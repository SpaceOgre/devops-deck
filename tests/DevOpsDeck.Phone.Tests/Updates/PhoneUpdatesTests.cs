using System.Globalization;
using System.Net;
using DevOpsDeck.App.Shared.About;
using DevOpsDeck.App.Shared.Updates;
using DevOpsDeck.App.Tests.Shared.Updates;
using DevOpsDeck.Phone.Tests.Support;
using DevOpsDeck.Phone.Updates;
using Microsoft.Extensions.Time.Testing;

namespace DevOpsDeck.Phone.Tests.Updates;

/// <summary>What the phone asks of GitHub, when, and what it says then.</summary>
public sealed class PhoneUpdatesTests
{
    [Test]
    public async Task A_released_app_looks_when_it_is_opened_and_asks_only_for_the_update_file_without_the_token()
    {
        using var phone = new Released();
        phone.Publish("1.2.0");

        await phone.OpenAsync();

        await Assert.That(phone.Updates.State.Offer?.Version).IsEqualTo("1.2.0");
        await Assert.That(phone.GitHub.Asked).IsEquivalentTo([UpdateAddresses.Latest.AbsoluteUri, GitHubReleases.Assets + "update"]);
        foreach (var request in phone.GitHub.Requests)
        {
            await Assert.That(request.Method).IsEqualTo(HttpMethod.Get);
            await Assert.That(request.Headers.Authorization).IsNull();
            await Assert.That(request.Headers.Select(h => h.Key)).IsEquivalentTo(["User-Agent"]);
        }

        await Assert.That(phone.App.Invented.Requests.Where(r => r.Contains("github", StringComparison.OrdinalIgnoreCase))).IsEmpty();
    }

    [Test]
    public async Task It_looks_at_most_once_a_day_and_after_four_hours_without_an_answer()
    {
        using var phone = new Released();
        phone.Publish("1.2.0");
        await phone.OpenAsync();
        var asked = phone.GitHub.Requests.Count;

        phone.Time.Advance(TimeSpan.FromHours(23.9));
        await phone.OpenAsync();
        await Assert.That(phone.GitHub.Requests.Count).IsEqualTo(asked);

        phone.Time.Advance(TimeSpan.FromHours(0.2));
        phone.GitHub.Answer(UpdateAddresses.Latest.AbsoluteUri, () => throw new HttpRequestException("no network"));
        await phone.OpenAsync();
        asked = phone.GitHub.Requests.Count;
        await Assert.That(phone.Updates.State.Problem).IsEqualTo(PhoneUpdateProblem.None);
        await Assert.That(PhoneUpdateWords.VersionNote(phone.Updates.State, phone.Time)).StartsWith("GitHub did not answer today at ");

        phone.Time.Advance(TimeSpan.FromHours(3.9));
        await phone.OpenAsync();
        await Assert.That(phone.GitHub.Requests.Count).IsEqualTo(asked);
        phone.Time.Advance(TimeSpan.FromHours(0.2));
        await phone.OpenAsync();
        await Assert.That(phone.GitHub.Requests.Count).IsGreaterThan(asked);
    }

    /// <summary>A process that stops during a look does not make the next start ask again.</summary>
    [Test]
    public async Task The_time_is_saved_before_the_request()
    {
        using var phone = new Released();
        phone.Publish("1.2.0");
        var held = new TaskCompletionSource();
        phone.GitHub.Until = held.Task;

        _ = phone.App.App.StartAsync();
        var looked = await File.ReadAllTextAsync(Path.Combine(phone.App.Folder, "updates.json"));
        await Assert.That(looked).Contains("\"LookedAt\":");
        phone.App.Again();
        await phone.App.App.StartAsync();

        await Assert.That(phone.GitHub.Requests.Count).IsEqualTo(1);
        held.SetResult();
    }

    [Test]
    public async Task Nothing_is_asked_while_it_is_locked_or_by_a_build_that_was_not_released()
    {
        using var phone = new Released();
        phone.Publish("1.2.0");
        phone.App.App.Set(s => s with { AskFingerprint = true });
        phone.App.Again();
        await phone.App.App.StartAsync();
        await Assert.That(phone.GitHub.Requests).IsEmpty();
        await phone.App.App.UnlockAsync();
        await phone.Updates.LookIfDueAsync();
        await Assert.That(phone.GitHub.Requests).IsNotEmpty();

        using var own = new Released(isRelease: false);
        own.Publish("1.2.0");
        await own.OpenAsync();
        await own.Updates.LookNowAsync();

        await Assert.That(own.Updates.State.Ability).IsEqualTo(PhoneUpdateAbility.OwnBuild);
        await Assert.That(own.GitHub.Requests).IsEmpty();
        await Assert.That(PhoneUpdateWords.VersionNote(own.Updates.State, own.Time)).IsEqualTo(UpdateWords.OnlyDownloaded);
    }

