using DevOpsDeck.App.Shared.Updates;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Enums;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>
/// The exchange of the program's files with real processes: whatever cuts it short, the next start is a whole version, and
/// the person's data is as it was.
/// </summary>
[RunOn(OS.Windows)]
public class UpdateInstallTests
{
    private const string Click = "kind=review-requested&item=pullrequest:4821";

    // Each change, in its order. A new one is cut here too: the two tests that count them fail until it is in.
    private static readonly string[] _install =
    [
        "kept DevOpsDeck.exe", "kept a.dll", "kept b.dll", "kept c.dll",
        "brought DevOpsDeck.exe", "brought a.dll", "brought b.dll", "brought c.dll", "replacing",
        "placed a.dll", "placed b.dll", "placed c.dll", "placed DevOpsDeck.exe", "placed",
        "copied the settings", "tried",
    ];

    private static readonly string[] _back =
    [
        "decided to put back", "brought back the exe", "put back the exe", "put back a.dll", "put back b.dll", "put back c.dll", "put back the settings", "ended",
    ];

    public static IEnumerable<string> Install() => [.. _install, "confirmed"];

    public static IEnumerable<string> Back() => [.. _install, .. _back];

    [Test]
    public async Task The_new_version_takes_the_place_and_opens_where_it_was_asked_for()
    {
        using var trial = new SwapTrial();
        trial.Update();
        await trial.UntilSaidAsync("1.2.0 up");
        await trial.CloseAsync();

        await Assert.That(trial.Said).IsEquivalentTo(
            ["1.1.0 started update 1.2.0", "1.1.0 up", "1.1.0 Prepared", "1.2.0 started --view settings --action tab:about", "1.2.0 up"]);
        await Assert.That(trial.Steps).IsEquivalentTo(Install());
        await Assert.That(trial.State).IsNull();
        await SameDataAsync(trial, "1.2.0");
    }

    [Test]
    [MethodDataSource(nameof(Install))]
    public async Task Cut_at_any_step_a_whole_version_starts(string step)
    {
        using var trial = new SwapTrial().With("SWAP_CUT_AT", step);
        trial.Update();
        var version = await StartsAfterTheCutAsync(trial);

        await SameDataAsync(trial, version);
    }

    [Test]
    [MethodDataSource(nameof(Back))]
    public async Task Cut_at_any_step_of_a_version_that_does_not_start_the_old_one_comes_back(string step)
    {
        using var trial = new SwapTrial("newer-settings").With("SWAP_CUT_AT", step);
        trial.Update();
        await StartsAfterTheCutAsync(trial);

        await SameDataAsync(trial, "1.1.0");
    }

    [Test]
    [Arguments("crash")]
    [Arguments("leave")]
    [Arguments("hang")]
    [Arguments("newer-settings")]
    public async Task A_version_that_does_not_get_to_its_first_frame_is_put_back(string next)
    {
        using var trial = new SwapTrial(next).With("SWAP_START", next == "hang" ? "3" : "60");
        trial.Update();
        await trial.UntilSaidAsync("1.1.0 up", times: 2);
        await trial.CloseAsync();

        await Assert.That(trial.State!.Outcome).IsEqualTo(SwapOutcome.DidNotStart);
        if (next != "hang")
        {
            // On a busy computer the limit ends the hanging one before it has done anything.
            await Assert.That(trial.Steps).IsEquivalentTo(Back());
            await Assert.That(trial.Said.Count(l => l.StartsWith("1.2.0 started", StringComparison.Ordinal))).IsEqualTo(1);
        }

        await SameDataAsync(trial, "1.1.0");
    }

    [Test]
    public async Task Settings_that_cannot_be_read_are_not_copied_over_a_good_copy()
    {
        using var trial = new SwapTrial("crash");
        await File.WriteAllTextAsync(trial.SettingsFile, "{ damaged");
        await File.WriteAllTextAsync(trial.SettingsFile + ".before-update", SwapTrial.Settings);
        trial.Update();
        await trial.UntilSaidAsync("1.1.0 up", times: 2);
        await trial.CloseAsync();

        await Assert.That(await File.ReadAllTextAsync(trial.SettingsFile)).IsEqualTo("{ damaged");
        await Assert.That(await File.ReadAllTextAsync(trial.SettingsFile + ".before-update")).IsEqualTo(SwapTrial.Settings);
    }

