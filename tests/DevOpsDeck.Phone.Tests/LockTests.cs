using DevOpsDeck.Phone.Requests;
using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests;

/// <summary>When the app asks again who it is, with a phone that says what the test tells it to.</summary>
public sealed class LockTests
{
    private static readonly PhoneMoment _left = new(TimeSpan.FromHours(5), TimeSpan.FromHours(2), TimeSpan.FromHours(4), IsClosed: false);

    [Test]
    [Arguments(0, false)]
    [Arguments(59, false)]
    [Arguments(60, false)]
    [Arguments(60.001, true)]
    [Arguments(61, true)]
    [Arguments(100_000, true)]
    [Arguments(-0.001, true)]
    public async Task It_asks_after_more_than_a_minute(double seconds, bool asks) =>
        await Assert.That(LockRule.Asks(_left, _left with { SinceBoot = _left.SinceBoot + TimeSpan.FromSeconds(seconds) })).IsEqualTo(asks);

    [Test]
    public async Task It_asks_at_once_when_the_phone_was_locked_or_does_not_say()
    {
        var back = _left with { SinceBoot = _left.SinceBoot + TimeSpan.FromSeconds(5) };
        await Assert.That(LockRule.Asks(_left, back)).IsFalse();
        await Assert.That(LockRule.Asks(_left, back with { LastKnown = _left.SinceBoot + TimeSpan.FromSeconds(3) })).IsTrue();
        await Assert.That(LockRule.Asks(_left, back with { Asleep = _left.Asleep + TimeSpan.FromSeconds(1) })).IsTrue();
        await Assert.That(LockRule.Asks(_left with { IsClosed = true }, back)).IsTrue();
        await Assert.That(LockRule.Asks(_left, back with { IsClosed = true })).IsTrue();
        await Assert.That(LockRule.Asks(_left with { LastKnown = null }, back with { LastKnown = null })).IsTrue();
        await Assert.That(LockRule.Asks(null, back)).IsTrue();
        await Assert.That(LockRule.Asks(_left, null)).IsTrue();
    }

    /// <summary>Covered from when it leaves until it is back, and what was open is still there within the minute.</summary>
    [Test]
    public async Task Within_the_minute_it_goes_on_where_it_was()
    {
        using var phone = await OpenAsync();
        phone.App.Navigation.Push(new PullRequestScreen(4821));
        var (session, asked) = (phone.App.Session, phone.Invented.Requests.Count);
        phone.App.Left();
        await Assert.That(phone.App.IsCovered).IsTrue();
        await Assert.That(phone.App.IsLocked).IsFalse();
        phone.App.Left();
        phone.Wait(59);
        await phone.App.StartAsync();
        await Assert.That(phone.App.IsCovered).IsTrue();

        phone.App.Returned();
        await Assert.That(phone.App.IsCovered).IsFalse();
        await Assert.That(phone.App.IsLocked).IsFalse();
        await Assert.That(ReferenceEquals(phone.App.Session, session)).IsTrue();
        await Assert.That(phone.App.Navigation.Stack[^1]).IsEqualTo(new PullRequestScreen(4821));
        await Assert.That(phone.Invented.Requests.Count).IsEqualTo(asked);
    }

    /// <summary>At no moment between covered and locked is it open.</summary>
    [Test]
    public async Task After_the_minute_it_is_locked_before_it_is_uncovered()
    {
        using var phone = await OpenAsync();
        phone.App.Left();
        phone.Wait(61);
        List<bool> closed = [];
        phone.App.Changed += () => closed.Add(phone.App.IsCovered || phone.App.IsLocked);
        phone.App.Returned();
        await Assert.That(phone.App.IsLocked).IsTrue();
        await Assert.That(closed).IsEquivalentTo([true]);
        await phone.App.UnlockAsync();
        await Assert.That(phone.App.IsLocked).IsFalse();
    }

