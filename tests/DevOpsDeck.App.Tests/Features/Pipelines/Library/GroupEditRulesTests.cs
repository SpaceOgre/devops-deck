using System.Text.Json.Nodes;
using DevOpsDeck.App.Features.Pipelines.Library;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.Pipelines.Library;

/// <summary>
/// What an edited variable group is sent as, what of an edit is laid on somebody else's change, and which groups are not edited at
/// all. Both ways of the switch for secrets are covered; <see cref="GroupState.AreSecretsKept"/> itself stays off.
/// </summary>
public class GroupEditRulesTests
{
    private static readonly Guid _here = new("5a3c1e00-0000-4000-8000-000000000101");

    private static readonly LibraryProject _other = new(new("5a3c1e00-0000-4000-8000-000000000301"), "Theirs");

    private static readonly GroupProjects _projects = new(_here, [_other]);

    private const string Raw = """
        {"id":7,"type":"Vsts","name":"orders Test","description":"d","odd":{"Deep":[1,2.50,null]},"providerData":null,
        "modifiedBy":{"id":"a","displayName":"Alex Example"},"modifiedOn":"2026-12-14T07:12:00.123Z",
        "variables":{"b":{"value":"2","isReadOnly":true,"later":"x"},"Password":{"value":null,"isSecret":true},"a":{"value":" 1\r\n"},"none":{"value":null}},
        "variableGroupProjectReferences":[
          {"projectReference":{"id":"5a3c1e00-0000-4000-8000-000000000101","name":"Ours"},"name":"orders Test","description":"d"},
          {"projectReference":{"id":"5a3c1e00-0000-4000-8000-000000000301","name":"Theirs"},"name":"orders Test"}]}
        """;

    private static GroupState State(string raw = Raw, Action<JsonObject>? change = null)
    {
        var json = (JsonObject)JsonNode.Parse(raw)!;
        change?.Invoke(json);
        return ((GroupRead.Editable)GroupState.Read(json, 7, areSecretsKept: true, new GroupProjects(_here, []))).Group;
    }

    private static GroupEdits Edits(params VariableEdit[] edits) => new(null, null, edits);

    private static void Set(JsonObject group, string name, string value) => group["variables"]![name]!["value"] = value;

    [Test]
    public async Task The_switch_for_secrets_is_off() => await Assert.That(GroupState.AreSecretsKept).IsFalse();

    [Test]
    public async Task Without_an_edit_the_group_is_sent_as_it_came()
    {
        await Assert.That(JsonNode.DeepEquals(GroupEdits.None.On(State(), _here), JsonNode.Parse(Raw))).IsTrue();
        await Assert.That(GroupEdits.None.On(State(), _here).ToJsonString()).Contains("""{"value":null,"isSecret":true}""");
    }

    [Test]
    public async Task Only_what_is_edited_differs_in_what_is_sent()
    {
        var sent = new GroupEdits("orders", null,
        [
            new VariableEdit.Change("b", "B", "3", false),
            new VariableEdit.Change("a", null, null, true),
            new VariableEdit.Remove("none"),
            new VariableEdit.Add("new", "\ttext ", false),
            new VariableEdit.Add("key", "typed", true),
        ]).On(State(), _here);

        var expected = (JsonObject)JsonNode.Parse(Raw)!;
        expected["name"] = "orders";
        expected["variableGroupProjectReferences"]![0]!["name"] = "orders";
        expected["variables"] = JsonNode.Parse(
            """
            {"B":{"value":"3","isReadOnly":true,"later":"x"},"Password":{"value":null,"isSecret":true},"a":{"value":" 1\r\n","isSecret":true},
            "new":{"value":"\ttext "},"key":{"value":"typed","isSecret":true}}
            """);
        await Assert.That(sent.ToJsonString()).IsEqualTo(expected.ToJsonString());
    }

    [Test]
    public async Task What_is_shown_and_reviewed_has_no_secret_in_it()
    {
        var edits = Edits(new VariableEdit.Change("Password", null, "typed-1", false), new VariableEdit.Change("b", null, "typed-2", true), new VariableEdit.Add("key", "typed-3", true), new VariableEdit.Change("a", null, null, true));
        var shown = edits.On(State(), _here, isShown: true).ToJsonString();
        var review = string.Join('\n', GroupEditRules.Review(State(), edits).Select(r => r.InWords));

        await Assert.That(shown).DoesNotContain("typed").And.Contains("***").And.DoesNotContain(" 1\\r\\n");
        await Assert.That(review).DoesNotContain("typed");
        await Assert.That($"{edits} {edits.Variables[0]} {edits.Variables[2]} {State()} {State().Variables[0]}").DoesNotContain("typed").And.DoesNotContain("Password");
        await Assert.That(GroupEditRules.Review(State(), edits)[0].InWords).IsEqualTo($"Changed: Password: a secret → {GroupEditRules.HiddenNew}");
    }

