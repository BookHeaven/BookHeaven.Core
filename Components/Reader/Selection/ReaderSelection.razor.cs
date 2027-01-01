using BookHeaven.Core.Abstractions;
using BookHeaven.Core.Entities;
using BookHeaven.Core.Extensions;
using BookHeaven.Core.Enums;
using BookHeaven.Core.Features.Reader.Abstractions;
using BookHeaven.Core.Localization;
using BookHeaven.Core.Shared;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace BookHeaven.Core.Components.Reader.Selection;

public sealed partial class ReaderSelection : IAsyncDisposable
{
    [Inject] private IJSRuntime JsRuntime { get; set; } = null!;
    [Inject] private IReaderService ReaderService { get; set; } = null!;
    [Inject] private IReaderAnnotationService AnnotationService { get; set; } = null!;
    [Inject] private IAlertService AlertService { get; set; } = null!;

    [Parameter] public RenderFragment<ReaderSelection>? SelectionTemplate { get; set; }
    [Parameter] public RenderFragment<ReaderSelection>? NoteTemplate { get; set; }
    [Parameter] public EventCallback<string> CopyRequested { get; set; }
    [Parameter] public EventCallback AnnotationLocationNotFound { get; set; }
    [Parameter] public string StartHandleLabel { get; set; } = string.Empty;
    [Parameter] public string EndHandleLabel { get; set; } = string.Empty;

    private DotNetObjectReference<ReaderSelection>? _dotNetReference;
    private IJSObjectReference? _module;
    private SelectionActionState _selectionActionState;
    private SelectionAction _selectionActions;
    private bool _restoreHighlightsOnNextRender;
    private bool _disposed;
    private EditingHighlight? _editingHighlight;
    private BookAnnotation? _noteAnnotation;
    private BookAnnotation? _pendingNavigation;
    private double _selectionActionLeft;
    private double _selectionActionTop;

    public bool IsSelectionActionVisible => _selectionActionState is not SelectionActionState.Hidden;
    public bool IsSelectionActionPositioned => _selectionActionState is SelectionActionState.Positioned;
    public bool IsEditedHighlightModified =>
        _editingHighlight?.State is EditingHighlightState.Modified;
    public bool IsNoteEditorVisible => _noteAnnotation is not null;
    public BookAnnotation? NoteAnnotation => _noteAnnotation;
    public SelectionAction SelectionActions => _selectionActions;
    public double SelectionActionLeft => _selectionActionLeft;
    public double SelectionActionTop => _selectionActionTop;

    protected override void OnInitialized()
    {
        AnnotationService.OnHighlightsChanged += OnHighlightsChanged;
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            await InitializeModuleAsync();
        }

        if (_module is null) return;

        if (IsSelectionActionVisible)
        {
            try
            {
                await _module.InvokeVoidAsync("ClampSelectionAction");
            }
            catch (JSException exception)
            {
                throw new InvalidOperationException("Failed to position the selection actions.", exception);
            }
            
            if (_selectionActionState is SelectionActionState.AwaitingPosition)
            {
                _selectionActionState = SelectionActionState.Positioned;
                StateHasChanged();
            }
        }

