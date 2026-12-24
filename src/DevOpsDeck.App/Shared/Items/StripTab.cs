using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Shared.Items;

/// <summary>
/// A tab on the side pane's strip as the strip draws it: the list's selection (<see cref="SelectionTab"/>, narrow windows
/// only) or an item (<see cref="SidePaneTab"/>).
/// </summary>
public abstract partial class StripTab : ObservableObject
{
    /// <summary>The id as people write it (<c>!4821</c>, <c>4102</c>).</summary>
    public abstract string Label { get; }

    /// <summary>The title shown after the id.</summary>
    public abstract string? DisplayTitle { get; }

    /// <summary>The kind's icon in <c>Icons.axaml</c>.</summary>
    public abstract string IconKey { get; }

    /// <summary>The icon's colour from data, or null.</summary>
    public abstract HexColour? IconColour { get; }

    /// <summary>The state's dot.</summary>
    public abstract StatusKind Status { get; }

    /// <summary>The tab's tooltip and accessible name.</summary>
    public abstract string ToolTip { get; }

    /// <summary>Shows the tab (a click, Enter or Space).</summary>
    public abstract IRelayCommand ActivateCommand { get; }

    /// <summary>Closes the tab; null for one that cannot be closed (the selection's), which then has no close button.</summary>
    public abstract IRelayCommand? CloseCommand { get; }

    /// <summary>Moves the tab's item to the main area, or back from there (a double click); null for the selection's.</summary>
    public virtual IRelayCommand? MoveCommand => null;

    /// <summary>Whether the tab takes the keyboard focus (the selection's does not: showing it focuses the detail pane).</summary>
    public virtual bool IsFocusable => true;

    /// <summary>Drawn without a close button: a tab that cannot be closed (the selection's).</summary>
    public bool IsPinned => CloseCommand is null;

    /// <summary>Drawn as the tab shown (raised, with its bar).</summary>
    [ObservableProperty]
    public partial bool IsShown { get; internal set; }

    /// <summary>The pane the tab stands for has the focus (its bar is in the accent).</summary>
    [ObservableProperty]
    public partial bool IsPaneFocused { get; internal set; }
}

/// <summary>
/// The list's selection as the stage's first tab in a narrow window: named, iconed and coloured as the selected row
/// (<see cref="IPaneSubject"/>), following the selection as it changes. Not closable and not counted in
/// <see cref="SidePaneViewModel.MaxTabs"/>; showing it focuses the detail pane, where the page's own detail pane shows the
/// selection under the strip. Beside an item in the main area it is the page's detail pane as a tab, in a window of any
/// width, while something is selected.
/// </summary>
public sealed class SelectionTab : StripTab
{
    private readonly SidePaneViewModel _pane;
    private INotifyPropertyChanged? _page;

    internal SelectionTab(SidePaneViewModel pane)
    {
        _pane = pane;
        ActivateCommand = new RelayCommand(pane.ShowSelection);
    }

    /// <summary>The selected row, or null when nothing is selected (or the page shown has no list).</summary>
    public IPaneSubject? Subject { get; private set; }

    public override string Label => Subject?.ShortLabel ?? "None";

    public override string? DisplayTitle => Subject is { } subject ? subject.Title : "Nothing selected";

    public override string IconKey => Subject?.IconKey ?? "Icon.Neutral";

    public override HexColour? IconColour => Subject?.IconColour;

    public override StatusKind Status => Subject?.Status ?? StatusKind.Neutral;

    public override string ToolTip => Subject is { } subject
        ? (subject.Title is { Length: > 0 } title ? $"{subject.SubjectName} · {title}" : subject.SubjectName) + " (the list's selection)"
        : "The list's selection: nothing is selected";

    public override IRelayCommand ActivateCommand { get; }

    public override IRelayCommand? CloseCommand => null;

    public override bool IsFocusable => false;

    /// <summary>Follows <paramref name="page"/>'s selection (null: none).</summary>
    internal void Watch(IPanePage? page)
    {
        _page?.PropertyChanged -= OnPageChanged;
        _page = page as INotifyPropertyChanged;
        _page?.PropertyChanged += OnPageChanged;
        SetSubject(page?.Subject);
    }

    private void OnPageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(IPanePage.Subject) or null or "")
        {
            SetSubject((sender as IPanePage)?.Subject);
        }
        else if (e.PropertyName is nameof(IPanePage.SubjectName))
        {
            _pane.OnSelectionChanged(cameOrWent: false);
        }
    }

    private void SetSubject(IPaneSubject? subject)
    {
        if (ReferenceEquals(subject, Subject))
        {
            return;
        }

        var cameOrWent = Subject is null != subject is null;
        Subject?.PropertyChanged -= OnSubjectChanged;
        Subject = subject;
        Subject?.PropertyChanged += OnSubjectChanged;
        OnPropertyChanged(nameof(Subject));
        RaiseFace();
        _pane.OnSelectionChanged(cameOrWent);
    }

    // The row's data changed (a refresh, its details): read every part of the tab again.
    private void OnSubjectChanged(object? sender, PropertyChangedEventArgs e) => RaiseFace();

    private void RaiseFace()
    {
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(DisplayTitle));
        OnPropertyChanged(nameof(IconKey));
        OnPropertyChanged(nameof(IconColour));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(ToolTip));
    }
}