    [Test]
    [Arguments(null)]
    [Arguments("typed")]
    public async Task The_value_of_what_becomes_a_secret_is_nowhere_in_the_review(string? typed)
    {
        var state = State(change: g => Set(g, "a", "was-plain"));
        foreach (var edits in new[]
        {
            Edits(new VariableEdit.Change("a", null, typed, true)),
            Edits(new VariableEdit.Change("a", "renamed", typed, true)),
            Edits(new VariableEdit.Remove("a"), new VariableEdit.Add("A", typed ?? "was-plain", true)),
        })
        {
            var rows = GroupEditRules.Review(state, edits);
            await Assert.That(rows.Any(r => r.Old == GroupEditRules.HiddenBefore)).IsTrue();
            await Assert.That(string.Join('\n', rows.Select(r => $"{r.Old} {r.Now} {r.InWords} {r.ToCopy}"))).DoesNotContain("was-plain").And.DoesNotContain("typed");
        }

        // Nor in what somebody else changed meanwhile: they removed it, changed it, or made it a secret themself.
        foreach (var after in new Action<JsonObject>[]
        {
            g => ((JsonObject)g["variables"]!).Remove("a"),
            g => Set(g, "a", "theirs"),
            g => g["variables"]!["a"] = new JsonObject { ["value"] = null, ["isSecret"] = true },
        })
        {
            var theirs = GroupEditRules.Between(state, State(change: after), Edits(new VariableEdit.Change("a", null, typed, true)));
            await Assert.That(theirs.Single().Old).IsEqualTo(GroupEditRules.HiddenBefore);
        }
    }

    // What a person can want of the variables b, a and none, for every pair of them: sent, and wanted by now.
    private static readonly GroupEdits[] _wants =
    [
        Edits(),
        Edits(new VariableEdit.Change("b", null, "x", false)),
        Edits(new VariableEdit.Change("b", "Y", null, false)),
        Edits(new VariableEdit.Change("b", "Z", "x", false)),
        Edits(new VariableEdit.Change("b", "a", null, false), new VariableEdit.Change("a", "b", null, false)),
        Edits(new VariableEdit.Remove("b")),
        Edits(new VariableEdit.Remove("a"), new VariableEdit.Change("b", "a", null, false)),
        Edits(new VariableEdit.Remove("b"), new VariableEdit.Add("B", "2", false)),
        Edits(new VariableEdit.Add("Y", "new", false)),
        Edits(new VariableEdit.Add("Z", "2", false), new VariableEdit.Change("none", null, "set", false)),
        new GroupEdits("other", "said", [new VariableEdit.Remove("none")]),
        new GroupEdits("third", null, []),
    ];

    [Test]
    public async Task After_a_save_that_arrived_unseen_the_group_becomes_what_is_wanted_by_now_whatever_was_sent()
    {
        var began = State();
        foreach (var sent in _wants)
        {
            foreach (var wish in _wants)
            {
                var there = State(sent.On(began, _here).ToJsonString());
                var (edits, lost) = UnansweredSave.Onward(began, wish, sent, there, _here);

                await Assert.That(lost).IsEmpty();
                await Assert.That(GroupEditRules.NotAsSent(wish.On(began, _here), edits.On(there, _here))).IsEmpty();
                await Assert.That(edits.Count == 0).IsEqualTo(GroupEditRules.NotAsSent(wish.On(began, _here), there.Copy()).Count == 0);
            }
        }
    }

    [Test]
    public async Task What_was_undone_after_an_arrived_save_is_in_the_review_and_a_name_goes_on_from_the_one_sent()
    {
        static string Said(GroupEdits sent, GroupEdits wish)
        {
            var there = State(sent.On(State(), _here).ToJsonString());
            return string.Join('|', GroupEditRules.Review(there, UnansweredSave.Onward(State(), wish, sent, there, _here).Edits).Select(r => r.InWords));
        }

        await Assert.That(Said(_wants[1], Edits())).IsEqualTo("Changed: b: x → 2");
        await Assert.That(Said(_wants[2], _wants[3])).IsEqualTo("Renamed: Y: Y → Z|Changed: Z: 2 → x");
        await Assert.That(Said(_wants[2], Edits())).IsEqualTo("Renamed: Y: Y → b");
        await Assert.That(Said(_wants[5], Edits())).IsEqualTo("New: b: 2");
        await Assert.That(Said(_wants[8], Edits())).IsEqualTo("Removed: Y, was new");
    }

