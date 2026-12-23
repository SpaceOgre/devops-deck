using System.Text.Json.Nodes;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>
/// One environment renamed in the Environments form, for the life of the draft: its place in <c>environments</c>, the
/// name it had when the rename started, the name it has now, and the name the places that named it hold now
/// (<see cref="EnvironmentReferences"/>). <see cref="Carried"/> differs from <see cref="Name"/> while the new name is not
/// unique yet; null when the environment's name was not unique when the rename started (nothing is carried then).
/// </summary>
public sealed class EnvironmentRename
{
    internal EnvironmentRename(int slot, string original, string? carried)
    {
        Slot = slot;
        Original = original;
        Name = original;
        Carried = carried;
    }

    /// <summary>Its index in <c>environments</c>.</summary>
    public int Slot { get; internal set; }

    /// <summary>Its name when the rename started.</summary>
    public string Original { get; }

    /// <summary>Its name now, as the form wrote it.</summary>
    public string Name { get; internal set; }

    /// <summary>The name its targets, deploy modes and production setting hold now, or null when it carries none.</summary>
    public string? Carried { get; internal set; }

    /// <summary>Whether the places that named it hold its name now (nothing waits for the name to be unique).</summary>
    public bool IsSettled => Carried is null || EnvironmentRenames.Same(Carried, Name);
}

/// <summary>
/// The environments renamed through the Environments form (never the JSON view, which stays literal), kept by the draft so a
/// rename's targets stay its own across a reload, a swap of two names, or a name typed through another's on the way. A
/// rename carries the places that named the environment (<see cref="EnvironmentReferences"/>) only to a name that no other
/// environment has, no other rename holds and nothing else names already; until then they keep the last name they had, and
/// they catch up as soon as the name is free. No Avalonia types.
/// </summary>
public sealed class EnvironmentRenames
{
    private readonly List<EnvironmentRename> _entries = [];

    /// <summary>The renames in progress or done, by slot.</summary>
    public IReadOnlyList<EnvironmentRename> Entries => _entries;

    /// <summary>The renames the unsaved-changes bar may say: from the name before to the name now.</summary>
    public IReadOnlyList<(string From, string To)> Pairs =>
        [.. _entries.Where(e => !Same(e.Original, e.Name)).Select(e => (e.Original, e.Name))];

    /// <summary>The rename tracked at <paramref name="slot"/>, or null.</summary>
    public EnvironmentRename? At(int slot) => _entries.FirstOrDefault(e => e.Slot == slot);

    /// <summary>
    /// The places that belong to the environment at <paramref name="slot"/>: those that name what its rename carries, or,
    /// with no rename, those that name it when its name is unique among the environments; else none (two environments of
    /// one name cannot tell their targets apart).
    /// </summary>
    public IReadOnlyList<EnvironmentReference> ReferencesOf(JsonObject? root, int slot)
    {
        if (root is null || ProfileNodes.Array(root, "environments") is not { } environments || slot >= environments.Count)
        {
            return [];
        }

        if (At(slot) is { } rename)
        {
            return rename.Carried is { } carried ? EnvironmentReferences.Find(root, carried) : [];
        }

        var name = NameAt(environments, slot);
        return Owns(environments, slot, name) ? EnvironmentReferences.Find(root, name) : [];
    }

    /// <summary>
    /// Renames the environment at <paramref name="slot"/> to <paramref name="name"/> in <paramref name="root"/>, and carries
    /// what named it as far as the rules allow, then lets every other rename waiting for its name catch up.
    /// </summary>
    internal void Rename(JsonObject root, int slot, string name)
    {
        if (ProfileNodes.Array(root, "environments") is not { } environments || slot >= environments.Count || environments[slot] is not JsonObject entry)
        {
            return;
        }

        if (At(slot) is not { } rename)
        {
            var before = NameAt(environments, slot);
            rename = new EnvironmentRename(slot, before, Owns(environments, slot, before) ? before : null);
            _entries.Add(rename);
        }

        ProfileNodes.SetText(entry, "name", name, removeWhenEmpty: false);
        rename.Name = name;
        Settle(root, environments);
    }

    /// <summary>The environment at <paramref name="from"/> moved to <paramref name="to"/> (as <see cref="ProfileNodes.Move"/>).</summary>
    internal void Moved(int from, int to)
    {
        foreach (var e in _entries)
        {
            if (e.Slot == from)
            {
                e.Slot = to;
            }
            else if (from < to && e.Slot > from && e.Slot <= to)
            {
                e.Slot--;
            }
            else if (from > to && e.Slot >= to && e.Slot < from)
            {
                e.Slot++;
            }
        }
    }

