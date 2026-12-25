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
    [Arguments($"Ask {Robin}", $"Ask {Robin} and {Rosa}", "Mentions Robin Sample (sample@example.test).", "Ask @Robin Sample (robin@example.test) and @Robin Sample (sample@example.test)")]
    [Arguments($"Ask {Robin}", $"Ask {Rosa}", "Mentions Robin Sample (sample@example.test).", "Ask @Robin Sample (sample@example.test)")]
    [Arguments("Ask", $"Ask {Rosa}", "Mentions Robin Sample.", "Ask @Robin Sample")]
    public async Task One_who_has_the_name_of_somebody_named_before_is_told_apart(string before, string after, string words, string line)
    {
        var mentions = Known(id => id == Guid.Parse(Robin[2..^1]) ? "robin@example.test" : "sample@example.test", "Robin Sample");
        await Assert.That(mentions.NewlyNamed(before, after, 0)).IsEqualTo(words);
        await Assert.That(mentions.InNames(before, after)(after)).IsEqualTo(line);
    }

    [Test]
    public async Task A_text_that_cannot_be_read_is_not_said_to_name_nobody()
    {
        var deep = new string('>', 5000) + $" {Robin}";
        await Assert.That(Known().NewlyNamed(string.Empty, deep, 0)).IsEqualTo("Whom and what it names could not be read.");
        await Assert.That(Known().NewlyNamed(deep, Robin, 0)).IsEqualTo("Whom and what it names could not be read.");
        await Assert.That(Known().NewlyNamed(string.Empty, "Nobody", 0)).IsNull();
    }

    [Test]
    public async Task A_mention_cut_in_one_text_is_pasted_in_another_of_the_organisation_and_only_as_it_was_cut()
    {
        var clip = new MentionClip();
        var from = Text(clip, "Rosa Example");
        from.Update(from.Show($"Ask {Rosa}"));
        from.Session.Draft.Copy(4, 17);
        // Opening another text forgets nothing.
        var to = Text(clip, null);
        to.Show("Ask ");

        await Assert.That(Paste(to, "Ask ", "@Rosa Example")).IsEqualTo($"Ask {Rosa}");
        await Assert.That(to.NewlyNamed("Ask ", to.Sent, 0)).IsEqualTo("Mentions Rosa Example.");
        await Assert.That(to.Chosen!.Values).Contains("Rosa Example");
        await Assert.That(Paste(Text(clip, null), string.Empty, "@Rosa Example ")).IsEqualTo("@Rosa Example ");
        await Assert.That(Paste(Text(new MentionClip(), null), string.Empty, "@Rosa Example")).IsEqualTo("@Rosa Example");

        static TextMentions Text(MentionClip clip, string? rosa) => new(new TextWriting(
            new MentionLookup(null, []) { Clip = clip }, null, rosa is null ? null : new Dictionary<Guid, string> { [Guid.Parse(Rosa[2..^1])] = rosa }));

        static string Paste(TextMentions mentions, string before, string pasted)
        {
            mentions.Update(before);
            mentions.Session.Draft.ExpectPaste(before.Length, before.Length);
            mentions.Update(before + pasted);
            return mentions.Sent;
        }
    }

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
