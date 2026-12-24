namespace DevOpsDeck.App.Shared.Updates;

/// <summary>What this copy of the app can do about a new version.</summary>
internal enum UpdateAbility
{
    /// <summary>Built from the source: it never looks, and nothing replaces it.</summary>
    OwnBuild,

    /// <summary>A release without the public key: it could check nothing, so it does not look.</summary>
    NoKey,

    /// <summary>It looks and tells, and the person downloads in the browser (a Mac).</summary>
    Tells,

    /// <summary>It looks and downloads.</summary>
    Downloads,
}

/// <summary>How far the version on offer is.</summary>
internal enum UpdatePhase
{
    /// <summary>No newer version is known.</summary>
    None,

    /// <summary>There is one, not downloaded.</summary>
    Out,

    Downloading,

    /// <summary>Downloaded, and its size, hash and signature are checked.</summary>
    Ready,
}

/// <summary>What went wrong last. A look the app made by itself reports no <see cref="NoAnswer"/>.</summary>
internal enum UpdateProblem
{
    None,

    /// <summary>GitHub could not be asked.</summary>
    NoAnswer,

    /// <summary>The update file is not signed by the key.</summary>
    NotTrusted,

    /// <summary>The update file is in a form this version does not know, as a later one may be.</summary>
    NotReadable,

    /// <summary>The download broke off.</summary>
    BrokeOff,

    /// <summary>The download is not the published file; it was deleted.</summary>
    NotAsPublished,

    /// <summary>The download could not be written.</summary>
    NotSaved,

    /// <summary>The download was there and checked, and was deleted or changed since.</summary>
    Gone,
}

/// <summary>What the last look of this run found when it found no version to offer.</summary>
internal enum UpdateAnswer
{
    None,

    /// <summary>The latest release is not newer, or it is a prerelease.</summary>
    NothingNewer,

    /// <summary>GitHub has no release, or one without an update file.</summary>
    NoRelease,

    /// <summary>A newer version without a download for this platform.</summary>
    OtherPlatform,
}

/// <summary>Everything the window shows of the updates, replaced as a whole.</summary>
/// <param name="Ability">What this copy can do.</param>
/// <param name="Phase">How far the offer is.</param>
/// <param name="Offer">The newer version; null in <see cref="UpdatePhase.None"/>.</param>
/// <param name="Problem">What went wrong last.</param>
/// <param name="IsLooking">Whether GitHub is being asked.</param>
/// <param name="IsRestoring">Whether what an earlier run kept is being checked.</param>
/// <param name="Answer">What the last look found without a version to offer.</param>
/// <param name="Percent">How much of the download is there.</param>
internal sealed record UpdateState(
    UpdateAbility Ability,
    UpdatePhase Phase = UpdatePhase.None,
    Update? Offer = null,
    UpdateProblem Problem = UpdateProblem.None,
    bool IsLooking = false,
    bool IsRestoring = false,
    UpdateAnswer Answer = UpdateAnswer.None,
    int Percent = 0)
{
    public bool CanLook => Ability is UpdateAbility.Tells or UpdateAbility.Downloads;

    /// <summary>Whether a button may start something.</summary>
    public bool IsIdle => !IsLooking && !IsRestoring && Phase != UpdatePhase.Downloading;
}