    /// <summary>The environment at <paramref name="slot"/> was removed.</summary>
    internal void Removed(int slot)
    {
        _entries.RemoveAll(e => e.Slot == slot);
        foreach (var e in _entries.Where(e => e.Slot > slot))
        {
            e.Slot--;
        }
    }

    /// <summary>
    /// Keeps only the renames whose slot still holds the name the form wrote (a change in the JSON view, or one that
    /// removed or moved environments there, ends the renames it touched: what they carried stays as the text has it).
    /// </summary>
    internal void Keep(JsonObject? root)
    {
        var environments = root is null ? null : ProfileNodes.Array(root, "environments");
        _entries.RemoveAll(e => environments is null || e.Slot >= environments.Count || !string.Equals(NameAt(environments, e.Slot), e.Name, StringComparison.Ordinal));
    }

    /// <summary>Forgets every rename (Discard, Apply).</summary>
    internal void Clear() => _entries.Clear();

    internal static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    // Every rename whose places do not hold its name yet takes it when it may, until none can move; then renames that wait
    // on each other in a ring (Test to Prod and Prod to Test: a swap) take their names together.
    private void Settle(JsonObject root, JsonArray environments)
    {
        for (var moved = true; moved;)
        {
            moved = false;
            foreach (var e in _entries.Where(e => !e.IsSettled))
            {
                if (MayTake(root, environments, e))
                {
                    EnvironmentReferences.Rename(root, EnvironmentReferences.Find(root, e.Carried!), e.Name);
                    e.Carried = e.Name;
                    moved = true;
                }
            }

            if (!moved && Ring(environments) is { } ring)
            {
                // Every member's places are found before any is renamed, so none takes another's.
                var found = ring.Select(e => EnvironmentReferences.Find(root, e.Carried!)).ToList();
                for (var i = 0; i < ring.Count; i++)
                {
                    EnvironmentReferences.Rename(root, found[i], ring[i].Name);
                    ring[i].Carried = ring[i].Name;
                }

                moved = true;
            }
        }
    }

    // Renames waiting in a ring: each wants the name the next one's places hold, the last the first's, and no environment
    // outside the ring has any of those names.
    private List<EnvironmentRename>? Ring(JsonArray environments)
    {
        foreach (var start in _entries.Where(e => !e.IsSettled && !string.IsNullOrWhiteSpace(e.Name)))
        {
            var ring = new List<EnvironmentRename> { start };
            for (var current = start; ;)
            {
                var next = _entries.FirstOrDefault(o => !o.IsSettled && o.Carried is { } c && Same(c, current.Name));
                if (next is null || !IsUnique(environments, current.Slot, current.Name))
                {
                    break;
                }

                if (ReferenceEquals(next, start))
                {
                    return ring;
                }

                if (ring.Contains(next))
                {
                    break;
                }

                ring.Add(next);
                current = next;
            }
        }

        return null;
    }

    // Whether the places that name name are the environment at slot's own: no other environment holds that name, unless
    // its rename carried its places elsewhere, and no other rename's places hold it.
    private bool Owns(JsonArray environments, int slot, string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        for (var i = 0; i < environments.Count; i++)
        {
            if (i == slot)
            {
                continue;
            }

            var conflict = At(i) is { } other ? other.Carried is { } carried && Same(carried, name) : Same(NameAt(environments, i), name);
            if (conflict)
            {
                return false;
            }
        }

        return true;
    }

    // A name the rename may carry to: not blank, no other environment's, no other rename's carried name, and nothing in
    // the profile names it yet (a target on an environment the list does not have, say).
    private bool MayTake(JsonObject root, JsonArray environments, EnvironmentRename rename) =>
        !string.IsNullOrWhiteSpace(rename.Name)
        && IsUnique(environments, rename.Slot, rename.Name)
        && !_entries.Any(o => !ReferenceEquals(o, rename) && o.Carried is { } carried && Same(carried, rename.Name))
        && EnvironmentReferences.Find(root, rename.Name).Count == 0;

    private static bool IsUnique(JsonArray environments, int slot, string name)
    {
        for (var i = 0; i < environments.Count; i++)
        {
            if (i != slot && Same(NameAt(environments, i), name))
            {
                return false;
            }
        }

        return true;
    }

    private static string NameAt(JsonArray environments, int index) =>
        environments[index] is JsonObject entry ? ProfileNodes.Text(entry, "name") : string.Empty;
}
