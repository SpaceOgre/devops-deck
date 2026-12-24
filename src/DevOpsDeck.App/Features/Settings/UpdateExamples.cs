using DevOpsDeck.App.Shared.Updates;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>Invented states of the updates for fixture mode (<c>--action update:&lt;name&gt;</c>), which asks GitHub nothing.</summary>
internal static class UpdateExamples
{
    public const string ActionPrefix = "update:";

    /// <summary>Shows the message in the window too, as when the app found the version by itself.</summary>
    public const string Message = "message";

    private static readonly Update _offer = new(
        new UpdateVersion(new(9, 2, 0), string.Empty),
        new UpdateManifestFile("win-x64", "DevOpsDeck-9.2.0-win-x64.zip", 25_400_000, new string('0', 64)),
        ["The project's wiki, to read and to write", "My work over several projects", "Deployments as one card for each app"]);

    public static UpdateState? Find(string name)
    {
        var none = new UpdateState(UpdateAbility.Downloads);
        var found = none with { Phase = UpdatePhase.Out, Offer = _offer };
        return name.ToLowerInvariant() switch
        {
            "none" => none,
            "newest" => none with { Answer = UpdateAnswer.NothingNewer },
            "looking" => none with { IsLooking = true },
            "no-answer" => none with { Problem = UpdateProblem.NoAnswer },
            "no-release" => none with { Answer = UpdateAnswer.NoRelease },
            "other-platform" => none with { Answer = UpdateAnswer.OtherPlatform },
            "not-readable" => none with { Problem = UpdateProblem.NotReadable },
            "gone" => found with { Problem = UpdateProblem.Gone },
            "not-trusted" => none with { Problem = UpdateProblem.NotTrusted },
            "out" or Message => found,
            "downloading" => found with { Phase = UpdatePhase.Downloading, Percent = 42 },
            "ready" => found with { Phase = UpdatePhase.Ready },
            "refused" => found with { Problem = UpdateProblem.NotAsPublished },
            "mac" => found with { Ability = UpdateAbility.Tells },
            "no-key" => new UpdateState(UpdateAbility.NoKey),
            _ => null,
        };
    }
}
