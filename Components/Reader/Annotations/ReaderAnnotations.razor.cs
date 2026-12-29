using BookHeaven.Core.Abstractions;
using BookHeaven.Core.Entities;
using BookHeaven.Core.Enums;
using BookHeaven.Core.Extensions;
using BookHeaven.Core.Features.Reader.Abstractions;
using Microsoft.AspNetCore.Components;

namespace BookHeaven.Core.Components.Reader.Annotations;

public sealed partial class ReaderAnnotations : IAsyncDisposable
{
    [Inject] private IReaderAnnotationService AnnotationService { get; set; } = null!;
    [Inject] private IAlertService AlertService { get; set; } = null!;

    [Parameter] public RenderFragment<ReaderAnnotations>? Content { get; set; }
    [Parameter] public RenderFragment<ReaderAnnotations>? NoteTemplate { get; set; }
    [Parameter] public EventCallback<BookAnnotation> OnOpenAnnotation { get; set; }

    public BookAnnotation? EditingAnnotation { get; private set; }
    public IReadOnlyList<BookAnnotation> Annotations => AnnotationService.GetAllAnnotations();

    protected override void OnInitialized() => AnnotationService.OnHighlightsChanged += RefreshUi;

    public Task OpenAnnotationAsync(BookAnnotation annotation) => OnOpenAnnotation.InvokeAsync(annotation);

    public void EditNote(BookAnnotation annotation)
    {
        EditingAnnotation = annotation.Clone();
        StateHasChanged();
    }

    public async Task DeleteAnnotationAsync(BookAnnotation annotation)
    {
        var result = await AnnotationService.DeleteAnnotationAsync(annotation.BookAnnotationId);
        if (result.IsFailure) await AlertService.ShowToastAsync(result.Error.Description, AlertSeverity.Error);
    }

    public async Task DeleteNoteAsync(BookAnnotation annotation)
    {
        var result = await AnnotationService.SaveAnnotationAsync(annotation.WithNote(null));
        if (result.IsFailure) await AlertService.ShowToastAsync(result.Error.Description, AlertSeverity.Error);
    }

    public async Task SaveNoteAsync(BookAnnotation annotation)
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
        EditingAnnotation = null;
        StateHasChanged();
    }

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

    public ValueTask DisposeAsync()
    {
        AnnotationService.OnHighlightsChanged -= RefreshUi;
        return ValueTask.CompletedTask;
    }
}
