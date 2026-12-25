using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// The page view models made so far. A page that shows one project at a time (<see cref="PageDefinition.IsOfOneProject"/>)
/// has one for each project it was shown for, on that project's own connection: what is selected, filtered and open in a
/// project is there when it is shown again, and an answer that comes later is for the page that asked.
/// </summary>
internal sealed class OpenPages
{
    private readonly List<OpenPage> _open = [];

    /// <summary>Their view models.</summary>
    public IEnumerable<object> ViewModels => _open.Select(o => o.ViewModel);

    /// <summary>The view model of <paramref name="page"/>, for <paramref name="project"/> where the page is of one, or null when it was not shown yet.</summary>
    public object? Find(PageDefinition page, ActiveConnection? project) => _open.Find(o => o.Page == page && o.Project == ProjectOf(page, project))?.ViewModel;

    /// <summary>The view model of <paramref name="page"/> for the context's project, made when there is none.</summary>
    public object Open(PageDefinition page, FeatureContext context)
    {
        if (Find(page, context.Connection) is { } open)
        {
            return open;
        }

        var made = page.CreateViewModel(context);
        _open.Add(new OpenPage(page, ProjectOf(page, context.Connection), made, ShapeOf(page, context.Services.Settings.Current)));
        return made;
    }

    /// <summary>Takes out the pages <paramref name="isGone"/> says; the caller hides and disposes them.</summary>
    public IReadOnlyList<OpenPage> Take(Predicate<OpenPage> isGone)
    {
        IReadOnlyList<OpenPage> gone = _open.FindAll(isGone);
        _ = _open.RemoveAll(isGone);
        return gone;
    }

    /// <summary>What of <paramref name="settings"/> the page's view model is built from (<see cref="PageDefinition.Shape"/>).</summary>
    public static string ShapeOf(PageDefinition page, AppSettings settings) => page.Shape?.Invoke(settings) ?? string.Empty;

    private static ProjectKey? ProjectOf(PageDefinition page, ActiveConnection? project) => page.IsOfOneProject ? project?.Key : null;
}

/// <summary>A page view model that was made.</summary>
/// <param name="Page">Its page.</param>
/// <param name="Project">The project it is of, for a page that shows one at a time; else null.</param>
/// <param name="ViewModel">The view model.</param>
/// <param name="Shape">What it was built from.</param>
internal sealed record OpenPage(PageDefinition Page, ProjectKey? Project, object ViewModel, string Shape);
