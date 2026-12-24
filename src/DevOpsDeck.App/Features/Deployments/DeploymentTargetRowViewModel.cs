using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.Items;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Panes;

namespace DevOpsDeck.App.Features.Deployments;

/// <summary>
/// One deploy target's row on the Deployments page (an environment of an app): updated in place on every refresh
/// (<see cref="Update"/>), so the selection stays. Its texts and tones come from <see cref="DeploymentPresenter"/>.
/// </summary>
public sealed partial class DeploymentTargetRowViewModel(string key) : FetchedRow, IPaneSubject
{
    /// <summary>The kind an <see cref="ItemRef"/> of a target has: <c>deploytarget:orders-api/Prod</c>. No tab opens it.</summary>
    public const string ItemKind = "deploytarget";

    /// <summary>The target's key, <c>{app}/{environment}</c>.</summary>
    public string Key { get; } = key;

    /// <summary>The target's state as last worked out.</summary>
    [ObservableProperty]
    public partial TargetDeployments? Target { get; private set; }

    /// <summary>The app, the group's title.</summary>
    [ObservableProperty]
    public partial string App { get; private set; } = string.Empty;

    /// <summary>The environment, the row's badge.</summary>
    [ObservableProperty]
    public partial string Environment { get; private set; } = string.Empty;

    /// <summary>The environment's badge tone (its <c>Environment.*</c> token, else neutral).</summary>
    [ObservableProperty]
    public partial BadgeTone EnvironmentTone { get; private set; }

    /// <summary>The profile's colour of an environment the design system has no token for, as a dot beside it; else null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEnvironmentColour))]
    public partial HexColour? EnvironmentColour { get; private set; }

    public bool HasEnvironmentColour => EnvironmentColour is not null;

    /// <summary>Whether the profile marks the environment as production.</summary>
    [ObservableProperty]
    public partial bool IsProduction { get; private set; }

    [ObservableProperty]
    public partial StatusKind Status { get; private set; }