    [Test]
    public async Task With_the_switch_off_it_asks_only_on_Look_now()
    {
        using var phone = new Released();
        phone.Publish("1.2.0");
        phone.Updates.SetLook(false);
        await phone.OpenAsync();
        await Assert.That(phone.GitHub.Requests).IsEmpty();
        await Assert.That(phone.App.Again().Updates.Looks).IsFalse();

        await phone.Updates.LookNowAsync();

        await Assert.That(phone.Updates.State.Offer?.Version).IsEqualTo("1.2.0");
    }

    [Test]
    public async Task What_it_found_is_there_at_the_next_start_and_after_Disconnect_without_a_request()
    {
        using var phone = new Released();
        phone.Publish("1.2.0");
        await phone.OpenAsync();
        var asked = phone.GitHub.Requests.Count;

        phone.App.Again();
        await Assert.That(phone.Updates.State.Offer?.Version).IsEqualTo("1.2.0");
        phone.App.App.Disconnect();
        phone.App.Again();

        await Assert.That(phone.Updates.State.Offer?.Version).IsEqualTo("1.2.0");
        await Assert.That(phone.GitHub.Requests.Count).IsEqualTo(asked);
    }

    [Test]
    public async Task The_card_is_put_away_once_per_version_and_the_offer_stays()
    {
        using var phone = new Released();
        phone.Publish("1.2.0");
        await phone.OpenAsync();
        var card = new NewsCard(phone.Updates);
        await Assert.That(card.Offer?.Version).IsEqualTo("1.2.0");

        card.PutAway();

        await Assert.That(card.Offer).IsNull();
        await Assert.That(card.Opened(isAtTop: true)).IsFalse();
        phone.App.Again();
        await Assert.That(phone.Updates.Card).IsNull();
        await Assert.That(phone.Updates.State.Offer?.Version).IsEqualTo("1.2.0");

        phone.Publish("1.3.0");
        phone.Time.Advance(PhoneUpdates.Every);
        await phone.OpenAsync();
        await Assert.That(phone.Updates.Card?.Version).IsEqualTo("1.3.0");
    }

    /// <summary>A version found while the list is read further down must not push it: the card waits.</summary>
    [Test]
    public async Task The_card_comes_in_only_at_the_top_of_the_list()
    {
        using var phone = new Released();
        phone.Publish("1.2.0");
        var card = new NewsCard(phone.Updates);
        await phone.OpenAsync();

        await Assert.That(card.Offer).IsNull();
        await Assert.That(card.Opened(isAtTop: false)).IsFalse();
        await Assert.That(card.Offer).IsNull();
        await Assert.That(card.Opened(isAtTop: true)).IsTrue();
        await Assert.That(card.Offer?.Version).IsEqualTo("1.2.0");
    }

    [Test]
    public async Task An_app_that_was_updated_offers_nothing_any_more()
    {
        using var phone = new Released();
        phone.Publish("1.2.0");
        await phone.OpenAsync();

        phone.Version = "1.2.0";
        phone.App.Again();

        await Assert.That(phone.Updates.State.Offer).IsNull();
        await Assert.That(phone.Updates.State.Answer).IsEqualTo(PhoneUpdateAnswer.Newest);
        await Assert.That(PhoneUpdateWords.VersionNote(phone.Updates.State, phone.Time)).StartsWith("The newest one. Looked today at ");
    }

    [Test]
    public async Task A_file_the_key_did_not_sign_and_a_release_without_the_phone_app_leave_the_offer_and_one_taken_back_does_not()
    {
        using var phone = new Released();
        using var other = new SignedUpdate();
        phone.Publish("1.2.0");
        await phone.OpenAsync();

        phone.Publish("1.3.0", other);
        await phone.Updates.LookNowAsync();
        await Assert.That((phone.Updates.State.Offer?.Version, phone.Updates.State.Problem)).IsEqualTo(("1.2.0", PhoneUpdateProblem.NotTrusted));

        phone.Publish("1.3.0", withPhone: false);
        await phone.Updates.LookNowAsync();
        await Assert.That((phone.Updates.State.Offer?.Version, phone.Updates.State.Problem)).IsEqualTo(("1.2.0", PhoneUpdateProblem.None));

        phone.Publish("1.0.0");
        await phone.Updates.LookNowAsync();
        await Assert.That(phone.Updates.State.Offer).IsNull();
        await Assert.That(phone.App.Again().Updates.State.Offer).IsNull();
    }