    /// <summary>The date is not what it counts by: a day forward does not lock, and a day back does not keep it open.</summary>
    [Test]
    [Arguments(1, 30, false)]
    [Arguments(-1, 30, false)]
    [Arguments(-1, 61, true)]
    public async Task A_changed_date_moves_nothing(int days, double seconds, bool asks)
    {
        var date = new MovedDate();
        var moment = _left;
        using var phone = new InventedApp(startsConnected: true);
        using var app = new PhoneApp(phone.App.Environment with { Time = date, Moment = () => moment });
        await app.StartAsync();
        app.Set(s => s with { AskFingerprint = true });
        app.Left();
        date.By = TimeSpan.FromDays(days);
        moment = moment with { SinceBoot = moment.SinceBoot + TimeSpan.FromSeconds(seconds) };
        app.Returned();
        await Assert.That(app.IsLocked).IsEqualTo(asks);
    }

    /// <summary>The power button with the app in front: it left the screen first, and the screen was off when it had left.</summary>
    [Test]
    public async Task A_screen_that_went_off_while_it_left_makes_it_ask()
    {
        using var phone = await OpenAsync();
        var awake = phone.Moment!;
        phone.App.Left();
        phone.Moment = awake with { IsClosed = true };
        phone.App.Left();
        phone.Moment = awake;
        phone.App.Returned();
        await Assert.That(phone.App.IsLocked).IsTrue();
    }

    [Test]
    public async Task A_phone_that_does_not_say_makes_it_ask()
    {
        using var phone = await OpenAsync();
        phone.App.Left();
        phone.Moment = null;
        phone.App.Returned();
        await Assert.That(phone.App.IsLocked).IsTrue();

        // Nor does an app that was told nothing about the phone open by itself.
        await Assert.That(new PhoneEnvironment(phone.Folder, phone.Secrets, TimeProvider.System, () => phone.Invented.Network, "1.0") { Os = InventedApp.Android, SystemName = "Android" }.Moment()).IsNull();
    }

    /// <summary>Android stopped it within the minute: it asks, and the token is not read before the answer.</summary>
    [Test]
    public async Task A_new_start_asks_and_reads_no_token_before_the_answer()
    {
        using var phone = await OpenAsync();
        phone.App.Left();
        phone.Wait(5);
        var next = phone.Again();
        var read = phone.Keys.Decrypted;
        await Assert.That(next.IsLocked).IsTrue();
        await next.StartAsync();
        next.Left();
        phone.Wait(5);
        await next.StartAsync();
        next.Returned();
        await next.StartAsync();
        await Assert.That(next.IsLocked).IsTrue();
        await Assert.That(next.Session).IsNull();
        await Assert.That(phone.Keys.Decrypted).IsEqualTo(read);
        await next.UnlockAsync();
        await Assert.That(next.Session).IsNotNull();
        await Assert.That(phone.Keys.Decrypted).IsEqualTo(read + 1);
    }

    /// <summary>A token that could not be read is tried at every return: not while it is undecided, and not while it is locked.</summary>
    [Test]
    public async Task A_token_that_waits_is_not_read_while_it_is_covered_or_locked()
    {
        using var phone = await OpenAsync();
        phone.Keys.AreClosed = true;
        var next = phone.Again();
        await next.UnlockAsync();
        await Assert.That(next.Connecting).IsNotNull();
        phone.Keys.AreClosed = false;
        var read = phone.Keys.Decrypted;
        next.Left();
        await next.StartAsync();
        phone.Wait(61);
        next.Returned();
        await next.StartAsync();
        await Assert.That(phone.Keys.Decrypted).IsEqualTo(read);
        await next.UnlockAsync();
        await Assert.That(next.Session).IsNotNull();
    }

    /// <summary>Android still had the process, but the person had closed the app.</summary>
    [Test]
    public async Task Opened_anew_it_asks_also_within_the_minute()
    {
        using var phone = await OpenAsync();
        phone.App.Left();
        phone.App.OpenedAnew();
        phone.App.Returned();
        await Assert.That(phone.App.IsLocked).IsTrue();
    }

    /// <summary>The answer came when the app had already left again.</summary>
    [Test]
    public async Task An_answer_while_it_is_away_does_not_uncover_it()
    {
        using var phone = await OpenAsync();
        phone.App.OpenedAnew();
        phone.App.Left();
        await phone.App.UnlockAsync();
        await Assert.That(phone.App.IsCovered).IsTrue();
        phone.Wait(61);
        phone.App.Returned();
        await Assert.That(phone.App.IsLocked).IsTrue();
    }

