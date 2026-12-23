namespace DevOpsDeck.App.Shared.Actions;

/// <summary>
/// Copy id and Copy link, which every kind of row offers (pull requests, work items, pipeline runs, deploy approvals):
/// Ctrl+C and Ctrl+Shift+C when no text is selected (<c>ListKeyboard</c>), the palette, a row's right-click menu and
/// <c>--action copy-id</c> / <c>copy-link</c>. They send nothing to Azure DevOps, so they skip the confirmation and a
/// toast says what was copied. The names are the same for every kind, so a page that mixes kinds (home) starts them on
/// whichever row is selected.
/// </summary>
public static class CopyActions
{
    /// <summary>The action name of Copy id.</summary>
    public const string IdName = "copy-id";

    /// <summary>The action name of Copy link.</summary>
    public const string LinkName = "copy-link";

    /// <summary>Copy id's key.</summary>
    public const string IdShortcut = "Ctrl+C";

    /// <summary>Copy link's key.</summary>
    public const string LinkShortcut = "Ctrl+Shift+C";

    /// <summary>Copy id for a kind of row: <c>Pull request: copy id</c>.</summary>
    /// <param name="kind">The palette's prefix: <c>Pull request</c>.</param>
    /// <param name="what">What the id is, in the tooltip: <c>the pull request's id</c>.</param>
    public static ActionDescriptor Id(string kind, string what) =>
        new(IdName, $"{kind}: copy id", "Copy id", IdShortcut) { ToolTipLabel = $"Copy {what}", Icon = "Icon.Copy" };

    /// <summary>Copy link for a kind of row: <c>Pull request: copy link</c>.</summary>
    /// <param name="kind">The palette's prefix.</param>
    /// <param name="what">Whose web page, in the tooltip: <c>the pull request's</c>.</param>
    public static ActionDescriptor Link(string kind, string what) =>
        new(LinkName, $"{kind}: copy link", "Copy link", LinkShortcut) { ToolTipLabel = $"Copy the link to {what} page", Icon = "Icon.Copy" };
}
