using DevOpsDeck.App.Shared.Design.Diagrams;

namespace DevOpsDeck.App.Tests.Shared.Design.Diagrams;

/// <summary>
/// That a git graph is read as Mermaid reads it. As the app draws what it reads, a mistake in reading shows in no comparison: so
/// each form is here with what it means by hand, from the grammar and the rules of Mermaid 11.4.0 (<c>gitGraph.langium</c>,
/// <c>gitGraphAst.ts</c>). A commit is written "branch|look|name|tags|lines", see <see cref="GitMeasure.Says"/>.
/// </summary>
public sealed class GitReadingTests
{
    private const string Unknown = "something the app does not draw";

    [Test]
    [Arguments("commit", "main|normal|||")]
    [Arguments("commit id: \"a b\"", "main|normal|ab||")]
    [Arguments("commit id:\"a\"", "main|normal|a||")]
    [Arguments("commit id: 'a \"b\"'", "main|normal|a\"b\"||")]
    [Arguments("commit id: \"it's\"", "main|normal|it's||")]
    [Arguments("commit id: \"\"", "main|normal|||")]
    [Arguments("commit tag: \"v1\"", "main|normal||v1|")]
    [Arguments("commit tag: \"v1\" tag: \"v2\" id: \"a\" tag: \"v3\"", "main|normal|a|v1,v2,v3|")]
    [Arguments("commit tag: \"\"", "main|normal|||")]
    [Arguments("commit type: NORMAL", "main|normal|||")]
    [Arguments("commit type: REVERSE", "main|reverse|||")]
    [Arguments("commit type:HIGHLIGHT id: \"a\"", "main|highlight|a||")]
    [Arguments("commit \"words\"", "main|normal|words||")]
    [Arguments("commit msg: \"words\" tag: \"v1\"", "main|normal|words|v1|")]
    [Arguments("commit id: \"a\"tag:\"b\"", "main|normal|a|b|")]
    [Arguments("commit%% a remark", "main|normal|||")]
    [Arguments("commit id: \"100%% a\" %% \"a remark\"", "main|normal|100%%a||")]
    [Arguments("%% a remark\n\n   commit   ", "main|normal|||")]
    [Arguments("commit id: \"a #35; b\"", "main|normal|a#b||")]
    [Arguments("commit\ncommit\ncommit", "main|normal|||", "main|normal|||0lane", "main|normal|||1lane")]
    [Arguments("commit\nbranch dev\ncommit", "main|normal|||", "dev|normal|||0fork")]
    [Arguments("branch dev\ncommit\ncommit", "dev|normal|||", "dev|normal|||0lane")]
    [Arguments("commit\nbranch \"two words\"\ncommit\ncheckout main\ncommit\nswitch 'two words'\ncommit", "main|normal|||", "twowords|normal|||0fork", "main|normal|||0lane", "twowords|normal|||1lane")]
    [Arguments("commit\nbranch dev\nbranch other\ncommit\ncheckout dev\ncommit", "main|normal|||", "other|normal|||0fork", "dev|normal|||0fork")]
    [Arguments("commit\nbranch commits\ncommit", "main|normal|||", "commits|normal|||0fork")]
    [Arguments("commit\nbranch release/1.0-rc\ncommit", "main|normal|||", "release/1.0-rc|normal|||0fork")]
    [Arguments("commit\nbranch \"commit\"\ncommit", "main|normal|||", "commit|normal|||0fork")]
    [Arguments("commit\nbranch dev\ncommit\ncheckout main\nmerge dev", "main|normal|||", "dev|normal|||0fork", "main|merge|||0lane,1merge")]
    [Arguments("commit\nbranch dev\ncommit\ncheckout main\nmerge dev id: \"m\" tag: \"t\" type: REVERSE", "main|normal|||", "dev|normal|||0fork", "main|reverse|m|t|0lane,1merge")]
    [Arguments("commit\nbranch dev\ncommit\ncheckout main\nmerge dev type: NORMAL", "main|normal|||", "dev|normal|||0fork", "main|normal|||0lane,1merge")]
    [Arguments("commit\nbranch dev\ncommit\ncheckout main\nbranch other\nmerge dev", "main|normal|||", "dev|normal|||0fork", "other|merge|||0fork,1merge")]
    [Arguments("commit\nbranch dev\ncommit id: \"x\"\ncheckout main\ncherry-pick id: \"x\"", "main|normal|||", "dev|normal|x||0fork", "main|cherry-pick||cherry-pick:x|0lane,1cherry-pick")]
    [Arguments("commit\nbranch dev\ncommit id: \"x\"\ncheckout main\ncherry-pick id: \"x\" tag: \"y\" tag: \"z\"", "main|normal|||", "dev|normal|x||0fork", "main|cherry-pick||y,z|0lane,1cherry-pick")]
    [Arguments("commit\nbranch dev\ncommit id: \"x\"\ncheckout main\ncherry-pick tag: \"\" id: \"x\"", "main|normal|||", "dev|normal|x||0fork", "main|cherry-pick|||0lane,1cherry-pick")]
    [Arguments("commit id: \"a\"\nbranch dev\ncommit id: \"x\"\ncheckout main\nmerge dev id: \"m\"\ncheckout dev\ncherry-pick id: \"m\" parent: \"a\"", "main|normal|a||", "dev|normal|x||0fork", "main|merge|m||0lane,1merge", "dev|cherry-pick||cherry-pick:m|parent:a|1lane,2cherry-pick")]
    [Arguments("commit id: \"a\"\nbranch dev\ncommit id: \"x\"\ncheckout main\ncherry-pick id: \"x\" parent: \"a\"", "main|normal|a||", "dev|normal|x||0fork", "main|cherry-pick||cherry-pick:x|0lane,1cherry-pick")]
    [Arguments("commit id: \"a\"\nbranch dev\ncherry-pick id: \"a\"", "main|normal|a||", "dev|cherry-pick||cherry-pick:a|0cherry-pick,0fork")]
    public async Task A_text_means_what_Mermaid_says(string statements, params string[] commits)
    {
        await Assert.That((await Diagrams.DrawAsync($"gitGraph\n{statements}")).WhyNot).IsNull();
        await Assert.That(string.Join(" / ", Measure($"gitGraph\n{statements}").Says())).IsEqualTo(string.Join(" / ", commits));
    }