    /// <summary>A stopped question, or a finger that is not known, opens nothing and turns nothing on.</summary>
    [Test]
    public async Task Only_a_known_person_opens_it()
    {
        using var phone = await OpenAsync();
        phone.App.OpenedAnew();
        await phone.App.UnlockAsync(() => Task.FromResult(false));
        await Assert.That(phone.App.IsLocked).IsTrue();
        await phone.App.UnlockAsync();
        await Assert.That(phone.App.IsLocked).IsFalse();

        phone.App.Set(s => s with { AskFingerprint = false });
        await phone.App.TurnLockOnAsync(() => Task.FromResult(false));
        await Assert.That(phone.App.Settings.AskFingerprint).IsFalse();
        await phone.App.TurnLockOnAsync(() => Task.FromResult(true));
        await Assert.That(phone.App.Settings.AskFingerprint).IsTrue();
    }

    /// <summary>
    /// A phone that asks for the PIN on a screen of its own: the app is left for it, and the answer comes before it is back.
    /// It asks no second time, stays covered until it is back, and a later time away counts as ever.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task An_answer_on_a_screen_of_the_phones_own_is_not_asked_for_again(bool isLocked)
    {
        using var phone = await OpenAsync();
        if (isLocked)
        {
            phone.App.OpenedAnew();
        }
        else
        {
            phone.App.Set(s => s with { AskFingerprint = false });
        }

        Task<bool> Ask()
        {
            phone.App.Left();
            phone.Wait(70);
            phone.Moment = phone.Moment! with { LastKnown = phone.Moment.SinceBoot };
            phone.App.Left();
            return Task.FromResult(true);
        }

        await (isLocked ? phone.App.UnlockAsync(Ask) : phone.App.TurnLockOnAsync(Ask));
        await Assert.That(phone.App.IsCovered).IsTrue();
        phone.App.Returned();
        await Assert.That(phone.App.IsCovered).IsFalse();
        await Assert.That(phone.App.IsLocked).IsFalse();

        phone.App.Left();
        phone.Wait(61);
        phone.App.Returned();
        await Assert.That(phone.App.IsLocked).IsTrue();
    }

    /// <summary>Notifications in front of it first, then left: its time away is from the first.</summary>
    [Test]
    public async Task The_first_time_it_left_counts()
    {
        using var phone = await OpenAsync();
        phone.App.Left();
        phone.Wait(61);
        phone.App.Left();
        phone.App.Returned();
        await Assert.That(phone.App.IsLocked).IsTrue();
    }

    /// <summary>The lock is in front of the screens and of connecting.</summary>
    [Test]
    public async Task The_lock_is_in_front_of_everything()
    {
        using var phone = await OpenAsync();
        await Assert.That(phone.App.Front).IsEqualTo(PhoneFront.Screens);
        phone.App.PasteNewToken();
        await Assert.That(phone.App.Front).IsEqualTo(PhoneFront.Connecting);
        phone.App.OpenedAnew();
        await Assert.That(phone.App.Front).IsEqualTo(PhoneFront.Lock);
        await phone.App.UnlockAsync();
        await Assert.That(phone.App.Front).IsEqualTo(PhoneFront.Connecting);
    }

    /// <summary>Something was in front of it at its very start, so that the start did nothing: it starts when that is gone.</summary>
    [Test]
    public async Task A_start_while_it_is_covered_is_made_up_for()
    {
        using var phone = await OpenAsync();
        phone.App.Set(s => s with { AskFingerprint = false, HideContent = true });
        var next = phone.Again();
        next.Left();
        await next.StartAsync();
        await Assert.That(next.Session).IsNull();
        next.Returned();
        await Assert.That(next.Session).IsNotNull();
    }

    [Test]
    public async Task Without_the_fingerprint_it_never_covers_or_asks()
    {
        using var phone = await OpenAsync();
        phone.App.Set(s => s with { AskFingerprint = false });
        phone.App.Left();
        await Assert.That(phone.App.IsCovered).IsFalse();
        phone.Moment = null;
        phone.App.Returned();
        phone.App.OpenedAnew();
        await Assert.That(phone.App.IsLocked).IsFalse();
    }

