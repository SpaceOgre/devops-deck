using System.Text.Json.Nodes;

namespace DevOpsDeck.App.Features.Pipelines.Library;

/// <summary>After a save that got no answer: what the person wants by now, held against what they sent.</summary>
public static class UnansweredSave
{
    /// <summary>
    /// The edits with what was undone since <paramref name="sent"/>, saves without an answer that may be there by now: what was undone
    /// is then an edit back to what <paramref name="group"/> has, for <see cref="GroupEditRules.Rebase"/> to hold against what is there.
    /// </summary>
    public static GroupEdits WithUndone(GroupEdits edits, GroupState group, IReadOnlyList<GroupEdits> sent)
    {
        ArgumentNullException.ThrowIfNull(edits);
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(sent);
        List<VariableEdit> wishes = [.. edits.Variables];
        foreach (var edit in sent.SelectMany(s => s.Variables))
        {
            _ = edit switch
            {
                VariableEdit.Change change => OfChange(change),
                VariableEdit.Remove remove => group.Find(remove.Name) is not null && Mine(remove.Name) < 0 && Put(-1, new VariableEdit.Change(remove.Name, remove.Name, null, false)),
                VariableEdit.Add add => group.Find(add.Name) is null && !wishes.Any(w => w is VariableEdit.Add mine && mine.Name == add.Name) && Put(-1, new VariableEdit.Remove(add.Name)),
            };
        }

        // A name that a save gave to another variable may be there with that one's value: then the value is wanted back too.
        foreach (var name in sent.SelectMany(s => s.Variables).Select(e => e is VariableEdit.Remove ? null : Named(e)).OfType<string>().Distinct(StringComparer.Ordinal))
        {
            var at = Mine(name);
            if (group.Find(name) is { IsSecret: false, Value: { } value } && (at < 0 || wishes[at] is VariableEdit.Change { NewValue: null, MakesSecret: false }))
            {
                Put(at, (at < 0 ? new VariableEdit.Change(name, null, null, false) : (VariableEdit.Change)wishes[at]) with { NewValue = value });
            }
        }

        return new GroupEdits(
            edits.Name ?? (sent.Any(s => s.Name is not null) ? group.Name : null),
            edits.Description ?? (sent.Any(s => s.Description is not null) ? group.Description : null),
            wishes);

        bool OfChange(VariableEdit.Change sentChange)
        {
            var at = Mine(sentChange.Name);
            if (group.Find(sentChange.Name) is not { } before || (at >= 0 && wishes[at] is VariableEdit.Remove))
            {
                return false;
            }

            var wish = at >= 0 ? (VariableEdit.Change)wishes[at] : new VariableEdit.Change(before.Name, null, null, false);
            var back = wish with
            {
                NewName = wish.NewName ?? (sentChange.NewName is null ? null : before.Name),
                NewValue = wish.NewValue ?? (before.IsSecret || wish.MakesSecret || (sentChange.NewValue is null && !sentChange.MakesSecret) ? null : before.Value ?? string.Empty),
            };
            return back != wish && Put(at, back);
        }

        // Where this person's edit of a variable that was there is; -1 without one.
        int Mine(string name) => wishes.FindIndex(w => w switch
        {
            VariableEdit.Change change => change.Name == name,
            VariableEdit.Remove remove => remove.Name == name,
            VariableEdit.Add => false,
        });

        bool Put(int at, VariableEdit edit)
        {
            if (at >= 0)
            {
                wishes[at] = edit;
            }
            else
            {
                wishes.Add(edit);
            }

            return true;
        }

        static string? Named(VariableEdit edit) => edit switch
        {
            VariableEdit.Change change => change.NewName,
            VariableEdit.Add add => add.Name,
            VariableEdit.Remove remove => remove.Name,
        };
    }

