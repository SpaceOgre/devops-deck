using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.CodeHealth;

/// <summary>
/// Rule 11 of <c>docs/agents/code-health.md</c>: a switch over an enum of ours names every member, so that the compiler
/// asks about a new one. All of <c>src/</c> is read, the phone app too.
/// </summary>
public sealed class SwitchTests
{
    // Enums that hold what Azure DevOps sends are left out: a value the app does not know belongs in the arm for the rest.
    private const string ServerValues = "src/DevOpsDeck.AzureDevOps/Dtos/";

    // The switches that had an arm for the rest when the rule was written, per file. The list only shrinks. Outside
    // MainActivity.cs, each one left says beside it why it keeps that arm.
    private static readonly Dictionary<string, int> _withRest = new(StringComparer.Ordinal)
    {
        ["src/DevOpsDeck.Android/MainActivity.cs"] = 2,
        ["src/DevOpsDeck.App/Features/PullRequests/DraftRow.cs"] = 2,
        ["src/DevOpsDeck.App/Features/PullRequests/DraftRules.cs"] = 1,
        ["src/DevOpsDeck.App/Features/PullRequests/PullRequestFilterRules.cs"] = 2,
        ["src/DevOpsDeck.App/Features/WorkItems/MarkdownBlocks.cs"] = 2,
        ["src/DevOpsDeck.App/Shared/Drafts/ConnectionDrafts.cs"] = 1,
        ["src/DevOpsDeck.App/Shell/PaletteItems.cs"] = 1,
        ["src/DevOpsDeck.App/Shell/PaletteSearch.cs"] = 1,
        ["src/DevOpsDeck.Core/Shared/Design/Diff/DiffText.cs"] = 1,
        ["src/DevOpsDeck.Core/Shared/People/TeamMembers.cs"] = 1,
        ["src/DevOpsDeck.Phone/Code/CodePlace.cs"] = 1,
        ["src/DevOpsDeck.Phone/Connection/TokenReport.cs"] = 1,
        ["src/DevOpsDeck.Phone/Links/LinkScreens.cs"] = 1,
        ["src/DevOpsDeck.Phone/Navigation.cs"] = 1,
        ["src/DevOpsDeck.Phone/Pipelines/ApprovalPage.cs"] = 1,
        ["src/DevOpsDeck.Phone/Writing/SendStep.cs"] = 1,
    };

    [Test]
    public async Task A_switch_over_an_enum_of_ours_names_every_member()
    {
        var sources = AppSources.Files("src", ".cs").ToList();
        var enums = sources.Where(f => !f.Path.StartsWith(ServerValues, StringComparison.Ordinal))
            .SelectMany(f => SourceSwitches.Enums(f.Text))
            .GroupBy(e => e.Name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.SelectMany(e => e.Members).ToHashSet(StringComparer.Ordinal), StringComparer.Ordinal);
        var found = sources.Select(f => (f.Path, Count: SourceSwitches.CountWithRest(f.Text, enums)))
            .Where(f => f.Count > 0)
            .ToDictionary(f => f.Path, f => f.Count, StringComparer.Ordinal);

        var wrong = found.Where(f => f.Value > _withRest.GetValueOrDefault(f.Key))
            .Select(f => $"[\"{f.Key}\"] = {f.Value}, // a switch has an arm for the rest: name every member")
            .Concat(_withRest.Where(k => found.GetValueOrDefault(k.Key) < k.Value)
                .Select(k => $"[\"{k.Key}\"] = {found.GetValueOrDefault(k.Key)}, // shrunk: lower it, or take it off the list"));
        await Assert.That(string.Join('\n', wrong.Order(StringComparer.Ordinal))).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task The_switches_with_an_arm_for_the_rest_are_found()
    {
        const string Source = """"
            enum Kind { One, [Some] Two = 4, Three }
            var a = kind switch { Kind.One => 1, _ => 0 };
            var b = kind switch { Kind.One => 1, Kind.Two => 2, Kind.Three => 3 };
            var c = (kind, flag) switch { (Kind.One, true) => 1, (_, _) => 0 };
            var d = kind switch { Kind.One => 1, var other => 0 };
            var e = kind switch { Kind.One when flag => 1, _ when flag => 2, Kind.One => 3, Kind.Two => 4, Kind.Three => 5 };
            var f = number switch { 1 => Kind.One, _ => Kind.Two };
            var g = $"{kind switch { Kind.One => "x", _ => "y" }} {{not code}}";
            // kind switch { Kind.One => 1, _ => 0 };
            var h = "kind switch { Kind.One => 1, _ => 0 }";
            switch (kind) { case Kind.One: break; default: break; }
            switch (kind) { case Kind.One: break; default: throw new Exception(); }
            switch (kind) { case Kind.One: break; }
            """";
        var enums = SourceSwitches.Enums(Source).ToDictionary(e => e.Name, e => e.Members.ToHashSet());

        await Assert.That(enums["Kind"]).IsEquivalentTo(["One", "Two", "Three"]);

        // a, c, d, g and the first statement.
        await Assert.That(SourceSwitches.CountWithRest(Source, enums)).IsEqualTo(5);
    }
}
