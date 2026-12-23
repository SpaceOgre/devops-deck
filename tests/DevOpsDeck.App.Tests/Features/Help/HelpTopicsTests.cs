using System.Text.RegularExpressions;
using DevOpsDeck.App.Features.Help;
using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Markdown;
using DevOpsDeck.App.Shared.Notifications;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Features.Help;

/// <summary>
/// The help index and what it ships: every topic has its text, every picture a topic names is in the app and every
/// picture in the app is named, every link in a topic resolves (another topic or a known place of the app), and no topic
/// names a web address or a picture by anything but its plain name.
/// </summary>
public partial class HelpTopicsTests
{
    [Test]
    public async Task Every_topic_has_a_unique_id_and_its_text()
    {
        await Assert.That(HelpTopics.All.Select(t => t.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count()).IsEqualTo(HelpTopics.All.Count);
        foreach (var topic in HelpTopics.All)
        {
            await Assert.That(topic.File).IsEqualTo(topic.Id + ".md");
            await Assert.That(HelpTopics.ReadText(topic)).IsNotNull().And.IsNotEmpty();
            await Assert.That(HelpTopics.Find(topic.Id.ToUpperInvariant())).IsEqualTo(topic);
        }

        await Assert.That(HelpTopics.Find(HelpTopics.IndexId)).IsEqualTo(HelpTopics.Index);
        await Assert.That(HelpTopics.Find("nothing-here")).IsNull();
    }

    [Test]
    public async Task The_index_links_every_topic()
    {
        var index = HelpTopics.ReadText(HelpTopics.Index)!;

        foreach (var topic in HelpTopics.All)
        {
            await Assert.That(index).Contains($"[{topic.Title}](help:{topic.Id})");
        }
    }

    [Test]
    public async Task The_notifications_topic_says_when_each_kind_fires_in_the_settings_own_names()
    {
        var text = HelpTopics.ReadText(HelpTopics.Find(HelpTopics.NotificationsId)!)!;

        foreach (var kind in NotificationKinds.All)
        {
            await Assert.That(text).Contains($"- **{NotificationKinds.Title(kind)}**: {NotificationKinds.WhenItFires(kind)}");
        }
    }

    [Test]
    public async Task The_token_topic_names_every_scope()
    {
        var text = HelpTopics.ReadText(HelpTopics.Find(HelpTopics.YourTokenId)!)!;

        foreach (var scope in TokenScopes.All)
        {
            await Assert.That(text).Contains(scope.Scope);
        }
    }

    [Test]
    public async Task Every_place_of_Settings_shows_the_page_it_names()
    {
        foreach (var place in HelpLinks.Places.Values)
        {
            using var fixtures = new DefaultFixtures();
            using var test = fixtures.Services();
            test.Services.Connection.LoadSaved();
            using var settings = new SettingsViewModel(test.Services, new RecordingNavigator());
            foreach (var action in place.Actions)
            {
                await Assert.That(settings.StartAction(action)).IsTrue();
            }

            await Assert.That(place.Title).StartsWith($"Settings › {((SettingsSubject)settings.Subject).Title}");
        }
    }

    [Test]
    public async Task Every_link_in_a_topic_resolves_and_none_is_a_web_address()
    {
        var problems = new List<string>();
        foreach (var topic in HelpTopics.All.Append(HelpTopics.Index))
        {
            var text = HelpTopics.ReadText(topic)!;
            foreach (Match link in LinkPattern().Matches(text))
            {
                var target = link.Groups["target"].Value;
                var uri = Uri.TryCreate(target, UriKind.Absolute, out var parsed) ? parsed : null;
                if (HelpLinks.TopicOf(uri) is null && HelpLinks.PlaceOf(uri) is null)
                {
                    problems.Add($"{topic.Id}: [{link.Groups["text"].Value}]({target}) does not resolve");
                }
            }

            // A web address may be shown in an example (a code block), never as a link: an autolink would be one.
            if (text.Contains("<http", StringComparison.OrdinalIgnoreCase))
            {
                problems.Add($"{topic.Id}: links a web address");
            }
        }

        await Assert.That(problems).IsEmpty();
    }

    [Test]
    public async Task Every_picture_named_is_shipped_and_every_shipped_picture_is_named()
    {
        var named = HelpTopics.All
            .SelectMany(t => PicturePattern().Matches(HelpTopics.ReadText(t)!).Select(m => m.Groups["name"].Value))
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();

        await Assert.That(named).IsNotEmpty();
        await Assert.That(named.All(BundledPictures.IsName)).IsTrue();
        await Assert.That(HelpTopics.PictureNames()).IsEquivalentTo(named);
        foreach (var name in named)
        {
            using var picture = HelpTopics.OpenPicture(name);
            await Assert.That(picture).IsNotNull();

            // A PNG, kept small (docs/agents/help.md: a picture is a crop, under 60 KB).
            var header = new byte[8];
            await picture!.ReadExactlyAsync(header);
            await Assert.That(header).IsEquivalentTo(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
            await Assert.That(picture.Length).IsLessThan(60_000);
        }
    }

    [Test]
    public async Task The_profile_sections_with_a_question_mark_name_topics_that_exist()
    {
        foreach (var section in Enum.GetValues<ProfileSection>())
        {
            await Assert.That(HelpTopics.Find(ProfileSections.HelpTopicOf(section))).IsNotNull();
            await Assert.That(ProfileSections.HelpToolTipOf(section)).StartsWith(HelpFeature.CommandPrefix);
        }

        await Assert.That(ProfileSections.HelpTopicOf(ProfileSection.Deployments)).IsEqualTo(HelpTopics.DeployTargetsId);
        await Assert.That(ProfileSections.HelpTopicOf(ProfileSection.Environments)).IsEqualTo(HelpTopics.DeployTargetsId);
        await Assert.That(ProfileSections.HelpTopicOf(ProfileSection.General)).IsEqualTo(HelpTopics.TeamProfileId);
        await Assert.That(ProfileSections.HelpTopicOf(ProfileSection.Versioning)).IsEqualTo(HelpTopics.TeamProfileId);
    }

    [Test]
    public async Task The_example_names_in_the_deploy_topic_are_the_example_profiles()
    {
        var text = HelpTopics.ReadText(HelpTopics.Find(HelpTopics.DeployTargetsId)!)!;
        var example = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "profiles", "example.profile.json"));

        foreach (var name in new[] { "orders-api", "orders-api docs", "search-indexer", "deploy_test", "deployApi", "includeDocs", "redeployOf" })
        {
            await Assert.That(text).Contains(name);
            await Assert.That(example).Contains(name);
        }
    }

    // [text](target), not an image (![…]).
    [GeneratedRegex(@"(?<!!)\[(?<text>[^\]]+)\]\((?<target>[^)\s]+)\)")]
    private static partial Regex LinkPattern();

    [GeneratedRegex(@"!\[[^\]]*\]\((?<name>[^)\s]+)\)")]
    private static partial Regex PicturePattern();
}