    // What Mermaid refuses, and what it reads or draws in a way that is not certain.
    [Test]
    [Arguments("commit id : \"a\"", Unknown)]
    [Arguments("commit id: a", Unknown)]
    [Arguments("commit id: \"a", Unknown)]
    [Arguments("commit id: \"a\" id: \"b\"", Unknown)]
    [Arguments("commit id: \"a\\b\"", Unknown)]
    [Arguments("commit id: \"<b>a</b>\"", Unknown)]
    [Arguments("commit type: normal", Unknown)]
    [Arguments("commit type: MERGE", Unknown)]
    [Arguments("commit words", Unknown)]
    [Arguments("Commit", Unknown)]
    [Arguments("commit; commit", Unknown)]
    [Arguments("commit parent: \"a\"", Unknown)]
    [Arguments("branch", Unknown)]
    [Arguments("branch two words", Unknown)]
    [Arguments("branch commit", Unknown)]
    [Arguments("branch 12", Unknown)]
    [Arguments("branch søk", Unknown)]
    [Arguments("branch title-page", Unknown)]
    [Arguments("branch a order: x", Unknown)]
    [Arguments("branch a order: -1", Unknown)]
    [Arguments("merge main msg: \"a\"", Unknown)]
    [Arguments("cherry-pick \"a\"", Unknown)]
    [Arguments("push", Unknown)]
    [Arguments("title: a", Unknown)]
    [Arguments("branch main", "a branch that is there already")]
    [Arguments("checkout dev", "a branch that is not there")]
    [Arguments("merge dev", "a branch that is not there")]
    [Arguments("commit\nmerge main", "a merge of a branch into itself")]
    [Arguments("commit\nbranch a\nmerge main", "a merge of a branch into itself")]
    [Arguments("branch a\ncommit\nmerge main", "a merge of or into a branch without commits")]
    [Arguments("branch a\ncommit\ncheckout main\nmerge a", "a merge of or into a branch without commits")]
    [Arguments("commit\nbranch a\ncheckout main\nmerge a", "a merge that brings nothing new")]
    [Arguments("commit\nbranch a\ncheckout main\ncommit\nmerge a", "a merge that brings nothing new")]
    [Arguments("commit id: \"a\"\ncommit id: \"a\"", "the name of another commit")]
    [Arguments("commit id: \"a\"\nbranch b\ncommit\ncheckout main\nmerge b id: \"a\"", "the name of another commit")]
    [Arguments("cherry-pick id: \"a\"", "a cherry-pick of a commit that is not there")]
    [Arguments("commit\ncherry-pick tag: \"a\"", "a cherry-pick of a commit that is not there")]
    [Arguments("commit \"a\"\nbranch b\ncommit\ncherry-pick id: \"a\"", "a cherry-pick of a commit that is not there")]
    [Arguments("commit id: \"a\"\ncherry-pick id: \"a\"", "a cherry-pick of a commit of the same branch")]
    [Arguments("branch b\ncommit id: \"a\"\ncheckout main\ncherry-pick id: \"a\"", "a cherry-pick into a branch without commits")]
    [Arguments("commit\nbranch b\ncommit\ncheckout main\nmerge b id: \"m\"\ncheckout b\ncherry-pick id: \"m\"", "a cherry-pick of a merge without its parent")]
    [Arguments("commit\nbranch b\ncommit\ncheckout main\nmerge b id: \"m\" type: HIGHLIGHT\ncheckout b\ncherry-pick id: \"m\"", "a cherry-pick of a merge without its parent")]
    [Arguments("commit id: \"a\"\ncommit id: \"b\"\nbranch c\ncommit\ncherry-pick id: \"b\" parent: \"b\"", "a parent that is not one of the commit's")]
    public async Task What_cannot_be_read_is_text_with_its_line_and_the_reason(string statements, string reason) =>
        await Assert.That((await Diagrams.DrawAsync($"gitGraph\n{statements}")).WhyNot).IsEqualTo($"Line {statements.Count(c => c == '\n') + 2} has {reason}.");

