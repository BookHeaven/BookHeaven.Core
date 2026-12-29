using BookHeaven.Core.Features.Reader.Models;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;

namespace BookHeaven.Core.Components.Reader;

internal sealed class ReaderSurfaceInterop(IJSRuntime jsRuntime) : IAsyncDisposable
{
    private const string ModulePath = "./_content/BookHeaven.Core/Components/Reader/ReaderSurface.razor.js";
    private const string GetReaderContextMethod = "getReaderContext";
    private const string WaitForAssetsMethod = "waitForAssets";
    private IJSObjectReference? _module;

    public async Task InitializeAsync()
    {
        try
        {
            _module = await jsRuntime.InvokeAsync<IJSObjectReference>("import", ModulePath);
        }
        catch (JSException exception)
        {
            throw new InvalidOperationException("Failed to load the reader surface module.", exception);
        }
    }

    public async Task<ReaderContext> GetReaderContextAsync(ElementReference chapter)
    {
        try
        {
            var info = await GetModule().InvokeAsync<ReaderContextInfo>(GetReaderContextMethod, chapter);
            return ReaderContext.FromBrowserInfo(info);
        }
        catch (JSException exception)
        {
            throw new InvalidOperationException("Failed to measure the reader surface.", exception);
        }
    }

    public async Task WaitForAssetsToLoadAsync(ElementReference chapter, string? fontFamily)
    {
        try
        {
            await GetModule().InvokeVoidAsync(WaitForAssetsMethod, chapter, fontFamily);
        }
        catch (JSException exception)
        {
            throw new InvalidOperationException("Failed to load the reader assets.", exception);
        }
    }

    private IJSObjectReference GetModule() =>
        _module ?? throw new InvalidOperationException("The reader module has not been initialized.");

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
