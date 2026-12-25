using System.Globalization;
using System.Text.Json.Nodes;
using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Features.Pipelines.Library;

/// <summary>What a person does to one variable. Its text (<see cref="ToString"/>) names nothing of it.</summary>
public closed record VariableEdit
{
    public sealed override string ToString() => "Variable edit";

    /// <summary>A variable that is there gets another name, another value, or becomes a secret; null and false leave it.</summary>
    /// <param name="Name">What it was called when it was read.</param>
    /// <param name="NewName">Its new name.</param>
    /// <param name="NewValue">Its new value.</param>
    /// <param name="MakesSecret">Whether a plain variable becomes a secret.</param>
    /// <param name="IsValueGone">The value was sent once and let go of: it must be typed again.</param>
    public sealed record Change(string Name, string? NewName, string? NewValue, bool MakesSecret, bool IsValueGone = false) : VariableEdit;

    /// <summary>A new variable, or one somebody else removed that is put back: <paramref name="From"/> is then all it was.</summary>
    public sealed record Add(string Name, string Value, bool IsSecret, bool IsValueGone = false, JsonObject? From = null) : VariableEdit;

    /// <summary>A variable that is there goes.</summary>
    public sealed record Remove(string Name) : VariableEdit;
}

/// <summary>Everything a person changed of a group; null leaves the name or the description.</summary>
public sealed record GroupEdits(string? Name, string? Description, IReadOnlyList<VariableEdit> Variables)
{
    public static GroupEdits None { get; } = new(null, null, []);

    public int Count => Variables.Count + (Name is null ? 0 : 1) + (Description is null ? 0 : 1);

    public override string ToString() => $"{Count} edits";

    /// <summary>The same edits without a secret's value, to remember what was sent.</summary>
    public GroupEdits WithoutSecrets(GroupState group)
    {
        ArgumentNullException.ThrowIfNull(group);
        return this with
        {
            Variables =
            [
                .. Variables.Select(e => e switch
                {
                    VariableEdit.Change { NewValue: not null } change when change.MakesSecret || group.Find(change.Name)?.IsSecret == true => change with { NewValue = Hidden },
                    VariableEdit.Add { IsSecret: true } add => add with { Value = Hidden },
                    _ => e,
                }),
            ],
        };
    }

    /// <summary>
    /// <paramref name="group"/> as Azure DevOps sent it with only these edits in it: what is sent. Every field the app does not know,
    /// every project and every variable not named here goes back as it came. <paramref name="isShown"/> puts <c>***</c> in the
    /// place of a secret's new value, for the dialog.
    /// </summary>
    public JsonObject On(GroupState group, Guid project, bool isShown = false)
    {
        ArgumentNullException.ThrowIfNull(group);
        var body = group.Copy();
        if (Name is not null)
        {
            RenameHere(body, "name", group.Name, Name, project);
            body["name"] = Name;
        }

        if (Description is not null)
        {
            RenameHere(body, "description", group.Description, Description, project);
            body["description"] = Description;
        }

        // Built anew, so a renamed variable stays where it was and a new name that differs in case alone is no second one.
        var variables = new JsonObject();
        foreach (var (key, node) in (JsonObject)body["variables"]!)
        {
            if (Variables.OfType<VariableEdit.Remove>().Any(r => r.Name == key))
            {
                continue;
            }

            var variable = (JsonObject)node!.DeepClone();
            if (Variables.OfType<VariableEdit.Change>().FirstOrDefault(c => c.Name == key) is not { } change)
            {
                variables.Add(key, variable);
                continue;
            }

            if (change.MakesSecret)
            {
                variable["isSecret"] = true;
            }

            var isSecret = change.MakesSecret || variable["isSecret"]?.GetValue<bool>() == true;
            if (change.NewValue is { } value)
            {
                variable["value"] = isSecret && isShown ? Hidden : value;
            }
            else if (change.MakesSecret && isShown)
            {
                variable["value"] = Hidden;
            }

            variables.Add(change.NewName ?? key, variable);
        }

        foreach (var added in Variables.OfType<VariableEdit.Add>())
        {
            var variable = (JsonObject?)added.From?.DeepClone() ?? [];
            if (added.IsSecret || added.Value.Length > 0 || added.From is null || variable["value"] is not null)
            {
                variable["value"] = added.IsSecret && isShown ? Hidden : added.Value;
            }

            if (added.IsSecret)
            {
                variable["isSecret"] = true;
            }

            variables.Add(added.Name, variable);
        }

        body["variables"] = variables;
        return body;
    }

