using System.Diagnostics;
using DevOpsDeck.App.Shared.Updates;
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
        ("put back the old exe", "1.1.0", DidNotStart),
        ("put back the settings", "1.1.0", DidNotStart),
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

        await Assert.That(trial.Said[^1]).StartsWith("1.2.0 box: DevOpsDeck 1.2.0 does not start on this computer, and 1.1.0 could not be put back.");
        await Assert.That((trial.InPlace, trial.State!.Step)).IsEqualTo(("1.2.0", SwapStep.Replacing));
        await Assert.That(trial.Broken()).IsEmpty();
    }

    [Test]
    public async Task Without_an_installer_the_app_stays_open()
    {
        using var trial = new SwapTrial("no-installer");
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