    /// <summary>The current deployment's label (<c>v2.7.1</c>, <c>main @ 1a2b3c4</c>), or <c>not known</c>.</summary>
    [ObservableProperty]
    public partial string Current { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasCurrent { get; private set; }

    /// <summary>The current deployment's part note (<c>API only</c>); empty when it deployed every part on by default.</summary>
    [ObservableProperty]
    public partial string CurrentParts { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasCurrentParts { get; private set; }

    [ObservableProperty]
    public partial string Incoming { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string IncomingCompact { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial BadgeTone IncomingTone { get; private set; }

    [ObservableProperty]
    public partial bool HasIncoming { get; private set; }

    [ObservableProperty]
    public partial string Failed { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string FailedCompact { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial BadgeTone FailedTone { get; private set; }

    [ObservableProperty]
    public partial bool HasFailed { get; private set; }

    [ObservableProperty]
    public partial string Superseded { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasSuperseded { get; private set; }

    /// <summary>Why they are superseded, the badge's tooltip.</summary>
    [ObservableProperty]
    public partial string SupersededReason { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Age { get; private set; } = string.Empty;

    /// <summary>The app and environment, what the keys act on: <c>orders-api · Prod</c>.</summary>
    [ObservableProperty]
    public partial string Name { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string ToolTip { get; private set; } = string.Empty;

    /// <summary>What its card says (<see cref="ShowCard"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Spoken))]
    public partial DeploymentCard Card { get; private set; } = DeploymentCard.Empty;

    /// <summary>Its card's column: its environment's place in <see cref="DeploymentCard.Columns"/>.</summary>
    [ObservableProperty]
    public partial int Column { get; set; }

    /// <summary>The card as a screen reader says it.</summary>
    public string Spoken => $"{Name}: {Card.Spoken}";

    ItemRef IPaneSubject.Ref => new(ItemKind, Key);

    string IPaneSubject.SubjectName => Name;

    string IPaneSubject.ShortLabel => Environment;

    string? IPaneSubject.Title => App;

    string IPaneSubject.IconKey => KindIcons.Deployment;

    HexColour? IPaneSubject.IconColour => null;

    /// <summary>Shows <paramref name="target"/> as of <paramref name="now"/>.</summary>
    public void Update(TargetDeployments target, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(target);
        App = target.Target.App;
        Environment = target.Target.Environment;
        EnvironmentTone = Shared.Profiles.EnvironmentTone.Of(target.Environment?.Colour);
        EnvironmentColour = Shared.Profiles.EnvironmentTone.ColourOf(target.Environment?.Colour);
        IsProduction = target.Environment?.Production == true;
        Name = DeploymentPresenter.KeyText(target.Key);
        Status = DeploymentPresenter.Status(target);
        Current = DeploymentPresenter.CurrentLabel(target);
        HasCurrent = target.Current is not null;
        CurrentParts = DeploymentPresenter.CurrentParts(target);
        HasCurrentParts = CurrentParts.Length > 0;
        Incoming = DeploymentPresenter.IncomingBadge(target);
        IncomingCompact = DeploymentPresenter.IncomingCompact(target);
        IncomingTone = DeploymentPresenter.IncomingTone(target);
        HasIncoming = Incoming.Length > 0;
        Failed = DeploymentPresenter.FailedBadge(target);
        FailedCompact = DeploymentPresenter.FailedCompact(target);
        FailedTone = target.Failed is { } failed ? DeploymentPresenter.FailedTone(failed) : BadgeTone.Neutral;
        HasFailed = Failed.Length > 0;
        Superseded = DeploymentPresenter.SupersededBadge(target);
        HasSuperseded = Superseded.Length > 0;
        SupersededReason = WordText.Capital(DeploymentPresenter.SupersededReason(target));
        Age = DeploymentPresenter.Age(target, now);
        ToolTip = string.Join(
            "\n",
            new[]
            {
                HasCurrentParts ? $"{Name}: {Current} ({CurrentParts})" : $"{Name}: {Current}",
                Incoming.Length > 0 ? $"Incoming: {Incoming}" : null,
                Failed.Length > 0 ? $"Last finished: {Failed}" : null,
                Superseded.Length > 0 ? $"{Superseded} ({DeploymentPresenter.SupersededReason(target)})" : null,
                target.UnknownRuns.Count switch
                {
                    0 => null,
                    1 => "1 run whose timeline could not be read",
                    var n => $"{n.ToString(System.Globalization.CultureInfo.InvariantCulture)} runs whose timeline could not be read",
                },
            }.OfType<string>());

        // Last: the detail pane reloads on it, with everything above already set.
        Target = target;
    }

    /// <summary>Works the card out again: after an <see cref="Update"/>, or when whose the approvals are changed.</summary>
    public void ShowCard(DateTimeOffset now, Func<Guid, ApprovalWaitsFor> waitsFor, bool isRead)
    {
        if (Target is { } target)
        {
            Card = DeploymentCard.Of(target, now, waitsFor, isRead);
        }
    }
}

/// <summary>One app's group on the Deployments page: its targets in profile order.</summary>
/// <param name="app">The app, as the profile names it.</param>
/// <param name="selection">The page's selection of targets, which every group's list shows.</param>
public sealed partial class DeploymentAppGroup(string app, Shared.Lists.IRowSelection selection) : ObservableObject
{
    public string App { get; } = app;

    /// <summary>The page's selection of targets (one across the groups), for the group's list.</summary>
    public Shared.Lists.IRowSelection Selection { get; } = selection;

    /// <summary>The app's targets shown (after the filter), in profile order.</summary>
    public ObservableCollection<DeploymentTargetRowViewModel> Rows { get; } = [];

    /// <summary>
    /// A line under the group when a run of its targets could not be read: <c>Whether run 9119 deployed is unknown: …</c>;
    /// null otherwise.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNote))]
    public partial string? Note { get; set; }

    public bool HasNote => Note is not null;

    /// <summary>Whether the targets show as cards, one column per environment; else as rows.</summary>
    [ObservableProperty]
    public partial bool ShowsCards { get; set; }

    /// <summary>How many columns the cards have, the same for every app.</summary>
    [ObservableProperty]
    public partial int Columns { get; set; }

    /// <summary>What goes on in the app, beside its name over the cards; null when it is calm.</summary>
    [ObservableProperty]
    public partial DeploymentCardLine? Doing { get; set; }

    /// <summary>How many of its environments wait for approval while it deploys to another; else null.</summary>
    [ObservableProperty]
    public partial DeploymentCardLine? AlsoWaits { get; set; }
}
