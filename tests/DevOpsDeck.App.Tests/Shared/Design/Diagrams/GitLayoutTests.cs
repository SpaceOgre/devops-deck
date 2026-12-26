using System.Xml.Linq;
using DevOpsDeck.App.Shared.Design.Diagrams;

namespace DevOpsDeck.App.Tests.Shared.Design.Diagrams;

/// <summary>
/// The app's own layout of git graphs (<see cref="GitLayout"/>): measured by <see cref="GitMeasure"/> from what is drawn, with
/// nothing of <see cref="DiagramPlaces"/>, which looks at the same things while the app runs.
/// </summary>
public sealed class GitLayoutTests
{
    private const string Long = "a name that is a good deal longer than anybody would give a commit, and then some more of it";

    [Test]
    [Arguments("the form of a wiki", "commit id: \"a\"\ncommit id: \"b\" tag: \"v1\"\nbranch x\ncheckout x\ncommit id: \"c\"\ncheckout main\nmerge x id: \"m\"\ncheckout x\ncherry-pick id: \"m\" parent: \"b\"")]
    [Arguments("nothing", "")]
    [Arguments("one commit", "commit")]
    [Arguments("branches without commits", "branch a\nbranch b\nbranch c")]
    [Arguments("a branch before the first commit", "branch a\ncommit\ncheckout main\ncommit\nmerge a")]
    [Arguments("three branches from one commit", "commit\nbranch a\ncommit\ncheckout main\nbranch b\ncommit\ncheckout main\nbranch c\ncommit")]
    [Arguments("branches that start again and again from one", "commit\nbranch a\ncheckout main\nbranch b\ncheckout main\nbranch c\ncommit\ncheckout a\ncommit\ncheckout b\ncommit\ncheckout main\ncommit")]
    [Arguments("a fork and a pick of the same commit", "commit id: \"a\"\nbranch b\ncherry-pick id: \"a\"")]
    [Arguments("picks of an old commit", "commit id: \"a\" tag: \"v1\"\nbranch b\ncommit\ncheckout main\ncommit id: \"x\"\ncommit id: \"y\"\ncheckout b\ncherry-pick id: \"a\"\ncherry-pick id: \"x\"\ncherry-pick id: \"a\"")]
    [Arguments("picks up and down past others", "commit id: \"a\"\nbranch b\ncommit id: \"b\"\nbranch c\ncommit id: \"c\"\ncheckout main\ncommit\ncheckout b\ncommit\ncheckout c\ncommit\ncherry-pick id: \"a\"\ncheckout main\ncherry-pick id: \"c\"\ncherry-pick id: \"b\"")]
    [Arguments("a merge of a branch whose commit is an old one of another", "commit\nbranch a\ncommit id: \"x\"\nbranch b\ncheckout a\ncommit id: \"y\"\ncheckout main\ncommit\nmerge b")]
    [Arguments("long words", "commit id: \"" + Long + "\" tag: \"" + Long + "\" tag: \"v1\"\nbranch \"" + Long + "\"\ncommit id: \"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa\"\ncheckout main\ncommit tag: \"" + Long + "2\"")]
    [Arguments("each look", "commit\ncommit type: NORMAL\ncommit type: REVERSE\ncommit type: HIGHLIGHT\nbranch a\ncommit id: \"a\"\ncheckout main\nmerge a type: REVERSE\ncheckout a\ncommit\ncheckout main\nmerge a type: HIGHLIGHT\ncherry-pick id: \"a\"")]
    [Arguments("a branch that starts past the wide name of another", "commit\nbranch b\ncommit id: \"a name of some length\" tag: \"a tag of some length\"\ncheckout main\ncommit\nbranch c\ncommit")]
    [Arguments("nine branches", "commit\nbranch b1\ncommit\nbranch b2\ncommit\nbranch b3\ncommit\nbranch b4\ncommit\nbranch b5\ncommit\nbranch b6\ncommit\nbranch b7\ncommit\nbranch b8\ncommit\ncheckout main\nmerge b8\ncommit")]
    public async Task Each_is_drawn_in_its_place(string what, string statements)
    {
        foreach (var way in (string[])["LR", "TB", "BT"])
        {
            var text = $"gitGraph {way}:\n{statements}";

            await Assert.That((await Diagrams.DrawAsync(text)).WhyNot).IsNull().Because($"{what}, {way}");
            await Assert.That(new GitMeasure(Place(text)).Faults(way)).IsEmpty().Because($"{what}, {way}");
        }
    }