    [Test]
    [Arguments("gitGraph:", "LR")]
    [Arguments("gitGraph :", "LR")]
    [Arguments("gitGraph LR:", "LR")]
    [Arguments("gitGraph TB :", "TB")]
    [Arguments("gitGraph BT: %% a remark", "BT")]
    [Arguments("gitGraph TB", null)]
    [Arguments("gitGraph RL:", null)]
    [Arguments("gitGraph: commit", null)]
    public async Task The_first_line_says_where_it_goes(string header, string? way)
    {
        var drawn = await Diagrams.DrawAsync($"{header}\ncommit\ncommit");

        await Assert.That(drawn.WhyNot).IsEqualTo(way is null ? "Its first line has something the app does not draw." : null);
        await Assert.That(DiagramSource.KindOf(header)).IsEqualTo("Git graph");
        if (way is not null)
        {
            await Assert.That(Measure($"{header}\ncommit\ncommit").Faults(way)).IsEmpty();
        }
    }

    // One without an order has 0, as the first branch, and those of the same order stand as they are made.
    [Test]
    [Arguments("branch a\nbranch b", "main,a,b")]
    [Arguments("branch a order: 2\nbranch b order: 1\nbranch c", "main,c,b,a")]
    [Arguments("branch a order:1\nbranch b order: 1", "main,a,b")]
    [Arguments("branch a order: 10\nbranch b order: 9", "main,b,a")]
    public async Task The_branches_stand_in_the_order_of_the_text(string statements, string lanes) =>
        await Assert.That(string.Join(',', Measure($"gitGraph\n{statements}").Lanes.Select(l => l.Name))).IsEqualTo(lanes);