    [Test]
    public async Task Starts_and_a_click_meanwhile_end_in_the_one_new_window()
    {
        using var trial = new SwapTrial();
        trial.Update();
        await trial.UntilAsync(() => trial.Steps.Contains("kept DevOpsDeck.exe"), "the installer");
        using var one = trial.Start();
        using var two = trial.Start();
        using var click = trial.Start("click", Click);
        await trial.UntilSaidAsync($"1.2.0 received {Click}");
        await Task.WhenAll(one.WaitForExitAsync(), two.WaitForExitAsync(), click.WaitForExitAsync()).WaitAsync(Wait.Limit);
        await trial.CloseAsync();

        await Assert.That(trial.Said.Count(l => l == "1.2.0 up")).IsEqualTo(1);
        await Assert.That(trial.Said.Count(l => l == "1.1.0 up")).IsEqualTo(1);
        await SameDataAsync(trial, "1.2.0");
    }

    [Test]
    [Arguments("runs elsewhere", nameof(SwapOutcome.InUse))]
    [Arguments("read-only file", nameof(SwapOutcome.NotWritten))]
    [Arguments("no room", nameof(SwapOutcome.NotWritten))]
    public async Task A_folder_that_cannot_be_changed_stays_as_it_is(string why, string outcome)
    {
        using var trial = new SwapTrial().With("SWAP_CLOSE", "1").With("SWAP_DISK", "0.2");
        var other = $"DevOpsDeck.SwapTrial.{Guid.NewGuid():N}";
        var blocked = Path.Combine(trial.Program, "c.dll.devopsdeck-new");
        switch (why)
        {
            case "runs elsewhere":
                // Another person's, or another session's: it is no part of this one's single instance.
                using (trial.With("SWAP_IDENTITY", other).Start())
                {
                    await trial.UntilSaidAsync("1.1.0 up");
                }

                trial.Without("SWAP_IDENTITY");
                break;
            case "read-only file":
                File.SetAttributes(Path.Combine(trial.Program, "b.dll"), FileAttributes.ReadOnly);
                break;
            default:
                // A folder in the way of the last file that is brought: it fails there, as on a full disk.
                Directory.CreateDirectory(blocked);
                break;
        }

        var before = trial.Said.Count(l => l == "1.1.0 up");
        trial.Update();
        await trial.UntilSaidAsync("1.1.0 up", times: before + 2);
        await trial.CloseAsync();
        File.SetAttributes(Path.Combine(trial.Program, "b.dll"), FileAttributes.Normal);

        await Assert.That(trial.State!.Outcome.ToString()).IsEqualTo(outcome);
        await SameDataAsync(trial, "1.1.0");
    }

    [Test]
    public async Task By_hand_the_installer_does_nothing()
    {
        using var trial = new SwapTrial();
        using var installer = trial.Start(DevOpsDeck.App.Shell.UpdateInstaller.Argument);
        await installer.WaitForExitAsync().WaitAsync(Wait.Limit);

        await Assert.That(installer.ExitCode).IsEqualTo(1);
        await SameDataAsync(trial, "1.1.0");
    }

    // The person starts the app again until a window opens; gives its version. Three starts are always enough.
    private static async Task<string> StartsAfterTheCutAsync(SwapTrial trial)
    {
        await trial.UntilAsync(() => trial.WasCut, "the cut");
        for (var i = 0; i < 3 && !IsUp(); i++)
        {
            using var start = trial.Start();
            await trial.UntilAsync(() => IsUp() || start.HasExited, "a window or a hand-over");
        }

        await trial.UntilAsync(IsUp, "a window");
        var version = trial.Said.Last(l => l.EndsWith(" up", StringComparison.Ordinal)).Split(' ')[0];
        await trial.CloseAsync();
        await Assert.That(trial.Said.Where(l => l.EndsWith(" mixed", StringComparison.Ordinal))).IsEmpty();
        return version;

        // The first is the old version, before the update.
        bool IsUp() => trial.Said.Count(l => l.EndsWith(" up", StringComparison.Ordinal)) >= 2;
    }

    private static async Task SameDataAsync(SwapTrial trial, string version)
    {
        await Assert.That(trial.Wrong(version)).IsEmpty();
        await Assert.That(await File.ReadAllTextAsync(trial.SettingsFile)).IsEqualTo(SwapTrial.Settings);
        await Assert.That(await File.ReadAllTextAsync(trial.Drafts)).IsEqualTo("the user's words");
    }
}
