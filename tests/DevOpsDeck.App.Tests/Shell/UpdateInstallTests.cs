using System.Diagnostics;
using DevOpsDeck.App.Shared.Updates;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Enums;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>
/// The exchange of the exe with real processes: whatever cuts it short, there is an exe with all its own files, the next
/// start opens a window and says what happened, and the person's data is as it was.
/// </summary>
[RunOn(OS.Windows)]
public class UpdateInstallTests
{
    private const string Click = "kind=review-requested&item=pullrequest:4821";
    private const string OtherClick = "kind=review-requested&item=pullrequest:4822";
    private const string Interrupted = nameof(SwapOutcome.None);
    private const string DidNotStart = nameof(SwapOutcome.DidNotStart);

    // Each change in its order, the version that the person gets after a cut there, and what it tells. A new change is cut
    // here too: the tests that compare all steps fail until it is in.
    private static readonly (string Step, string Version, string? Tells)[] _install =
    [
        ("unpacking", "1.1.0", null),
        ("prepared", "1.1.0", Interrupted),
        ("kept the old exe", "1.1.0", Interrupted),
        ("brought the new exe", "1.1.0", Interrupted),
        ("copied the settings", "1.1.0", Interrupted),
        ("replacing", "1.1.0", Interrupted),
        ("placed the new exe", "1.2.0", null),
    ];

    private static readonly (string Step, string Version, string? Tells)[] _confirm =
    [
        ("confirmed", "1.2.0", null),
        ("cleaned the old folder", "1.2.0", null),
        ("cleaned the new folder", "1.2.0", null),
        ("cleaned up", "1.2.0", null),
    ];

    private static readonly (string Step, string Version, string? Tells)[] _back =
    [
        ("decided to put back", "1.1.0", DidNotStart),
        ("put back the settings", "1.1.0", DidNotStart),
        ("put back the old exe", "1.1.0", DidNotStart),
        ("ended", "1.1.0", DidNotStart),
        // Told already: the next start says it no more.
        ("cleaned the old folder", "1.1.0", null),
        ("cleaned the new folder", "1.1.0", null),
        ("cleaned up", "1.1.0", null),
    ];

    public static IEnumerable<(string Step, string Version, string? Tells)> Install() => [.. _install, .. _confirm];

    // A version that does not start: once its exe is in place, the old one comes back by itself.
    public static IEnumerable<(string Step, string Version, string? Tells)> Back() =>
        [.. _install.Select(s => s.Version == "1.2.0" ? (s.Step, "1.1.0", DidNotStart) : s), .. _back];

    [Test]
    public async Task The_new_version_takes_the_place_and_opens_where_it_was_asked_for()
    {
        using var trial = new SwapTrial();
        trial.Update();
        await trial.UntilSaidAsync("1.2.0 up");
        await trial.CloseAsync();

        await Assert.That(trial.Said).IsEquivalentTo(
            ["1.1.0 started update close", "1.1.0 up", "1.1.0 Prepared", "1.2.0 started --view settings --action tab:about", "1.2.0 up"]);
        await Assert.That(trial.Steps).IsEquivalentTo(Install().Select(s => s.Step));
        await SameDataAsync(trial, "1.2.0");
    }

    [Test]
    [MethodDataSource(nameof(Install))]
    public Task Cut_at_any_step_the_next_start_is_a_whole_version(string step, string version, string? tells) =>
        StartsAfterACutAsync("ok", step, version, tells);

    [Test]
    [MethodDataSource(nameof(Back))]
    public Task Cut_at_any_step_of_a_version_that_does_not_start_the_old_one_comes_back(string step, string version, string? tells) =>
        StartsAfterACutAsync("newer-settings", step, version, tells);

    [Test]
    public async Task A_cut_exchange_goes_on_in_a_folder_that_was_moved()
    {
        using var trial = new SwapTrial().With("SWAP_CUT_AT", "placed the new exe");
        trial.Update();
        await trial.UntilCutAsync();
        await trial.CloseAsync();
        trial.Move();
        using var start = trial.Start();
        await trial.UntilSaidAsync("1.2.0 up");
        await trial.CloseAsync();

        await SameDataAsync(trial, "1.2.0");
    }

    [Test]
    [Arguments("crash")]
    [Arguments("hang")]
    [Arguments("newer-settings")]
    public async Task A_version_that_fails_twice_is_put_back(string next)
    {
        using var trial = new SwapTrial(next).With("SWAP_START", next == "hang" ? "3" : "60");
        trial.Update();
        await trial.UntilSaidAsync("1.1.0 tells DidNotStart");
        await trial.CloseAsync();

        if (next != "hang")
        {
            // On a busy computer the limit ends the hanging one before it has done anything.
            await Assert.That(trial.Steps).IsEquivalentTo(Back().Select(s => s.Step));
            await Assert.That(Starts(trial)).IsEqualTo(2);
        }

        await SameDataAsync(trial, "1.1.0");
    }

