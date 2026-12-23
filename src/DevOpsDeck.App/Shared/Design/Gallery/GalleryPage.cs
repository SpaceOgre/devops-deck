namespace DevOpsDeck.App.Shared.Design.Gallery;

/// <summary>Which style gallery page <c>--gallery</c> shows instead of the main content.</summary>
public enum GalleryPage
{
    None,

    /// <summary><c>--gallery</c>: every token and control, then the three-pane composite.</summary>
    Full,

    /// <summary><c>--gallery composite</c>: only the three-pane composite.</summary>
    Composite,

    /// <summary>
    /// <c>--gallery rows</c>: only the sections feature slices add (the pull request and work item rows at three list widths), for
    /// <c>artifacts/screenshots/rows-*.png</c>.
    /// </summary>
    Rows,
}
