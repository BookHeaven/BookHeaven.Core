using BookHeaven.Core.Abstractions.Services;
using BookHeaven.Core.DOM.Services.Abstractions;
using BookHeaven.Core.Entities;
using BookHeaven.Core.Extensions;
using BookHeaven.Core.Features.Books;
using BookHeaven.Core.Features.BooksProgress;
using BookHeaven.Core.Features.Reader.Abstractions;
using BookHeaven.Core.Features.Reader.Enums;
using BookHeaven.Core.Features.Reader.Extensions;
using BookHeaven.Core.Features.Reader.Models;
using BookHeaven.EbookManager.Abstractions;
using BookHeaven.EbookManager.Entities;
using BookHeaven.EbookManager.Enums;
using Mediator;

namespace BookHeaven.Core.Features.Reader.Services;

public sealed class ReaderService(
    IUrlBuilder urlBuilder,
    IReaderSettingsService readerSettingsService,
    IEbookManagerProvider ebookManagerProvider,
    IReaderCacheService readerCacheService,
    IPageCalculator pageCalculator,
    ISender sender,
    IReaderAnnotationService annotationService,
    TimeProvider timeProvider) : IReaderService
{
    private ReaderRecountState _recountState = ReaderRecountState.None;
    private int _columnCount = 1;

    public ReaderState? State { get; private set; }
    private ReaderFlowState FlowState { get; set; } = ReaderFlowState.Uninitialized;
    private ReaderPageCalculationState PageCalculationState { get; set; } = ReaderPageCalculationState.NotStarted;

    public bool IsInitialLoadReady =>
        FlowState is ReaderFlowState.Ready or ReaderFlowState.WaitingForChapterAssets;
    public bool IsCurrentChapterLoaded => FlowState == ReaderFlowState.Ready;
    public bool IsCalculatingPages => PageCalculationState is
        ReaderPageCalculationState.CalculatingInitialPages or ReaderPageCalculationState.RecalculatingPages;

    public ProfileSettings? Settings => readerSettingsService.ReaderSettings;

    public event Action? OnPageChanged;
    public event Action? OnChapterChanged;
    public event Action? OnTotalPagesChanged;

    private static readonly TimeSpan SaveProgressInterval = TimeSpan.FromSeconds(5);

    private Guid _bookId;
    private Guid _profileId;
    private BookProgress? _progress;
    private ITimer? _saveTimer;
    private volatile bool _isDirty;
    private int _isSaving;

    private CancellationTokenSource? _calcCts;
    private Guid _assetLoadToken = Guid.NewGuid();
    private IReaderViewAdapter? _viewAdapter;
    private int _viewFlowRunning;

    public async Task<Result> InitializeAsync(Guid bookId, Guid profileId, IReaderViewAdapter viewAdapter)
    {
        ArgumentNullException.ThrowIfNull(viewAdapter);

        TransitionFlowTo(ReaderFlowState.Uninitialized);
        TransitionPageCalculationTo(ReaderPageCalculationState.NotStarted);
        TransitionRecountTo(ReaderRecountState.None);
        _viewAdapter = viewAdapter;

        _bookId = bookId;
        _profileId = profileId;
        State = new(timeProvider);
        await readerSettingsService.LoadSettings(profileId);

        var getBook = await sender.Send(new GetBook.Query { BookId = bookId });
        if (getBook.IsFailure) return FailInitialization(getBook.Error);
        var book = getBook.Value;

        var getProgress = await sender.Send(new GetBookProgressByProfile.Query(bookId, profileId));
        if (getProgress.IsFailure) return FailInitialization(getProgress.Error);
        _progress = getProgress.Value;

        var getAnnotations = await annotationService.InitializeAsync(bookId, profileId);
        if (getAnnotations.IsFailure) return FailInitialization(getAnnotations.Error);

        // Debounced auto-save: a navigation marks the progress dirty and the timer
        // persists it at most once per interval, so rapid page turns don't hit the
        // database on every turn.
        if(_saveTimer is not null) await _saveTimer.DisposeAsync();
        _saveTimer = timeProvider.CreateTimer(timer =>
        {
            if (_isDirty && _isSaving == 0)
            {
                _ = SaveProgressAsync();
            }
        }, null, SaveProgressInterval, SaveProgressInterval);

        State.SetEbook(await LoadEbookAsync(book));
        TransitionFlowTo(ReaderFlowState.Initialized);
        return Result.Success();
    }

    private Result FailInitialization(Error error)
    {
        TransitionFlowTo(ReaderFlowState.Initialized);
        return Result.Failure(error);
    }

    public async Task<bool> AdvanceViewAsync()
    {
        var viewAdapter = _viewAdapter
            ?? throw new InvalidOperationException("The reader view adapter has not been initialized.");

        if (Interlocked.Exchange(ref _viewFlowRunning, 1) != 0) return false;

        try
        {
            switch (FlowState)
            {
                case ReaderFlowState.Initialized:
                    await InitializeViewAsync(viewAdapter);
                    return true;

                case ReaderFlowState.WaitingForInitialAssets or ReaderFlowState.WaitingForChapterAssets:
                    await WaitForChapterAssetsAsync(viewAdapter);
                    return true;

                case ReaderFlowState.Ready when _recountState == ReaderRecountState.Requested:
                    await RecountPagesAsync(viewAdapter);
                    return true;

                default:
                    return false;
            }
        }
        finally
        {
            Interlocked.Exchange(ref _viewFlowRunning, 0);
        }
    }

    private async Task InitializeViewAsync(IReaderViewAdapter viewAdapter)
    {
        var context = await viewAdapter.GetReaderContextAsync();
        _columnCount = Math.Max(1, context.ColumnCount);
        await LoadCachedPagesAsync(context);
        if (State?.PagesPerChapter.Length > 0)
        {
            NavigateToInitialPage();
        }
        else
        {
            await UpdateTotalPagesAsync(context);
        }

        InvalidateAssetLoad();
    }

    private async Task WaitForChapterAssetsAsync(IReaderViewAdapter viewAdapter)
    {
        var assetLoadToken = _assetLoadToken;
        await viewAdapter.WaitForAssetsToLoadAsync();
        if (IsAssetWaitStale(assetLoadToken) || PageCalculationState != ReaderPageCalculationState.Ready) return;

        await viewAdapter.RestoreHighlightsAsync();
        if (IsAssetWaitStale(assetLoadToken)) return;

        TransitionFlowTo(ReaderFlowState.Ready);
    }

    private async Task RecountPagesAsync(IReaderViewAdapter viewAdapter)
    {
        TransitionRecountTo(ReaderRecountState.None);
        var calculationCompleted = false;
        try
        {
            var context = await viewAdapter.GetReaderContextAsync();
            _columnCount = Math.Max(1, context.ColumnCount);
            await UpdateTotalPagesAsync(context);
            calculationCompleted = true;
        }
        finally
        {
            // Re-queue the recount when it failed so the next advance retries it.
            if (!calculationCompleted && _recountState == ReaderRecountState.None)
            {
                TransitionRecountTo(ReaderRecountState.Requested);
            }
        }
    }

    public void RequestPageRecount()
    {
        if (IsCalculatingPages)
        {
            TransitionRecountTo(ReaderRecountState.RequestedDuringCalculation);
        }
        else
        {
            TransitionRecountTo(ReaderRecountState.Requested);
        }
    }

    private async Task LoadCachedPagesAsync(ReaderContext readerContext)
    {
        if (State?.Ebook is null || Settings is null) return;
        var options = Settings.ToPageCalculatorOptions(readerContext);
        var cachedPages = await readerCacheService.LoadCachedPagesAsync(_bookId, options.CalculateHash());
        if (cachedPages.Length > 0)
        {
            State.SetPagesPerChapter(cachedPages);
        }
    }

    private async Task<Ebook> LoadEbookAsync(Book book)
    {
        var format = (Format)book.Format;
        var reader = ebookManagerProvider.GetReader(format);
        var ebookFilePath = urlBuilder.EbookFilePath(book.BookId, book.Format);
        var content = await readerCacheService.LoadCachedContentAsync(_bookId, format);
        if (content is null)
        {
            var ebook = await reader.ReadAllAsync(ebookFilePath);
            _ = readerCacheService.CacheContentAsync(_bookId, format, ebook.Content);
            return ebook;
        }

        return new Ebook
        {
            FilePath = ebookFilePath,
            Format = format,
            Title = book.Title ?? Path.GetFileNameWithoutExtension(ebookFilePath),
            Content = content
        };
    }

    public void PauseTimer()
    {
        _saveTimer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        State?.PauseTimer();
    }

    public void ResumeTimer()
    {
        _saveTimer?.Change(SaveProgressInterval, SaveProgressInterval);
        State?.ResumeTimer();
    }

    private async Task CalculatePagesAsync(ReaderContext readerContext)
    {
        if (State?.Ebook is null || Settings is null) return;

        var calculationState = PageCalculationState is
            ReaderPageCalculationState.Ready or ReaderPageCalculationState.RecalculatingPages
            ? ReaderPageCalculationState.RecalculatingPages
            : ReaderPageCalculationState.CalculatingInitialPages;
        TransitionPageCalculationTo(calculationState);
        var cts = new CancellationTokenSource();
        _calcCts = cts;

        var options = Settings.ToPageCalculatorOptions(readerContext);
        try
        {
            int[] pageCounts;
            if (State.IsComic)
            {
                if (State.Ebook.Pages == 0)
                {
                    var metadata = await ebookManagerProvider.GetReader(State.Ebook.Format)
                        .ReadMetadataAsync(State.Ebook.FilePath);
                    State.Ebook.Pages = metadata.Pages;
                }

                pageCounts = ComicPagesPerChapter(State.Ebook.Pages, options.ColumnCount);
            }
            else
            {
                var pages = await pageCalculator.CalculatePagesAsync(State.Ebook, options, cts.Token);
                pageCounts = ToPagesPerChapter(pages, options.ColumnCount);
            }
            State.SetPagesPerChapter(pageCounts);
            _ = readerCacheService.SaveCachedPagesAsync(_bookId, _profileId, options.CalculateHash(), pageCounts);
            OnTotalPagesChanged?.Invoke();
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // Disposal cancels the active calculation; discard its partial result.
        }
        finally
        {
            if (ReferenceEquals(_calcCts, cts)) _calcCts = null;
            if (_recountState == ReaderRecountState.RequestedDuringCalculation)
            {
                TransitionRecountTo(ReaderRecountState.Requested);
            }
            var isInitialCalculation = calculationState == ReaderPageCalculationState.CalculatingInitialPages;
            TransitionPageCalculationTo(
                FlowState == ReaderFlowState.Uninitialized || isInitialCalculation
                    ? ReaderPageCalculationState.NotStarted
                    : ReaderPageCalculationState.Ready);
            cts.Dispose();
        }
    }

    private static int[] ToPagesPerChapter(int[] columnCounts, int columnCount)
    {
        return columnCount <= 1 ? columnCounts : columnCounts.Select(columns => (columns + columnCount - 1) / columnCount).ToArray();
    }

    private static int[] ComicPagesPerChapter(int pageCount, int columnCount)
    {
        var spreadCount = Math.Max(1, (int)Math.Ceiling(pageCount / (double)Math.Max(1, columnCount)));
        return [spreadCount];
    }

    private void ChangeChapter(int chapter, int page)
    {
        State!.SetChapterAndPage(chapter, page);
        annotationService.SetChapter(chapter, State.ChapterTitle);
        MarkDirty();
        InvalidateAssetLoad();
        OnChapterChanged?.Invoke();
    }

    /// <summary>
    /// Invalidates any in-flight asset wait and moves the flow into the matching
    /// waiting state so the new chapter's assets are loaded before going Ready.
    /// </summary>
    private void InvalidateAssetLoad()
    {
        _assetLoadToken = Guid.NewGuid();
        if (FlowState is ReaderFlowState.Initialized or ReaderFlowState.WaitingForInitialAssets)
        {
            TransitionFlowTo(ReaderFlowState.WaitingForInitialAssets);
        }
        else if (FlowState is ReaderFlowState.Ready or ReaderFlowState.WaitingForChapterAssets)
        {
            TransitionFlowTo(ReaderFlowState.WaitingForChapterAssets);
        }
    }

    private void MarkDirty()
    {
        _isDirty = true;
    }

    private void NavigateToInitialPage()
    {
        if (State is null) return;

        // Clamp the saved chapter first so its page count is read from a valid index.
        var targetChapter = Math.Clamp(_progress?.Chapter ?? 0, 0, Math.Max(0, State.TotalChapters - 1));
        var chapterPageCount = State.PagesPerChapter.ElementAtOrDefault(targetChapter);
        var targetPage = 1;

        if (chapterPageCount > 0 && _progress?.ChapterProgress > 0)
        {
            targetPage = Math.Clamp((int)Math.Round(_progress.ChapterProgress * chapterPageCount), 1, chapterPageCount);
        }

        _progress?.StartDate ??= DateTimeOffset.Now;
        ChangeChapter(targetChapter, targetPage);
        State.StartTimer();
        TransitionPageCalculationTo(ReaderPageCalculationState.Ready);
    }

    private async Task UpdateTotalPagesAsync(ReaderContext context)
    {
        await CalculatePagesAsync(context);
        if (PageCalculationState is
            ReaderPageCalculationState.NotStarted or ReaderPageCalculationState.CalculatingInitialPages)
        {
            NavigateToInitialPage();
        }
    }

    private void TransitionFlowTo(ReaderFlowState nextState)
    {
        if (FlowState == nextState) return;

        var isAllowed = (FlowState, nextState) switch
        {
            (_, ReaderFlowState.Uninitialized) => true,
            (ReaderFlowState.Uninitialized, ReaderFlowState.Initialized) => true,
            (ReaderFlowState.Initialized, ReaderFlowState.WaitingForInitialAssets) => true,
            (ReaderFlowState.WaitingForInitialAssets, ReaderFlowState.Ready) => true,
            (ReaderFlowState.Ready, ReaderFlowState.WaitingForChapterAssets) => true,
            (ReaderFlowState.WaitingForChapterAssets, ReaderFlowState.Ready) => true,
            _ => false
        };

        if (!isAllowed)
        {
            throw new InvalidOperationException($"Invalid reader flow transition: {FlowState} -> {nextState}.");
        }

        FlowState = nextState;
    }

    private void TransitionPageCalculationTo(ReaderPageCalculationState nextState)
    {
        if (PageCalculationState == nextState) return;

        var isAllowed = (PageCalculationState, nextState) switch
        {
            (_, ReaderPageCalculationState.NotStarted) => true,
            (ReaderPageCalculationState.NotStarted, ReaderPageCalculationState.CalculatingInitialPages) => true,
            (ReaderPageCalculationState.NotStarted, ReaderPageCalculationState.Ready) => true,
            (ReaderPageCalculationState.Ready, ReaderPageCalculationState.RecalculatingPages) => true,
            (ReaderPageCalculationState.RecalculatingPages, ReaderPageCalculationState.Ready) => true,
            _ => false
        };

        if (!isAllowed)
        {
            throw new InvalidOperationException(
                $"Invalid page calculation transition: {PageCalculationState} -> {nextState}.");
        }

        PageCalculationState = nextState;
    }

    private void TransitionRecountTo(ReaderRecountState nextState)
    {
        if (_recountState == nextState) return;

        var isAllowed = (_recountState, nextState) switch
        {
            (_, ReaderRecountState.None) => true,
            (ReaderRecountState.None, ReaderRecountState.Requested) => true,
            (ReaderRecountState.None, ReaderRecountState.RequestedDuringCalculation) => true,
            (ReaderRecountState.Requested, ReaderRecountState.RequestedDuringCalculation) => true,
            (ReaderRecountState.RequestedDuringCalculation, ReaderRecountState.Requested) => true,
            _ => false
        };

        if (!isAllowed)
        {
            throw new InvalidOperationException($"Invalid page recount transition: {_recountState} -> {nextState}.");
        }

        _recountState = nextState;
    }

    private static bool IsWaitingForAssets(ReaderFlowState state) =>
        state is ReaderFlowState.WaitingForInitialAssets or ReaderFlowState.WaitingForChapterAssets;

    private bool IsAssetWaitStale(Guid assetLoadToken) =>
        assetLoadToken != _assetLoadToken || !IsWaitingForAssets(FlowState);

    public void NavigateToChapter(TocEntry tocEntry)
    {
        if(State is null) return;
        var chapter = State?.Ebook!.Content.Chapters.Index().FirstOrDefault(i => i.Item.Identifier == tocEntry.Id);
        if(chapter?.Item is null) return;
        ChangeChapter(chapter.Value.Index, ResolveChapterPage(tocEntry, chapter.Value.Index));
    }

    /// <summary>
    /// Computes the spread page to open when a table of contents entry targets a
    /// specific page within its chapter (like each comic page). Entries without a
    /// page target always open at the first spread.
    /// </summary>
    private int ResolveChapterPage(TocEntry tocEntry, int chapterIndex)
    {
        if (tocEntry.Page is not { } targetPage || targetPage <= 1) return 1;

        var page = (int)Math.Ceiling(targetPage / (double)_columnCount);
        var chapterPageCount = State!.PagesPerChapter.ElementAtOrDefault(chapterIndex);
        return chapterPageCount > 0 ? Math.Clamp(page, 1, chapterPageCount) : Math.Max(1, page);
    }

    public void NextPage() => MovePage(1);

    public void PreviousPage() => MovePage(-1);

    private void MovePage(int direction)
    {
        if (State is null || State.TotalPages <= 0) return;

        var targetPage = State.PageNumber + direction;
        if (targetPage >= 1 && targetPage <= State.TotalPages)
        {
            SetPageWithinChapter(targetPage);
            return;
        }

        var targetChapter = State.ChapterNumber + direction;
        if (targetChapter < 0 || targetChapter >= State.TotalChapters) return;

        var targetPageNumber = direction > 0 ? 1 : State.PagesPerChapter.ElementAtOrDefault(targetChapter);
        ChangeChapter(targetChapter, targetPageNumber);
        OnTotalPagesChanged?.Invoke();
    }

    private void SetPageWithinChapter(int pageNumber)
    {
        State!.SetChapterAndPage(State.ChapterNumber, pageNumber);
        MarkDirty();
        OnPageChanged?.Invoke();
    }

    public void NextChapter()
    {
        if (State is null || State.ChapterNumber >= State.TotalChapters - 1) return;
        ChangeChapter(State.ChapterNumber + 1, 1);
    }

    public void PreviousChapter()
    {
        if (State is null || State.ChapterNumber <= 0) return;
        ChangeChapter(State.ChapterNumber - 1, 1);
    }

    public async Task SaveProgressAsync()
    {
        var state = State;
        var progress = _progress;
        if (state is null || progress is null || state.TotalPages == 0) return;
        // Only one save may be in flight; a concurrent call is dropped because the
        // in-flight save already reflects the latest navigation.
        if (Interlocked.Exchange(ref _isSaving, 1) == 1) return;
        try
        {
            progress.Chapter = state.ChapterNumber;
            progress.ChapterProgress = (double)state.ChapterProgress;

            if (progress.EndDate is null)
            {
                progress.Progress = state.ProgressAsPercentage;
                progress.ElapsedTime += state.GetElapsedReadingTime();
                progress.LastRead = DateTimeOffset.Now;

                if (state.ChapterNumber == state.Ebook!.Content.Chapters.Count - 1 &&
                    state.PageNumber == state.TotalPages)
                {
                    progress.EndDate = DateTimeOffset.Now;
                }
            }

            await sender.Send(new UpdateBookProgress.Command(progress));
            _isDirty = false;
        }
        finally
        {
            Interlocked.Exchange(ref _isSaving, 0);
        }
    }

    public bool NavigateToAnnotation(BookAnnotation annotation)
    {
        var chapters = State?.Ebook?.Content.Chapters;
        if (State is null || chapters is null) return false;
        if (annotation.ChapterIndex < 0 || annotation.ChapterIndex >= chapters.Count) return false;

        if (annotation.ChapterIndex != State.ChapterNumber)
        {
            ChangeChapter(annotation.ChapterIndex, 1);
        }
        else
        {
            SetPageWithinChapter(1);
        }
        return true;
    }

    public void NavigateToPage(int pageNumber)
    {
        if (State is null) return;

        var pageCount = State.PagesPerChapter.ElementAtOrDefault(State.ChapterNumber);
        var targetPageNumber = Math.Clamp(pageNumber, 1, Math.Max(1, pageCount));
        if (State.PageNumber == targetPageNumber) return;

        SetPageWithinChapter(targetPageNumber);
    }

    public void Dispose()
    {
        TransitionFlowTo(ReaderFlowState.Uninitialized);
        TransitionPageCalculationTo(ReaderPageCalculationState.NotStarted);
        TransitionRecountTo(ReaderRecountState.None);
        State = null;
        _bookId = Guid.Empty;
        _profileId = Guid.Empty;
        _progress = null;
        _viewAdapter = null;
        InvalidateAssetLoad();
        annotationService.Clear();
        // Waiting here also guarantees an in-flight save (whose state was already
        // captured locally) completes before the service is torn down.
        _saveTimer?.Dispose();
        _saveTimer = null;
        _calcCts?.Cancel();
        readerSettingsService.Dispose();
    }
}