    // The same seeds each time: with a failure, the number gives the text.
    [Test]
    [Arguments(0)]
    [Arguments(100)]
    [Arguments(200)]
    public async Task Any_git_graph_is_drawn_in_its_place(int first)
    {
        var failures = new List<string>();
        for (var seed = first; seed < first + 100; seed++)
        {
            var (text, way, lanes, says) = RandomGitGraphs.Make(seed);
            var source = Diagrams.Read(text);
            var place = source.Draw(Diagrams.Colours, CancellationToken.None)!;
            var drawing = new GitMeasure(place);
            failures.AddRange(drawing.Faults(way).Prepend(DiagramDrawing.Read(source, place, Diagrams.Colours).WhyNot).OfType<string>().Select(f => $"{seed}: {f}"));

            // What is drawn is what was written, by the writer's own list: nothing of the app has read it.
            failures.AddRange(says.SequenceEqual(drawing.Says(), StringComparer.Ordinal) ? [] : [$"{seed}: {string.Join(" / ", says.Except(drawing.Says()).Take(3))} is drawn as {string.Join(" / ", drawing.Says().Except(says).Take(3))}"]);
            failures.AddRange(lanes.SequenceEqual(drawing.Lanes.Select(l => l.Name), StringComparer.Ordinal) ? [] : [$"{seed}: the branches are {string.Join(", ", drawing.Lanes.Select(l => l.Name))}"]);
        }

        await Assert.That(failures).IsEmpty();
    }

    // What this looks for it can find: each fault made on purpose is one, and the app shows the text.
    [Test]
    [Arguments("a commit on another branch", "commit", 1, 0, -60)]
    [Arguments("a commit before the one before it", "commit", 1, -140, 0)]
    [Arguments("a commit beside its line", "commit", 1, 0, 14)]
    [Arguments("a line beside its commit", "gitgraph-link", 0, 0, 14)]
    [Arguments("a name beside its branch", "gitgraph-branch", 1, 0, 14)]
    [Arguments("a name on a commit", "gitgraph-branch", 0, 70, 0)]
    public async Task A_thing_moved_from_its_place_is_noticed(string what, string kind, int number, int right, int down)
    {
        const string Text = "gitGraph\ncommit id: \"One\" tag: \"v1\"\nbranch dev\ncommit id: \"Two\"\ncheckout main\ncommit id: \"Three\"\nmerge dev";
        var source = Diagrams.Read(Text);
        var place = Place(Text);
        var thing = place.Descendants().Where(e => e.Attribute("class")?.Value == kind).ElementAt(number);
        thing.ReplaceWith(new XElement(place.Name.Namespace + "g", new XAttribute("transform", $"translate({right},{down})"), thing));

        await Assert.That(new GitMeasure(place).Faults("LR")).IsNotEmpty().Because(what);
        await Assert.That(DiagramDrawing.Read(source, place, Diagrams.Colours).Picture).IsNull().Because(what);
    }

    // Each on its branch and at the end of its line, but the second and the third in each other's column.
    [Test]
    public async Task Commits_in_another_order_are_noticed()
    {
        var place = Place("gitGraph\ncommit\nbranch b\ncheckout main\ncommit\ncheckout b\ncommit");
        foreach (var number in place.Descendants().Attributes().Where(a => a.Name.LocalName is "data-index" or "data-to" && a.Parent!.Attribute("class")!.Value != "gitgraph-branch" && a.Value is "1" or "2").ToList())
        {
            number.Value = number.Value == "1" ? "2" : "1";
        }

        await Assert.That(DiagramDrawing.Read(Diagrams.Read("gitGraph\ncommit\nbranch b\ncommit\ncheckout main\ncommit"), place, Diagrams.Colours).Picture).IsNull();
    }

