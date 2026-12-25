using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Shell;

/// <summary>
/// The page view models made so far. A page that shows one project at a time (<see cref="PageDefinition.IsOfOneProject"/>)
/// has one for each project it was shown for, on that project's own connection: what is selected, filtered and open in a
/// project is there when it is shown again, and an answer that comes later is for the page that asked. While it shows all of
/// them together (<see cref="ShownProject.IsOfAll"/>) it has one more, of all.
/// </summary>
internal sealed class OpenPages(ShownProject shown)
{
    private readonly List<OpenPage> _open = [];

    /// <summary>Their view models.</summary>
    public IEnumerable<object> ViewModels => _open.Select(o => o.ViewModel);

    /// <summary>The view model of <paramref name="page"/>, for <paramref name="project"/> where the page is of one, or null when it was not shown yet.</summary>
    public object? Find(PageDefinition page, ActiveConnection? project)
    {
        var owner = OwnerOf(page, project);
        return _open.Find(o => o.Page == page && o.Owner == owner)?.ViewModel;
    }

    /// <summary>The view model of <paramref name="page"/> for the context's project, made when there is none.</summary>
    public object Open(PageDefinition page, FeatureContext context)
    {
        if (Find(page, context.Connection) is { } open)
        {
            return open;
        }

        var owner = OwnerOf(page, context.Connection);
        var made = (owner is PageOwner.AllProjects ? page.CreateForAll! : page.CreateViewModel)(context);
        _open.Add(new OpenPage(page, owner, made, ShapeOf(page, context.Services.Settings.Current)));
        return made;
    }

    /// <summary>Whether <paramref name="page"/> shows all projects together now.</summary>
    public bool IsOfAll(PageDefinition page) => page.CreateForAll is not null && shown.IsOfAll(page.Key);

    private PageOwner OwnerOf(PageDefinition page, ActiveConnection? project) => IsOfAll(page) ? new PageOwner.AllProjects() : PageOwner.Of(page, project);

    /// <summary>Takes out the pages <paramref name="isGone"/> says; the caller hides and disposes them.</summary>
    public IReadOnlyList<OpenPage> Take(Predicate<OpenPage> isGone)
    {
        IReadOnlyList<OpenPage> gone = _open.FindAll(isGone);
        _ = _open.RemoveAll(isGone);
        return gone;
    }

    /// <summary>What of <paramref name="settings"/> the page's view model is built from (<see cref="PageDefinition.Shape"/>).</summary>
    public static string ShapeOf(PageDefinition page, AppSettings settings) => page.Shape?.Invoke(settings) ?? string.Empty;
}

/// <summary>What a page's view model was made for.</summary>
internal abstract record PageOwner
{
    private PageOwner()
    {
    }

    /// <summary>The page shows the whole app (My work, Settings).</summary>
    public sealed record WholeApp : PageOwner;

    /// <summary>The page shows one project at a time: this one.</summary>
    /// <param name="Key">The project.</param>
    public sealed record OneProject(ProjectKey Key) : PageOwner;

    /// <summary>The page can show one project at a time, and shows all of them together.</summary>
    public sealed record AllProjects : PageOwner;

    /// <summary>The page shows one project at a time, and there is no connection.</summary>
    public sealed record NoProject : PageOwner;

    public static PageOwner Of(PageDefinition page, ActiveConnection? project) =>
        !page.IsOfOneProject ? new WholeApp()
        : project is null ? new NoProject()
        : new OneProject(project.Key);
}

/// <summary>A page view model that was made.</summary>
/// <param name="Page">Its page.</param>
/// <param name="Owner">What it was made for.</param>
/// <param name="ViewModel">The view model.</param>
/// <param name="Shape">What it was built from.</param>
internal sealed record OpenPage(PageDefinition Page, PageOwner Owner, object ViewModel, string Shape);