        if (_restoreHighlightsOnNextRender)
        {
            _restoreHighlightsOnNextRender = false;
            await RestoreHighlightsAsync();
        }
    }

    // The module is published only once initialized: other renders can happen while this is pending.
    private async Task InitializeModuleAsync()
    {
        try
        {
            var module = await JsRuntime.InvokeAsync<IJSObjectReference>("import",
                "./_content/BookHeaven.Core/Components/Reader/Selection/ReaderSelection.razor.js");
            if (_disposed)
            {
                await module.DisposeAsync();
                return;
            }

            _dotNetReference = DotNetObjectReference.Create(this);
            await module.InvokeVoidAsync(
                "Initialize",
                _dotNetReference,
                StartHandleLabel,
                EndHandleLabel);
            if (_disposed)
            {
                await DisposeModuleAsync(module);
                return;
            }

            _module = module;
        }
        catch (JSException exception)
        {
            throw new InvalidOperationException("Failed to initialize text selection.", exception);
        }
    }

    private static async Task DisposeModuleAsync(IJSObjectReference module)
    {
        try
        {
            await module.InvokeVoidAsync("Dispose");
            await module.DisposeAsync();
        }
        catch (JSDisconnectedException)
        {
        }
    }

    public async Task RestoreHighlightsAsync()
    {
        if (_module is null)
        {
            _restoreHighlightsOnNextRender = true;
            return;
        }

        try
        {
            await _module.InvokeVoidAsync("RestoreHighlights", AnnotationService.GetAnnotationsForCurrentChapter());
            await CompletePendingNavigationAsync();
        }
        catch (JSException exception)
        {
            throw new InvalidOperationException("Failed to restore highlights.", exception);
        }
    }

    public async Task NavigateToAnnotationAsync(BookAnnotation annotation)
    {
        var currentChapter = ReaderService.State?.ChapterNumber;
        _pendingNavigation = annotation;
        if (!ReaderService.NavigateToAnnotation(annotation))
        {
            _pendingNavigation = null;
            await AnnotationLocationNotFound.InvokeAsync();
            return;
        }

        if (currentChapter == annotation.ChapterIndex)
        {
            await CompletePendingNavigationAsync();
        }
    }

    private async Task CompletePendingNavigationAsync()
    {
        if (_pendingNavigation is not { } annotation) return;
        _pendingNavigation = null;
        if (ReaderService.State?.ChapterNumber != annotation.ChapterIndex)
        {
            await AnnotationLocationNotFound.InvokeAsync();
            return;
        }

        var page = await GetPageForTextOffsetAsync(annotation.StartOffset);
        if (page is null)
        {
            await AnnotationLocationNotFound.InvokeAsync();
            return;
        }

        ReaderService.NavigateToPage(page.Value);
    }

    public async Task<int?> GetPageForTextOffsetAsync(int offset)
    {
        if (_module is null) throw new InvalidOperationException("The selection module is not initialized.");
        try
        {
            return await _module.InvokeAsync<int?>("GetPageForTextOffset", offset);
        }
        catch (JSException exception)
        {
            throw new InvalidOperationException("Failed to locate the annotation.", exception);
        }
    }

    [JSInvokable("OnTextSelected")]
    public Task OnTextSelected(
        string? text,
        double left,
        double top,
        int startOffset,
        int endOffset,
        bool isEditingHighlight,
        int originalStartOffset,
        int originalEndOffset,
        bool isEditingHighlightModified)
    {
        _selectionActionState = string.IsNullOrWhiteSpace(text)
            ? SelectionActionState.Hidden
            : SelectionActionState.AwaitingPosition;
        _selectionActionLeft = left;
        _selectionActionTop = top;
        if (isEditingHighlight)
        {
            var annotation = _editingHighlight?.Annotation;
            if (annotation is null ||
                annotation.StartOffset != originalStartOffset ||
                annotation.EndOffset != originalEndOffset)
            {
                var existing = AnnotationService.GetAnnotationForRange(originalStartOffset, originalEndOffset);
                annotation = existing is not null &&
                             existing.StartOffset == originalStartOffset &&
                             existing.EndOffset == originalEndOffset
                    ? existing.Clone()
                    : null;
            }

            _editingHighlight = annotation is null
                ? null
                : new EditingHighlight(
                    annotation,
                    isEditingHighlightModified
                        ? EditingHighlightState.Modified
                        : EditingHighlightState.Unmodified);
        }
        else
        {
            _editingHighlight = null;
        }

        _selectionActions = !IsSelectionActionVisible || IsEditedHighlightModified
            ? SelectionAction.None
            : (AnnotationService.HasUnhighlightedInRange(startOffset, endOffset)
                ? SelectionAction.Highlight
                : SelectionAction.None)
              | (AnnotationService.HasRemovableAnnotationsInRange(startOffset, endOffset)
                  ? SelectionAction.RemoveHighlight
                  : SelectionAction.None)
              | (!isEditingHighlight && AnnotationService.HasAdjacentAnnotations(startOffset, endOffset)
                  ? SelectionAction.Combine
                  : SelectionAction.None);
        return InvokeAsync(StateHasChanged);
    }

    [JSInvokable("OnSelectionPageTurn")]
    public bool OnSelectionPageTurn(int direction)
    {
        var state = ReaderService.State;
        if (state is null) return false;

        switch (direction)
        {
            case 1:
            {
                if (state.PageNumber >= state.TotalPages) return false;
                ReaderService.NextPage();
                break;
            }
            case -1:
            {
                if (state.PageNumber <= 1) return false;
                ReaderService.PreviousPage();
                break;
            }
            default:
                return false;
        }

        return true;
    }

    public async Task ApplyHighlight()
    {
        await UpdateHighlightsFromSelectionAsync(range =>
            AnnotationService.AddAnnotationAsync(range.StartOffset, range.EndOffset, range.Text));
    }

    public async Task CombineHighlights()
    {
        await UpdateHighlightsFromSelectionAsync(range =>
            AnnotationService.CombineAdjacentAnnotationsAsync(range.StartOffset, range.EndOffset, range.Text));
    }

    public async Task RemoveHighlight()
    {
        await UpdateHighlightsFromSelectionAsync(range =>
            AnnotationService.RemoveAnnotationsAsync(range.StartOffset, range.EndOffset));
    }

    public async Task ApplyEditedHighlight()
    {
        if (_module is null || _editingHighlight is null) return;

        try
        {
            var annotation = _editingHighlight.Annotation.Clone();
            var range = await _module.InvokeAsync<HighlightRange?>("ConsumeSelection", true);
            HideSelectionAction();
            _editingHighlight = null;
            if (range is null) return;

            annotation.StartOffset = range.StartOffset;
            annotation.EndOffset = range.EndOffset;
            annotation.Text = range.Text;
            var result = await AnnotationService.UpdateAnnotationRangeAsync(annotation);
            if (result.IsFailure)
            {
                await AlertService.ShowToastAsync(result.Error.Description, AlertSeverity.Error);
            }
        }
        catch (JSException)
        {
            await AlertService.ShowToastAsync(Translations.FAILED_TO_SAVE_CHANGES, AlertSeverity.Error);
        }
    }

    public async Task CopySelection()
    {
        if (_module is null) return;

        try
        {
            var text = await _module.InvokeAsync<string?>("GetSelectedText");
            if (string.IsNullOrEmpty(text)) return;

            await CopyRequested.InvokeAsync(text);
            HideSelectionAction();
        }
        catch (JSException)
        {
            await AlertService.ShowToastAsync(Translations.FAILED_TO_COPY_SELECTION, AlertSeverity.Error);
        }
        catch (InvalidOperationException)
        {
            await AlertService.ShowToastAsync(Translations.FAILED_TO_COPY_SELECTION, AlertSeverity.Error);
        }
    }

    private async Task UpdateHighlightsFromSelectionAsync(Func<HighlightRange, Task<Result>> update)
    {
        if (_module is null) return;

        try
        {
            var range = await _module.InvokeAsync<HighlightRange?>("ConsumeSelection");
            Result? result = null;
            if (range is not null)
            {
                result = await update(range);
            }
            HideSelectionAction();
            _editingHighlight = null;
            if (result is { IsFailure: true })
            {
                await AlertService.ShowToastAsync(result.Error.Description, AlertSeverity.Error);
            }
        }
        catch (JSException)
        {
            await AlertService.ShowToastAsync(Translations.FAILED_TO_UPDATE_HIGHLIGHT, AlertSeverity.Error);
        }
    }

    public async Task EditNote()
    {
        if (_module is null) return;

        try
        {
            var range = await _module.InvokeAsync<HighlightRange?>("ConsumeSelection");
            if (range is null) return;

            var existingAnnotation = AnnotationService.GetAnnotationForRange(range.StartOffset, range.EndOffset);
            _noteAnnotation = existingAnnotation?.Clone() ?? new BookAnnotation
            {
                ChapterIndex = ReaderService.State?.ChapterNumber ?? 0,
                ChapterTitle = ReaderService.State?.ChapterTitle ?? string.Empty,
                StartOffset = range.StartOffset,
                EndOffset = range.EndOffset,
                Text = range.Text
            };
            HideSelectionAction();
        }
        catch (JSException)
        {
            await AlertService.ShowToastAsync(Translations.FAILED_TO_EDIT_NOTE, AlertSeverity.Error);
        }
    }

    public async Task SaveNote(BookAnnotation annotation)
    {
        var result = await AnnotationService.SaveAnnotationAsync(annotation);
        if (result.IsFailure)
        {
            await AlertService.ShowToastAsync(result.Error.Description, AlertSeverity.Error);
            return;
        }

        CancelNote();
    }

    public void CancelNote()
    {
        _noteAnnotation = null;
        StateHasChanged();
    }

    private void HideSelectionAction()
    {
        _selectionActionState = SelectionActionState.Hidden;
        StateHasChanged();
    }

    private async void OnHighlightsChanged()
    {
        _restoreHighlightsOnNextRender = true;
        try
        {
            await InvokeAsync(StateHasChanged);
        }
        catch (Exception exception)
        {
            await DispatchExceptionAsync(exception);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        AnnotationService.OnHighlightsChanged -= OnHighlightsChanged;
        try
        {
            if (_module is not null)
            {
                await DisposeModuleAsync(_module);
            }
        }
        finally
        {
            _dotNetReference?.Dispose();
        }
    }
}