    /// <summary>A window that opens is not yet a version that works: it has to stay for a while.</summary>
    [Test]
    public async Task A_version_that_fails_after_its_window_opened_is_put_back()
    {
        using var trial = new SwapTrial("crash-later");
        trial.Update();
        await trial.UntilSaidAsync("1.2.0 up");
        await Assert.That(trial.State!.Step).IsEqualTo(SwapStep.Replacing);
        trial.GoOn();
        await trial.UntilSaidAsync("1.1.0 tells DidNotStart");
        await trial.CloseAsync();

        await Assert.That(trial.Said.Count(l => l == "1.2.0 up")).IsEqualTo(2);
        await SameDataAsync(trial, "1.1.0");
    }

    [Test]
    public async Task One_that_the_person_closes_before_that_works()
    {
        using var trial = new SwapTrial("close-soon").With("SWAP_WAIT_AT", "kept the old exe");
        trial.Update();
        await trial.UntilAsync(() => trial.Steps.Contains("kept the old exe"), "the installer");
        using var click = trial.Start("click", Click);
        await click.WaitForExitAsync().WaitAsync(Wait.Limit);
        trial.GoOn();
        await trial.UntilAsync(() => trial.State?.Step == SwapStep.Installed, "the end");
        await trial.CloseAsync();

        await Assert.That(Starts(trial)).IsEqualTo(1);
        await Assert.That(trial.InPlace).IsEqualTo("1.2.0");
    }

    /// <summary>The limit is for the window: a version whose window is there is the person's, and only they end it. It takes as long as the limit, in which a busy computer has to open the window.</summary>
    [Test]
    public async Task A_version_whose_window_opened_is_never_ended()
    {
        using var trial = new SwapTrial("hang-later").With("SWAP_START", "8");
        trial.Update();
        await trial.UntilSaidAsync("1.2.0 is still there");
        await Assert.That((Starts(trial), trial.State!.Step)).IsEqualTo((1, SwapStep.Replacing));
        await trial.CloseAsync();

        await Assert.That(trial.State!.Step).IsEqualTo(SwapStep.Installed);
        await Assert.That(trial.Said.Any(l => l.StartsWith("1.1.0 tells", StringComparison.Ordinal))).IsFalse();
    }

    /// <summary>The person's own start is as good to judge the version by as the installer's.</summary>
    [Test]
    [Arguments("crash")]
    [Arguments("hang")]
    public async Task A_start_by_the_person_that_was_faster_is_watched_too(string next)
    {
        using var trial = new SwapTrial(next).With("SWAP_START", "5").With("SWAP_SLOW", "1.2.0");
        trial.Update();
        await trial.UntilSaidAsync("1.2.0 is slow");
        using var start = trial.Start();
        await trial.UntilAsync(() => Starts(trial) == 1, "the person's start");
        trial.GoOn();
        await trial.UntilSaidAsync("1.1.0 tells DidNotStart");
        await trial.CloseAsync();

        await SameDataAsync(trial, "1.1.0");
    }

    [Test]
    public async Task A_start_by_the_person_while_the_new_version_hangs_changes_nothing()
    {
        using var trial = new SwapTrial("hang").With("SWAP_START", "5");
        trial.Update();
        await trial.UntilAsync(() => Starts(trial) == 1, "the new version");
        using var start = trial.Start();
        await start.WaitForExitAsync().WaitAsync(Wait.Limit);
        await trial.UntilSaidAsync("1.1.0 tells DidNotStart");
        await trial.CloseAsync();

        await SameDataAsync(trial, "1.1.0");
    }

    /// <summary>A virus scanner took the new exe out of its place: the old one is whole, and nothing else is there to start.</summary>
    [Test]
    public async Task A_new_exe_that_is_gone_does_not_stop_the_old_one()
    {
        using var trial = new SwapTrial("crash-later");
        trial.Update();
        await trial.UntilSaidAsync("1.2.0 up");
        // A running exe can be renamed, not deleted.
        File.Move(Path.Combine(trial.Program, AppFiles.Exe), Path.Combine(trial.Program, "taken"));
        trial.GoOn();
        await trial.UntilSaidAsync("1.1.0 tells DidNotStart");
        await trial.CloseAsync();
        File.Delete(Path.Combine(trial.Program, "taken"));

        await Assert.That(Starts(trial)).IsEqualTo(1);
        await SameDataAsync(trial, "1.1.0");
    }

    [Test]
    [Arguments("prepared")]
    [Arguments("brought the new exe")]
    public async Task An_old_exe_that_is_gone_does_not_stop_the_new_one(string gone)
    {
        using var trial = new SwapTrial().With("SWAP_WAIT_AT", gone);
        trial.Update();
        await trial.UntilAsync(() => trial.Steps.Contains(gone), gone);
        File.Move(Path.Combine(trial.Program, AppFiles.Exe), Path.Combine(trial.Program, "taken"));
        trial.GoOn();
        await trial.UntilSaidAsync("1.2.0 up");
        await trial.CloseAsync();
        File.Delete(Path.Combine(trial.Program, "taken"));

        await SameDataAsync(trial, "1.2.0");
    }

