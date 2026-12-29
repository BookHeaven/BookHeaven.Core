using BookHeaven.Core.Entities;

namespace BookHeaven.Core.Components.Reader.Selection;

internal sealed record EditingHighlight(BookAnnotation Annotation, EditingHighlightState State);
