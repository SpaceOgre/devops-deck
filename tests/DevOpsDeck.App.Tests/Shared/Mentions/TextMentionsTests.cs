using DevOpsDeck.App.Shared.Mentions;

namespace DevOpsDeck.App.Tests.Shared.Mentions;

/// <summary>A long text's people: ids in what is kept and sent, names in the box, and the same text back to the character.</summary>
public class TextMentionsTests
{
    private const string Robin = "@<5A3C1E00-0000-4000-8000-000000000002>";
    private const string Rosa = "@<5A3C1E00-0000-4000-8000-000000000017>";

    private static TextMentions Known(Func<Guid, string?>? signIn = null, string second = "Rosa Example") => new(new TextWriting(
        new MentionLookup(null, [], signIn),
        null,
        new Dictionary<Guid, string> { [Guid.Parse(Robin[2..^1])] = "Robin Sample", [Guid.Parse(Rosa[2..^1])] = second }));

    [Test]
    [Arguments($"Ask {Robin}, then {Rosa}.", "Ask @Robin Sample, then @Rosa Example.")]
    [Arguments($"{Robin}{Robin}\r\n{Robin}", null)]
    [Arguments($"`{Robin}` and {Robin}", $"`{Robin}` and @Robin Sample")]
    [Arguments("Ask @<5a3c1e00-0000-4000-8000-000000000002>", "Ask @<5a3c1e00-0000-4000-8000-000000000002>")]
    [Arguments("Ask @<5A3C1E00-0000-4000-8000-0000000000AA>", "Ask @<5A3C1E00-0000-4000-8000-0000000000AA>")]
    [Arguments($"{Robin}s part", $"{Robin}s part")]
    [Arguments("Ask @Robin Sample", "Ask @Robin Sample")]
    [Arguments("", "")]
    public async Task What_was_sent_shows_names_and_is_the_same_again(string sent, string? shown)
    {
        var mentions = Known();
        var text = mentions.Show(sent);
        mentions.Update(text);

        await Assert.That(mentions.Sent).IsEqualTo(sent);
        if (shown is not null)
        {
            await Assert.That(text).IsEqualTo(shown);
        }
    }

    [Test]
    [Arguments("", $"Ask {Robin} and {Rosa}", "Mentions Robin Sample and Rosa Example.")]
    [Arguments($"Ask {Robin}", $"Ask {Robin} and {Rosa}", "Mentions Rosa Example.")]
    [Arguments($"Ask {Robin}", $"Please ask {Robin}", null)]
    [Arguments($"Ask {Robin}", "Ask", null)]
    [Arguments("", "@<5A3C1E00-0000-4000-8000-0000000000AA>", "Mentions a person known only by id.")]
    [Arguments("#4102", "#4102 #4103 #4104 #7 !4821", "Names work items #4103 and #4104, which Azure DevOps may link to this one.")]
    [Arguments("", $"`{Robin}` and `#4103`", null)]
    public async Task Only_what_is_newly_named_is_said(string before, string after, string? words) =>
        await Assert.That(Known().NewlyNamed(before, after, own: 7)).IsEqualTo(words);

    [Test]
    public async Task Two_of_one_name_are_told_apart_by_how_they_sign_in()
    {
        var mentions = Known(id => id == Guid.Parse(Robin[2..^1]) ? "robin@example.test" : "sample@example.test", "Robin Sample");
        await Assert.That(mentions.NewlyNamed(string.Empty, $"{Robin} {Rosa}", 0))
            .IsEqualTo("Mentions Robin Sample (robin@example.test) and Robin Sample (sample@example.test).");
        await Assert.That(mentions.Show($"{Robin} {Rosa}")).IsEqualTo("@Robin Sample @Robin Sample");
        await Assert.That(mentions.Sent).IsEqualTo($"{Robin} {Rosa}");
    }
}
