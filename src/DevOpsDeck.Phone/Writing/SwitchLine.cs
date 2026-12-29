namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// The line under an open pull request while <see cref="WriteScopes.ChangePullRequests"/> is off, so that the phone does not look unable to vote. A tap leads to
/// the switch in Settings; its cross hides it for good (<see cref="PhoneApp.HideSwitchLine"/>).
/// </summary>
public static class SwitchLine
{
    public const string Words = "Voting and auto-complete are off. Turn on in Settings";

    /// <summary>What a screen reader says for the cross.</summary>
    public const string Hide = "Hide the line about voting and auto-complete";
}