    /// <summary>What stands for a secret's value wherever the request is shown.</summary>
    public const string Hidden = "***";

    // A group has a name and a description in each of its projects. Those of this project follow, unless they say something else
    // than the group; one that says none has the group's. The other projects keep theirs.
    private static void RenameHere(JsonObject body, string field, string old, string now, Guid project)
    {
        foreach (var reference in ((JsonArray)body["variableGroupProjectReferences"]!).OfType<JsonObject>())
        {
            if (GroupState.IsProject(reference, project) && (GroupState.Text(reference[field]) is not { Length: > 0 } said || said == old))
            {
                reference[field] = now;
            }
        }
    }
}

/// <summary>Something both the person and somebody else changed: the person says which one counts.</summary>
/// <param name="Key">Which one: a variable's name after <c>v:</c>, or the group's <c>name</c> or <c>description</c>.</param>
/// <param name="Title">What it is.</param>
/// <param name="Theirs">What the other person left.</param>
/// <param name="Mine">What this person wants.</param>
public sealed record GroupClash(string Key, string Title, string Theirs, string Mine)
{
    public override string ToString() => "Clash";
}

/// <summary>One difference between two states of a group, or one edit, for a list.</summary>
/// <param name="Kind">Changed, New, Removed, Renamed or Secret.</param>
/// <param name="Name">The variable, or the group's name or description.</param>
/// <param name="Old">What it was, made visible; null when there was none.</param>
/// <param name="Now">What it becomes; null when it goes.</param>
/// <param name="Note">What follows from it, or null.</param>
public sealed record GroupDifference(string Kind, string Name, string? Old, string? Now, string? Note = null)
{
    /// <summary>The name and the values without the marks for what cannot be seen; null where that is no different.</summary>
    public (string? Name, string? Old, string? Now) Exact { get; init; }

    /// <summary>As it is copied: the only record of the old values, so exact. What is not shown is not in it either.</summary>
    public string ToCopy => string.Join('\n', new[]
    {
        $"{Kind}: {Exact.Name ?? Name}",
        Old is null ? null : $"was: {Exact.Old ?? Old}",
        Now is null ? null : $"now: {Exact.Now ?? Now}",
    }.OfType<string>());

    public bool HasOld => Old is not null;

    public bool HasNow => Now is not null;

    public bool HasBoth => HasOld && HasNow;

    public bool HasNote => Note is not null;

    /// <summary>As it is read aloud.</summary>
    public string InWords => $"{Kind}: {Name}" + (Old, Now) switch
    {
        (null, null) => string.Empty,
        (null, _) => $": {Now}",
        (_, null) => $", was {Old}",
        _ => $": {Old} → {Now}",
    };

    public override string ToString() => "Difference";
}

/// <summary>The rules of editing a variable group. Pure; tests call it.</summary>
public static class GroupEditRules
{
    public const string HiddenNew = "a new value, not shown";
    public const string HiddenBefore = "its value, not shown";
    private const string HiddenOld = "a secret";
    private const string NoValue = "no value";

