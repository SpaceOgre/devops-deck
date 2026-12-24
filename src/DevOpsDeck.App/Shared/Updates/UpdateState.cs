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

    /// <summary>The update file is not signed by the key, or not one this version understands.</summary>
    NotTrusted,

    /// <summary>The download broke off.</summary>
    BrokeOff,

    /// <summary>The download is not the published file; it was deleted.</summary>
    NotAsPublished,

    /// <summary>The download could not be written.</summary>
    NotSaved,
}

/// <summary>Everything the window shows of the updates, replaced as a whole.</summary>
/// <param name="Ability">What this copy can do.</param>
/// <param name="Phase">How far the offer is.</param>
/// <param name="Offer">The newer version; null in <see cref="UpdatePhase.None"/>.</param>
/// <param name="Problem">What went wrong last.</param>
/// <param name="IsLooking">Whether GitHub is being asked.</param>
/// <param name="IsNewest">Whether the last look of this run found that no newer version is published.</param>
/// <param name="Percent">How much of the download is there.</param>
internal sealed record UpdateState(
    UpdateAbility Ability,
    UpdatePhase Phase = UpdatePhase.None,
    Update? Offer = null,
    UpdateProblem Problem = UpdateProblem.None,
    bool IsLooking = false,
    bool IsNewest = false,
    int Percent = 0)
{
    public bool CanLook => Ability is UpdateAbility.Tells or UpdateAbility.Downloads;
}