    /// <summary>The disk takes no more once all that needs much room is on it.</summary>
    [Test]
    [Arguments("copied the settings", null)]
    [Arguments("replacing", nameof(SwapOutcome.NotWritten))]
    public async Task A_disk_that_refuses_the_state_or_the_rename_leaves_the_old_version(string after, string? tells)
    {
        using var trial = new SwapTrial().With("SWAP_WAIT_AT", after).With("SWAP_DISK", "0.2");
        trial.Update();
        await trial.UntilAsync(() => trial.Steps.Contains(after), after);
        // A folder with the name of the file that is written, or another program that holds the exe.
        var inTheWay = Path.Combine(trial.Program, SwapFile.Name + ".part");
        using (var held = tells is null ? null : new FileStream(Path.Combine(trial.Program, AppFiles.Exe), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            if (tells is null)
            {
                Directory.CreateDirectory(inTheWay);
            }

            trial.GoOn();
            await trial.UntilSaidAsync("1.1.0 up", times: 2);
        }

        await trial.CloseAsync();
        if (tells is null)
        {
            // Nothing could be noted. It is told by the first start that can.
            Directory.Delete(inTheWay);
        }

        trial.Without("SWAP_DISK");
        await RunOnceAsync(trial);
        await Assert.That(trial.Said.Where(l => l.Contains(" tells ", StringComparison.Ordinal))).IsEquivalentTo([$"1.1.0 tells {tells ?? Interrupted}"]);
        await SameDataAsync(trial, "1.1.0");
    }

    /// <summary>What a later version may write says nothing to this one: it starts, and changes and deletes nothing.</summary>
    [Test]
    [Arguments("\"step\": \"Replacing\"", "\"step\": \"Mending\"")]
    [Arguments("\"outcome\": \"None\"", "\"outcome\": \"TooWarm\"")]
    public async Task An_unknown_step_or_outcome_is_left_alone(string known, string later)
    {
        using var trial = new SwapTrial().With("SWAP_CUT_AT", "replacing");
        trial.Update();
        await trial.UntilCutAsync();
        await trial.CloseAsync();
        var file = Path.Combine(trial.Program, SwapFile.Name);
        var text = (await File.ReadAllTextAsync(file)).Replace(known, later, StringComparison.Ordinal);
        await Assert.That(text).Contains(later);
        await File.WriteAllTextAsync(file, text);
        var before = Directory.GetFiles(trial.Program, "*", SearchOption.AllDirectories);
        await RunOnceAsync(trial);

        await Assert.That(await File.ReadAllTextAsync(file)).IsEqualTo(text);
        await Assert.That(Directory.GetFiles(trial.Program, "*", SearchOption.AllDirectories)).IsEquivalentTo(before);
        await Assert.That(trial.Said.Any(l => l.Contains(" tells ", StringComparison.Ordinal))).IsFalse();
    }

    /// <summary>A state that is there and cannot be read says nothing: the version may be watched all the same.</summary>
    [Test]
    public async Task A_new_version_that_cannot_read_the_state_says_all_the_same_that_it_works()
    {
        using var trial = new SwapTrial().With("SWAP_WAIT_AT", "placed the new exe").With("SWAP_DISK", "0.2").With("SWAP_START", "5");
        trial.Update();
        await trial.UntilAsync(() => trial.Steps.Contains("placed the new exe"), "the new exe");
        using (new FileStream(Path.Combine(trial.Program, SwapFile.Name), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            trial.GoOn();
            await trial.UntilSaidAsync("1.2.0 up");
        }

        await trial.CloseAsync();
        trial.Without("SWAP_DISK");
        await RunOnceAsync(trial);

        // Two starts: the update's and the last one's. None was ended, and nothing was put back.
        await Assert.That(trial.Said.Any(l => l.Contains(" tells ", StringComparison.Ordinal))).IsFalse();
        await Assert.That(trial.InPlace).IsEqualTo("1.2.0");
    }

    /// <summary>The start that finds a cut update gives way to the installer, and with it what it was started for.</summary>
    [Test]
    public async Task The_click_of_the_start_that_finds_a_cut_update_is_given_on()
    {
        using var trial = new SwapTrial().With("SWAP_CUT_AT", "placed the new exe");
        trial.Update();
        await trial.UntilCutAsync();
        await trial.CloseAsync();
        using var click = trial.Start("click", Click);
        await trial.UntilSaidAsync($"1.2.0 received {Click}");
        await trial.CloseAsync();

        await Assert.That(trial.Said.Count(l => l.EndsWith("received " + Click, StringComparison.Ordinal))).IsEqualTo(1);
        await SameDataAsync(trial, "1.2.0");
    }

    /// <summary>That start holds the one instance's place until the installer is ready, and takes what comes for it.</summary>
    [Test]
    public async Task A_click_while_that_start_gives_way_is_given_on_too()
    {
        using var trial = new SwapTrial().With("SWAP_CUT_AT", "placed the new exe");
        trial.Update();
        await trial.UntilCutAsync();
        await trial.CloseAsync();
        // What closed the last ones would let this one go on at once.
        trial.Hold();
        using var first = trial.With("SWAP_HOLD", "1").Start("click", Click);
        await trial.UntilSaidAsync("1.2.0 gets ready");
        using var second = trial.Start("click", OtherClick);
        await second.WaitForExitAsync().WaitAsync(Wait.Limit);
        await Assert.That(trial.Said).Contains("1.2.0 handed over");
        trial.GoOn();
        await trial.UntilSaidAsync($"1.2.0 received {Click}");
        await trial.UntilSaidAsync($"1.2.0 received {OtherClick}");
        await trial.CloseAsync();

        await Assert.That(trial.Said.Count(l => l.Contains(" received kind", StringComparison.Ordinal))).IsEqualTo(2);
        await SameDataAsync(trial, "1.2.0");
    }

    [Test]
    public async Task One_failure_does_not_put_it_back()
    {
        using var trial = new SwapTrial("crash-once");
        trial.Update();
        await trial.UntilSaidAsync("1.2.0 up");
        await trial.CloseAsync();

        await Assert.That(Starts(trial)).IsEqualTo(2);
        await SameDataAsync(trial, "1.2.0");
    }

    [Test]
    [Arguments("leave")]
    [Arguments("sign-out")]
    public async Task An_end_that_says_nothing_of_the_version_leaves_it_to_the_next_start(string next)
    {
        using var trial = new SwapTrial(next);
        trial.Update();
        for (var starts = 1; starts <= 3; starts++)
        {
            await trial.UntilAsync(() => Starts(trial) == starts, "a start of the new version");
            await trial.CloseAsync();
            await Assert.That((trial.InPlace, trial.State!.Step)).IsEqualTo(("1.2.0", SwapStep.Replacing));
            using var start = trial.Start();
        }

        await trial.UntilAsync(() => Starts(trial) == 4, "the last start");
        await trial.CloseAsync();
        await Assert.That(trial.Broken()).IsEmpty();
    }

    [Test]
    public async Task Settings_that_cannot_be_read_are_not_copied_over_a_good_copy()
    {
        using var trial = new SwapTrial("crash");
        await File.WriteAllTextAsync(trial.SettingsFile, "{ damaged");
        await File.WriteAllTextAsync(trial.SettingsFile + ".before-update", SwapTrial.Settings);
        trial.Update();
        await trial.UntilSaidAsync("1.1.0 tells DidNotStart");
        await trial.CloseAsync();

        await Assert.That(await File.ReadAllTextAsync(trial.SettingsFile)).IsEqualTo("{ damaged");
        await Assert.That(await File.ReadAllTextAsync(trial.SettingsFile + ".before-update")).IsEqualTo(SwapTrial.Settings);
    }

    /// <summary>A click taken meanwhile reaches the version that stays, not one that fails and would take it along.</summary>
    [Test]
    [Arguments("crash-once", "1.2.0")]
    [Arguments("crash", "1.1.0")]
    public async Task A_click_meanwhile_outlives_a_version_that_fails(string behaviour, string stays)
    {
        using var trial = new SwapTrial(behaviour).With("SWAP_WAIT_AT", "kept the old exe");
        trial.Update();
        await trial.UntilAsync(() => trial.Steps.Contains("kept the old exe"), "the installer");
        using var click = trial.Start("click", Click);
        await click.WaitForExitAsync().WaitAsync(Wait.Limit);
        trial.GoOn();
        await trial.UntilSaidAsync($"{stays} received {Click}");
        await trial.CloseAsync();

        await Assert.That(trial.Said.Count(l => l.EndsWith(Click, StringComparison.Ordinal))).IsEqualTo(1);
        await SameDataAsync(trial, stays);
    }

    /// <summary>It opens with the window, not only once the version is known to work.</summary>
    [Test]
    public async Task A_click_meanwhile_does_not_wait_until_the_version_has_shown_that_it_works()
    {
        using var trial = new SwapTrial("hang-later").With("SWAP_WAIT_AT", "kept the old exe");
        trial.Update();
        await trial.UntilAsync(() => trial.Steps.Contains("kept the old exe"), "the installer");
        using var click = trial.Start("click", Click);
        await click.WaitForExitAsync().WaitAsync(Wait.Limit);
        trial.GoOn();
        await trial.UntilSaidAsync($"1.2.0 received {Click}");

        await Assert.That(trial.State!.Step).IsEqualTo(SwapStep.Replacing);
        await trial.CloseAsync();
    }

    /// <summary>A click comes once: a start that took it to hand it over, and found nobody, opens it itself.</summary>
    [Test]
    public async Task A_start_that_cannot_hand_over_keeps_what_it_was_asked_for()
    {
        var identity = $"DevOpsDeck.SwapTrial.{Guid.NewGuid():N}";
        using var running = SingleInstance.TryClaim(identity);
        var asked = 0;
        var start = new AppStart(Environment.ProcessPath!, "1.1.0", isRelease: false, "settings.json", identity, _ => { });

        var code = start.Run(() => $"{++asked}", _ => false, () => null, () => 7);

        await Assert.That((code, asked)).IsEqualTo((7, 1));
        await Assert.That(string.Join(' ', start.Asked)).IsEqualTo("1");
    }

    [Test]
    public async Task Starts_and_a_click_meanwhile_end_in_the_one_new_window()
    {
        using var trial = new SwapTrial().With("SWAP_WAIT_AT", "kept the old exe");
        trial.Update();
        await trial.UntilAsync(() => trial.Steps.Contains("kept the old exe"), "the installer");
        using var one = trial.Start();
        using var click = trial.Start("click", Click);
        await Task.WhenAll(one.WaitForExitAsync(), click.WaitForExitAsync()).WaitAsync(Wait.Limit);
        await trial.UntilAsync(() => trial.Steps.Contains("took a click"), "the click");
        trial.GoOn();
        await trial.UntilSaidAsync($"1.2.0 received {Click}");
        await trial.CloseAsync();

        await Assert.That(trial.Said.Count(l => l == "1.1.0 handed over")).IsEqualTo(2);
        await Assert.That((trial.Said.Count(l => l == "1.1.0 up"), trial.Said.Count(l => l == "1.2.0 up"))).IsEqualTo((1, 1));
        await SameDataAsync(trial, "1.2.0");
    }

    [Test]
    [Arguments("runs elsewhere", nameof(SwapOutcome.InUse))]
    [Arguments("read-only exe", nameof(SwapOutcome.NotWritten))]
    [Arguments("full disk", nameof(SwapOutcome.NotWritten))]
    public async Task An_exe_that_cannot_be_replaced_stays_and_the_person_is_told(string why, string outcome)
    {
        using var trial = new SwapTrial().With("SWAP_CLOSE", "1").With("SWAP_DISK", "0.2");
        var exe = Path.Combine(trial.Program, AppFiles.Exe);
        switch (why)
        {
            case "runs elsewhere":
                // Another person's, or another session's: it is no part of this one's single instance.
                using (trial.With("SWAP_IDENTITY", $"DevOpsDeck.SwapTrial.{Guid.NewGuid():N}").Start())
                {
                    await trial.UntilSaidAsync("1.1.0 up");
                }

                trial.Without("SWAP_IDENTITY");
                break;
            case "read-only exe":
                File.SetAttributes(exe, FileAttributes.ReadOnly);
                break;
            default:
                trial.With("SWAP_FAIL_AT", "brought the new exe");
                break;
        }

        trial.Update();
        await trial.UntilSaidAsync($"1.1.0 tells {outcome}");
        await trial.CloseAsync();
        File.SetAttributes(exe, FileAttributes.Normal);
        // On a busy computer the short limits may leave the deleting to the next start.
        trial.Without("SWAP_FAIL_AT");
        trial.Without("SWAP_DISK");
        await RunOnceAsync(trial);

        await SameDataAsync(trial, "1.1.0");
    }

    [Test]
    public async Task When_the_old_version_cannot_be_put_back_the_person_is_told()
    {
        using var trial = new SwapTrial("crash").With("SWAP_FAIL_AT", "decided to put back");
        trial.Update();
        await trial.UntilAsync(() => trial.Said.Any(l => l.Contains(" box: ", StringComparison.Ordinal)), "the message");
        await trial.CloseAsync();

        await Assert.That(trial.Said[^1]).StartsWith("1.2.0 box: DevOpsDeck 1.2.0 fails on this computer, and 1.1.0 could not be put back.");
        await Assert.That((trial.InPlace, trial.State!.Step)).IsEqualTo(("1.2.0", SwapStep.Replacing));
        await Assert.That(trial.Broken()).IsEmpty();
    }

    /// <summary>While the message is open nothing is held: a start opens a window, and what was taken before is given to it.</summary>
    [Test]
    public async Task A_message_that_is_open_is_in_nobodys_way()
    {
        using var trial = new SwapTrial("crash").With("SWAP_WAIT_AT", "kept the old exe").With("SWAP_FAIL_AT", "decided to put back").With("SWAP_BOX", "1");
        trial.Update();
        await trial.UntilAsync(() => trial.Steps.Contains("kept the old exe"), "the installer");
        using var before = trial.Start("click", Click);
        await before.WaitForExitAsync().WaitAsync(Wait.Limit);
        trial.GoOn();
        await trial.UntilAsync(() => trial.Said.Any(l => l.Contains(" box: ", StringComparison.Ordinal)), "the message");

        // What was in the way of putting it back is gone. The first installer still runs, from the new version's folder.
        trial.Without("SWAP_FAIL_AT");
        trial.With("SWAP_DISK", "1");
        using var meanwhile = trial.Start("click", OtherClick);
        await trial.UntilSaidAsync($"1.1.0 received {OtherClick}");
        trial.CloseBox();
        await trial.UntilSaidAsync($"1.1.0 received {Click}");
        await trial.CloseAsync();
        trial.Without("SWAP_DISK");
        await RunOnceAsync(trial);

        await SameDataAsync(trial, "1.1.0");
    }

    /// <summary>The settings are back already when the exe cannot follow: the version that stays keeps those it left.</summary>
    [Test]
    public async Task A_new_version_that_stays_keeps_its_settings()
    {
        using var trial = new SwapTrial("newer-settings").With("SWAP_FAIL_AT", "put back the settings");
        trial.Update();
        await trial.UntilAsync(() => trial.Said.Any(l => l.Contains(" box: ", StringComparison.Ordinal)), "the message");
        await trial.CloseAsync();

        await Assert.That((trial.InPlace, trial.State!.Step)).IsEqualTo(("1.2.0", SwapStep.Replacing));
        await Assert.That(await File.ReadAllTextAsync(trial.SettingsFile)).Contains("1.2.0");
        trial.Without("SWAP_FAIL_AT");
        using var start = trial.Start();
        await trial.UntilSaidAsync("1.1.0 tells DidNotStart");
        await trial.CloseAsync();
        await SameDataAsync(trial, "1.1.0");
    }

    /// <summary>It would wait for that one for as long as it is open: the next start here finishes it.</summary>
    [Test]
    public async Task While_an_app_of_another_folder_is_open_it_ends_and_says_so()
    {
        using var trial = new SwapTrial("crash").With("SWAP_CLOSE", "1").With("SWAP_SLOW", "1.2.0");
        trial.Update();
        await trial.UntilSaidAsync("1.2.0 is slow");
        using (trial.TakePlace())
        {
            trial.GoOn();
            await trial.UntilAsync(() => trial.Said.Any(l => l.Contains(" box: ", StringComparison.Ordinal)), "the message");
            await trial.CloseAsync();
        }

        await Assert.That(trial.Said[^1]).StartsWith("1.2.0 box: DevOpsDeck 1.2.0 fails on this computer, and another DevOpsDeck is open.");
        await Assert.That(Starts(trial)).IsEqualTo(2);
        trial.Without("SWAP_CLOSE");
        trial.Without("SWAP_SLOW");
        using var start = trial.Start();
        await trial.UntilSaidAsync("1.1.0 tells DidNotStart");
        await trial.CloseAsync();
        await SameDataAsync(trial, "1.1.0");
    }

    [Test]
    public async Task A_version_that_works_in_another_session_is_not_put_back_and_nothing_is_said()
    {
        using var trial = new SwapTrial("crash-later");
        trial.Update();
        await trial.UntilSaidAsync("1.2.0 up");
        new SwapFile(trial.Program).Write(trial.State! with { Step = SwapStep.Installed });
        trial.GoOn();
        await trial.UntilSaidAsync("1.2.0 up", times: 2);
        await trial.CloseAsync();

        await Assert.That((trial.InPlace, trial.State!.Step)).IsEqualTo(("1.2.0", SwapStep.Installed));
        await Assert.That(trial.Said.Any(l => l.Contains(" box: ", StringComparison.Ordinal))).IsFalse();
    }

    /// <summary>A scanner takes the old exe too, just as it is back.</summary>
    [Test]
    public async Task An_old_version_that_does_not_start_after_it_was_put_back_is_said()
    {
        using var trial = new SwapTrial("crash").With("SWAP_WAIT_AT", "put back the old exe").With("SWAP_DISK", "0.2");
        trial.Update();
        await trial.UntilAsync(() => trial.Steps.Contains("put back the old exe"), "the old exe");
        File.Move(Path.Combine(trial.Program, AppFiles.Exe), Path.Combine(trial.Program, "taken"));
        trial.GoOn();
        await trial.UntilAsync(() => trial.Said.Any(l => l.Contains(" box: ", StringComparison.Ordinal)), "the message");
        await trial.CloseAsync();

        await Assert.That(trial.Said[^1]).StartsWith("1.2.0 box: DevOpsDeck could not be started: its file is gone or blocked");
        File.Move(Path.Combine(trial.Program, "taken"), Path.Combine(trial.Program, AppFiles.Exe));
        trial.Without("SWAP_DISK");
        await RunOnceAsync(trial);
        await Assert.That(trial.Said).Contains("1.1.0 tells DidNotStart");
        await SameDataAsync(trial, "1.1.0");
    }

    /// <summary>Settings that are there and cannot be copied: the new version must not come in over them.</summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Without_a_copy_of_the_settings_nothing_is_replaced(bool isLocked)
    {
        using var trial = new SwapTrial().With("SWAP_WAIT_AT", "brought the new exe").With("SWAP_DISK", "0.2");
        trial.Update();
        await trial.UntilAsync(() => trial.Steps.Contains("brought the new exe"), "the new exe");
        var inTheWay = trial.SettingsFile + ".before-update.part";
        using (isLocked ? new FileStream(trial.SettingsFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None) : null)
        {
            if (!isLocked)
            {
                Directory.CreateDirectory(inTheWay);
            }

            trial.GoOn();
            await trial.UntilSaidAsync("1.1.0 tells SettingsNotCopied");
        }

        await trial.CloseAsync();
        trial.Without("SWAP_DISK");
        await RunOnceAsync(trial);

        await Assert.That(trial.Steps).DoesNotContain("copied the settings");
        await Assert.That(trial.Steps).DoesNotContain("placed the new exe");
        await SameDataAsync(trial, "1.1.0");
    }

    [Test]
    public async Task Settings_that_cannot_be_put_back_are_said_and_never_come_later()
    {
        const string Newer = """{ "theme": "Light" }""";
        const string Own = """{ "theme": "System" }""";
        using var trial = new SwapTrial("crash-later").With("SWAP_DISK", "0.2");
        trial.Update();
        await trial.UntilSaidAsync("1.2.0 up");
        await File.WriteAllTextAsync(trial.SettingsFile, Newer);
        var inTheWay = trial.SettingsFile + ".part";
        Directory.CreateDirectory(inTheWay);
        trial.GoOn();
        await trial.UntilSaidAsync("1.1.0 tells DidNotStart and new settings");
        await trial.CloseAsync();
        await Assert.That(await File.ReadAllTextAsync(trial.SettingsFile)).IsEqualTo(Newer);

        Directory.Delete(inTheWay);
        await File.WriteAllTextAsync(trial.SettingsFile, Own);
        trial.Without("SWAP_DISK");
        await RunOnceAsync(trial);
        await Assert.That(await File.ReadAllTextAsync(trial.SettingsFile)).IsEqualTo(Own);
        await Assert.That(trial.Wrong("1.1.0")).IsEmpty();
    }

    /// <summary>The settings are back before the old exe is, so a start that ends the update has none to write over the person's.</summary>
    [Test]
    public async Task A_start_that_ends_a_cut_put_back_leaves_the_settings()
    {
        const string Own = """{ "theme": "System" }""";
        using var trial = new SwapTrial("newer-settings").With("SWAP_CUT_AT", "put back the old exe");
        trial.Update();
        await trial.UntilCutAsync();
        await trial.CloseAsync();
        await Assert.That(await File.ReadAllTextAsync(trial.SettingsFile)).IsEqualTo(SwapTrial.Settings);
        await File.WriteAllTextAsync(trial.SettingsFile, Own);
        await RunOnceAsync(trial);

        await Assert.That(trial.Said).Contains("1.1.0 tells DidNotStart");
        await Assert.That(await File.ReadAllTextAsync(trial.SettingsFile)).IsEqualTo(Own);
        await Assert.That(File.Exists(trial.SettingsFile + ".before-update")).IsFalse();
    }

    /// <summary>A window speaks for its own process: one that opened and failed says nothing for the start after it.</summary>
    [Test]
    public async Task A_window_that_opened_before_does_not_count_for_a_start_that_hangs()
    {
        using var trial = new SwapTrial("open-then-hang").With("SWAP_START", "8").With("SWAP_SLOW", "1.2.0");
        trial.Update();
        await trial.UntilSaidAsync("1.2.0 is slow");
        using var opens = trial.Start();
        await opens.WaitForExitAsync().WaitAsync(Wait.Limit);
        using var hangs = trial.Start();
        await trial.UntilAsync(() => Starts(trial) == 2, "the start that hangs");
        trial.GoOn();
        await trial.UntilSaidAsync("1.1.0 tells DidNotStart");
        await trial.CloseAsync();

        await SameDataAsync(trial, "1.1.0");
    }

    /// <summary>One that says nothing is given up although its output stays open: the wait itself ends, and the process with it.</summary>
    [Test]
    [Arguments("no-installer")]
    [Arguments("silent-installer")]
    public async Task Without_an_installer_that_answers_the_app_stays_open(string next)
    {
        using var trial = new SwapTrial(next).With("SWAP_READY", "5");
        trial.Update();
        await trial.UntilSaidAsync("1.1.0 NoInstaller");
        await trial.CloseAsync();
        await RunOnceAsync(trial);

        await Assert.That(trial.Said.Any(l => l.Contains("tells", StringComparison.Ordinal))).IsFalse();
        await SameDataAsync(trial, "1.1.0");
    }

    [Test]
    public async Task An_app_that_is_kept_open_installs_nothing_and_can_again()
    {
        using var trial = new SwapTrial();
        trial.Update("stay");
        await trial.UntilSaidAsync("1.1.0 stays");
        await trial.CloseAsync();
        trial.Update();
        await trial.UntilSaidAsync("1.2.0 up");
        await trial.CloseAsync();

        await Assert.That(trial.Said.Any(l => l.Contains("tells", StringComparison.Ordinal))).IsFalse();
        await SameDataAsync(trial, "1.2.0");
    }

    [Test]
    [Arguments("die", false)]
    [Arguments("lose-the-installer", true)]
    public async Task An_installer_without_the_word_does_nothing_and_that_is_told(string then, bool startsAgain)
    {
        using var trial = new SwapTrial();
        trial.Update(then);
        await trial.UntilSaidAsync("1.1.0 Prepared");
        if (!startsAgain)
        {
            await trial.CloseAsync();
            using var start = trial.Start();
        }

        await trial.UntilSaidAsync("1.1.0 tells None");
        await trial.CloseAsync();

        await SameDataAsync(trial, "1.1.0");
    }

    [Test]
    public async Task By_hand_the_installer_does_nothing()
    {
        using var trial = new SwapTrial().With("SWAP_CUT_AT", "prepared");
        trial.Update();
        await trial.UntilCutAsync();
        await trial.CloseAsync();

        // In its place it waits for the word; anywhere else it has no work at all.
        File.Copy(Path.Combine(trial.Program, AppFiles.FolderOf("1.2.0"), AppFiles.Exe), Path.Combine(trial.Program, AppFiles.FolderOf("1.1.0"), AppFiles.Exe));
        foreach (var exe in (string[])[Path.Combine(AppFiles.FolderOf("1.2.0"), AppFiles.Exe), Path.Combine(AppFiles.FolderOf("1.1.0"), AppFiles.Exe), AppFiles.Exe])
        {
            using var installer = trial.StartExe(exe, InstallerProcess.Argument);
            await installer.WaitForExitAsync().WaitAsync(Wait.Limit);
            await Assert.That(installer.ExitCode).IsEqualTo(1);
        }

        await Assert.That(trial.State!.Step).IsEqualTo(SwapStep.Prepared);
        await Assert.That((trial.InPlace, string.Join(' ', trial.Steps))).IsEqualTo(("1.1.0", "unpacking prepared"));
    }

    [Test]
    public async Task A_build_from_the_source_leaves_an_update_alone()
    {
        using var trial = new SwapTrial().With("SWAP_CUT_AT", "placed the new exe");
        trial.Update();
        await trial.UntilCutAsync();
        await trial.CloseAsync();
        trial.With("SWAP_OWN_BUILD", "1");
        using (var installer = trial.StartExe(Path.Combine(AppFiles.FolderOf("1.2.0"), AppFiles.Exe), InstallerProcess.Argument))
        {
            await installer.WaitForExitAsync().WaitAsync(Wait.Limit);
            await Assert.That(installer.ExitCode).IsEqualTo(1);
        }

        await RunOnceAsync(trial);

        await Assert.That(trial.State!.Step).IsEqualTo(SwapStep.Replacing);
        await Assert.That(trial.Steps).DoesNotContain("confirmed");
    }

    [Test]
    public async Task A_version_without_its_files_says_so()
    {
        using var trial = new SwapTrial();
        File.Delete(Path.Combine(trial.Program, AppFiles.FolderOf("1.1.0"), "e_sqlite3.dll"));
        using var start = trial.Start();
        await start.WaitForExitAsync().WaitAsync(Wait.Limit);

        await Assert.That(start.ExitCode).IsEqualTo(1);
        await Assert.That(trial.Said).IsEquivalentTo(
            ["1.1.0 box: DevOpsDeck 1.1.0 needs the file e_sqlite3.dll in the folder DevOpsDeck-1.1.0, and it is not there. Unpack the whole download again."]);
    }

    private static int Starts(SwapTrial trial) => trial.Said.Count(l => l.StartsWith("1.2.0 started", StringComparison.Ordinal));

    private static async Task StartsAfterACutAsync(string next, string step, string version, string? tells)
    {
        using var trial = new SwapTrial(next).With("SWAP_CUT_AT", step);
        trial.Update();
        await trial.UntilCutAsync();
        await Assert.That(trial.Broken()).IsEmpty();

        // The person starts the app once more. It opens, or the window that is open already comes forward.
        var before = trial.Said.Length;
        using var start = trial.Start();
        string? Runs() => trial.Said.Skip(before).FirstOrDefault(l => l.EndsWith(" up", StringComparison.Ordinal) || l.EndsWith(" handed over", StringComparison.Ordinal));
        await trial.UntilAsync(() => Runs() is not null, "a window");
        await Assert.That(Runs()!.Split(' ')[0]).IsEqualTo(version);
        await trial.CloseAsync();

        var told = trial.Said.Skip(before).Where(l => l.Contains(" tells ", StringComparison.Ordinal)).ToList();
        await Assert.That(told).IsEquivalentTo(tells is null ? [] : new[] { $"{version} tells {tells}" });
        await Assert.That(trial.Said.Where(l => l.Contains(" box: ", StringComparison.Ordinal))).IsEmpty();
        await SameDataAsync(trial, version);
    }

    private static async Task RunOnceAsync(SwapTrial trial)
    {
        var ups = trial.Said.Count(l => l.EndsWith(" up", StringComparison.Ordinal));
        using var start = trial.Start();
        await trial.UntilAsync(() => trial.Said.Count(l => l.EndsWith(" up", StringComparison.Ordinal)) > ups, "a window");
        await trial.CloseAsync();
    }

    private static async Task SameDataAsync(SwapTrial trial, string version)
    {
        await Assert.That(trial.Wrong(version)).IsEmpty();
        await Assert.That(await File.ReadAllTextAsync(trial.SettingsFile)).IsEqualTo(SwapTrial.Settings);
        await Assert.That(await File.ReadAllTextAsync(trial.Drafts)).IsEqualTo("the user's words");
    }
}