    [Test]
    public async Task A_first_release_without_the_phone_app_offers_nothing_and_says_so()
    {
        using var phone = new Released();
        phone.Publish("1.2.0", withPhone: false);

        await phone.OpenAsync();

        await Assert.That(phone.Updates.State.Offer).IsNull();
        await Assert.That(phone.Updates.State.Answer).IsEqualTo(PhoneUpdateAnswer.NotForPhone);
    }

    [Test]
    public async Task Without_a_release_and_with_no_answer_to_Look_now_it_says_what_happened()
    {
        using var phone = new Released();
        await phone.Updates.LookNowAsync();
        await Assert.That(phone.Updates.State.Answer).IsEqualTo(PhoneUpdateAnswer.NoRelease);

        phone.GitHub.Answer(UpdateAddresses.Latest.AbsoluteUri, () => throw new HttpRequestException("no network"));
        await phone.Updates.LookNowAsync();

        await Assert.That(phone.Updates.State.Problem).IsEqualTo(PhoneUpdateProblem.NoAnswer);
    }

    /// <summary>The app stayed on My work while a later version came, or the one the card names was taken back.</summary>
    [Test]
    public async Task The_cross_puts_away_the_version_the_card_names_and_the_card_follows_what_is_on_offer()
    {
        using var phone = new Released();
        phone.Publish("1.2.0");
        await phone.OpenAsync();
        var card = new NewsCard(phone.Updates);
        var other = new NewsCard(phone.Updates);

        phone.Publish("1.3.0");
        await phone.Updates.LookNowAsync();
        card.PutAway();

        await Assert.That(phone.Updates.Card?.Version).IsEqualTo("1.3.0");
        await Assert.That(card.Opened(isAtTop: true)).IsTrue();
        await Assert.That(card.Offer?.Version).IsEqualTo("1.3.0");

        // Another version in the same place moves nothing, so it also comes while the list is read further down.
        await Assert.That(other.Opened(isAtTop: false)).IsTrue();
        await Assert.That(other.Offer?.Version).IsEqualTo("1.3.0");

        // Taken away it would move the list: it goes when the list is at its top.
        phone.Publish("1.0.0");
        await phone.Updates.LookNowAsync();
        await Assert.That(card.Opened(isAtTop: false)).IsFalse();
        await Assert.That(card.Offer?.Version).IsEqualTo("1.3.0");
        await Assert.That(card.Opened(isAtTop: true)).IsTrue();
        await Assert.That(card.Offer).IsNull();
    }

    [Test]
    [Arguments("unsigned")]
    [Arguments("unreadable")]
    [Arguments("403")]
    [Arguments("503")]
    [Arguments("no answer")]
    public async Task Nothing_says_newest_after_a_look_that_did_not_show_it(string next)
    {
        using var phone = new Released();
        using var other = new SignedUpdate();
        phone.Publish("1.0.0");
        await phone.OpenAsync();
        await Assert.That(PhoneUpdateWords.VersionNote(phone.Updates.State, phone.Time)).StartsWith("The newest one.");

        switch (next)
        {
            case "unsigned":
                phone.Publish("1.3.0", other);
                break;
            case "unreadable":
                phone.GitHub.Serve(UpdateAddresses.Latest.AbsoluteUri, "update", phone.Key.Sign("not json"));
                break;
            case "no answer":
                phone.GitHub.Answer(UpdateAddresses.Latest.AbsoluteUri, () => throw new HttpRequestException("no network"));
                break;
            default:
                var status = (HttpStatusCode)int.Parse(next, CultureInfo.InvariantCulture);
                phone.GitHub.Answer(UpdateAddresses.Latest.AbsoluteUri, () => new HttpResponseMessage(status));
                break;
        }

        phone.Time.Advance(PhoneUpdates.Every);
        await phone.OpenAsync();

        await Assert.That(PhoneUpdateWords.VersionNote(phone.Updates.State, phone.Time)).DoesNotContain("newest");
        phone.App.Again();
        await Assert.That(PhoneUpdateWords.VersionNote(phone.Updates.State, phone.Time)).DoesNotContain("newest");
    }