    [Test]
    public async Task What_cannot_be_carried_over_an_arrived_save_is_named()
    {
        var sent = Edits(new VariableEdit.Change("b", null, null, true));
        var there = State(change: g => g["variables"]!["b"] = new JsonObject { ["value"] = null, ["isSecret"] = true, ["isReadOnly"] = true, ["later"] = "x" });
        var (edits, lost) = UnansweredSave.Onward(State(), Edits(), sent, there, _here);
        await Assert.That(edits.Count).IsEqualTo(0);
        await Assert.That(lost.Single()).IsEqualTo("b is a secret now, and cannot be made plain again here");

        // A late save of mine took away what somebody else had changed: the projects are nothing an edit can put back.
        var began = State(change: g => g["variableGroupProjectReferences"]!.AsArray().RemoveAt(1));
        await Assert.That(UnansweredSave.Onward(began, Edits(), Edits(), State(), _here).Lost).IsEquivalentTo(["the projects that use it"]);

        // A secret that was sent is not asked for again; one that is kept is not touched.
        var secret = Edits(new VariableEdit.Add("key", "***", true));
        var with = State(change: g => g["variables"]!["key"] = new JsonObject { ["value"] = null, ["isSecret"] = true });
        await Assert.That(UnansweredSave.Onward(State(), Edits(new VariableEdit.Add("key", string.Empty, true, IsValueGone: true)), secret, with, _here).Edits.Count).IsEqualTo(0);
    }

    private static void Rename(JsonObject group, string from, string to)
    {
        var variables = group["variables"]!.AsObject();
        var variable = variables[from]!.DeepClone();
        variables.Remove(from);
        variables[to] = variable;
    }

    [Test]
    public async Task A_name_both_gave_leaves_one_variable_and_another_name_is_asked()
    {
        var now = State(change: g => Rename(g, "b", "Y"));
        await Assert.That(GroupEditRules.Rebase(_wants[2], State(), now, _ => throw new InvalidOperationException("Nothing to ask.")).Edits.Count).IsEqualTo(0);
        await Assert.That(GroupEditRules.Rebase(Edits(new VariableEdit.Change("b", "Y", "x", false)), State(), now, _ => throw new InvalidOperationException("Nothing to ask.")).Edits.Variables.Single())
            .IsEqualTo(new VariableEdit.Change("Y", null, "x", false));

        var (mine, clashes) = GroupEditRules.Rebase(_wants[3], State(), now, _ => true);
        await Assert.That(clashes.Single().Theirs).IsEqualTo("removed, and Y is there in its place");
        await Assert.That(mine.Variables.Single()).IsEqualTo(new VariableEdit.Change("Y", "Z", "x", false));
        await Assert.That(GroupEditRules.Rebase(_wants[3], State(), now, _ => false).Edits.Count).IsEqualTo(0);
    }

    [Test]
    public async Task A_variable_I_remove_and_somebody_renames_is_asked()
    {
        var now = State(change: g => Rename(g, "b", "Y"));
        var (mine, clashes) = GroupEditRules.Rebase(_wants[5], State(), now, _ => true);
        await Assert.That($"{clashes.Single().Theirs} / {clashes[0].Mine}").IsEqualTo("removed, and Y is there in its place / removed");
        await Assert.That(mine.Variables.Single()).IsEqualTo(new VariableEdit.Remove("Y"));
        await Assert.That(GroupEditRules.Rebase(_wants[5], State(), now, _ => false).Edits.Count).IsEqualTo(0);

        // Another value is another variable; and it is gone without one.
        await Assert.That(GroupEditRules.Rebase(_wants[5], State(), State(change: g => { Rename(g, "b", "Y"); Set(g, "Y", "9"); }), _ => true).Clashes).IsEmpty();
        await Assert.That(GroupEditRules.Rebase(_wants[5], State(), State(change: g => g["variables"]!.AsObject().Remove("b")), _ => true).Clashes).IsEmpty();
    }

