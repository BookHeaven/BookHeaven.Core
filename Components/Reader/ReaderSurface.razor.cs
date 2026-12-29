using BookHeaven.Core.Features.Reader.Abstractions;
using BookHeaven.Core.Features.Reader.Models;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace BookHeaven.Core.Components.Reader;

public sealed partial class ReaderSurface : IReaderViewAdapter
{
    [Inject] private IReaderService ReaderService { get; set; } = null!;
    [Inject] private IReaderSettingsService ReaderSettingsService { get; set; } = null!;
    [Inject] private IJSRuntime JsRuntime { get; set; } = null!;

    [Parameter] public Guid BookId { get; set; }
    [Parameter] public Guid ProfileId { get; set; }
    [Parameter] public string? Id { get; set; }
    [Parameter] public string? Class { get; set; }
    [Parameter] public RenderFragment? ChildContent { get; set; }
    [Parameter] public EventCallback RestoreHighlights { get; set; }
    [Parameter] public EventCallback ViewStateChanged { get; set; }

    private ElementReference _chapter;
    private ReaderSurfaceInterop? _interop;
    private bool _disposed;

    protected override async Task OnInitializedAsync()
    {
        ReaderService.OnPageChanged += RefreshUi;
        ReaderService.OnChapterChanged += RefreshUi;
        ReaderService.OnTotalPagesChanged += RefreshUi;
        ReaderSettingsService.OnSettingChanged += OnSettingChanged;

        var result = await ReaderService.InitializeAsync(BookId, ProfileId, this);
        if (result.IsFailure)
        {
            throw new InvalidOperationException(result.Error.Description);
        }
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            var interop = new ReaderSurfaceInterop(JsRuntime);
            await interop.InitializeAsync();
            if (_disposed)
            {
                await interop.DisposeAsync();
                return;
            }

            // Published only once loaded: other renders can happen while the import is pending.
            _interop = interop;
        }

        if (_interop is not null && await ReaderService.AdvanceViewAsync())
        {
            StateHasChanged();
            await ViewStateChanged.InvokeAsync();
        }
    }

    Task<ReaderContext> IReaderViewAdapter.GetReaderContextAsync() =>
        GetInterop().GetReaderContextAsync(_chapter);

    Task IReaderViewAdapter.WaitForAssetsToLoadAsync() =>
        GetInterop().WaitForAssetsToLoadAsync(_chapter, ReaderSettingsService.ReaderSettings?.SelectedFont);

    Task IReaderViewAdapter.RestoreHighlightsAsync() => RestoreHighlights.InvokeAsync();

    private ReaderSurfaceInterop GetInterop() =>
        _interop ?? throw new InvalidOperationException("The reader surface has not been initialized.");

    private async void RefreshUi()
    {
        try
        {
            await InvokeAsync(StateHasChanged);
        }
        catch (Exception exception)
        {
            await DispatchExceptionAsync(exception);
        }
    }

    private void OnSettingChanged(string? settingName) => RefreshUi();

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        ReaderService.OnPageChanged -= RefreshUi;
        ReaderService.OnChapterChanged -= RefreshUi;
        ReaderService.OnTotalPagesChanged -= RefreshUi;
        ReaderSettingsService.OnSettingChanged -= OnSettingChanged;
        try
        {
            await ReaderService.SaveProgressAsync();
        }
        finally
        {
            ReaderService.Dispose();
            if (_interop is not null)
            {
                await _interop.DisposeAsync();
            }
        }
    }
}
