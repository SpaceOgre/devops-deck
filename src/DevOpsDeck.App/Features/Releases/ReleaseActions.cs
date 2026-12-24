using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Items;

namespace DevOpsDeck.App.Features.Releases;

/// <summary>
/// The version actions, named once: <see cref="ReleaseDetailViewModel.StartAction"/>, the palette, the keys
/// (<see cref="ReleasesKeyboard"/>) and the detail pane's buttons read them. Only <see cref="Tag"/> writes, after its dialog.
/// </summary>
public static class ReleaseActions
{
    /// <summary>O: opens the tag (or the next version's branch) in the repository's files in the browser.</summary>
    public static ActionDescriptor Open { get; } =
        new("open", "Version: open in browser", "Open in browser", "O") { ToolTipLabel = "Open the tag in the repository in the browser", Icon = "Icon.External", Main = 1 };

    /// <summary>Copies the version's tag name (<c>v2.8.0</c>).</summary>
    public static ActionDescriptor CopyId { get; } = CopyActions.Id("Version", "the version's tag") with { Main = 2 };

    /// <summary>Copies the link to the tag in the repository.</summary>
    public static ActionDescriptor CopyLink { get; } = CopyActions.Link("Version", "the tag's") with { Main = 3 };

    /// <summary>Opens the dialog that tags the next version. It has no key: a tag may start a deployment.</summary>
    public static ActionDescriptor Tag { get; } =
        new("tag-version", "Version: tag it…", "Tag the version…", string.Empty) { ToolTipLabel = "Create the version's tag: a dialog shows what it will be put on first", Icon = KindIcons.Release };

    /// <summary>Every action, in the palette's order.</summary>
    public static IReadOnlyList<ActionDescriptor> All { get; } = [Tag, Open, CopyId, CopyLink];
}
