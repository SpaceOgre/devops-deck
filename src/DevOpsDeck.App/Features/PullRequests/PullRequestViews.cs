using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Features.PullRequests;

/// <summary>One entry of the view switcher: Mine, All active, or a view the user saved.</summary>
/// <param name="Name">What the switcher shows.</param>
/// <param name="Scope">Mine or all active.</param>
/// <param name="Filter">The filters it sets (none for Mine and All active).</param>
/// <param name="IsSaved">Whether the user saved it (it can be renamed and deleted).</param>
public sealed record PullRequestViewOption(string Name, PullRequestScope Scope, PullRequestFilter Filter, bool IsSaved)
{
    public override string ToString() => Name;
}

/// <summary>What the page's small dialog is doing.</summary>
public enum PullRequestViewDialog
{
    None,
    Save,
    Rename,
    Delete,
}

/// <summary>
/// The Pull requests page's views: the switcher (<see cref="Options"/>: Mine, the default and the page as it always was;
/// All active; then the user's saved views) and the small dialog that saves, renames or deletes one. A saved view is a
/// scope and filters under a name, kept per user in <c>settings.json</c> (<c>pullRequestViews</c>, never in a profile),
/// with the view shown last, which the page shows again on start. Nothing here is sent to Azure DevOps, so it does not go
/// through the action pipeline; the dialog has the confirm dialog's look, and a delete asks first. No Avalonia types.
/// </summary>
public sealed partial class PullRequestViews : ObservableObject
{
    /// <summary>The switcher's first entry, and the default.</summary>
    public const string MineName = "Mine";

    /// <summary>The switcher's second entry.</summary>
    public const string AllActiveName = "All active";

    private readonly IPullRequestList _panel;
    private readonly SettingsStore _settings;
    private bool _choosing;

    public PullRequestViews(IPullRequestList panel, SettingsStore settings)
    {
        _panel = panel ?? throw new ArgumentNullException(nameof(panel));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        Rebuild();
        var stored = _settings.Current.PullRequestViewOptions;
        Choose(Find(stored.LastView) ?? Options[0], remember: false);
    }

    /// <summary>The switcher's entries, in order.</summary>
    public ObservableCollection<PullRequestViewOption> Options { get; } = [];

    /// <summary>The view chosen; choosing one sets the panel's scope and filters (and remembers it for the next start).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSavedSelected))]
    [NotifyCanExecuteChangedFor(nameof(RenameCommand), nameof(DeleteCommand))]
    public partial PullRequestViewOption? Selected { get; set; }

    /// <summary>Whether the view chosen is a saved one (Rename and Delete apply).</summary>
    public bool IsSavedSelected => Selected?.IsSaved == true;

