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
        return ((GroupRead.Editable)GroupState.Read(json, 7, areSecretsKept: true)).Group;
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
        await Assert.That(GroupEditRules.Review(State(), edits)[0]).IsEqualTo(new GroupDifference("Changed", "Password", "a secret", GroupEditRules.HiddenNew));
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

        await Assert.That(((GroupRead.BrowserOnly)GroupState.Read(raw, 7, areSecretsKept: true)).Why).Contains(why);
    }

    [Test]
    public async Task A_group_with_a_secret_is_edited_only_with_the_switch()
    {
        await Assert.That(((GroupRead.BrowserOnly)GroupState.Read((JsonObject)JsonNode.Parse(Raw)!, 7, areSecretsKept: false)).Why).StartsWith("It has secrets.");
        await Assert.That(GroupState.Read(null, 7, areSecretsKept: false)).IsTypeOf<GroupRead.Gone>();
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
        await Assert.That(GroupEditRules.Between(State(), now).Select(d => d.InWords)).IsEquivalentTo(["Changed: a: ·1␍↵\n → theirs", "New: theirs: t"], CollectionOrdering.Matching);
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
        await Assert.That(back).IsEqualTo(new VariableEdit.Add("Pass", string.Empty, true, IsValueGone: true));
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