    /// <summary>
    /// The edits made on <paramref name="began"/>, for <paramref name="now"/>, which somebody else changed meanwhile: only what the
    /// person did, never what they merely saw. What is there already falls away. What both changed is a <see cref="GroupClash"/>,
    /// and <paramref name="isMine"/> says for its key which one counts. <paramref name="sent"/> are the saves without an answer: a
    /// name given in one of them may be there by now.
    /// </summary>
    public static (GroupEdits Edits, IReadOnlyList<GroupClash> Clashes) Rebase(
        GroupEdits edits, GroupState began, GroupState now, Func<string, bool> isMine, params IReadOnlyList<GroupEdits> sent)
    {
        ArgumentNullException.ThrowIfNull(edits);
        ArgumentNullException.ThrowIfNull(began);
        ArgumentNullException.ThrowIfNull(now);
        ArgumentNullException.ThrowIfNull(isMine);
        List<GroupClash> clashes = [];

        // Names with an edit of their own: another variable is not found again under them.
        HashSet<string> taken = [.. edits.Variables.Select(e => e switch
        {
            VariableEdit.Add add => add.Name,
            VariableEdit.Remove remove => remove.Name,
            VariableEdit.Change change => change.Name,
        })];

        string? Text(string key, string title, string? mine, string before, string theirs)
        {
            if (mine is null || mine == theirs)
            {
                return null;
            }

            return theirs == before || Mine(new GroupClash(key, title, Visible(theirs), Visible(mine))) ? mine : null;
        }

        bool Mine(GroupClash clash)
        {
            clashes.Add(clash);
            return isMine(clash.Key);
        }

        var name = Text("name", "Name of the group", edits.Name, began.Name, now.Name);
        var description = Text("description", "Description of the group", edits.Description, began.Description, now.Description);
        List<VariableEdit> kept = [];
        foreach (var edit in edits.Variables)
        {
            VariableEdit? on = edit switch
            {
                VariableEdit.Change change => OfChange(change),
                VariableEdit.Remove remove => OfRemove(remove),
                VariableEdit.Add add => OfAdd(add),
            };
            if (on is not null)
            {
                kept.Add(on);
            }
        }

        return (new GroupEdits(name, description, kept), clashes);

        VariableEdit? OfChange(VariableEdit.Change change)
        {
            var before = began.Find(change.Name);
            if (now.Find(change.Name) is not { } theirs)
            {
                if (RenamedTo(change.Name, change.NewName) is { } other && change.NewName is { } wanted)
                {
                    // Renamed by both. To the same name: only the rest is left. To another: which one counts?
                    return wanted == other.Name || Mine(new GroupClash(KeyOf(change.Name), Visible(change.Name), HasItsValue(other), MineText(change, before)))
                        ? OnTheirs(change with { Name = other.Name }, before is null ? null : before with { Name = other.Name }, other)
                        : null;
                }

                // They removed it. Mine puts it back, whole; a secret nobody typed cannot be.
                var value = change.NewValue ?? before?.Value;
                var isSecret = change.MakesSecret || before?.IsSecret == true;
                var back = new VariableEdit.Add(change.NewName ?? change.Name, value ?? string.Empty, isSecret, change.IsValueGone || (isSecret && value is null), began.CopyOf(change.Name));
                return Mine(new GroupClash(KeyOf(change.Name), Visible(change.Name), "removed", MineText(change, before))) ? back : null;
            }

            return OnTheirs(change, before, theirs);
        }

        VariableEdit? OnTheirs(VariableEdit.Change change, GroupVariable? before, GroupVariable theirs)
        {
            var rest = change.NewName == theirs.Name ? change with { NewName = null } : change;
            if (change.MakesSecret && theirs.IsSecret)
            {
                rest = rest with { MakesSecret = false };
            }

            if (change.NewValue is not null && !theirs.IsSecret && !change.MakesSecret && change.NewValue == (theirs.Value ?? string.Empty))
            {
                rest = rest with { NewValue = null };
            }

            // Another value of theirs is only in the way of a value of mine, or of the secret I make of the one I saw.
            if ((rest.NewValue is not null || rest.IsValueGone || rest.MakesSecret) && theirs != before
                && !Mine(new GroupClash(KeyOf(change.Name), Visible(change.Name), ValueText(theirs), MineText(change, before))))
            {
                rest = rest with { NewValue = null, IsValueGone = false, MakesSecret = false };
            }
            else if (rest is { MakesSecret: true, NewValue: null, IsValueGone: false } && theirs != before)
            {
                rest = rest with { NewValue = before?.Value, IsValueGone = before?.Value is null };
            }

            return rest is { NewName: null, NewValue: null, MakesSecret: false, IsValueGone: false } ? null : rest;
        }

        // What a variable that is gone is called now: a name this person gave it too, or the one new variable that has its value.
        GroupVariable? RenamedTo(string name, string? mine)
        {
            var named = sent.SelectMany(s => s.Variables).OfType<VariableEdit.Change>().Where(c => c.Name == name).Select(c => c.NewName).Prepend(mine)
                .OfType<string>().Where(n => n != name && !taken.Contains(n) && began.Find(n) is null).Select(now.Find).FirstOrDefault(v => v is not null);
            if (named is null && began.Find(name) is { IsSecret: false, Value: { } value })
            {
                var same = now.Variables.Where(v => !v.IsSecret && v.Value == value && began.Find(v.Name) is null && !taken.Contains(v.Name)).Take(2).ToList();
                named = same.Count == 1 ? same[0] : null;
            }

            if (named is not null)
            {
                taken.Add(named.Name);
            }

            return named;
        }

        static string HasItsValue(GroupVariable other) => $"removed, and {Visible(other.Name)} is there in its place";

        VariableEdit? OfRemove(VariableEdit.Remove remove) =>
            now.Find(remove.Name) is not { } theirs
                ? RenamedTo(remove.Name, null) is { } other && Mine(new GroupClash(KeyOf(remove.Name), Visible(remove.Name), HasItsValue(other), "removed")) ? new VariableEdit.Remove(other.Name) : null
            : theirs == began.Find(remove.Name) || Mine(new GroupClash(KeyOf(remove.Name), Visible(remove.Name), ValueText(theirs), "removed")) ? remove
            : null;

        VariableEdit? OfAdd(VariableEdit.Add add)
        {
            // Mine alone, or there with the same value. One of mine that is renamed or removed in the same edit is not in the way.
            if (now.Like(add.Name) is not { } theirs || began.Like(add.Name) is not null)
            {
                return add;
            }

            if (theirs is { IsSecret: false, Value: { } value } && !add.IsSecret && value == add.Value && theirs.Name == add.Name)
            {
                return null;
            }

            return Mine(new GroupClash(KeyOf(theirs.Name), Visible(theirs.Name), ValueText(theirs), add.IsSecret ? HiddenNew : Visible(add.Value)))
                ? new VariableEdit.Change(theirs.Name, theirs.Name == add.Name ? null : add.Name, add.IsValueGone ? null : add.Value, add.IsSecret && !theirs.IsSecret, add.IsValueGone)
                : null;
        }
    }