    [Test]
    [Arguments("{'mainBranchName': 'trunk'}", "trunk,b", "trunk|normal|a||", null)]
    [Arguments("{\"mainBranchName\": \"the trunk\", \"mainBranchOrder\": 2}", "b,thetrunk", "thetrunk|normal|a||", null)]
    [Arguments("{'showBranches': false}", "", "main|normal|a||", null)]
    [Arguments("{'showCommitLabel': false}", "main,b", "main|normal|||", null)]
    [Arguments("{'rotateCommitLabel': false, 'parallelCommits': false, 'diagramPadding': 8}", "main,b", "main|normal|a||", null)]
    [Arguments("{'rotateCommitLabel': true}", "main,b", "main|normal|a||", "The names of commits are not turned.")]
    [Arguments("{'parallelCommits': true}", "main,b", "main|normal|a||", "Commits stand in the order of the text, not beside each other.")]
    public async Task Settings_that_say_what_is_drawn_are_followed_or_mentioned(string settings, string lanes, string commit, string? lacks)
    {
        var text = $"%%{{init: {{'gitGraph': {settings}}}}}%%\ngitGraph\ncommit id: \"a\"\nbranch b";
        var drawing = Measure(text);

        await Assert.That((await Diagrams.DrawAsync(text)).Picture?.Lacks).IsEqualTo(lacks);
        await Assert.That((await Diagrams.DrawAsync(text)).WhyNot).IsNull();
        await Assert.That(string.Join(',', drawing.Lanes.Select(l => l.Name))).IsEqualTo(lanes);
        await Assert.That(drawing.Says()).IsEquivalentTo([commit]);
        await Assert.That(drawing.Faults("LR")).IsEmpty();
    }

    [Test]
    [Arguments("%%{init: {'gitGraph': {'mainBranchName': 3}}}%%\ngitGraph\ncommit", 1)]
    [Arguments("%%{init: {'gitGraph': {'mainBranchName': 'a}}}%%\ngitGraph\ncommit", 1)]
    [Arguments("%%{init: {'gitGraph': {'mainBranchNames': 'a'}}}%%\ngitGraph\ncommit", 1)]
    [Arguments("gitGraph\ncommit\n%%{init: {'gitGraph': {'mainBranchName': 'a'}}}%%", 3)]
    [Arguments("%%{init: {'gitGraph': {'showBranches': false}}}%%\nflowchart TD\nA --> B", 1)]
    [Arguments("---\nconfig:\n  gitGraph:\n    showBranches: false\n---\ngitGraph\ncommit", 3)]
    public async Task Settings_that_cannot_be_followed_are_the_reason_for_the_text(string text, int line) =>
        await Assert.That((await Diagrams.DrawAsync(text)).WhyNot).IsEqualTo($"Line {line} has a setting the app does not have.");

    [Test]
    [Arguments("commit id: \"a\" msg: \"words\"", "The message of a commit that has a name is left out.")]
    [Arguments("commit msg: \"words\"", null)]
    [Arguments("commit id: \"1\"\ncommit", null)]
    public async Task A_message_that_has_no_place_is_mentioned(string statements, string? sentence) =>
        await Assert.That((await Diagrams.DrawAsync($"gitGraph\n{statements}")).Picture!.Lacks).IsEqualTo(sentence);

    private static GitMeasure Measure(string text) => new(Diagrams.Read(text).Draw(Diagrams.Colours, CancellationToken.None)!);
}