    [Test]
    public async Task What_was_undone_is_asked_when_the_save_arrived_and_somebody_changed_the_group_after_it()
    {
        static string Values(JsonObject group) => $"{group["name"]} {group["description"]} "
            + string.Join('|', group["variables"]!.AsObject().OrderBy(v => v.Key, StringComparer.Ordinal).Select(v => $"{v.Key}={v.Value!["value"]}"));

        foreach (var sent in _wants)
        {
            var theirs = State(sent.On(State(), _here).ToJsonString(), g => g["variables"]!["theirs"] = new JsonObject { ["value"] = "t" });
            foreach (var wish in _wants.Where((_, i) => i is 0 or 1 or 3 or 5 or 11))
            {
                var began = State();
                var mine = GroupEditRules.Rebase(UnansweredSave.WithUndone(wish, began, [sent]), began, theirs, _ => true, sent).Edits.On(theirs, _here);
                mine["variables"]!.AsObject().Remove("theirs");
                await Assert.That(Values(mine)).IsEqualTo(Values(wish.On(began, _here))).Because($"sent {Array.IndexOf(_wants, sent)}, wanted {Array.IndexOf(_wants, wish)}");

                // When it did not arrive there is nothing to undo, and nothing to ask.
                await Assert.That(GroupEditRules.Rebase(UnansweredSave.WithUndone(Edits(), began, [sent]), began, began, _ => throw new InvalidOperationException("Nothing to ask."), sent).Edits.Count).IsEqualTo(0);
            }
        }
    }

    [Test]
    public async Task The_note_of_a_hidden_value_says_no_number()
    {
        await Assert.That(GroupEditRules.WhitespaceNote("  a\nb ", isHidden: true)).IsEqualTo("It has spaces at the start, spaces at the end and line breaks.");
        await Assert.That(GroupEditRules.WhitespaceNote("   ", isHidden: true)).IsEqualTo("It has only spaces.");
    }

    [Test]
    public async Task A_name_that_is_taken_again_gets_its_new_value_and_not_nothing()
    {
        string? Note(params VariableEdit[] edits) => GroupEditRules.Review(State(), Edits(edits))[0].Note;

        await Assert.That(Note(new VariableEdit.Remove("b"))).IsEqualTo("Pipelines that use it get nothing.");
        await Assert.That(Note(new VariableEdit.Remove("b"), new VariableEdit.Add("b", "3", false))).IsNull();
        await Assert.That(Note(new VariableEdit.Remove("b"), new VariableEdit.Change("a", "b", null, false))).IsNull();
        await Assert.That(Note(new VariableEdit.Change("b", "c", null, false))).IsEqualTo("Pipelines that use the old name get nothing.");
        await Assert.That(Note(new VariableEdit.Change("b", "c", null, false), new VariableEdit.Add("b", "3", false))).IsEqualTo("Pipelines that use the old name get the other variable that has it now.");
    }

    [Test]
    public async Task What_is_copied_is_exact_and_a_value_that_did_not_come_is_not_called_empty()
    {
        var rows = GroupEditRules.Review(State(), Edits(new VariableEdit.Change("a", null, "2\t", false), new VariableEdit.Remove("none"), new VariableEdit.Change("b", "x\u200By", null, false)));

        await Assert.That(rows[0].ToCopy).IsEqualTo("Changed: a\nwas:  1\r\n\nnow: 2\t");
        await Assert.That(rows[0].Old).IsNotEqualTo(" 1\r\n");
        await Assert.That(rows[1].Old).IsEqualTo("no value");
        await Assert.That(rows[2].ToCopy).IsEqualTo("Renamed: b\nwas: b\nnow: x\u200By");
        await Assert.That(rows[2].Now).DoesNotContain("\u200B");
    }

    [Test]
    public async Task A_name_with_characters_that_cannot_be_seen_is_told()
    {
        await Assert.That(GroupEditRules.NameNote("Api.Key")).IsNull();
        await Assert.That(GroupEditRules.NameNote("Api\u200B.Key")).StartsWith("The name has characters that cannot be seen: ").And.DoesNotContain("\u200B");
    }

    [Test]
    public async Task A_variable_without_a_value_that_mine_puts_back_is_no_secret()
    {
        var now = State(change: g => ((JsonObject)g["variables"]!).Remove("none"));
        var add = (VariableEdit.Add)GroupEditRules.Rebase(Edits(new VariableEdit.Change("none", "other", null, false)), State(), now, _ => true).Edits.Variables.Single();

        await Assert.That(add.IsValueGone).IsFalse();
        await Assert.That(Edits(add).On(now, _here)["variables"]!["other"]!.ToJsonString()).IsEqualTo("""{"value":null}""");
    }

