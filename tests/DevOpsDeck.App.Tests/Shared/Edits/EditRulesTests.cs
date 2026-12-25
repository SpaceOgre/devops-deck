using System.Net;
using DevOpsDeck.App.Shared.Design.Diff;
using DevOpsDeck.App.Shared.Edits;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Tests.Shared.Edits;

/// <summary>What a read right before the send says about an edit, and the line endings nobody touched.</summary>
public class EditRulesTests
{
    [Test]
    [Arguments("old", "old", "mine", "go")]
    [Arguments("mine", "old", "mine", "there")]
    [Arguments("a\r\nb", "old", "a\nb", "there")]
    [Arguments("other", "old", "mine", "behind")]
    [Arguments("old ", "old", "mine", "behind")]
    [Arguments("a\r\nb", "a\nb", "mine", "go")]
    [Arguments("mine", "old", "mine \n", "there")]
    [Arguments("mine\n", "old", "mine", "there")]
    [Arguments(" mine", "old", "mine", "behind")]
    [Arguments("old ", "old", "old", "behind")]
    public async Task A_text_is_sent_only_over_exactly_what_the_edit_began_with(string now, string began, string mine, string expected)
    {
        await Assert.That(Name(EditRules.Compare(new TextFound(now), began, mine))).IsEqualTo(expected);
    }

    [Test]
    public async Task What_could_not_be_read_is_never_sent_over()
    {
        await Assert.That(Name(EditRules.Compare(new TextGone("The comment"), "old", "mine"))).IsEqualTo("gone");
        await Assert.That(Name(EditRules.Compare(new TextLocked("No."), "old", "mine"))).IsEqualTo("locked");
        await Assert.That(Name(EditRules.Compare(new TextNotRead("No."), "old", "mine"))).IsEqualTo("unread");
    }

    [Test]
    public async Task A_missing_text_is_gone_and_every_other_failure_is_not_known()
    {
        async Task<string> Of(AdoApiException ex) => Name(EditRules.Compare(await EditRules.ReadAsync("The comment", () => throw ex), "old", "mine"));

        await Assert.That(await Of(new AdoApiException(AdoErrorKind.NotFound, "No.", HttpStatusCode.NotFound))).IsEqualTo("gone");
        await Assert.That(await Of(new AdoApiException(AdoErrorKind.Forbidden, "No.", HttpStatusCode.Forbidden))).IsEqualTo("unread");
        await Assert.That(await Of(new AdoApiException(AdoErrorKind.Network, "No."))).IsEqualTo("unread");
    }

    [Test]
    [Arguments("a\r\nb\r\nc", "a\nB\nc", "a\r\nB\r\nc")]
    [Arguments("a\nb", "a\nb\nc", "a\nb\nc")]
    [Arguments("a\r\nb\nc", "a\nb\nc!", "a\r\nb\nc!")]
    [Arguments("", "new\ntext", "new\ntext")]
    [Arguments("a\rb\n\nc", "a\n\nc", "a\n\nc")]
    public async Task Lines_nobody_touched_end_as_they_did(string before, string typed, string sent)
    {
        await Assert.That(TextChanges.WithEndingsOf(typed, before)).IsEqualTo(sent);
    }

    private static string Name(EditCheck check) => check switch
    {
        EditCanGo => "go",
        EditIsThere => "there",
        EditIsBehind => "behind",
        TextGone => "gone",
        TextLocked => "locked",
        TextNotRead => "unread",
    };
}
