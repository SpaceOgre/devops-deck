namespace DevOpsDeck.App.Shared.Settings;

/// <summary>Settings › About's choices on updates, with what the app has to remember of them (<c>updates</c> in <c>settings.json</c>).</summary>
/// <param name="Look">Whether the app looks for a new version by itself, once a day.</param>
/// <param name="Download">Whether it also downloads one by itself; off until the user turns it on.</param>
/// <param name="Skipped">The version the user does not want to hear of, <c>1.2.0</c>.</param>
/// <param name="Told">The version the message in the window was shown for: once per version.</param>
/// <param name="LastLooked">When GitHub was last asked, also when it did not answer.</param>
/// <param name="Unanswered">Whether that look got no answer: the next one comes sooner.</param>
public sealed record UpdateSettings(bool Look = true, bool Download = false, string? Skipped = null, string? Told = null, DateTimeOffset? LastLooked = null, bool Unanswered = false)
{
    public static UpdateSettings Default { get; } = new();
}
