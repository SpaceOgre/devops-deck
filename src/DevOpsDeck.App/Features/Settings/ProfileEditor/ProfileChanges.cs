using System.Text.Json.Nodes;
using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>
/// What applying a draft would change, in plain words for the unsaved-changes bar and the toast after Apply: pages that
/// appear or go ("Deployments page appears"), then each section that differs ("2 environments changed", "Merge queue
/// removed", "Other settings changed: repositories"). Worked out from the two texts' trees (property names ignoring case)
/// and the two profiles' sections; no Avalonia types.
/// </summary>
public static class ProfileChanges
{
    private static readonly string[] _known =
    [
        "name", ProfileDocument.OrganizationUrlKey, ProfileDocument.ProjectKey, ProfileDocument.TeamKey,
        "environments", "release", "mergeQueue", "pullRequests", "deployments", "versioning",
    ];

    /// <summary>
    /// The changes from <paramref name="appliedText"/> (null: no profile) to <paramref name="draftText"/>. Only
    /// <paramref name="renames"/> (what the Environments form's rename did, <see cref="EnvironmentRenames.Pairs"/>) are said
    /// as renames, and only while the old name is gone and the new one is new; any other change of names is said as
    /// environments removed and added, with what that removed.
    /// </summary>
    public static IReadOnlyList<string> Describe(string? appliedText, string draftText, IReadOnlyList<(string From, string To)>? renames = null)
    {
        ArgumentNullException.ThrowIfNull(draftText);
        var before = ProfileDocument.TryParse(appliedText) ?? new JsonObject();
        if (ProfileDocument.TryParse(draftText) is not { } after)
        {
            return ["The JSON does not read yet"];
        }

        var beforeProfile = Read(appliedText);
        var afterProfile = Read(draftText);
        var changes = new List<string>();
        Page(changes, "Deployments", beforeProfile.HasDeployments, afterProfile.HasDeployments);
        Page(changes, "Releases", beforeProfile.HasVersioning, afterProfile.HasVersioning);
        if (appliedText is null)
        {
            changes.Add("A new profile for this connection");
        }

        var renamed = Renames(ProfileNodes.Array(before, "environments"), ProfileNodes.Array(after, "environments"), renames ?? []);
        Environments(changes, ProfileNodes.Array(before, "environments"), ProfileNodes.Array(after, "environments"), renamed);

        // What the renames carried (targets, deploy modes, the production environment) is said with them, so the
        // sections they touched count as changed only for anything else.
        var carriedBefore = (JsonObject)before.DeepClone();
        foreach (var (from, to) in renamed)
        {
            EnvironmentReferences.Rename(carriedBefore, EnvironmentReferences.Find(carriedBefore, from), to);
        }

        foreach (var (from, to) in renamed)
        {
            var carried = EnvironmentReferences.Find(after, to).Where(r => EnvironmentReferences.Find(before, from).Contains(r)).ToList();
            changes.Add(carried.Count == 0 ? $"{from} renamed to {to}" : $"{from} renamed to {to} in {EnvironmentReferences.Describe(carried)}");
        }

        before = carriedBefore;
        Section(changes, "Release rhythm", before, after, "release");
        Section(changes, "Merge queue", before, after, "mergeQueue");
        Section(changes, "Pull request defaults", before, after, "pullRequests");
        if (beforeProfile.HasDeployments == afterProfile.HasDeployments)
        {
            Section(changes, "Deployments", before, after, "deployments");
            AppDeploysRemoved(changes, before, after);
        }

        if (beforeProfile.HasVersioning == afterProfile.HasVersioning)
        {
            Section(changes, "Versioning", before, after, "versioning");
        }

        var others = before.Select(p => p.Key).Concat(after.Select(p => p.Key))
            .Where(k => !_known.Contains(k, StringComparer.OrdinalIgnoreCase))
            .Concat(["name"])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(k => !JsonNode.DeepEquals(ProfileNodes.Get(before, k), ProfileNodes.Get(after, k)))
            .ToList();
        if (others.Count > 0)
        {
            changes.Add($"Other settings changed: {string.Join(", ", others)}");
        }

        return changes;
    }

    private static ConnectionProfile Read(string? text) =>
        text is not null && ProfileReader.Check(text, ProfileDraft.Source).Profile is { } profile ? profile.ConnectionProfile : ConnectionProfile.None;

    private static void Page(List<string> changes, string page, bool before, bool after)
    {
        if (before != after)
        {
            changes.Add(after ? $"{page} page appears" : $"{page} page goes away");
        }
    }