    /// <summary>The dialog shown, or none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDialogOpen), nameof(DialogTitle), nameof(DialogDescription), nameof(DialogConfirmText),
        nameof(IsDialogDestructive), nameof(DialogNameLabel), nameof(DialogDetails))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmDialogCommand))]
    public partial PullRequestViewDialog Dialog { get; private set; }

    public bool IsDialogOpen => Dialog != PullRequestViewDialog.None;

    /// <summary>The name typed in the save or rename dialog.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DialogDescription), nameof(DialogDetails))]
    [NotifyCanExecuteChangedFor(nameof(ConfirmDialogCommand))]
    public partial string DialogName { get; set; } = string.Empty;

    public string DialogTitle => Dialog switch
    {
        PullRequestViewDialog.Save => "Save view",
        PullRequestViewDialog.Rename => $"Rename “{Selected?.Name}”",
        PullRequestViewDialog.Delete => $"Delete the view “{Selected?.Name}”?",
        PullRequestViewDialog.None => string.Empty,
    };

    /// <summary>What the dialog does, in one sentence, and why it cannot yet when the name does not do.</summary>
    public string DialogDescription => Dialog switch
    {
        PullRequestViewDialog.Save when NameProblem(DialogName, null) is { } problem => problem,
        PullRequestViewDialog.Save when Saved(DialogName) is { } same =>
            $"Replaces the saved view “{same.Name}” with what the list shows now. Kept in this app only; nothing is sent to Azure DevOps.",
        PullRequestViewDialog.Save => "Keeps what the list shows now under a name, in the view switcher and the palette. Kept in this app only; nothing is sent to Azure DevOps.",
        PullRequestViewDialog.Rename when NameProblem(DialogName, Selected?.Name) is { } problem => problem,
        PullRequestViewDialog.Rename => "Only the name changes. Nothing is sent to Azure DevOps.",
        PullRequestViewDialog.Delete => "The view goes from the switcher and the palette; the pull requests are not touched, and nothing is sent to Azure DevOps. It cannot be undone, but saving the same filters again brings it back.",
        PullRequestViewDialog.None => string.Empty,
    };

    /// <summary>What the view holds: <c>All active · Repository: orders-api · Draft: no drafts</c>.</summary>
    public string DialogDetails => Dialog switch
    {
        PullRequestViewDialog.Save => PullRequestFilterRules.Describe(_panel.Scope, _panel.Filter),
        PullRequestViewDialog.Rename or PullRequestViewDialog.Delete => Selected is { } view ? PullRequestFilterRules.Describe(view.Scope, view.Filter) : string.Empty,
        PullRequestViewDialog.None => string.Empty,
    };

    /// <summary>The name field's label; null hides it (Delete).</summary>
    public string? DialogNameLabel => Dialog is PullRequestViewDialog.Save or PullRequestViewDialog.Rename ? "Name" : null;

    public string DialogConfirmText => Dialog switch
    {
        PullRequestViewDialog.Save => "Save view",
        PullRequestViewDialog.Rename => "Rename",
        PullRequestViewDialog.Delete => "Delete view",
        PullRequestViewDialog.None => string.Empty,
    };

    public bool IsDialogDestructive => Dialog == PullRequestViewDialog.Delete;

    /// <summary>Chooses the view named <paramref name="name"/> (ignoring case; <c>all</c> is All active); false when none is.</summary>
    public bool Choose(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (Find(name) is not { } view)
        {
            return false;
        }

        Selected = view;
        return true;
    }

    /// <summary>
    /// Takes over the views saved, renamed and deleted while this page was not shown (another project's page did it). The view
    /// chosen stays, also under a new name; one that is gone or holds something else now is followed only while the list
    /// shows just what it held. Nothing is remembered: the user chose nothing here.
    /// </summary>
    public void FollowSettings()
    {
        var before = Options.Where(o => o.IsSaved).ToList();
        if (_settings.Current.PullRequestViewOptions.Views.Select(OptionOf).SequenceEqual(before))
        {
            return;
        }

        Dialog = PullRequestViewDialog.None;
        var was = Selected;
        Rebuild();
        if (was is null)
        {
            return;
        }

        var isAsSaved = _panel.Scope == was.Scope && _panel.Filter == was.Filter;
        var now = Find(was.Name)
            ?? Options.FirstOrDefault(o => o.IsSaved && o.Scope == was.Scope && o.Filter == was.Filter && !before.Any(b => Same(b.Name, o.Name)));
        if (now is not null && !isAsSaved)
        {
            Mark(now);
        }
        else if (now is not null || isAsSaved)
        {
            Choose(now ?? Options[0], remember: false);
        }
        else
        {
            Mark(Options.First(o => !o.IsSaved && o.Scope == _panel.Scope));
        }
    }

    /// <summary>Opens the save dialog for what the list shows now, with <paramref name="name"/> typed (else the view's name).</summary>
    [RelayCommand]
    public void Save(string? name = null)
    {
        DialogName = name ?? (Selected is { IsSaved: true } saved ? saved.Name : string.Empty);
        Dialog = PullRequestViewDialog.Save;
    }

    [RelayCommand(CanExecute = nameof(IsSavedSelected))]
    public void Rename()
    {
        DialogName = Selected!.Name;
        Dialog = PullRequestViewDialog.Rename;
    }

    [RelayCommand(CanExecute = nameof(IsSavedSelected))]
    public void Delete()
    {
        DialogName = string.Empty;
        Dialog = PullRequestViewDialog.Delete;
    }

    [RelayCommand]
    public void CancelDialog() => Dialog = PullRequestViewDialog.None;

    /// <summary>Saves, renames or deletes, as the dialog says; then closes it.</summary>
    [RelayCommand(CanExecute = nameof(CanConfirmDialog))]
    public void ConfirmDialog()
    {
        if (!CanConfirmDialog())
        {
            return;
        }

        var dialog = Dialog;
        Dialog = PullRequestViewDialog.None;
        var name = DialogName.Trim();
        var views = _settings.Current.PullRequestViewOptions.Views.ToList();
        switch (dialog)
        {
            case PullRequestViewDialog.Save:
                var saved = new SavedPullRequestView(name, _panel.Scope, _panel.Filter);
                var index = views.FindIndex(v => Same(v.Name, name));
                if (index >= 0)
                {
                    views[index] = saved;
                }
                else
                {
                    views.Add(saved);
                }

                Store(views, name);
                break;
            case PullRequestViewDialog.Rename:
                var old = Selected!.Name;
                views = [.. views.Select(v => Same(v.Name, old) ? v with { Name = name } : v)];
                Store(views, name);
                break;
            case PullRequestViewDialog.Delete:
                var gone = Selected!.Name;
                views.RemoveAll(v => Same(v.Name, gone));
                Store(views, MineName);
                break;
        }
    }

    public bool CanConfirmDialog() => Dialog switch
    {
        PullRequestViewDialog.Save => NameProblem(DialogName, null) is null,
        PullRequestViewDialog.Rename => NameProblem(DialogName, Selected?.Name) is null,
        PullRequestViewDialog.Delete => IsSavedSelected,
        PullRequestViewDialog.None => false,
    };

    partial void OnSelectedChanged(PullRequestViewOption? value)
    {
        if (value is not null && !_choosing)
        {
            Choose(value, remember: true);
        }
    }

    // Shows the view: the panel takes its scope and filters, and the settings remember it for the next start.
    private void Choose(PullRequestViewOption view, bool remember)
    {
        Mark(view);
        _panel.Scope = view.Scope;
        _panel.Filter = view.Filter;
        if (remember)
        {
            _settings.Update(s => s with { PullRequestViews = s.PullRequestViewOptions with { LastView = view.Name } });
        }
    }

    // Writes the saved views, rebuilds the switcher and shows the view named show (as it now is).
    private void Store(List<SavedPullRequestView> views, string show)
    {
        _settings.Update(s => s with { PullRequestViews = new PullRequestViewSettings(views, show) });
        Rebuild();
        var view = Find(show) ?? Options[0];
        Mark(view);

        // A view saved or renamed is what the list shows already; after a delete, Mine shows.
        if (_panel.Scope != view.Scope || _panel.Filter != view.Filter)
        {
            _panel.Scope = view.Scope;
            _panel.Filter = view.Filter;
        }
    }

    // The switcher says the view; the list stays as it is.
    private void Mark(PullRequestViewOption view)
    {
        _choosing = true;
        try
        {
            Selected = view;
        }
        finally
        {
            _choosing = false;
        }
    }

    private static PullRequestViewOption OptionOf(SavedPullRequestView view) =>
        new(view.Name, view.Scope, view.Filter ?? PullRequestFilter.None, IsSaved: true);

    private void Rebuild()
    {
        _choosing = true;
        try
        {
            Options.Clear();
            Options.Add(new PullRequestViewOption(MineName, PullRequestScope.Mine, PullRequestFilter.None, IsSaved: false));
            Options.Add(new PullRequestViewOption(AllActiveName, PullRequestScope.AllActive, PullRequestFilter.None, IsSaved: false));
            foreach (var view in _settings.Current.PullRequestViewOptions.Views)
            {
                Options.Add(OptionOf(view));
            }
        }
        finally
        {
            _choosing = false;
        }
    }

    private PullRequestViewOption? Find(string? name) =>
        name is null ? null
        : string.Equals(name.Trim(), "all", StringComparison.OrdinalIgnoreCase) ? Options[1]
        : Options.FirstOrDefault(o => Same(o.Name, name.Trim()));

    private SavedPullRequestView? Saved(string name) =>
        _settings.Current.PullRequestViewOptions.Views.FirstOrDefault(v => Same(v.Name, name.Trim()));

    // Why a name will not do, or null: empty, a built-in view's, or (renaming) another saved view's.
    private string? NameProblem(string name, string? renaming)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0)
        {
            return "Type a name for the view.";
        }

        if (Same(trimmed, MineName) || Same(trimmed, AllActiveName))
        {
            return $"“{trimmed}” is a built-in view; choose another name.";
        }

        return renaming is not null && !Same(trimmed, renaming) && Saved(trimmed) is not null
            ? $"A view named “{trimmed}” exists already; choose another name."
            : null;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
