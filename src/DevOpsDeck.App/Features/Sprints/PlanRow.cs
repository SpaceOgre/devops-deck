using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevOpsDeck.App.Features.WorkItems;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.Sprints;

/// <summary>
/// A row of one side of the Plan view: a story, or a task or bug of an open story. What the work item says is
/// <see cref="Item"/> (the row every work item list uses); the rest is the plan's.
/// </summary>
public sealed partial class PlanRow(int id, Action<PlanRow> tick, Action<PlanRow> fold) : ObservableObject
{
    public int Id { get; } = id;

    /// <summary>The work item as the lists show it.</summary>
    public WorkItemRowViewModel Item { get; } = new(id);

    [ObservableProperty]
    public partial bool IsChild { get; set; }

    [ObservableProperty]
    public partial bool IsTicked { get; set; }

    [ObservableProperty]
    public partial bool CanFold { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FoldText))]
    public partial bool IsOpen { get; set; }

    /// <summary><c>new, from the backlog</c> on a story moved in; <c>1/4 done</c> on another; empty on a child.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBadge), nameof(BadgeToolTip))]
    public partial string Badge { get; set; } = string.Empty;

    [ObservableProperty]
    public partial BadgeTone BadgeTone { get; set; }

    /// <summary>What changed under a drafted story, so it is not sent; empty for none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMark))]
    public partial string Mark { get; set; } = string.Empty;

    /// <summary>On a child: <c>comes along</c>, <c>stays</c> or <c>already there</c>.</summary>
    [ObservableProperty]
    public partial string Note { get; set; } = string.Empty;

    public bool HasBadge => Badge.Length > 0;

    /// <summary>A progress badge in words (<see cref="StoryProgress.Description"/>); null for any other badge.</summary>
    public string? BadgeToolTip => HasBadge && Badge == Item.Progress ? Item.ProgressToolTip : null;

    public bool HasMark => Mark.Length > 0;

    public bool IsStory => !IsChild;

    public string FoldText => IsOpen ? "Hide its tasks and bugs" : "Show its tasks and bugs";

    partial void OnIsChildChanged(bool value) => OnPropertyChanged(nameof(IsStory));

    [RelayCommand]
    public void ToggleTick() => tick(this);

    [RelayCommand]
    public void ToggleFold() => fold(this);
}

/// <summary>How many of a side's stories one person has.</summary>
public sealed record PlanPerson(Shared.People.PersonKey? Person, string Name, int Count)
{
    public string Text => Count.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public string ToolTip => $"{Name}: {Text} {(Count == 1 ? "story" : "stories")}";
}

/// <summary>A choice of a side's chooser.</summary>
public sealed partial class PlanChoice(PlanPlace place, Action<PlanChoice> choose) : ObservableObject
{
    public PlanPlace Place { get; } = place;

    public string Name => Place.Name;

    [ObservableProperty]
    public partial string Detail { get; set; } = string.Empty;

    /// <summary>Off when the other side shows it.</summary>
    [ObservableProperty]
    public partial bool IsEnabled { get; set; } = true;

    [ObservableProperty]
    public partial bool IsChosen { get; set; }

    /// <summary>Whether a dragged story is over it.</summary>
    [ObservableProperty]
    public partial bool IsDropTarget { get; set; }

    [RelayCommand]
    public void Choose()
    {
        if (IsEnabled)
        {
            choose(this);
        }
    }
}

/// <summary>One side of the Plan view: its place, what it lists, what is ticked and its selection.</summary>
public sealed partial class PlanSide : ObservableObject
{
    public PlanSide(bool isLeft)
    {
        IsLeft = isLeft;
        Selection = new RowSelection<PlanRow>(() => [.. Rows], r => r.Id);
    }

    public bool IsLeft { get; }

    public ObservableRowList<PlanRow> Rows { get; } = [];

    public RowSelection<PlanRow> Selection { get; }

    public HashSet<int> Ticked { get; } = [];

    public System.Collections.ObjectModel.ObservableCollection<PlanChoice> Choices { get; } = [];

    public PlanPlace? Place { get; set; }

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    /// <summary><c>14 days left</c>, <c>28 Dec – 15 Jan</c>.</summary>
    [ObservableProperty]
    public partial string Dates { get; set; } = string.Empty;

    /// <summary><c>4 stories, 3 new, 1 moved out</c>.</summary>
    [ObservableProperty]
    public partial string Count { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPeople))]
    public partial IReadOnlyList<PlanPerson> People { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNobody), nameof(HasPeople))]
    public partial string? Nobody { get; set; }

    public bool HasNobody => Nobody is not null;

    public bool HasPeople => !IsLeft && (People.Count > 0 || Nobody is not null);

    [ObservableProperty]
    public partial string? Empty { get; set; }

    [ObservableProperty]
    public partial bool IsChooserOpen { get; set; }

    /// <summary>Whether the keys are this side's.</summary>
    [ObservableProperty]
    public partial bool IsActive { get; set; }

    [ObservableProperty]
    public partial string TickedText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasTicks { get; set; }

    [ObservableProperty]
    public partial string MoveText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool CanMoveTicked { get; set; }

    [RelayCommand]
    public void ToggleChooser() => IsChooserOpen = !IsChooserOpen;
}