    /// <summary>
    /// The edits that make <paramref name="there"/> what the person wants by now, when <paramref name="there"/> is their own save that
    /// arrived unseen: everything in it is known, so what they undid since is an edit back, with what <paramref name="group"/> still
    /// has of it, and a name goes on from the one that was sent. <c>Lost</c> says what no edit can do.
    /// </summary>
    /// <param name="group">What the dialog's fields began with.</param>
    /// <param name="wishes">What the person wants changed of it now.</param>
    /// <param name="sent">What they wanted when they sent it.</param>
    /// <param name="there">What is there now.</param>
    /// <param name="project">This project.</param>
    public static (GroupEdits Edits, IReadOnlyList<string> Lost) Onward(GroupState group, GroupEdits wishes, GroupEdits sent, GroupState there, Guid project)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(wishes);
        ArgumentNullException.ThrowIfNull(sent);
        ArgumentNullException.ThrowIfNull(there);
        var left = there.Variables.ToDictionary(v => v.Name, StringComparer.Ordinal);
        List<VariableEdit> edits = [];
        List<string> lost = [];
        List<VariableEdit.Add> unmatched = [];
        foreach (var before in group.Variables)
        {
            if (wishes.Variables.Any(w => w is VariableEdit.Remove remove && remove.Name == before.Name))
            {
                continue;
            }

            var wish = wishes.Variables.OfType<VariableEdit.Change>().FirstOrDefault(c => c.Name == before.Name) ?? new VariableEdit.Change(before.Name, null, null, false);
            var asSent = sent.Variables.OfType<VariableEdit.Change>().FirstOrDefault(c => c.Name == before.Name);
            var isSecret = before.IsSecret || wish.MakesSecret;
            var value = wish.NewValue ?? before.Value;
            var whole = new VariableEdit.Add(wish.NewName ?? before.Name, value ?? string.Empty, isSecret, wish.IsValueGone || (isSecret && value is null), group.CopyOf(before.Name));
            var wasRemoved = sent.Variables.Any(s => s is VariableEdit.Remove remove && remove.Name == before.Name);
            if (!wasRemoved && left.Remove(asSent?.NewName ?? before.Name, out var now))
            {
                // Of a secret only what was typed is known to be another value.
                Match(now, whole, isSecret && wish.NewValue is null && asSent?.NewValue is null);
            }
            else
            {
                unmatched.Add(whole);
            }
        }

        foreach (var whole in unmatched.Concat(wishes.Variables.OfType<VariableEdit.Add>()))
        {
            if (left.Remove(whole.Name, out var now))
            {
                Match(now, whole, isKept: false);
            }
            else
            {
                edits.Add(whole);
            }
        }

        edits.AddRange(left.Keys.Select(name => new VariableEdit.Remove(name)));
        var onward = new GroupEdits(
            (wishes.Name ?? group.Name) is var name && name == there.Name ? null : name,
            (wishes.Description ?? group.Description) is var description && description == there.Description ? null : description,
            edits);

        // Whatever is not as wanted after these edits is named, never dropped.
        foreach (var what in GroupEditRules.NotAsSent(wishes.On(group, project, isShown: true), onward.On(there, project, isShown: true)))
        {
            if (lost.Count == 0 || what != "which variables are secret")
            {
                lost.Add(what);
            }
        }

        return (onward, lost);

        void Match(GroupVariable now, VariableEdit.Add whole, bool isKept)
        {
            var newName = whole.Name == now.Name ? null : whole.Name;
            if (now.IsSecret && !whole.IsSecret)
            {
                lost.Add($"{GroupEditRules.Visible(now.Name)} is a secret now, and cannot be made plain again here");
                Put(new VariableEdit.Change(now.Name, newName, null, false));
            }
            else if (whole.IsSecret)
            {
                var isValueKept = whole.IsValueGone || isKept;
                Put(new VariableEdit.Change(
                    now.Name, newName, isValueKept && (now.IsSecret || whole.IsValueGone || whole.Value == now.Value) ? null : whole.Value, !now.IsSecret, whole.IsValueGone && !now.IsSecret));
            }
            else if (!GroupEditRules.IsRest(whole.From ?? [], there.CopyOf(now.Name)!, "value", "isSecret") || !GroupEditRules.IsRest(there.CopyOf(now.Name)!, whole.From ?? [], "value", "isSecret")
                || (now.Value is not null && whole is { Value: "", From: { } from } && from["value"] is null))
            {
                // It differs in what no edit of a field says: put back whole.
                edits.Add(new VariableEdit.Remove(now.Name));
                edits.Add(whole);
            }
            else
            {
                Put(new VariableEdit.Change(now.Name, newName, whole.Value == (now.Value ?? string.Empty) ? null : whole.Value, false));
            }
        }

        void Put(VariableEdit.Change change)
        {
            if (change is not { NewName: null, NewValue: null, MakesSecret: false, IsValueGone: false })
            {
                edits.Add(change);
            }
        }
    }
}
