using BookHeaven.Core.Entities;
using BookHeaven.Core.Features.Fonts;
using BookHeaven.Core.Features.Reader.Abstractions;
using Mediator;
using Microsoft.AspNetCore.Components;

namespace BookHeaven.Core.Components.Reader.Fonts;

public sealed partial class ReaderFontCatalog : IAsyncDisposable
{
    [Inject] private ISender Sender { get; set; } = null!;
    [Inject] private IReaderSettingsService SettingsService { get; set; } = null!;

    [Parameter] public bool SelectedFamilyOnly { get; set; }
    [Parameter] public bool FamiliesOnly { get; set; }
    [Parameter] public RenderFragment<IReadOnlyList<Font>>? Content { get; set; }

    private IReadOnlyList<Font> _fonts = [];
    private bool _loaded;
    private bool _disposed;
    private int _loadVersion;

    protected override async Task OnInitializedAsync()
    {
        SettingsService.OnSettingChanged += OnSettingChanged;
        if (!SelectedFamilyOnly) await LoadFontsAsync();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (SelectedFamilyOnly && !_loaded && SettingsService.ReaderSettings is not null)
        {
            await LoadFontsAsync();
            if (!_disposed) StateHasChanged();
        }
    }

    private async Task LoadFontsAsync()
    {
        var version = ++_loadVersion;
        var family = SelectedFamilyOnly ? SettingsService.ReaderSettings?.SelectedFont : null;
        var result = await Sender.Send(new GetAllFonts.Query(family));
        if (result.IsFailure) throw new InvalidOperationException(result.Error.Description);
        if (_disposed || version != _loadVersion) return;

        _fonts = FamiliesOnly
            ? result.Value.DistinctBy(font => font.Family).ToList()
            : result.Value;
        _loaded = true;
    }

    private async void OnSettingChanged(string? settingName)
    {
        if (!SelectedFamilyOnly || (!string.IsNullOrEmpty(settingName) &&
            settingName != nameof(SettingsService.ReaderSettings.SelectedFont))) return;
        try
        {
            await InvokeAsync(async () =>
            {
                await LoadFontsAsync();
                if (!_disposed) StateHasChanged();
            });
        }
        catch (Exception exception)
        {
            await DispatchExceptionAsync(exception);
        }
    }

    public ValueTask DisposeAsync()
    {
        _disposed = true;
        SettingsService.OnSettingChanged -= OnSettingChanged;
        return ValueTask.CompletedTask;
    }
}