    private static string KeyOf(string variable) => $"v:{variable}";

    private static string ValueText(GroupVariable variable) => variable.IsSecret ? HiddenOld : variable.Value is { } value ? Visible(value) : NoValue;

    private static string MineText(VariableEdit.Change change, GroupVariable? before) =>
        change.MakesSecret ? "a secret"
        : change.NewValue is null && change.NewName == change.Name ? "as it was"
        : change.NewValue is null ? change.NewName is { } name ? $"renamed to {Visible(name)}" : "a value to type again"
        : before?.IsSecret == true ? HiddenNew
        : Visible(change.NewValue);

    /// <summary>What somebody else changed between two reads, for the dialog. A value this person makes a secret is not in it.</summary>
    public static IReadOnlyList<GroupDifference> Between(GroupState before, GroupState after, GroupEdits? mine = null)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var hidden = (mine ?? GroupEdits.None).Variables.OfType<VariableEdit.Change>().Where(c => c.MakesSecret).Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        List<GroupDifference> found = [.. Texts(before, after.Name, after.Description)];
        foreach (var name in before.Variables.Concat(after.Variables).Select(v => v.Name).Distinct(StringComparer.Ordinal).Order(StringComparer.CurrentCultureIgnoreCase))
        {
            switch (before.Find(name), after.Find(name))
            {
                case (null, { } added):
                    found.Add(new GroupDifference("New", Visible(name), null, ValueText(added)));
                    break;
                case ({ } removed, null):
                    found.Add(new GroupDifference("Removed", Visible(name), hidden.Contains(name) ? HiddenBefore : ValueText(removed), null));
                    break;
                case ({ } old, { } now) when old != now:
                    found.Add(new GroupDifference(
                        "Changed", Visible(name), hidden.Contains(name) || (now.IsSecret && !old.IsSecret) ? HiddenBefore : ValueText(old), ValueText(now)));
                    break;
                case ({ }, { }) when !JsonNode.DeepEquals(before.CopyOf(name), after.CopyOf(name)):
                    found.Add(new GroupDifference("Changed", Visible(name), null, null, "Something else of it than its value."));
                    break;
                default:
                    break;
            }
        }

        found.AddRange(Projects(before, after));
        var (whole, wholeNow) = (before.Copy(), after.Copy());
        string[] said = ["name", "description", "variables", "variableGroupProjectReferences", "createdBy", "modifiedBy", "modifiedOn"];
        if (!IsRest(whole, wholeNow, said) || !IsRest(wholeNow, whole, said))
        {
            found.Add(new GroupDifference("Changed", "The group", null, null, "Something else than its name, description, variables and projects."));
        }

