namespace BookHeaven.Core.Components.Reader.Selection;

[Flags]
public enum SelectionAction
{
    None = 0,
    Highlight = 1 << 0,
    RemoveHighlight = 1 << 1,
    Combine = 1 << 2
}

public static class SelectionActionExtensions
{
    public static bool Contains(this SelectionAction actions, SelectionAction action) =>
        (actions & action) == action;
}