using DevOpsDeck.App.Features.Pipelines.Library;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.AzureDevOps.Dtos;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Features.Pipelines.Library;

/// <summary>What the Library keeps of an answer, what its filter finds, and its words.</summary>
public class LibraryRulesTests
{
    private static readonly Guid _project = new("5a3c1e00-0000-4000-8000-000000000101");
    private static readonly DateTimeOffset _now = new(2026, 12, 14, 9, 30, 0, TimeSpan.Zero);

    private static LibraryGroup Group(params (string Name, LibraryValue Value)[] variables) =>
        new(1, "orders Test", string.Empty, false, false, [], string.Empty, null, [.. variables.Select(v => new LibraryVariable(v.Name, v.Value))]);

    private static VariableGroup Answer(int id, string? name, string type = "Vsts", Dictionary<string, VariableValue?>? variables = null, bool shared = false, params (Guid Id, string Name)[] projects) =>
        new(id, name, null, type, shared, null, null, variables, [.. projects.Select(p => new VariableGroupProjectReference(new VariableGroupProject(p.Id, p.Name), name))]);

    [Test]
    public async Task A_secret_and_a_vaults_variable_never_keep_a_value_also_when_one_came()
    {
        var list = LoadLibrary.Map(
        [
            Answer(1, "plain", variables: new() { ["b"] = new("2", false, false), ["a"] = new("hidden", true, false), ["c"] = new(null, false, false), ["d"] = null, ["e"] = new("", false, false) }),
            Answer(2, "vault", "AzureKeyVault", new() { ["key"] = new("hidden", false, false) }),
        ], _project);

        await Assert.That(list.Groups[0].Variables.Select(v => (v.Name, v.Value))).IsEquivalentTo(
            new (string, LibraryValue)[]
            {
                ("a", new LibraryValue.Secret()), ("b", new LibraryValue.Shown("2")), ("c", new LibraryValue.Missing()),
                ("d", new LibraryValue.Missing()), ("e", new LibraryValue.Shown("")),
            },
            CollectionOrdering.Matching);
        await Assert.That(list.Groups[1].IsKeyVault).IsTrue();
        await Assert.That(list.Groups[1].Variables.Single().Value).IsEqualTo(new LibraryValue.Secret());
    }

    [Test]
    public async Task Groups_are_by_name_once_each_and_one_more_than_the_limit_is_said()
    {
        var other = Guid.NewGuid();
        var list = LoadLibrary.Map([Answer(5, "web"), Answer(4, "Orders", projects: [(_project, "Ours"), (other, "Theirs")]), Answer(4, "Orders"), Answer(3, null, shared: true), Answer(2, "old")], _project, max: 3);

        await Assert.That(list.Groups.Select(g => g.Name)).IsEquivalentTo(["Orders", "Variable group 3", "web"], CollectionOrdering.Matching);
        await Assert.That(list.Truncated).IsTrue();
        await Assert.That((list.Groups[0].IsInOtherProjects, string.Join(',', list.Groups[0].OtherProjects))).IsEqualTo((true, "Theirs"));
        await Assert.That((list.Groups[1].IsInOtherProjects, list.Groups[1].OtherProjects.Count)).IsEqualTo((true, 0));
        await Assert.That(LibraryRules.NoteText(list.Groups[1])).IsEqualTo("Other projects use it too.");
        await Assert.That(list.Groups[2].IsInOtherProjects).IsFalse();
        await Assert.That(LoadLibrary.Map([Answer(1, "a")], _project, max: 1).Truncated).IsFalse();
    }

    [Test]
    [Arguments("", true)]
    [Arguments("ORDERS", true)]
    [Arguments("log.level", true)]
    [Arguments("debug", true)]
    [Arguments("orders debug", true)]
    [Arguments("orders warning", false)]
    [Arguments("password", true)]
    [Arguments("not shown", false)]
    [Arguments("secret", false)]
    public async Task The_filter_finds_group_name_and_value_and_a_secret_by_its_name_only(string filter, bool found)
    {
        var group = Group(("Log.Level", new LibraryValue.Shown("Debug")), ("Password", new LibraryValue.Secret()));

        await Assert.That(LibraryRules.Matches(group, LibraryRules.Words(filter))).IsEqualTo(found);
    }

    [Test]
    public async Task Marks_are_in_order_and_joined_where_words_overlap()
    {
        await Assert.That(LibraryRules.Marks("orders-test orders", ["ders-t", "orders"])).IsEquivalentTo([new CharRange(0, 8), new CharRange(12, 6)], CollectionOrdering.Matching);
        await Assert.That(LibraryRules.Marks("orders", [])).IsEmpty();
    }

    [Test]
    public async Task The_lines_leave_out_what_is_not_known_and_say_so()
    {
        var group = Group(("A", new LibraryValue.Shown("1=2")), ("B", new LibraryValue.Secret()), ("C", new LibraryValue.Shown("")), ("D", new LibraryValue.Missing()));

        await Assert.That(LibraryRules.Lines(group)).IsEqualTo($"A=1=2{Environment.NewLine}C=");
        await Assert.That(LibraryRules.LinesCopied(group)).IsEqualTo("Copied 2 variables as name=value, without 2 whose value Azure DevOps does not show");
        await Assert.That(LibraryRules.LinesCopied(Group(("A", new LibraryValue.Shown("1"))))).IsEqualTo("Copied 1 variable as name=value");
    }

    [Test]
    public async Task What_is_not_known_of_a_group_is_left_out()
    {
        var group = Group(("A", new LibraryValue.Secret()));

        await Assert.That(LibraryRules.RowText(group, _now)).IsEqualTo("1");
        await Assert.That(LibraryRules.ChangedText(group, _now)).IsNull();
        await Assert.That(LibraryRules.NoteText(group)).IsNull();
        await Assert.That(LibraryRules.ToolTip(group, _now)).IsEqualTo("orders Test\n1 variable");
        await Assert.That(LibraryRules.ChangedText(group with { ChangedBy = "Alex Example" }, _now)).IsEqualTo("Changed by Alex Example");
        await Assert.That(LibraryRules.ChangedText(group with { ChangedAt = _now.AddYears(-1) }, _now)).Contains("2025");
        await Assert.That(LibraryRules.RowText(group with { IsKeyVault = true, IsInOtherProjects = true, ChangedAt = _now }, _now)).IsEqualTo("Key Vault · other projects too · 1");
    }

    [Test]
    public async Task Nothing_of_a_group_is_printed()
    {
        var group = Group(("Log.Level", new LibraryValue.Shown("Debug")));
        object[] all = [group, group.Variables[0], group.Variables[0].Value, new LibraryGroupList([group]), new LibraryVariableRow(group.Variables[0], ["debug"]), new MarkedTextContent("Debug", [])];

        foreach (var printed in all.Select(o => o.ToString()!))
        {
            await Assert.That(printed).DoesNotContain("Log.Level");
            await Assert.That(printed).DoesNotContain("Debug");
            await Assert.That(printed).DoesNotContain("orders");
        }
    }
}