        return found;
    }

    // Whether every field of one but these is the same in the other; one that is null may be left out there.
    internal static bool IsRest(JsonObject one, JsonObject other, params ReadOnlySpan<string> but)
    {
        foreach (var (field, value) in one)
        {
            if (!but.Contains(field) && !JsonNode.DeepEquals(value, other[field]))
            {
                return false;
            }
        }

        return true;
    }

    // Who has the group, and what it is called there.
    private static IEnumerable<GroupDifference> Projects(GroupState before, GroupState after)
    {
        var (old, now) = (ById(before), ById(after));
        foreach (var id in old.Keys.Union(now.Keys, StringComparer.OrdinalIgnoreCase))
        {
            var (was, isNow) = (old.GetValueOrDefault(id), now.GetValueOrDefault(id));
            var project = (isNow ?? was) is { } any && GroupState.ProjectName(any) is { Length: > 0 } name ? name : "a project without a name";
            if (was is null)
            {
                yield return new GroupDifference("New", "Project that uses it", null, project, "It gets your changes too.");
            }
            else if (isNow is null)
            {
                yield return new GroupDifference("Removed", "Project that uses it", project, null);
            }
            else if (Words(was) != Words(isNow))
            {
                yield return new GroupDifference("Changed", $"Name or description in {project}", Words(was), Words(isNow));
            }
            else if (!JsonNode.DeepEquals(was, isNow))
            {
                yield return new GroupDifference("Changed", project, null, null, "Something else of how it uses the group.");
            }
        }

        static Dictionary<string, JsonObject> ById(GroupState group) =>
            GroupState.References(group.Copy()).DistinctBy(GroupState.ProjectOf, StringComparer.OrdinalIgnoreCase).ToDictionary(r => GroupState.ProjectOf(r)!, StringComparer.OrdinalIgnoreCase);

        static string Words(JsonObject reference) =>
            Visible(string.Join(": ", new[] { GroupState.Text(reference["name"]), GroupState.Text(reference["description"]) }.Where(t => !string.IsNullOrEmpty(t))));
    }

    /// <summary>The review: what each edit does.</summary>
    public static IReadOnlyList<GroupDifference> Review(GroupState group, GroupEdits edits)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(edits);
        List<GroupDifference> rows = [.. Texts(group, edits.Name ?? group.Name, edits.Description ?? group.Description)
            .Select(r => group.IsShared ? r with { Note = $"{(r.Note is null ? string.Empty : r.Note + " ")}Only in this project: it stays as it is in {group.OthersText}." } : r)];
        foreach (var edit in edits.Variables)
        {
            rows.AddRange(edit switch
            {
                VariableEdit.Change change => OfChange(change),
                VariableEdit.Add add =>
                [
                    new GroupDifference("New", Visible(add.Name), null, add.IsSecret ? "a secret, not shown" : Visible(add.Value), add.IsSecret ? "It cannot be seen afterwards." : null)
                    { Exact = (add.Name, null, add.IsSecret ? null : add.Value) },
                ],
                VariableEdit.Remove remove => OfRemove(remove),
            });
        }

        return rows;

        // Whether another variable has that name after the save.
        bool IsTaken(string name) => edits.Variables.Any(e => (e switch
        {
            VariableEdit.Add add => add.Name,
            VariableEdit.Change change => change.NewName,
            VariableEdit.Remove => null,
        }) == name);

        IEnumerable<GroupDifference> OfChange(VariableEdit.Change change)
        {
            var before = group.Find(change.Name) ?? new GroupVariable(change.Name, null, false);
            var name = change.NewName ?? change.Name;
            if (change.NewName is { } renamed)
            {
                yield return new GroupDifference(
                    "Renamed", Visible(change.Name), Visible(change.Name), Visible(renamed),
                    IsTaken(change.Name) ? "Pipelines that use the old name get the other variable that has it now." : "Pipelines that use the old name get nothing.")
                { Exact = (change.Name, change.Name, renamed) };
            }

            if (change.MakesSecret)
            {
                yield return new GroupDifference(
                    "Secret", Visible(name), before.Value is null ? NoValue : HiddenBefore, change.NewValue is null ? "the same value, as a secret" : HiddenNew,
                    "It cannot be seen afterwards, nor made plain again here.")
                { Exact = (name, null, null) };
            }
            else if (change.NewValue is { } value)
            {
                yield return new GroupDifference("Changed", Visible(name), ValueText(before), before.IsSecret ? HiddenNew : Visible(value))
                { Exact = (name, before.IsSecret ? null : before.Value, before.IsSecret ? null : value) };
            }
        }

        IEnumerable<GroupDifference> OfRemove(VariableEdit.Remove remove)
        {
            var gone = group.Find(remove.Name) ?? new GroupVariable(remove.Name, null, false);
            var isHidden = gone.IsSecret || edits.Variables.Any(e => e is VariableEdit.Add { IsSecret: true } again && string.Equals(again.Name, remove.Name, StringComparison.OrdinalIgnoreCase));
            yield return new GroupDifference(
                "Removed", Visible(remove.Name), isHidden && gone is { IsSecret: false, Value: not null } ? HiddenBefore : ValueText(gone), null,
                IsTaken(remove.Name) ? null : "Pipelines that use it get nothing.")
            { Exact = (remove.Name, isHidden ? null : gone.Value, null) };
        }
    }

    /// <summary><c>5 variables, 1 of them secret</c>: what the edits leave alone.</summary>
    public static string KeptText(GroupState group, GroupEdits edits)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(edits);
        var touched = edits.Variables.Select(e => e switch
        {
            VariableEdit.Change change => change.Name,
            VariableEdit.Remove remove => remove.Name,
            VariableEdit.Add => null,
        }).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var kept = group.Variables.Where(v => !touched.Contains(v.Name)).ToList();
        var secrets = kept.Count(v => v.IsSecret);
        return kept.Count == 0 ? "no variable" : WordText.Count(kept.Count, "variable") + (secrets > 0 ? $", {secrets.ToString(CultureInfo.InvariantCulture)} of them secret" : string.Empty);
    }

    /// <summary>
    /// What differs between what was sent and what is there after it, in kinds and never by a variable's name, as it is said in a
    /// notice; none when the save is as it was meant. Everything that was sent is compared, also what the app does not know, but
    /// for who changed the group last and when. Whether a secret kept its value cannot be read.
    /// </summary>
    public static IReadOnlyList<string> NotAsSent(JsonObject sent, JsonObject there)
    {
        ArgumentNullException.ThrowIfNull(sent);
        ArgumentNullException.ThrowIfNull(there);
        List<string> wrong = [];
        void Say(bool differs, string what)
        {
            if (differs && !wrong.Contains(what))
            {
                wrong.Add(what);
            }
        }

        Say(!IsText(sent, there, "name") || !IsText(sent, there, "description"), "the group's name or description");
        Say(!string.Equals(GroupState.Text(sent["type"]), GroupState.Text(there["type"]), StringComparison.OrdinalIgnoreCase), "its type");

        var (mine, theirs) = (Objects(sent["variables"]), Objects(there["variables"]));
        Say(!mine.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(theirs.Keys), "which variables it has");
        foreach (var (name, variable) in mine)
        {
            if (!theirs.TryGetValue(name, out var now))
            {
                continue;
            }

            var isSecret = GroupState.IsTrue(variable["isSecret"]);
            Say(isSecret != GroupState.IsTrue(now["isSecret"]), "which variables are secret");
            Say(!isSecret && !GroupState.IsTrue(now["isSecret"]) && !IsText(variable, now, "value"), "a value");
            Say(GroupState.IsTrue(variable["isReadOnly"]) != GroupState.IsTrue(now["isReadOnly"]), "which variables are read-only");
            Say(!IsRest(variable, now, "value", "isSecret", "isReadOnly"), "something else of a variable");
        }

        var (projects, projectsNow) = (ByProject(sent), ByProject(there));
        Say(!projects.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(projectsNow.Keys), "the projects that use it");
        foreach (var (id, reference) in projects)
        {
            if (projectsNow.TryGetValue(id, out var now))
            {
                Say(!IsText(reference, now, "name") || !IsText(reference, now, "description"), "its name or description in a project");
                Say(!IsRest(reference, now, "name", "description", "projectReference"), "something else of a project that uses it");
            }
        }

        Say(GroupState.IsTrue(sent["isShared"]) != GroupState.IsTrue(there["isShared"]), "whether other projects use it");
        Say(!JsonNode.DeepEquals(sent["providerData"], there["providerData"]), "its provider's data");
        Say(!IsRest(sent, there, "name", "description", "type", "variables", "variableGroupProjectReferences", "isShared", "providerData", "createdBy", "createdOn", "modifiedBy", "modifiedOn"), "something else of the group");
        return wrong;

        static bool IsText(JsonObject one, JsonObject other, string field) => (GroupState.Text(one[field]) ?? string.Empty) == (GroupState.Text(other[field]) ?? string.Empty);

        static Dictionary<string, JsonObject> Objects(JsonNode? of) =>
            (of as JsonObject ?? []).ToDictionary(v => v.Key, v => v.Value as JsonObject ?? [], StringComparer.Ordinal);

        static Dictionary<string, JsonObject> ByProject(JsonObject group) =>
            GroupState.References(group).DistinctBy(r => GroupState.ProjectOf(r) ?? string.Empty, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(r => GroupState.ProjectOf(r) ?? string.Empty, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A value with what cannot be seen in it made visible: spaces at either end, line breaks, tabs and other characters without a
    /// form of their own. <see cref="WhitespaceNote"/> says what the marks are.
    /// </summary>
    public static string Visible(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length == 0)
        {
            return "(empty)";
        }

        var (start, end) = (value.Length - value.TrimStart(' ').Length, value.TrimEnd(' ').Length);
        var text = new System.Text.StringBuilder(value.Length + 8);
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            _ = c switch
            {
                ' ' when i < start || i >= end => text.Append('·'),
                ' ' => text.Append(c),
                '\n' => text.Append("↵\n"),
                '\r' => text.Append(i + 1 < value.Length && value[i + 1] == '\n' ? "␍" : "␍\n"),
                '\t' => text.Append('⇥'),
                _ when IsUnseen(c) => text.Append(CultureInfo.InvariantCulture, $"[U+{(int)c:X4}]"),
                _ => text.Append(c),
            };
        }

        return text.ToString();
    }

    /// <summary>What cannot be seen in a value, in words; null when there is nothing. Of a hidden one no number is said.</summary>
    public static string? WhitespaceNote(string value, bool isHidden = false)
    {
        ArgumentNullException.ThrowIfNull(value);
        string Some(int count, string what) => isHidden ? $"{what}s" : WordText.Count(count, what);
        List<string> notes = [];
        var trimmed = value.Trim(' ');
        var before = value.Length - value.TrimStart(' ').Length;
        if (value.Length > 0 && trimmed.Length == 0)
        {
            notes.Add($"only {Some(value.Length, "space")}");
        }
        else
        {
            if (before > 0)
            {
                notes.Add($"{Some(before, "space")} at the start");
            }

            if (value.Length - before - trimmed.Length is > 0 and var after)
            {
                notes.Add($"{Some(after, "space")} at the end");
            }
        }

        if (HasLineBreak(value))
        {
            notes.Add(isHidden ? "line breaks" : WordText.Count(value.ReplaceLineEndings("\n").Count(c => c == '\n') + 1, "line"));
        }

        if (value.Contains('\t', StringComparison.Ordinal))
        {
            notes.Add("tabs");
        }

        if (value.Any(IsUnseen))
        {
            notes.Add("characters that cannot be seen");
        }

        return notes.Count == 0 ? null : $"It has {WordText.Join(notes)}.";
    }

    public static bool HasLineBreak(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.AsSpan().IndexOfAny('\r', '\n') >= 0;
    }

    /// <summary>What a name has that cannot be seen, in words; null when there is nothing. Two such names can look the same.</summary>
    public static string? NameNote(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.Any(c => IsUnseen(c) || char.IsControl(c)) ? $"The name has characters that cannot be seen: {Visible(name)}." : null;
    }

    private static bool IsUnseen(char c) => c is not (' ' or '\t' or '\r' or '\n')
        && (char.IsControl(c) || char.IsWhiteSpace(c) || char.GetUnicodeCategory(c) is UnicodeCategory.Format);

    private static IEnumerable<GroupDifference> Texts(GroupState before, string name, string description)
    {
        if (before.Name != name)
        {
            yield return new GroupDifference("Renamed", "Name of the group", Visible(before.Name), Visible(name), "Pipelines name a group by its name: those that use the old one stop finding it.")
            { Exact = (null, before.Name, name) };
        }

        if (before.Description != description)
        {
            yield return new GroupDifference("Changed", "Description of the group", Visible(before.Description), Visible(description))
            { Exact = (null, before.Description, description) };
        }
    }
}