/// <summary>One tab of the side pane: its item, its kind's keys, and whether it is the one shown.</summary>
public sealed partial class SidePaneTab : StripTab
{
    internal SidePaneTab(IItemTab tab, KeyKind? keys, SidePaneViewModel pane)
    {
        Tab = tab;
        Keys = keys;
        IsPaneFocused = pane.Panes.IsSideFocused;
        ActivateCommand = new RelayCommand(() => pane.Show(this));
        MoveCommand = new RelayCommand(() => pane.ToggleMain(this));
        CloseCommand = new RelayCommand(() => pane.Close(this));
        CloseOthersCommand = new RelayCommand(() => pane.CloseOthers(this));
        CloseAllCommand = new RelayCommand(() => pane.CloseAll());
        tab.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(IItemTab.Ref):
                    CloseTheOther(pane);
                    break;
                case nameof(IItemTab.ShortLabel):
                    OnPropertyChanged(nameof(Label));
                    break;
                case nameof(IItemTab.IconKey):
                    OnPropertyChanged(nameof(IconKey));
                    break;
                case nameof(IItemTab.IconColour):
                    OnPropertyChanged(nameof(IconColour));
                    break;
                case nameof(IItemTab.Status):
                    OnPropertyChanged(nameof(Status));
                    break;
            }

            if (e.PropertyName is nameof(IItemTab.Title) or nameof(IItemTab.Name))
            {
                OnPropertyChanged(nameof(ToolTip));
            }

            if (e.PropertyName is nameof(IItemTab.Title) or nameof(IItemTab.IsLoading) or nameof(IItemTab.ErrorText))
            {
                OnPropertyChanged(nameof(DisplayTitle));
            }
        };
    }

    // The item turned out to be one that another tab shows: one of them closes, never the one in the main area, nor the one shown.
    private void CloseTheOther(SidePaneViewModel pane)
    {
        if (this != pane.Main.Active && pane.Main.Tab?.Ref == Tab.Ref)
        {
            pane.Close(this);
        }
        else if (pane.Tabs.FirstOrDefault(t => t != this && t.Tab.Ref == Tab.Ref) is { } other)
        {
            pane.Close(other == pane.Active ? this : other);
        }
    }

    /// <summary>The item.</summary>
    public IItemTab Tab { get; }

    /// <summary>The kind's keys, or null.</summary>
    public KeyKind? Keys { get; }

    // Says when the item may not be seen, given what opens the link it was opened by (null when it was opened by its id).
    private Func<IItemTab, Func<Task>?, ItemRefusal?>? _explain;
    private Func<Task>? _inBrowser;

    /// <summary>Why the item may not be seen, or null.</summary>
    internal ItemRefusal? Refusal => _explain?.Invoke(Tab, _inBrowser);

    /// <summary>See <see cref="SidePaneViewModel.Explain"/>.</summary>
    internal void Explain(Func<IItemTab, Func<Task>?, ItemRefusal?> explain, Func<Task>? inBrowser)
    {
        _explain = explain;
        _inBrowser = inBrowser ?? _inBrowser;
        OnPropertyChanged(nameof(DisplayTitle));
    }

    /// <summary>The side pane's active tab: the one it shows (in a narrow window, while the side pane has the focus).</summary>
    [ObservableProperty]
    public partial bool IsActive { get; internal set; }

    /// <summary>When it was last shown, by the side pane's own count (the cap closes the smallest).</summary>
    internal long LastShown { get; set; }

    public override string Label => Tab.ShortLabel;

    public override string IconKey => Tab.IconKey;

    public override HexColour? IconColour => Tab.IconColour;

    public override StatusKind Status => Tab.Status;

    /// <summary>The tab's tooltip: <c>Task 4150 · Add retry budget…</c>.</summary>
    public override string ToolTip => Tab.Title is { Length: > 0 } title ? $"{Tab.Name} · {title}" : Tab.Name;

    /// <summary>What the tab shows as its title: the item's, else "Loading…" while it is read, else "Could not load".</summary>
    public override string? DisplayTitle => Tab.Title is { Length: > 0 } title ? title
        : Tab.IsLoading ? "Loading…"
        : Refusal is not null ? "No access"
        : Tab.ErrorText is not null ? "Could not load"
        : null;

    /// <summary>Shows the tab and focuses the side pane (a click).</summary>
    public override IRelayCommand ActivateCommand { get; }

    /// <inheritdoc />
    public override IRelayCommand MoveCommand { get; }

    /// <summary>Closes the tab (its button, a middle click, Ctrl+W on the shown one).</summary>
    public override IRelayCommand CloseCommand { get; }

    public IRelayCommand CloseOthersCommand { get; }

    public IRelayCommand CloseAllCommand { get; }
}