    // The colour of the branch a merge comes from, and of the one that starts; the ninth has that of the first.
    [Test]
    public async Task A_line_has_the_colour_of_its_branch()
    {
        var lines = Place("gitGraph\ncommit\nbranch dev\ncommit\ncheckout main\ncommit\nmerge dev").Descendants().Where(e => e.Attribute("class")?.Value == "gitgraph-link").ToDictionary(l => $"{l.Attribute("data-from")!.Value} {l.Attribute("data-to")!.Value}", l => l.Attribute("stroke")!.Value);

        await Assert.That(lines["1 3"]).IsEqualTo(lines["0 1"]);
        await Assert.That(lines["2 3"]).IsEqualTo(lines["0 2"]);
        await Assert.That(lines["1 3"]).IsNotEqualTo(lines["2 3"]);
    }

    [Test]
    public async Task It_goes_where_the_text_says_and_starts_at_the_first_branch()
    {
        foreach (var (way, right, down) in ((string, int, int)[])[("LR", 1, 0), ("TB", 0, 1), ("BT", 0, -1)])
        {
            var text = $"gitGraph {way}:\ncommit\ncommit";
            var (dots, name) = (new GitMeasure(Place(text)).Dots.ToList(), new GitMeasure(Place(text)).Lanes[0].Box.Middle);
            var start = (await Diagrams.DrawAsync(text)).Picture!.Start;

            await Assert.That((Math.Sign(Math.Round(dots[1].X - dots[0].X)), Math.Sign(Math.Round(dots[1].Y - dots[0].Y)))).IsEqualTo((right, down));
            await Assert.That(Math.Abs(start.X - name.X) + Math.Abs(start.Y - name.Y)).IsLessThan(2);
        }
    }

    // The narrower it is, the larger its words are on a page.
    [Test]
    public async Task To_the_right_commits_of_two_branches_stand_closer_than_their_words_are_wide()
    {
        const string Statements = "commit\nbranch b\ncommit id: \"a name of some length\"\ncheckout main\ncommit id: \"another name as long\"";
        var right = new GitMeasure(Place($"gitGraph\n{Statements}")).Dots.ToList();
        var down = new GitMeasure(Place($"gitGraph TB:\n{Statements}")).Dots.ToList();

        await Assert.That(right[2].X - right[1].X).IsLessThan(60);
        await Assert.That(down[2].Y - down[1].Y).IsGreaterThan(36);
    }

    [Test]
    public async Task The_same_text_gives_the_same_drawing()
    {
        var text = RandomGitGraphs.Make(12).Text;

        await Assert.That(Place(text).ToString()).IsEqualTo(Place(text).ToString());
    }

    // The longest text there may be, each line with as much as it can mean: what is drawn grows with the lines, and no faster.
    [Test]
    public async Task The_largest_texts_are_drawn_or_refused()
    {
        var (small, large) = (Text(20), Text(90));

        await Assert.That((await Diagrams.DrawAsync(small)).WhyNot).IsNull();
        await Assert.That((await Diagrams.DrawAsync(large)).WhyNot).IsNull();
        await Assert.That(Place(large).Descendants().Count()).IsLessThan(Place(small).Descendants().Count() * 5);
        await Assert.That((await Diagrams.DrawAsync("gitGraph\n" + string.Concat(Enumerable.Repeat("commit\n", 399)))).WhyNot).IsEqualTo("It is too large to draw.");

        static string Text(int rounds) => "gitGraph TB:\ncommit id: \"a\"\nbranch b\ncommit id: \"b\"\n" + string.Concat(Enumerable.Range(0, rounds).Select(i => i % 2 == 0 ? "checkout main\ncherry-pick id: \"b\" tag: \"\"\nmerge b\n" : "checkout b\ncommit\ncherry-pick id: \"a\" tag: \"\"\n"));
    }

    private static XElement Place(string text) => Diagrams.Read(text).Draw(Diagrams.Colours, CancellationToken.None)!;
}