    /// <summary>An error status is GitHub's answer: it counts for the day, and only Look now says it.</summary>
    [Test]
    public async Task An_error_status_counts_as_an_answer()
    {
        using var phone = new Released();
        phone.GitHub.Answer(UpdateAddresses.Latest.AbsoluteUri, () => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        await phone.OpenAsync();
        var asked = phone.GitHub.Requests.Count;
        await Assert.That((phone.Updates.State.Problem, phone.Updates.State.Unanswered)).IsEqualTo((PhoneUpdateProblem.None, false));

        phone.Time.Advance(PhoneUpdates.AfterNoAnswer);
        await phone.OpenAsync();
        await Assert.That(phone.GitHub.Requests.Count).IsEqualTo(asked);

        await phone.Updates.LookNowAsync();
        await Assert.That(phone.Updates.State.Problem).IsEqualTo(PhoneUpdateProblem.NoAnswer);
    }

    [Test]
    public async Task A_clock_that_was_set_back_does_not_stop_it_from_looking()
    {
        var start = new DateTimeOffset(2026, 3, 4, 10, 34, 0, TimeSpan.Zero);
        using var phone = new Released();
        phone.Publish("1.2.0");
        await phone.OpenAsync();
        var asked = phone.GitHub.Requests.Count;

        phone.Time = new FakeTimeProvider(start.AddDays(-3));
        phone.App.Again();
        await phone.OpenAsync();

        await Assert.That(phone.GitHub.Requests.Count).IsGreaterThan(asked);
    }

    /// <summary>Whether it may look is not known then: the switch is off until the person turns it on.</summary>
    [Test]
    public async Task With_a_damaged_record_the_switch_is_off_until_it_is_turned_on()
    {
        using var phone = new Released();
        phone.Publish("1.2.0");
        await File.WriteAllTextAsync(Path.Combine(Directory.CreateDirectory(phone.App.Folder).FullName, "updates.json"), "not json");
        phone.App.Again();

        await phone.OpenAsync();
        await Assert.That(phone.GitHub.Requests).IsEmpty();

        await Assert.That(phone.Updates.Looks).IsFalse();
        await phone.Updates.LookNowAsync();
        await Assert.That(phone.Updates.State.Offer?.Version).IsEqualTo("1.2.0");
        await Assert.That(phone.Updates.Looks).IsFalse();
        await Assert.That(phone.App.Again().Updates.Looks).IsFalse();

        phone.Updates.SetLook(true);
        await Assert.That(phone.App.Again().Updates.Looks).IsTrue();
    }

    [Test]
    public async Task The_download_is_the_APKs_own_address_and_the_page_the_versions()
    {
        var offer = new PhoneOffer("1.2.0", 1, []);

        await Assert.That(offer.Download.AbsoluteUri).IsEqualTo("https://github.com/SpaceOgre/devops-deck/releases/download/v1.2.0/DevOpsDeck-1.2.0-android.apk");
        await Assert.That(offer.Page).IsEqualTo(ProjectAddresses.Release("1.2.0"));
    }

    [Test]
    public async Task What_leaves_this_phone_says_that_GitHub_is_asked() =>
        await Assert.That(AboutWords.PhoneAlso).Contains("asks GitHub for new versions, without the token");

    [Test]
    public async Task Only_a_fixture_build_pretends()
    {
        using var phone = new Released();

        await Assert.That(() => phone.Updates.Pretend(new PhoneUpdateState(PhoneUpdateAbility.Looks))).Throws<InvalidOperationException>();
    }

    /// <summary>A released app on an invented GitHub, with a key of the test's own.</summary>
    private sealed class Released : IDisposable
    {
        public Released(bool isRelease = true)
        {
            App = new InventedApp(environment: built => built with
            {
                IsRelease = isRelease,
                Version = Version,
                Time = Time,
                Invented = null,
                GitHub = () => GitHub,
                SigningKey = () => Key.Key,
            });
        }

        public string Version { get; set; } = "1.1.0";

        public FakeTimeProvider Time { get; set; } = new(new DateTimeOffset(2026, 3, 4, 10, 34, 0, TimeSpan.Zero));

        public GitHubReleases GitHub { get; } = new();

        public SignedUpdate Key { get; } = new();

        public InventedApp App { get; }

        public PhoneUpdates Updates => App.App.Updates;

        public void Publish(string version, SignedUpdate? key = null, bool withPhone = true) => GitHub.Serve(
            UpdateAddresses.Latest.AbsoluteUri, "update", (key ?? Key).Sign(SignedUpdate.Json(version, phone: withPhone ? SignedUpdate.Phone(version) : null)));

        // The app is opened, and what it asked then is answered.
        public async Task OpenAsync()
        {
            await App.App.StartAsync();
            await Updates.LookIfDueAsync();
        }

        public void Dispose()
        {
            App.Dispose();
            Key.Dispose();
        }
    }
}
