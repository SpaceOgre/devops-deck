using DevOpsDeck.App.Features.Releases;
using DevOpsDeck.Phone.Team;

namespace DevOpsDeck.Phone;

/// <summary>What the Pipelines place keeps for each project: its last tab, the calendar's fold and the line about a profile.</summary>
public sealed partial class PhoneApp
{
    /// <summary>The line that deployments and releases need a team profile: without a profile, until its cross.</summary>
    public bool ShowsProfileLine => Session is { HasProfile: false } && Settings.Shown is { ProfileLineHidden: false };

    /// <summary>The words of that line.</summary>
    public const string ProfileLineWords = "Deployments and releases need a team profile.";

    /// <summary>Shows a tab of the Pipelines place, and keeps it for the next time.</summary>
    public void ShowPipelinesTab(PipelinesTab tab)
    {
        Session?.Team?.Show(tab);
        SetAnyway(s => s.WithShown(p => p with { PipelinesTab = tab }));
    }

    /// <summary>For good, in this project. When the phone cannot keep it, it holds until the app is stopped.</summary>
    public void HideProfileLine() => SetAnyway(s => s.WithShown(p => p with { ProfileLineHidden = true }));

    /// <summary>Folded until the person chose only where there are more environments than the desktop unfolds by itself.</summary>
    public bool IsCalendarFolded(int environments) => Settings.Shown?.CalendarFolded ?? environments > ReleaseCalendar.UnfoldedEnvironments;

    public void FoldCalendar(bool folded) => SetAnyway(s => s.WithShown(p => p with { CalendarFolded = folded }));
}
