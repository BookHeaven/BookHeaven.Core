using BookHeaven.Core.Features.Reader.Abstractions;
using BookHeaven.EbookManager.Entities;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace BookHeaven.Core.Components.Reader.TableOfContents;

public sealed partial class ReaderTocEntry : IAsyncDisposable
{
    private const string ModulePath = "./_content/BookHeaven.Core/Components/Reader/TableOfContents/ReaderTocEntry.razor.js";

    [Inject] private IReaderService ReaderService { get; set; } = null!;
    [Inject] private IJSRuntime JsRuntime { get; set; } = null!;

    [Parameter, EditorRequired] public TocEntry Entry { get; set; } = null!;
    [Parameter] public string? CurrentChapterId { get; set; }
    [Parameter] public bool ScrollSelectedIntoView { get; set; }
    [Parameter] public bool ExpandOnSelectionChange { get; set; }
    [Parameter] public RenderFragment<ReaderTocEntry>? Content { get; set; }

    public bool IsExpanded { get; private set; }
    public bool IsSelected => Entry.Id is not null && Entry.Id == CurrentChapterId;

    private IJSObjectReference? _module;
    private TocEntry? _lastEntry;
    private string? _lastSelectedChapterId;
    private bool _shouldScroll;

    protected override void OnParametersSet()
    {
        if (!ReferenceEquals(_lastEntry, Entry) || ExpandOnSelectionChange)
        {
            IsExpanded = Entry.Entries.Count > 0 && Entry.ContainsEntry(CurrentChapterId ?? string.Empty);
            _lastEntry = Entry;
        }

        if (IsSelected && _lastSelectedChapterId != Entry.Id)
        {
            _shouldScroll = ScrollSelectedIntoView;
            _lastSelectedChapterId = Entry.Id;
        }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!_shouldScroll || Entry.Id is null) return;
        try
        {
            _module ??= await JsRuntime.InvokeAsync<IJSObjectReference>("import", ModulePath);
            await _module.InvokeVoidAsync("scrollToEntry", Entry.Id);
            _shouldScroll = false;
        }
        catch (JSException exception)
        {
            throw new InvalidOperationException("Failed to scroll to the current chapter.", exception);
        }
    }

    public void Toggle()
    {
        IsExpanded = !IsExpanded;
        StateHasChanged();
    }

    public void Navigate() => ReaderService.NavigateToChapter(Entry);

    public async ValueTask DisposeAsync()
    {
        if (_module is null) return;
        try
        {
            await _module.DisposeAsync();
        }
        catch (JSDisconnectedException)
        {
        }
    }
}
