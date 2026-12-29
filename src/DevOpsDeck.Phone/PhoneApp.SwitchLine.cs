using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.Phone.PullRequests;

namespace DevOpsDeck.Phone;

/// <summary>The <see cref="Writing.SwitchLine"/>. It reads nothing and turns nothing on.</summary>
public sealed partial class PhoneApp
{
    /// <summary>On an open pull request that was read, a draft too, while the switch of the project on screen is off and the line was not hidden.</summary>
    public bool ShowsSwitchLine(PullRequestPage page)
    {
        ArgumentNullException.ThrowIfNull(page);
        return !Settings.SwitchLineHidden && Settings.Shown is { ChangePullRequests: false } && page.Details.Value is { Snapshot.State: PullRequestState.Active };
    }

    /// <summary>For good, in every project. When the phone cannot keep it, it holds until the app is stopped.</summary>
    public void HideSwitchLine() => SetAnyway(s => s with { SwitchLineHidden = true });
}
