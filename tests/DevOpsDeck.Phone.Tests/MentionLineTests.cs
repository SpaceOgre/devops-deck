using DevOpsDeck.App.Shared.Design.Markdown;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace DevOpsDeck.Phone.Tests;

/// <summary>What is written right after a link in a text is drawn with it once, and what gives way in a short line.</summary>
public sealed class MentionLineTests
{
    [Test]
    [Arguments("Numbers go on #4199.", ".", "Numbers go on ")]
    [Arguments("After #4199, the rest", ",", "After | the rest")]
    [Arguments("(see #4199). The rest", ").", "(see | The rest")]
    [Arguments("Is it #4199?!", "?!", "Is it ")]
    [Arguments("**#4199**, the rest", ",", " the rest")]
    [Arguments("**#4199.** The rest", ".", " The rest")]
    // As texts written as HTML arrive: every mark escaped, and so a piece of its own.
    [Arguments(@"Moved to #4199\)\. The rest", ").", "Moved to | The rest")]
    [Arguments("Moved to #4199 and more", "", "Moved to | and more")]
    [Arguments("Moved to #4199 (and more)", "", "Moved to | (and more)")]
    [Arguments("<span style=\"color:red\">#4199</span>, the rest", ",", " the rest")]
    public async Task The_marks_after_a_link_are_drawn_with_it_and_not_again(string text, string after, string others)
    {
        var (mentions, words) = Read(text, _ => true);
        await Assert.That(MentionLine.After(mentions.Single())).IsEqualTo(after);
        await Assert.That(string.Join('|', words.Where(w => w.Length > 0))).IsEqualTo(others);
    }

    [Test]
    public async Task Each_link_of_several_has_its_own_marks()
    {
        var (mentions, words) = Read("From #4101, #4133 and !4817.", _ => true);
        await Assert.That(mentions.Select(MentionLine.After)).IsEquivalentTo([",", "", "."]);
        await Assert.That(words).IsEquivalentTo(["From ", " ", " and ", ""]);
    }

    /// <summary>One that is not known stays as it was written, with everything after it.</summary>
    [Test]
    public async Task Without_a_link_the_words_stay_whole()
    {
        var (_, words) = Read("From #4101, and #4133.", m => m.Id == 4133);
        await Assert.That(words).IsEquivalentTo(["From ", ", and ", ""]);
    }

    [Test]
    [Arguments(300, 120, 60, 120, 60)]
    [Arguments(150, 120, 60, 90, 60)]
    [Arguments(108, 120, 60, 48, 60)]
    // Not even the least of the title fits beside the state: the state is cut too.
    [Arguments(80, 120, 60, 48, 32)]
    [Arguments(30, 120, 60, 30, 0)]
    [Arguments(-5, 120, 60, 0, 0)]
    // A short title needs no more than itself.
    [Arguments(80, 20, 60, 20, 60)]
    [Arguments(200, 120, 0, 120, 0)]
    public async Task The_title_gives_way_first(double room, double title, double state, double shownTitle, double shownState) =>
        await Assert.That(MentionLine.Share(room, title, state, 48)).IsEqualTo((shownTitle, shownState));

    // The words between the links, each without what is drawn with the link before it.
    private static (IReadOnlyList<MentionInline> Mentions, IReadOnlyList<string> Words) Read(string text, Func<MentionInline, bool> isLink)
    {
        var document = Markdig.Markdown.Parse(MarkdownText.Prepare(text), MarkdownText.Pipeline);
        return ([.. document.Descendants<MentionInline>()],
            [.. document.Descendants<LiteralInline>().Select(l => l.Content.ToString()[MentionLine.DrawnBefore(l, isLink)..])]);
    }
}
