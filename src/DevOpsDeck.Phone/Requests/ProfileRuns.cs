using System.Globalization;
using System.Text.Json;
using DevOpsDeck.App.Features.Deployments;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.Phone.Requests;

/// <summary>
/// Which runs of a pipeline, which stages once more, and which new tags <see cref="RequestGuard"/> lets out: only what a team profile's Deploy with a
/// version or an allowed branch at a named commit, its Redeploy, Roll back on one of its targets, or its next version can ask for. It is worked out from the profile alone, without the code that built the request, so a mistake there does not
/// start another pipeline, another branch, or an environment the profile does not have, nor tag another repository.
/// </summary>
internal static class ProfileRuns
{
    /// <summary>Whether <paramref name="profile"/> can ask for this run, for its check, for this stage once more, or for this tag.</summary>
    /// <param name="profile">The team profile of now.</param>
    /// <param name="uri">Where it goes: the runs of one pipeline, one stage of a run, or the refs of a repository (<see cref="PhoneWrites"/> has checked that).</param>
    /// <param name="body">What it says, one of the forms in <see cref="PhoneWrites"/>.</param>
    internal static bool Allows(ConnectionProfile profile, Uri uri, ReadOnlySpan<byte> body)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(uri);
        if (uri.Segments is [.., "stages/", var stage])
        {
            return IsRollBack(profile, Uri.UnescapeDataString(stage));
        }

        if (uri.Segments is [.., "repositories/", var repository, "refs"])
        {
            return IsVersion(profile, Uri.UnescapeDataString(repository.TrimEnd('/')), body);
        }

        if (profile.Deployments is not { } deployments
            || uri.Segments is not [.., var id, _]
            || !int.TryParse(id.TrimEnd('/'), NumberStyles.None, CultureInfo.InvariantCulture, out var pipeline))
        {
            return false;
        }

        var reader = new Utf8JsonReader(body);
        using var json = JsonDocument.ParseValue(ref reader);
        var self = json.RootElement.GetProperty("resources").GetProperty("repositories").GetProperty(PipelinesClient.SelfRepository);
        var refName = self.GetProperty("refName").GetString();
        var sent = json.RootElement.TryGetProperty("templateParameters", out var parameters)
            ? parameters.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString() ?? string.Empty, StringComparer.Ordinal)
            : [];
        return self.TryGetProperty("version", out _)
            ? IsBranchDeploy(deployments.Deploy, pipeline, refName, sent)
            : IsDeploy(profile, deployments.Deploy, pipeline, refName, sent) || IsRedeploy(profile, pipeline, refName, sent);
    }

    // A version tag, in one of the modes that deploy one, with what that mode says and its parts on or off.
    private static bool IsDeploy(ConnectionProfile profile, DeploySettings? deploy, int pipeline, string? refName, Dictionary<string, string> sent) =>
        deploy?.Pipeline == pipeline
        && profile.Versioning is { } versioning
        && GitRefs.Tag(refName) is { } tag
        && VersionNames.TryParseTag(versioning.Tag, tag) is not null
        && (deploy.Modes ?? []).Any(m => m.OffersVersions && Are(sent, m.Parameters ?? new Dictionary<string, string>(), deploy.PartsOf(m)));

    // A branch at a commit, in one of the modes that offer that branch or always deploy it, with what that same mode says. Which commit is
    // the permit's to know: a profile names none.
    private static bool IsBranchDeploy(DeploySettings? deploy, int pipeline, string? refName, Dictionary<string, string> sent) =>
        deploy?.Pipeline == pipeline
        && GitRefs.IsBranch(refName)
        && GitRefs.Branch(refName) is var branch
        && (deploy.Modes ?? []).Any(m =>
            (m.AllowsBranch(branch) || string.Equals(m.OwnBranch, branch, StringComparison.Ordinal))
            && Are(sent, m.Parameters ?? new Dictionary<string, string>(), deploy.PartsOf(m)));

    // A run by its number to one environment that the profile has a target on, through the redeploy pipeline of that target.
    private static bool IsRedeploy(ConnectionProfile profile, int pipeline, string? refName, Dictionary<string, string> sent) =>
        refName == DeploymentActionRules.RedeployRef(profile)
        && profile.Targets.Any(t =>
            DeploymentActionRules.RedeployOf(t, profile) is { } redeploy
            && redeploy.Pipeline == pipeline
            && t.Pipelines.Contains(pipeline)
            && sent.TryGetValue(redeploy.SourceRunParameter, out var run)
            && int.TryParse(run, NumberStyles.None, CultureInfo.InvariantCulture, out var source)
            && source > 0
            && Are(sent, new Dictionary<string, string> { [redeploy.EnvironmentParameter] = t.Environment, [redeploy.SourceRunParameter] = run }, redeploy.Parts ?? []));

    // The stage of a target that may be rolled back: the body and the address name no pipeline, and the run is the permit's to know.
    private static bool IsRollBack(ConnectionProfile profile, string stage) =>
        profile.Targets.Any(t => string.Equals(t.Stage, stage, StringComparison.Ordinal) && DeploymentRules.RollbackOf(t, profile.Targets) == RollbackPolicy.Allowed);

    // A tag in the profile's form, in its own repository. Which version comes next is what was read, and the commit is the permit's to know.
    private static bool IsVersion(ConnectionProfile profile, string repository, ReadOnlySpan<byte> body)
    {
        var reader = new Utf8JsonReader(body);
        using var json = JsonDocument.ParseValue(ref reader);
        return profile.Versioning is { } versioning
            && string.Equals(versioning.Repository, repository, StringComparison.Ordinal)
            && GitRefs.Tag(json.RootElement[0].GetProperty("name").GetString()) is { } tag
            && VersionNames.TryParseTag(versioning.Tag, tag) is { } version
            && string.Equals(VersionNames.TagName(versioning.Tag, version), tag, StringComparison.Ordinal);
    }

    // These values as they are, each part that they do not set as true or false, and nothing else.
    private static bool Are(Dictionary<string, string> sent, IReadOnlyDictionary<string, string> set, IReadOnlyList<DeployPart> parts)
    {
        var free = parts.Select(p => p.Parameter).Where(p => !set.ContainsKey(p)).ToHashSet(StringComparer.Ordinal);
        return sent.Count == set.Count + free.Count
            && set.All(s => sent.TryGetValue(s.Key, out var value) && string.Equals(value, s.Value ?? string.Empty, StringComparison.Ordinal))
            && free.All(p => sent.TryGetValue(p, out var value) && value is "true" or "false");
    }
}