    /// <summary>Recent apps show the app itself at first: what is hidden from them is covered, and nothing asks for it.</summary>
    [Test]
    public async Task What_is_hidden_is_covered_without_the_fingerprint_too()
    {
        using var phone = await OpenAsync();
        phone.App.Set(s => s with { AskFingerprint = false, HideContent = true });
        phone.App.Left();
        await Assert.That(phone.App.IsCovered).IsTrue();
        phone.Wait(61);
        phone.App.Returned();
        await Assert.That(phone.App.IsCovered).IsFalse();
        await Assert.That(phone.App.IsLocked).IsFalse();
    }

    /// <summary>
    /// Whoever holds the unlocked phone can send all that the app can: a write that is added has to be in the words about the lock
    /// too, and here with the part that names it.
    /// </summary>
    [Test]
    public async Task The_words_name_every_write()
    {
        Dictionary<string, string> named = new()
        {
            ["a comment on a work item"] = "they can also, in your name:\n• comment",
            ["a comment on a pull request itself"] = "they can also, in your name:\n• comment",
            ["an image for a comment or a long text of a work item"] = "add images",
            ["the text of an own comment on a work item"] = "change your comments",
            ["the text of an own comment on a pull request"] = "change your comments",
            ["a like of a comment on a pull request"] = "like comments",
            ["the end of the person's own like"] = "like comments",
            ["a reaction to a comment on a work item"] = "react to them",
            ["the end of the person's own reaction"] = "react to them",
            ["a work item's state, and nothing else of it"] = "change the status and the texts of work items",
            ["one long text of a work item that is Markdown already"] = "the texts of work items, which are the whole team's",
            ["the answer to one approval that waits for the person"] = "• approving or rejecting a deployment",
            ["the person's own vote on a pull request"] = "vote on pull requests, change their descriptions, add images to them, cancel auto-complete and publish your drafts, if you turned that on",
            ["the end of auto-complete on a pull request"] = "vote on pull requests, change their descriptions, add images to them, cancel auto-complete and publish your drafts, if you turned that on",
            ["the end of a draft, which publishes it"] = "• approving a pull request, or publishing a draft, that can merge by it",
            ["the description of a pull request, and nothing else of it"] = "change their descriptions",
            ["an image for a comment on a pull request or its description"] = "add images to them",
            ["auto-complete on a pull request, as the person"] = "• setting auto-complete",
            ["the check of such a run, which starts nothing"] = "• turning on Start deployments, starting each deployment",
            ["a run that deploys what the person chose, through the team profile's own pipeline"] = "• turning on Start deployments, starting each deployment",
            ["a deploy stage of the team profile once more, on the earlier run the person chose"] = "• turning on Start deployments, starting each deployment",
            ["one new tag of a version, on the commit the person was shown, in the team profile's repository"] = "starting each deployment and creating a tag",
        };
        await Assert.That(named.Keys).IsEquivalentTo(PhoneWrites.All.Select(w => w.Request.For));
        foreach (var words in named.Values)
        {
            await Assert.That(string.Join('\n', LockWords.Explained(InventedApp.Android))).Contains(words);
        }
    }

    /// <summary>The words say the time that the rule has, and where the token is revoked.</summary>
    [Test]
    public async Task The_words_are_what_it_does()
    {
        await Assert.That(LockRule.Wait).IsEqualTo(TimeSpan.FromMinutes(1));
        await Assert.That(LockWords.Under(isOn: true, InventedApp.Android)).IsEqualTo("When you open the app, and when you have been away for more than a minute.");
        await Assert.That(LockWords.Under(isOn: false, InventedApp.Android)).IsEqualTo("Off: anyone who holds your unlocked phone can read and change things in your name.");
        await Assert.That(LockWords.Explained(InventedApp.Android)[1]).StartsWith("These ask for your finger, face or PIN every time, also with the lock off:");

        using var phone = await OpenAsync();
        await Assert.That(phone.App.TokenPage!.AbsoluteUri).IsEqualTo($"{InventedApp.Address}/_usersSettings/tokens");
        phone.App.Disconnect();
        await Assert.That(phone.App.TokenPage).IsNull();
    }

    private static async Task<InventedApp> OpenAsync()
    {
        var phone = new InventedApp(startsConnected: true);
        await phone.App.StartAsync();
        phone.App.Set(s => s with { AskFingerprint = true });
        return phone;
    }

    private sealed class MovedDate : TimeProvider
    {
        public TimeSpan By { get; set; }

        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + By;
    }
}
