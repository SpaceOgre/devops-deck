using DevOpsDeck.App.Shared.Design.Diff;

namespace DevOpsDeck.App.Tests.Shared.Design.Diff;

/// <summary>Two texts written from the same one (<see cref="LineMerge"/>): no line of either is lost without a person saying so.</summary>
public class LineMergeTests
{
    [Test]
    [Arguments("a\nb\nc\nd", "A\nb\nc\nd", "a\nb\nc\nD", "A\nb\nc\nD")]
    [Arguments("a\nb\nc", "a\nb\nc\nmine", "theirs\na\nb\nc", "theirs\na\nb\nc\nmine")]
    [Arguments("a\nb\nc", "a\nb\nc", "a\nc", "a\nc")]
    [Arguments("a\nb\nc", "c", "a\nb\nc", "c")]
    [Arguments("a\nb\nc", "b\nc", "a\nb", "b")]
    public async Task Changes_in_different_places_are_put_together(string before, string mine, string theirs, string both)
    {
        await Assert.That(LineMerge.Of(before, mine, theirs).Clean()).IsEqualTo(both);
        await Assert.That(LineMerge.Of(before, theirs, mine).Clean()).IsEqualTo(both);
    }

    [Test]
    [Arguments("a\nb\nc", "a\nMINE\nc", "a\nTHEIRS\nc")]
    [Arguments("a\nb\nc", "a\nsame\nc", "a\nsame\nc")]
    [Arguments("a\nb\nc\nd", "a\nB\nc\nd", "a\nb\nC\nd")]
    [Arguments("a\nb", "a\nmine\nb", "a\ntheirs\nb")]
    [Arguments("a\nb", "a\nb\nmine", "a\nb\ntheirs")]
    [Arguments("a\nb\nc", "a\nc", "a\nB\nc")]
    [Arguments("", "mine", "theirs")]
    public async Task Changes_that_touch_are_for_a_person_to_choose(string before, string mine, string theirs)
    {
        var merge = LineMerge.Of(before, mine, theirs);

        await Assert.That(merge.IsClean).IsFalse();
        await Assert.That(merge.Clean()).IsNull();
        await Assert.That(merge.Text(_ => MergeChoice.Mine)).IsEqualTo(mine);
        await Assert.That(merge.Text(_ => MergeChoice.Theirs)).IsEqualTo(theirs);
    }

    [Test]
    public async Task Both_holds_every_line_of_both()
    {
        var merge = LineMerge.Of("a\nb\nc", "a\nmine\nc", "a\ntheirs\nc");

        await Assert.That(merge.Text(_ => MergeChoice.Both)).IsEqualTo("a\ntheirs\nmine\nc");
    }

    [Test]
    public async Task Line_endings_alone_are_no_change()
    {
        await Assert.That(LineMerge.Of("a\r\nb\r\n", "a\nb\nmine\n", "a\r\nb\r\n").Clean()).IsEqualTo("a\nb\nmine\n");
    }

    // The oracle knows where each edit was made: every line both kept is there once and in order, every line somebody wrote is
    // there, and a line somebody took away is gone.
    [Test]
    public async Task Random_edits_never_lose_a_line()
    {
        var random = new Random(20261225);
        var (clean, touching) = (0, 0);
        for (var round = 0; round < 3000; round++)
        {
            var before = Enumerable.Range(0, random.Next(0, 14)).Select(i => $"line {i}").ToList();
            var (mine, mineGone) = Edit(before, "mine", random);
            var (theirs, theirsGone) = Edit(before, "theirs", random);
            var merge = LineMerge.Of(string.Join('\n', before), string.Join('\n', mine), string.Join('\n', theirs));

            if (merge.IsClean)
            {
                clean++;
                var lines = merge.Clean()!.Split('\n');
                var kept = before.Where(l => !mineGone.Contains(l) && !theirsGone.Contains(l));
                await Assert.That(lines.Where(l => l.StartsWith("line", StringComparison.Ordinal))).IsEquivalentTo(kept);
                await Assert.That(lines.Where(l => l.StartsWith("mine", StringComparison.Ordinal))).IsEquivalentTo(mine.Where(l => l.StartsWith("mine", StringComparison.Ordinal)));
                await Assert.That(lines.Where(l => l.StartsWith("theirs", StringComparison.Ordinal))).IsEquivalentTo(theirs.Where(l => l.StartsWith("theirs", StringComparison.Ordinal)));
            }
            else
            {
                touching++;
                var both = merge.Text(_ => MergeChoice.Both).Split('\n');
                await Assert.That(mine.Concat(theirs).Where(l => !l.StartsWith("line", StringComparison.Ordinal)).Except(both)).IsEmpty();
            }

            await Assert.That(string.Join('\n', merge.Parts.SelectMany(p => p.IsMine ? p.Mine : p.Base))).IsEqualTo(string.Join('\n', mine));
            await Assert.That(string.Join('\n', merge.Parts.SelectMany(p => p.Base))).IsEqualTo(string.Join('\n', before));
        }

        await Assert.That(clean).IsGreaterThan(300);
        await Assert.That(touching).IsGreaterThan(300);
    }

    private static (List<string> Lines, HashSet<string> Gone) Edit(List<string> before, string name, Random random)
    {
        var (lines, gone) = (new List<string>(), new HashSet<string>());
        var made = 0;
        foreach (var line in before)
        {
            switch (random.Next(9))
            {
                case 0:
                    gone.Add(line);
                    break;
                case 1:
                    gone.Add(line);
                    lines.Add($"{name} {made++}");
                    break;
                case 2:
                    lines.Add($"{name} {made++}");
                    lines.Add(line);
                    break;
                default:
                    lines.Add(line);
                    break;
            }
        }

        if (random.Next(6) == 0)
        {
            lines.Add($"{name} {made}");
        }

        return (lines, gone);
    }
}
