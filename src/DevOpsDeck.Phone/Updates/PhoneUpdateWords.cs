using DevOpsDeck.App.Shared.Updates;

namespace DevOpsDeck.Phone.Updates;

/// <summary>What the phone says of new versions; what the desktop says too is in <c>UpdateWords</c>.</summary>
public static class PhoneUpdateWords
{
    public const string LookUnder = "Asks GitHub once a day, when you open the app. Nothing about you or your work is sent";

    public const string CardUnder = "See what is new and download it";

    public const string Download = "Download in browser";

    /// <summary>The line under "Version 1.0.0" on About.</summary>
    public static string VersionNote(PhoneUpdateState state, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(time);
        return state.Ability switch
        {
            PhoneUpdateAbility.OwnBuild => UpdateWords.OnlyDownloaded,
            PhoneUpdateAbility.NoKey => UpdateWords.CannotUpdate,
            PhoneUpdateAbility.Looks when state.IsLooking => "Looking…",
            PhoneUpdateAbility.Looks when state.LookedAt is not { } looked => "Not looked yet",
            PhoneUpdateAbility.Looks => Looked(state, UpdateWords.Moment(state.LookedAt!.Value, time)),
        };
    }

    private static string Looked(PhoneUpdateState state, string at)
    {
        if (state.Unanswered)
        {
            return $"GitHub did not answer {at}";
        }

        if (state.Answer == PhoneUpdateAnswer.NoRelease)
        {
            return $"GitHub has no release to compare with. Looked {at}";
        }

        if (state.Offer is not null)
        {
            return $"Looked {at}";
        }

#pragma warning disable CS8524 // An unnamed value of an enum of ours.
        return state.Answer switch
        {
            PhoneUpdateAnswer.Newest => $"The newest one. Looked {at}",
            PhoneUpdateAnswer.NotForPhone => $"A newer version is out, without an app for Android. Looked {at}",
            PhoneUpdateAnswer.NoRelease or PhoneUpdateAnswer.None => $"Looked {at}",
        };
#pragma warning restore CS8524
    }
}