    [Test]
    [Arguments("""{"type":"AzureKeyVault"}""", "Key Vault")]
    [Arguments("""{"type":"Other"}""", "form")]
    [Arguments("""{"id":8}""", "form")]
    [Arguments("""{"id":"7"}""", "form")]
    [Arguments("""{"name":""}""", "form")]
    [Arguments("""{"description":3}""", "form")]
    [Arguments("""{"variables":[]}""", "form")]
    [Arguments("""{"variables":{"x":null}}""", "form")]
    [Arguments("""{"variables":{"x":{"value":3}}}""", "form")]
    [Arguments("""{"variables":{"x":{"value":"1","isSecret":"true"}}}""", "form")]
    [Arguments("""{"variables":{"x":{"value":null,"IsSecret":true}}}""", "form")]
    [Arguments("""{"variables":{"x":{"value":"seen","isSecret":true}}}""", "form")]
    [Arguments("""{"variables":{"x":{"value":"1"},"X":{"value":"2"}}}""", "form")]
    [Arguments("""{"variables":{"x":{"value":"1","value":"2"}}}""", "form")]
    [Arguments("""{"variableGroupProjectReferences":[]}""", "form")]
    [Arguments("""{"isShared":"true"}""", "form")]
    [Arguments("""{"IsShared":true}""", "form")]
    [Arguments("""{"variableGroupProjectReferences":[{"name":"x"}]}""", "form")]
    public async Task A_group_that_is_not_wholly_understood_is_not_edited(string with, string why)
    {
        var raw = (JsonObject)JsonNode.Parse(Raw)!;
        var other = (JsonObject)JsonNode.Parse(with)!;
        foreach (var name in other.Select(p => p.Key).ToList())
        {
            raw[name] = other[name]!.DeepClone();
        }

        // Through text, as an answer comes: a name that is there twice is only then in it.
        if (with.Contains("\"value\":\"1\",\"value\"", StringComparison.Ordinal))
        {
            raw = (JsonObject)JsonNode.Parse(Raw.Replace("\"b\":{\"value\":\"2\"", "\"b\":{\"value\":\"2\",\"value\":\"3\"", StringComparison.Ordinal))!;
        }

        await Assert.That(((GroupRead.BrowserOnly)GroupState.Read(raw, 7, areSecretsKept: true, _projects)).Why).Contains(why);
    }

    [Test]
    public async Task A_group_with_a_secret_is_edited_only_with_the_switch()
    {
        await Assert.That(((GroupRead.BrowserOnly)GroupState.Read((JsonObject)JsonNode.Parse(Raw)!, 7, areSecretsKept: false, _projects)).Why).StartsWith("It has secrets.");
        await Assert.That(GroupState.Read(null, 7, areSecretsKept: false, _projects)).IsTypeOf<GroupRead.Gone>();
    }

    [Test]
    public async Task Any_difference_between_two_reads_is_seen_but_a_persons_picture()
    {
        await Assert.That(State().IsSameAs(State(change: g => g["modifiedBy"]!["imageUrl"] = "x"))).IsTrue();
        foreach (var change in new Action<JsonObject>[]
        {
            g => g["modifiedOn"] = "2026-12-14T07:12:00.124Z", g => g["modifiedBy"]!["id"] = "b", g => Set(g, "b", "9"), g => g["odd"]!["Deep"]![0] = 2,
            g => g["variableGroupProjectReferences"]!.AsArray().RemoveAt(1), g => g["description"] = null, g => g["more"] = true,
        })
        {
            await Assert.That(State().IsSameAs(State(change: change))).IsFalse();
        }
    }

