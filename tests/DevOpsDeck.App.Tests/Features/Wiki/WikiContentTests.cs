using DevOpsDeck.App.Features.Wiki;

namespace DevOpsDeck.App.Tests.Features.Wiki;

/// <summary>What was not changed is sent as it was (<see cref="WikiContent"/>), and what a page may be called (<see cref="WikiPageNames"/>).</summary>
public class WikiContentTests
{
    private static readonly WikiSource _wiki = new(Guid.NewGuid(), "Fabrikam wiki", IsCode: false, Guid.NewGuid(), "/", ["wikiMain"]);

    [Test]
    [Arguments("a\r\nb\r\n")]
    [Arguments("a\nb")]
    [Arguments("a\r\nb\nc\r\n")]
    [Arguments("\uFEFFa\r\nb\r\n")]
    [Arguments("\uFEFF")]
    [Arguments("")]
    [Arguments("a\rb\r\n\r\n")]
    public async Task A_text_not_changed_goes_back_as_it_came(string content) =>
        await Assert.That(WikiContent.ToSend(WikiContent.ToType(content), content)).IsEqualTo(content);

    [Test]
    [Arguments("a\r\nb\nc\r\n", "a\nb\nnew\nc\n", "a\r\nb\nnew\r\nc\r\n")]
    [Arguments("\uFEFFa\r\nb", "a\nb!", "\uFEFFa\r\nb!")]
    [Arguments("a\r\nb\r\n", "a\nb", "a\r\nb")]
    [Arguments("a\nb", "a\nb\n", "a\nb\n")]
    public async Task Only_what_was_typed_is_another(string before, string typed, string sent) =>
        await Assert.That(WikiContent.ToSend(typed, before)).IsEqualTo(sent);

    [Test]
    public async Task Line_endings_and_a_byte_order_mark_are_no_difference()
    {
        await Assert.That(WikiContent.AreSame("\uFEFFa\r\nb", "a\nb")).IsTrue();
        await Assert.That(WikiContent.AreSame("a\nb", "a\nb\n")).IsFalse();
        await Assert.That(WikiContent.AreSame("a", "A")).IsFalse();
    }

    [Test]
    [Arguments("When the alarm comes")]
    [Arguments("What? \"Really\": yes")]
    [Arguments("Vad gör vi när larmet går")]
    [Arguments("well-known")]
    public async Task A_usual_title_is_taken(string title) =>
        await Assert.That(WikiPageNames.Problem(_wiki, title, "/On call", ["Rota"])).IsNull();

    [Test]
    [Arguments("")]
    [Arguments(" On call")]
    [Arguments("On call ")]
    [Arguments("a/b")]
    [Arguments("a\\b")]
    [Arguments("a#b")]
    [Arguments("a\nb")]
    [Arguments("party 🎉")]
    [Arguments(".hidden")]
    [Arguments("end.")]
    [Arguments("CON")]
    [Arguments("rota")]
    public async Task A_title_Azure_DevOps_would_refuse_or_a_taken_one_is_said_before_sending(string title) =>
        await Assert.That(WikiPageNames.Problem(_wiki, title, "/On call", ["Rota"])).IsNotNull();

    [Test]
    public async Task The_whole_path_counts_not_the_title_alone()
    {
        var title = new string('a', 100);
        await Assert.That(WikiPageNames.Problem(_wiki, title, "/On call", [])).IsNull();
        await Assert.That(WikiPageNames.Problem(_wiki, title, "/" + new string('b', 140), [])).Contains("too long");
    }
}