    private static void Section(List<string> changes, string title, JsonObject before, JsonObject after, string key)
    {
        var a = ProfileNodes.Get(before, key);
        var b = ProfileNodes.Get(after, key);
        if (JsonNode.DeepEquals(a, b))
        {
            return;
        }

        changes.Add(a is null ? $"{title} added" : b is null ? $"{title} removed" : $"{title} changed");
    }

    // Own-pipeline Deploys that go (each app's entries, counted): said on their own, since one choice or one environment
    // removal can take more of them than the form showed.
    private static void AppDeploysRemoved(List<string> changes, JsonObject before, JsonObject after)
    {
        static Dictionary<string, int> Counted(JsonObject root) =>
            (ProfileNodes.At(root, "deployments.appDeploys") as JsonArray ?? [])
                .OfType<JsonObject>()
                .GroupBy(e => ProfileNodes.Text(e, "app").Trim(), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        var a = Counted(before);
        var b = Counted(after);
        foreach (var (app, count) in a)
        {
            var gone = count - b.GetValueOrDefault(app);
            if (gone > 0)
            {
                var name = app.Length == 0 ? "an app without a name" : app;
                changes.Add(gone == 1 ? $"{name}'s own-pipeline Deploy removed" : $"{gone} own-pipeline Deploys of {name} removed");
            }
        }
    }

    private static void Environments(List<string> changes, JsonArray? before, JsonArray? after, List<(string From, string To)> renames)
    {
        var a = Named(before);
        var b = Named(after);
        var added = b.Keys.Count(k => !a.ContainsKey(k));
        var removed = a.Keys.Count(k => !b.ContainsKey(k));
        var changed = b.Keys.Count(k => a.TryGetValue(k, out var old) && !JsonNode.DeepEquals(old, b[k]));

        // A renamed environment (its name is new, the one in its place before is gone) is said as a rename, and counts as
        // changed only when more than its name changed.
        added -= renames.Count;
        removed -= renames.Count;
        foreach (var (from, to) in renames)
        {
            if (a.TryGetValue(from, out var old) && old is JsonObject oldEntry && b.TryGetValue(to, out var now))
            {
                var same = (JsonObject)oldEntry.DeepClone();
                ProfileNodes.Set(same, "name", JsonValue.Create(to));
                if (!JsonNode.DeepEquals(same, now))
                {
                    changed++;
                }
            }
        }

        Count(changes, added, "added");
        Count(changes, removed, "removed");
        Count(changes, changed, "changed");
        // The environments in both, in another order than before (added and removed ones aside).
        var kept = b.Keys.Where(a.ContainsKey).ToList();
        if (!a.Keys.Where(b.ContainsKey).SequenceEqual(kept, StringComparer.OrdinalIgnoreCase))
        {
            changes.Add("Environments reordered");
        }
    }

    // The renames the form did that still hold: the old name is in the applied profile and gone from the draft, the new
    // one in the draft and not in the applied profile; each name once.
    private static List<(string From, string To)> Renames(JsonArray? before, JsonArray? after, IReadOnlyList<(string From, string To)> done)
    {
        var renames = new List<(string From, string To)>();
        var a = Named(before);
        var b = Named(after);
        foreach (var (from, to) in done)
        {
            var f = from.Trim();
            var t = to.Trim();
            if (f.Length > 0 && t.Length > 0 && a.ContainsKey(f) && !b.ContainsKey(f) && b.ContainsKey(t) && !a.ContainsKey(t)
                && !renames.Any(r => string.Equals(r.From, f, StringComparison.OrdinalIgnoreCase) || string.Equals(r.To, t, StringComparison.OrdinalIgnoreCase)))
            {
                renames.Add((f, t));
            }
        }

        return renames;
    }

    private static string KeyOf(JsonArray environments, int index)
    {
        var name = environments[index] is JsonObject entry ? ProfileNodes.Text(entry, "name") : string.Empty;
        return string.IsNullOrWhiteSpace(name) ? $"#{index}" : name;
    }

    private static void Count(List<string> changes, int count, string what)
    {
        if (count > 0)
        {
            changes.Add(count == 1 ? $"1 environment {what}" : $"{count} environments {what}");
        }
    }

    // The environments by name (ignoring case); an entry without one is keyed by its place, so it still counts.
    private static Dictionary<string, JsonNode?> Named(JsonArray? environments)
    {
        var named = new Dictionary<string, JsonNode?>(StringComparer.OrdinalIgnoreCase);
        if (environments is null)
        {
            return named;
        }

        for (var i = 0; i < environments.Count; i++)
        {
            named.TryAdd(KeyOf(environments, i), environments[i]);
        }

        return named;
    }
}
