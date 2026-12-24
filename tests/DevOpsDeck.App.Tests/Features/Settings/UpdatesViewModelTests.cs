using DevOpsDeck.App.Features.Settings;
using DevOpsDeck.App.Shared.Updates;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Features.Settings;

public sealed class UpdatesViewModelTests
{
    [Test]
    public async Task A_copy_built_from_the_source_says_so_and_only_opens_the_versions()
    {
        using var test = new TestServices();
        using var updates = new UpdatesViewModel(test.Services);

        await updates.OpenVersionsCommand.ExecuteAsync(null);

        await Assert.That(updates.VersionTitle).IsEqualTo($"Version {AppVersion.Current}, built from the source");
        await Assert.That(updates.CanLook).IsFalse();
        await Assert.That(updates.LookNowCommand.CanExecute(null)).IsFalse();
        await Assert.That(test.Launcher.Opened).IsEquivalentTo([UpdateAddresses.Releases]);
    }

    [Test]
    public async Task Each_state_offers_its_own_buttons()
    {
        using var test = new TestServices();
        using var updates = new UpdatesViewModel(test.Services);

        foreach (var (state, buttons) in new[]
        {
            ("none", ""), ("newest", ""), ("no-answer", ""), ("no-key", ""),
            ("out", "skip download"), ("downloading", "stop"), ("ready", "skip restart"), ("refused", "skip download page"), ("gone", "skip download"),
            ("not-trusted", "page"), ("not-readable", "page"), ("mac", "skip fetch"),
            ("not-here", "skip restart page"), ("in-use", "skip restart page"), ("not-installed", "skip restart page"), ("settings-not-copied", "skip restart"), ("put-back", "log"),
        })
        {
            test.Services.Updates.Show(UpdateExamples.Find(state)!, isFound: false);
            var shown = new[]
            {
                (updates.CanSkip, "skip"), (updates.CanDownload, "download"), (updates.CanStop, "stop"),
                (updates.CanRestart, "restart"), (updates.CanFetch, "fetch"), (updates.ProblemHasPage, "page"), (updates.ProblemHasLog, "log"),
            };
            await Assert.That(string.Join(' ', shown.Where(b => b.Item1).Select(b => b.Item2))).IsEqualTo(buttons).Because(state);
        }
    }

    [Test]
    public async Task Settings_that_did_not_come_back_are_said_in_the_card()
    {
        using var test = new TestServices();
        using var updates = new UpdatesViewModel(test.Services);
        test.Services.Updates.Show(UpdateExamples.Find("put-back")!, isFound: false);
        var without = updates.ProblemDetail;
        test.Services.Updates.Show(UpdateExamples.Find("put-back-settings")!, isFound: false);

        await Assert.That(updates.ProblemDetail).IsEqualTo(without + " Your settings from before could not be put back: they are as that version left them.");
    }

    /// <summary>Fixture mode with a published copy: it shows what an ordinary start shows, and has nothing that touches the program's folder.</summary>
    [Test]
    public async Task A_start_that_takes_no_part_in_updates_shows_the_button_and_has_no_exchange()
    {
        using var test = new TestServices();
        var services = test.Services;
        using var updates = AppServices.CreateUpdates(services.Settings, services.Paths, UpdateClient.Offline(services.Time), isRelease: true, start: null, services.Time, services.Log);

        await Assert.That((updates.CanInstall, updates.Swap)).IsEqualTo((true, null));
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Restart_asks_first_and_not_now_leaves_everything(bool confirms)
    {
        using var test = new TestServices();
        using var updates = new UpdatesViewModel(test.Services);
        test.Services.Updates.Show(UpdateExamples.Find("ready")!, isFound: false);
        var was = test.Services.Updates.State;

        var restart = updates.RestartCommand.ExecuteAsync(null);
        var question = await test.Services.Actions.WhenConfirmingAsync();
        await Assert.That((question.Title, question.CancelText)).IsEqualTo(("Restart and update to 9.2.0?", "Not now"));
        if (confirms)
        {
            test.Services.Actions.Confirm();
        }
        else
        {
            test.Services.Actions.Cancel();
        }

        await restart;

        // Also with a yes: a copy built from the source has nothing that could replace it.
        await Assert.That(test.Services.Updates.Swap).IsNull();
        await Assert.That(test.Services.Updates.State).IsEqualTo(was);
    }

    [Test]
    public async Task The_switches_are_saved_and_by_default_it_looks_and_does_not_download()
    {
        using var test = new TestServices();
        using var updates = new UpdatesViewModel(test.Services);
        await Assert.That((updates.Looks, updates.DownloadsByItself)).IsEqualTo((true, false));

        (updates.Looks, updates.DownloadsByItself) = (false, true);

        await Assert.That(test.Services.Settings.Current.Updates!.Look).IsFalse();
        await Assert.That(test.Services.Settings.Current.Updates!.Download).IsTrue();
    }

    [Test]
    public async Task Invented_states_are_shown_in_fixture_mode_only()
    {
        using var test = new TestServices();
        using var settings = new SettingsViewModel(test.Services, new RecordingNavigator());

        await Assert.That(settings.StartAction("update:ready")).IsFalse();
        await Assert.That(test.Services.Updates.HasOffer).IsFalse();
    }

    [Test]
    public async Task What_could_not_be_checked_leads_to_the_versions_not_to_an_older_offer()
    {
        using var test = new TestServices();
        using var updates = new UpdatesViewModel(test.Services);
        var offered = UpdateExamples.Find("out")!;

        test.Services.Updates.Show(offered with { Problem = UpdateProblem.NotTrusted }, isFound: false);
        await updates.OpenProblemPageCommand.ExecuteAsync(null);
        test.Services.Updates.Show(offered with { Problem = UpdateProblem.NotAsPublished }, isFound: false);
        await updates.OpenProblemPageCommand.ExecuteAsync(null);

        await Assert.That(test.Launcher.Opened).IsEquivalentTo([UpdateAddresses.Releases, UpdateAddresses.Page(offered.Offer!.Version)]);
    }

    [Test]
    public async Task This_build_is_not_marked_as_a_release() =>
        await Assert.That(AppVersion.IsRelease).IsFalse();
}