    [Test]
    public async Task Only_the_persons_changes_are_laid_on_somebody_elses()
    {
        var edits = Edits(new VariableEdit.Change("b", null, "mine", false), new VariableEdit.Add("new", "1", false), new VariableEdit.Remove("none"));
        var now = State(change: g =>
        {
            Set(g, "a", "theirs");
            g["variables"]!["theirs"] = new JsonObject { ["value"] = "t" };
            g["later"] = 1;
        });

        var (rebased, clashes) = GroupEditRules.Rebase(edits, State(), now, _ => throw new InvalidOperationException("Nothing to ask."));
        var sent = rebased.On(now, _here);

        await Assert.That(clashes).IsEmpty();
        await Assert.That(sent["variables"]!.ToJsonString()).IsEqualTo(
            """{"b":{"value":"mine","isReadOnly":true,"later":"x"},"Password":{"value":null,"isSecret":true},"a":{"value":"theirs"},"theirs":{"value":"t"},"new":{"value":"1"}}""");
        await Assert.That((int)sent["later"]!).IsEqualTo(1);
        await Assert.That(GroupEditRules.Between(State(), now).Select(d => d.InWords)).IsEquivalentTo(["Changed: a: ·1␍↵\n → theirs", "New: theirs: t", "Changed: The group"], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task What_both_changed_is_asked_one_by_one(bool isMine)
    {
        var edits = new GroupEdits(null, "mine", [new VariableEdit.Change("b", null, "mine", false), new VariableEdit.Remove("a"), new VariableEdit.Add("new", "mine", false), new VariableEdit.Change("none", null, "mine", false)]);
        var now = State(change: g =>
        {
            g["description"] = "theirs";
            Set(g, "b", "theirs");
            Set(g, "a", "theirs");
            g["variables"]!["NEW"] = new JsonObject { ["value"] = "theirs" };
            g["variables"]!.AsObject().Remove("none");
        });

        var (rebased, clashes) = GroupEditRules.Rebase(edits, State(), now, _ => isMine);
        var sent = rebased.On(now, _here);

        await Assert.That(clashes.Select(c => $"{c.Key}: {c.Theirs} / {c.Mine}")).IsEquivalentTo(
            ["description: theirs / mine", "v:b: theirs / mine", "v:a: theirs / removed", "v:NEW: theirs / mine", "v:none: removed / mine"], CollectionOrdering.Matching);
        await Assert.That(sent["variables"]!.ToJsonString()).IsEqualTo(isMine
            ? """{"b":{"value":"mine","isReadOnly":true,"later":"x"},"Password":{"value":null,"isSecret":true},"new":{"value":"mine"},"none":{"value":"mine"}}"""
            : now.Copy()["variables"]!.ToJsonString());
        await Assert.That(rebased.Count).IsEqualTo(isMine ? 5 : 0);
    }

    [Test]
    public async Task What_somebody_did_too_falls_away()
    {
        var edits = new GroupEdits("n", null, [new VariableEdit.Change("b", null, "same", false), new VariableEdit.Remove("a"), new VariableEdit.Add("new", "same", false), new VariableEdit.Change("none", null, null, true)]);
        var now = State(change: g =>
        {
            g["name"] = "n";
            Set(g, "b", "same");
            g["variables"]!.AsObject().Remove("a");
            g["variables"]!["new"] = new JsonObject { ["value"] = "same" };
            g["variables"]!["none"] = new JsonObject { ["value"] = null, ["isSecret"] = true };
        });

        await Assert.That(GroupEditRules.Rebase(edits, State(), now, _ => throw new InvalidOperationException("Nothing to ask.")).Edits.Count).IsEqualTo(0);
    }

    [Test]
    public async Task A_secret_that_was_let_go_of_is_asked_for_again_never_sent_empty()
    {
        var edits = Edits(new VariableEdit.Change("b", null, null, true, IsValueGone: true));
        var now = State(change: g => Set(g, "b", "theirs"));

        var mine = GroupEditRules.Rebase(edits, State(), now, _ => true).Edits.Variables.Single();
        await Assert.That(mine).IsEqualTo(new VariableEdit.Change("b", null, null, true, IsValueGone: true));

        // They removed the secret I gave a value: mine puts it back, and its value is typed again.
        var gone = State(change: g => g["variables"]!.AsObject().Remove("Password"));
        var back = GroupEditRules.Rebase(Edits(new VariableEdit.Change("Password", "Pass", null, false)), State(), gone, _ => true).Edits.Variables.Single();
        await Assert.That((VariableEdit.Add)back with { From = null }).IsEqualTo(new VariableEdit.Add("Pass", string.Empty, true, IsValueGone: true));
    }

    [Test]
    public async Task What_is_there_after_a_save_is_compared_and_said_without_names()
    {
        var sent = Edits(new VariableEdit.Add("key", "typed", true)).On(State(), _here, isShown: true);
        JsonObject There(Action<JsonObject> change)
        {
            var there = (JsonObject)sent.DeepClone();
            there["variables"]!["key"]!["value"] = null;
            change(there);
            return there;
        }

        await Assert.That(GroupEditRules.NotAsSent(sent, There(g => g["modifiedOn"] = "later"))).IsEmpty();
        await Assert.That(GroupEditRules.NotAsSent(sent, There(g => Set(g, "b", "x")))).IsEquivalentTo(["a value"]);
        await Assert.That(GroupEditRules.NotAsSent(sent, There(g => g["variables"]!["Password"]!["isSecret"] = false))).IsEquivalentTo(["which variables are secret"]);
        await Assert.That(GroupEditRules.NotAsSent(sent, There(g => g["variables"]!.AsObject().Remove("a")))).IsEquivalentTo(["which variables it has"]);
        await Assert.That(GroupEditRules.NotAsSent(sent, There(g => g["variableGroupProjectReferences"]!.AsArray().RemoveAt(1)))).IsEquivalentTo(["the projects that use it"]);
        await Assert.That(GroupEditRules.NotAsSent(sent, There(g => g["name"] = "x"))).IsEquivalentTo(["the group's name or description"]);
    }

    [Test]
    public async Task Everything_that_was_sent_is_compared_and_what_differs_is_named()
    {
        var sent = GroupEdits.None.On(State(change: g => (g["isShared"], g["providerData"]) = (true, new JsonObject { ["vault"] = "v" })), _here, isShown: true);
        foreach (var (what, change) in new (string, Action<JsonObject>)[]
        {
            ("which variables are read-only", g => g["variables"]!["b"]!["isReadOnly"] = false),
            ("which variables are read-only", g => g["variables"]!["a"]!["isReadOnly"] = true),
            ("something else of a variable", g => g["variables"]!["b"]!.AsObject().Remove("later")),
            ("its name or description in a project", g => g["variableGroupProjectReferences"]![0]!["description"] = "x"),
            ("its name or description in a project", g => g["variableGroupProjectReferences"]![1]!["name"] = "x"),
            ("whether other projects use it", g => g["isShared"] = false),
            ("its provider's data", g => g["providerData"] = null),
            ("something else of the group", g => g["odd"]!["Deep"]![0] = 2),
        })
        {
            var there = (JsonObject)sent.DeepClone();
            change(there);
            await Assert.That(GroupEditRules.NotAsSent(sent, there)).IsEquivalentTo([what]);
        }

        var same = (JsonObject)sent.DeepClone();
        same["variables"]!["none"]!.AsObject().Remove("value");
        same["variableGroupProjectReferences"]![1]!["description"] = null;
        same["modifiedBy"] = new JsonObject { ["id"] = "b" };
        await Assert.That(GroupEditRules.NotAsSent(sent, same)).IsEmpty();
    }

    [Test]
    public async Task A_group_whose_projects_are_not_all_named_is_not_edited()
    {
        GroupRead Read(Action<JsonObject> change, params LibraryProject[] others)
        {
            var raw = (JsonObject)JsonNode.Parse(Raw)!;
            change(raw);
            return GroupState.Read(raw, 7, areSecretsKept: true, new GroupProjects(_here, others));
        }

        static void Alone(JsonObject g) => g["variableGroupProjectReferences"]!.AsArray().RemoveAt(1);

        foreach (var read in new[]
        {
            Read(g => { Alone(g); g["isShared"] = true; }),
            Read(g => { g["variableGroupProjectReferences"]![1] = g["variableGroupProjectReferences"]![0]!.DeepClone(); g["isShared"] = true; }),
            Read(Alone, _other),
            Read(Alone, new LibraryProject(Guid.Empty, "Theirs")),
            Read(_ => { }, _other, new LibraryProject(new("5a3c1e00-0000-4000-8000-000000000999"), "Third")),
            Read(g => g["variableGroupProjectReferences"]!.AsArray().RemoveAt(0)),
        })
        {
            await Assert.That(((GroupRead.BrowserOnly)read).Why).StartsWith("Azure DevOps did not name every project");
        }

        await Assert.That(Read(Alone)).IsTypeOf<GroupRead.Editable>();
        var both = ((GroupRead.Editable)Read(g => g["isShared"] = true, _other, new LibraryProject(Guid.Empty, "theirs"))).Group;
        await Assert.That((both.IsShared, both.OthersText)).IsEqualTo((true, "Theirs"));
    }

    [Test]
    public async Task A_change_of_the_projects_or_of_what_is_not_shown_is_named()
    {
        static string Said(Action<JsonObject> change) => string.Join('|', GroupEditRules.Between(State(), State(change: change)).Select(d => $"{d.InWords} {d.Note}"));

        await Assert.That(Said(g => g["variableGroupProjectReferences"]!.AsArray().Add((JsonNode)new JsonObject { ["projectReference"] = new JsonObject { ["id"] = "5a3c1e00-0000-4000-8000-000000000999", ["name"] = "Third" } })))
            .IsEqualTo("New: Project that uses it: Third It gets your changes too.");
        await Assert.That(Said(g => g["variableGroupProjectReferences"]!.AsArray().RemoveAt(1))).StartsWith("Removed: Project that uses it, was Theirs");
        await Assert.That(Said(g => g["variableGroupProjectReferences"]![1]!["name"] = "other")).StartsWith("Changed: Name or description in Theirs: orders Test → other");
        await Assert.That(Said(g => g["variables"]!["b"]!["isReadOnly"] = false)).StartsWith("Changed: b Something else");
        await Assert.That(Said(g => g["odd"] = 1)).StartsWith("Changed: The group Something else");
        await Assert.That(Said(g => g["modifiedOn"] = "2026-12-15T07:12:00Z")).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task A_name_that_differs_in_case_alone_is_another_one()
    {
        var now = State(change: g =>
        {
            var variables = g["variables"]!.AsObject();
            var b = variables["b"]!.DeepClone();
            variables.Remove("b");
            variables["B"] = b;
        });

        await Assert.That(State().IsSameAs(now)).IsFalse();
        await Assert.That(GroupEditRules.Between(State(), now).Select(d => d.InWords)).IsEquivalentTo(["Removed: b, was 2", "New: B: 2"]);
    }

    [Test]
    public async Task A_removed_variable_that_mine_puts_back_is_all_it_was()
    {
        var gone = State(change: g => g["variables"]!.AsObject().Remove("b"));
        var edits = GroupEditRules.Rebase(Edits(new VariableEdit.Change("b", null, "mine", false)), State(), gone, _ => true).Edits;

        await Assert.That(edits.On(gone, _here)["variables"]!["b"]!.ToJsonString()).IsEqualTo("""{"value":"mine","isReadOnly":true,"later":"x"}""");
    }

    [Test]
    [Arguments(null, "new")]
    [Arguments("", "new")]
    [Arguments("d", "new")]
    [Arguments("its own", "its own")]
    public async Task This_projects_description_follows_unless_it_says_something_else(string? said, string becomes)
    {
        var group = State(change: g =>
        {
            var here = g["variableGroupProjectReferences"]![0]!.AsObject();
            here.Remove("description");
            if (said is not null)
            {
                here["description"] = said;
            }
        });
        var sent = new GroupEdits(null, "new", []).On(group, _here);

        await Assert.That((string?)sent["variableGroupProjectReferences"]![0]!["description"]).IsEqualTo(becomes);
        await Assert.That(sent["variableGroupProjectReferences"]![1]!["description"]).IsNull();

        // A group without one too: null and nothing are the same.
        var bare = State(change: g => { g["description"] = null; g["variableGroupProjectReferences"]![0]!.AsObject().Remove("description"); });
        await Assert.That((string?)new GroupEdits(null, "new", []).On(bare, _here)["variableGroupProjectReferences"]![0]!["description"]).IsEqualTo("new");
    }

    [Test]
    public async Task A_new_name_of_a_shared_group_says_who_keeps_the_old_one()
    {
        var row = GroupEditRules.Review(State(), new GroupEdits("orders", null, [])).Single();
        await Assert.That(row.Note!).EndsWith("Only in this project: it stays as it is in Theirs.");
        var alone = State(change: g => g["variableGroupProjectReferences"]!.AsArray().RemoveAt(1));
        await Assert.That(GroupEditRules.Review(alone, new GroupEdits("orders", null, [])).Single().Note!).DoesNotContain("Only in this project");
    }

    [Test]
    [Arguments("", "(empty)", null)]
    [Arguments("a b", "a b", null)]
    [Arguments(" a  ", "·a··", "It has 1 space at the start and 2 spaces at the end.")]
    [Arguments("  ", "··", "It has only 2 spaces.")]
    [Arguments("a\r\nb\n", "a␍↵\nb↵\n", "It has 3 lines.")]
    [Arguments("a\tb", "a⇥b", "It has tabs.")]
    [Arguments("a\u00A0\u200B", "a[U+00A0][U+200B]", "It has characters that cannot be seen.")]
    public async Task What_cannot_be_seen_in_a_value_is_shown_and_said(string value, string shown, string? note)
    {
        await Assert.That(GroupEditRules.Visible(value)).IsEqualTo(shown);
        await Assert.That(GroupEditRules.WhitespaceNote(value)).IsEqualTo(note);
    }
}
