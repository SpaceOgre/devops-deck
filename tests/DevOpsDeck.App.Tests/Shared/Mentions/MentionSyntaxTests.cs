using DevOpsDeck.App.Shared.Mentions;

namespace DevOpsDeck.App.Tests.Shared.Mentions;

/// <summary>Where typing <c>@</c> opens the list, and where it does not. <c>|</c> marks the caret.</summary>
public class MentionSyntaxTests
{
    private static MentionTrigger? Find(string marked)
    {
        var caret = marked.IndexOf('|', StringComparison.Ordinal);
        return MentionSyntax.Find(marked.Remove(caret, 1), caret);
    }

    [Test]
    [Arguments("@|", 0, "")]
    [Arguments("@ro|", 0, "ro")]
    [Arguments("Ping @Robin Sa|", 5, "Robin Sa")]
    [Arguments("line\n@ro|", 5, "ro")]
    [Arguments("line\r\n@ro|", 6, "ro")]
    [Arguments("(@ro|)", 1, "ro")]
    [Arguments("[@ro|", 1, "ro")]
    [Arguments("{@ro|", 1, "ro")]
    [Arguments("<@ro|", 1, "ro")]
    [Arguments("`code` @ro|", 7, "ro")]
    [Arguments("```\ncode\n```\n@ro|", 13, "ro")]
    [Arguments("- item\n    @ro|", 11, "ro")]
    public async Task The_list_opens(string marked, int at, string query)
    {
        await Assert.That(Find(marked)).IsEqualTo(new MentionTrigger(at, query));
    }

    [Test]
    [Arguments("|")]
    [Arguments("plain|")]
    [Arguments("name@ex|")]
    [Arguments("robin.sample@example|")]
    [Arguments("a1@|")]
    [Arguments("\"@ro|")]
    [Arguments("@@|")]
    [Arguments("@ |")]
    [Arguments("@ro\nnext|")]
    [Arguments("`@ro|`")]
    [Arguments("`@ro|")]
    [Arguments("`` a ` @ro| ``")]
    [Arguments("```\n@ro|\n```")]
    [Arguments("```\n@ro|")]
    [Arguments("~~~\n@ro|")]
    [Arguments("text\n\n    @ro|")]
    [Arguments("|@ro")]
    public async Task The_list_does_not_open(string marked)
    {
        await Assert.That(Find(marked)).IsNull();
    }

    [Test]
    public async Task Too_long_a_run_after_an_at_is_not_a_name()
    {
        await Assert.That(Find("@" + new string('a', MentionSyntax.MaxQuery) + "|")).IsNotNull();
        await Assert.That(Find("@" + new string('a', MentionSyntax.MaxQuery + 1) + "|")).IsNull();
    }
}
