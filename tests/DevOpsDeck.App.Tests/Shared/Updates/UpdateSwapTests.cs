using System.Diagnostics;
using System.Security.Cryptography;
using DevOpsDeck.App.Shared.Updates;
using DevOpsDeck.App.Shell;
using DevOpsDeck.App.Tests.Support;
using TUnit.Core.Enums;

namespace DevOpsDeck.App.Tests.Shared.Updates;

/// <summary>What the running app writes and deletes in its own folder, and what it leaves alone.</summary>
[RunOn(OS.Windows)]
public sealed class UpdateSwapTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly StringWriter _word = new();

    public UpdateSwapTests()
    {
        Directory.CreateDirectory(InProgram("DevOpsDeck-1.1.0"));
        Directory.CreateDirectory(_folder.File("updates"));
        File.WriteAllText(InProgram("DevOpsDeck.exe"), "old");
        File.WriteAllText(InProgram("DevOpsDeck-1.1.0", "libSkiaSharp.dll"), "old");
        File.WriteAllText(InProgram("notes.txt"), "not the app's");
    }

    private SwapFile State => new(Program);

    private string Program => _folder.File("program");

    public void Dispose()
    {
        _word.Dispose();
        _folder.Dispose();
    }

    [Test]
    public async Task The_installer_gets_the_word_only_as_the_app_ends()
    {
        var swap = Swap();
        await Assert.That(await swap.PrepareAsync(Offer(), CancellationToken.None)).IsEqualTo(PrepareResult.Prepared);
        await Assert.That(_word.ToString()).IsEqualTo(string.Empty);

        await Assert.That(swap.LetGo()).IsTrue();
        await Assert.That(_word.ToString().Trim()).IsEqualTo(InstallerProcess.Go);
    }

    [Test]
    public async Task A_folder_that_no_update_made_is_not_written_into()
    {
        Directory.CreateDirectory(InProgram("DevOpsDeck-1.2.0"));
        await File.WriteAllTextAsync(InProgram("DevOpsDeck-1.2.0", "mine.txt"), "mine");

        await Assert.That(await Swap().PrepareAsync(Offer(), CancellationToken.None)).IsEqualTo(PrepareResult.FolderTaken);
        await Assert.That(Directory.GetFiles(InProgram("DevOpsDeck-1.2.0")).Select(f => Path.GetFileName(f)!)).IsEquivalentTo(["mine.txt"]);
        await Assert.That(State.Exists).IsFalse();
    }

    [Test]
    public async Task While_another_update_of_the_folder_is_under_way_nothing_is_changed()
    {
        var state = Installed() with { Step = SwapStep.Prepared };
        State.Write(state);
        using (State.TryHold())
        {
            await Assert.That(await Swap().PrepareAsync(Offer(), CancellationToken.None)).IsEqualTo(PrepareResult.InUse);
        }

        await Assert.That(State.Read()!.Step).IsEqualTo(SwapStep.Prepared);
        await Assert.That(File.Exists(InProgram("DevOpsDeck-update.lock"))).IsFalse();
    }

    [Test]
    [Arguments("1.2.0", nameof(SwapStep.Replacing))]
    [Arguments("1.2.0", nameof(SwapStep.PuttingBack))]
    [Arguments("1.1.0", nameof(SwapStep.PuttingBack))]
    public async Task An_exchange_that_a_start_has_to_finish_is_not_written_over(string runs, string step)
    {
        State.Write(Installed() with { Step = Enum.Parse<SwapStep>(step) });
        Directory.CreateDirectory(InProgram("DevOpsDeck-1.2.0"));

        await Assert.That(await Swap(runs).PrepareAsync(Offer(), CancellationToken.None)).IsEqualTo(PrepareResult.InUse);
        await Assert.That(State.Read()!.Step.ToString()).IsEqualTo(step);
        await Assert.That(File.Exists(InProgram("DevOpsDeck-1.1.0", "libSkiaSharp.dll"))).IsTrue();
    }

    [Test]
    public async Task What_stops_the_unpacking_leaves_nothing_behind()
    {
        var offer = Offer();
        using var stop = new CancellationTokenSource();
        var swap = Swap(done: step =>
        {
            if (step == "unpacking")
            {
                stop.Cancel();
            }
        });

        await Assert.That(() => swap.PrepareAsync(offer, stop.Token)).Throws<OperationCanceledException>();
        await Assert.That(Directory.GetFileSystemEntries(Program).Select(f => Path.GetFileName(f)!)).IsEquivalentTo(["DevOpsDeck.exe", "DevOpsDeck-1.1.0", "notes.txt"]);
    }

    [Test]
    public async Task Only_files_that_the_state_names_are_deleted()
    {
        Next();
        await File.WriteAllTextAsync(InProgram("DevOpsDeck-1.1.0", "mine.txt"), "mine");
        State.Write(Installed());

        Swap("1.2.0").CleanUp();

        await Assert.That(Directory.GetFiles(Program, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(Program, f).Replace('\\', '/'))).IsEquivalentTo(
            ["DevOpsDeck.exe", "notes.txt", "DevOpsDeck-1.1.0/mine.txt", "DevOpsDeck-1.2.0/libSkiaSharp.dll"]);
    }

    [Test]
    public async Task A_link_is_not_followed()
    {
        Next();
        var elsewhere = _folder.File("elsewhere");
        await MoveAndLinkAsync("DevOpsDeck-1.1.0", elsewhere);
        State.Write(Installed());
        Swap("1.2.0").CleanUp();
        await Assert.That(File.Exists(Path.Combine(elsewhere, "libSkiaSharp.dll"))).IsTrue();

        // Nor is the version in use one that lies elsewhere.
        await Assert.That(await Swap().PrepareAsync(Offer(), CancellationToken.None)).IsEqualTo(PrepareResult.NotHere);
        Directory.Delete(InProgram("DevOpsDeck-1.1.0"));
    }

    [Test]
    public async Task A_link_in_the_place_of_the_new_versions_folder_is_not_followed_either()
    {
        Next();
        var elsewhere = _folder.File("elsewhere");
        await MoveAndLinkAsync("DevOpsDeck-1.2.0", elsewhere);
        var before = Directory.GetFiles(elsewhere);
        State.Write(Installed() with { Step = SwapStep.Ended, Outcome = SwapOutcome.DidNotStart, IsTold = true });
        Swap().CleanUp();

        await Assert.That(before).IsNotEmpty();
        await Assert.That(Directory.GetFiles(elsewhere)).IsEquivalentTo(before);
        Directory.Delete(InProgram("DevOpsDeck-1.2.0"));
    }

    private async Task MoveAndLinkAsync(string name, string elsewhere)
    {
        Directory.Move(InProgram(name), elsewhere);
        using var link = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", InProgram(name), elsewhere]) { CreateNoWindow = true })!;
        await link.WaitForExitAsync().WaitAsync(Wait.Limit);
        await Assert.That(Directory.Exists(InProgram(name))).IsTrue();
    }

    [Test]
    [Arguments("""{ "step": "replacing" }""")]
    [Arguments("not json")]
    [Arguments("null")]
    public async Task A_state_that_is_not_whole_deletes_nothing_but_itself(string text)
    {
        Next();
        await File.WriteAllTextAsync(InProgram(SwapFile.Name), text);
        await Assert.That(State.Read()).IsNull();

        Swap().CleanUp();

        await Assert.That(State.Exists).IsFalse();
        await Assert.That(Directory.Exists(InProgram("DevOpsDeck-1.2.0"))).IsTrue();
    }

    /// <summary>
    /// Two versions read and write these: a name that changes here is not understood by the versions already out there
    /// ("Change together" in docs/agents/updates.md).
    /// </summary>
    [Test]
    public async Task What_two_versions_say_to_each_other_keeps_its_form()
    {
        State.Write(new SwapState(SwapStep.Ended, "1.1.0", "1.2.0", ["a.dll"], ["b.dll"], HasSettings: true, SwapOutcome.DidNotStart, IsTold: true, HasNewSettings: true));
        var text = await File.ReadAllTextAsync(InProgram("DevOpsDeck-update.json"));

        await Assert.That(string.Concat(text.Where(c => !char.IsWhiteSpace(c)))).IsEqualTo(
            """{"step":"Ended","from":"1.1.0","to":"1.2.0","oldFiles":["a.dll"],"newFiles":["b.dll"],"hasSettings":true,"outcome":"DidNotStart","isTold":true,"hasNewSettings":true}""");
        await Assert.That(string.Join(' ', Enum.GetNames<SwapStep>())).IsEqualTo("Unknown Unpacking Prepared Replacing PuttingBack Installed Ended");
        await Assert.That(string.Join(' ', Enum.GetNames<SwapOutcome>())).IsEqualTo("None Cancelled InUse NotWritten SettingsNotCopied DidNotStart Unknown");
        string[] words = [InstallerProcess.Argument, InstallerProcess.Ready, InstallerProcess.Go, UpdateStart.OpenedName("x", 7), UpdateStart.WorksName("x"), string.Join(' ', AppStart.AtAbout)];
        await Assert.That(string.Join('|', words)).IsEqualTo(@"--install-update|ready|go|Local\x.Opened.7|Local\x.Works|--view settings --action tab:about");
        await Assert.That((AppFiles.Exe, AppFiles.FolderOf("1.2.0"), SwapFile.Name, SingleInstance.AppIdentity, InstanceMessage.Show))
            .IsEqualTo(("DevOpsDeck.exe", "DevOpsDeck-1.2.0", "DevOpsDeck-update.json", "DevOpsDeck.Instance", "DevOpsDeck/1 show"));
    }

    [Test]
    public async Task A_change_that_is_refused_is_tried_again()
    {
        var tries = 0;
        DiskRetry.Run(() =>
        {
            if (++tries < 3)
            {
                throw new IOException("Held.");
            }
        });

        await Assert.That(tries).IsEqualTo(3);
    }

    [Test]
    public async Task Only_the_time_in_which_the_computer_was_awake_counts()
    {
        var awake = new AwakeTime(5000);
        _ = awake.Look(5600);
        await Assert.That(awake.Look(5600 + 3_600_000)).IsEqualTo(TimeSpan.FromMilliseconds(1600));
    }

    [Test]
    [Arguments("\"Mending\"", "\"None\"")]
    [Arguments("7", "\"None\"")]
    [Arguments("{ \"name\": \"Mending\" }", "\"None\"")]
    [Arguments("\"Ended\"", "\"TooWarm\"")]
    [Arguments("\"Installed\"", "null")]
    public async Task What_a_later_version_says_is_left_as_it_is(string step, string outcome)
    {
        Next();
        var text = $$"""{ "step": {{step}}, "from": "1.1.0", "to": "1.2.0", "oldFiles": [], "newFiles": ["libSkiaSharp.dll"], "outcome": {{outcome}}, "mood": 3 }""";
        await File.WriteAllTextAsync(InProgram(SwapFile.Name), text);
        await Assert.That(State.Read()!.IsKnown).IsFalse();

        Swap().CleanUp();
        Swap().Told();
        await Assert.That(Swap().Untold()).IsNull();
        await Assert.That(await Swap().PrepareAsync(Offer(), CancellationToken.None)).IsEqualTo(PrepareResult.InUse);

        await Assert.That(await File.ReadAllTextAsync(InProgram(SwapFile.Name))).IsEqualTo(text);
        await Assert.That(File.Exists(InProgram("DevOpsDeck-1.2.0", "libSkiaSharp.dll"))).IsTrue();
    }

    /// <summary>What was not told is still there after any number of starts; told, it goes with what the update left.</summary>
    [Test]
    public async Task What_the_person_was_not_told_stays()
    {
        Next();
        State.Write(Installed() with { Step = SwapStep.Ended, Outcome = SwapOutcome.DidNotStart });
        Swap().CleanUp();
        Swap().CleanUp();
        await Assert.That(Swap().Untold()!.To).IsEqualTo("1.2.0");

        Swap().Told();
        await Assert.That((Swap().Untold(), State.Exists, Directory.Exists(InProgram("DevOpsDeck-1.2.0")))).IsEqualTo(((SwapState?)null, false, false));
    }

    [Test]
    public async Task What_the_person_was_not_told_is_read_once_a_scanner_lets_go()
    {
        Next();
        State.Write(Installed() with { Step = SwapStep.Ended, Outcome = SwapOutcome.DidNotStart });
        using var scanner = new FileStream(InProgram(SwapFile.Name), FileMode.Open, FileAccess.Read, FileShare.None);
        var reader = Environment.CurrentManagedThreadId;
        AppDomain.CurrentDomain.FirstChanceException += LetGo;
        SwapState? untold;
        try
        {
            untold = Swap().Untold();
        }
        finally
        {
            AppDomain.CurrentDomain.FirstChanceException -= LetGo;
        }

        await Assert.That(scanner.CanRead).IsFalse();
        await Assert.That(untold!.To).IsEqualTo("1.2.0");

        // As soon as the first try was refused.
        void LetGo(object? sender, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs refused)
        {
            if (refused.Exception is IOException && Environment.CurrentManagedThreadId == reader)
            {
                scanner.Dispose();
            }
        }
    }

    [Test]
    public async Task An_exe_that_is_gone_is_held_by_nobody()
    {
        var files = new ProgramFiles(Program, Installed());
        await Assert.That(files.IsFree(TimeSpan.Zero)).IsTrue();
        using (new FileStream(InProgram("DevOpsDeck.exe"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await Assert.That(files.IsFree(TimeSpan.Zero)).IsFalse();
        }

        File.Delete(InProgram("DevOpsDeck.exe"));
        await Assert.That(files.IsFree(TimeSpan.Zero)).IsTrue();
    }

    [Test]
    public async Task A_state_whose_names_leave_the_folder_is_none()
    {
        State.Write(Installed());
        await Assert.That(State.Read()!.To).IsEqualTo("1.2.0");

        foreach (var bad in (SwapState[])
            [
                Installed() with { To = "../1.2.0" }, Installed() with { To = "1.2" }, Installed() with { From = "1.1.0\n" }, Installed() with { From = "1.2.0" },
                Installed() with { OldFiles = ["../x"] }, Installed() with { NewFiles = ["a/b"] },
            ])
        {
            State.Write(bad);
            await Assert.That(State.Read()).IsNull();
        }
    }

    [Test]
    [Arguments(@"\\server\share\DevOpsDeck")]
    [Arguments("relative")]
    public async Task A_share_is_no_safe_disk(string program)
    {
        await Assert.That(ProgramFiles.IsSafeDisk(program)).IsEqualTo(program == "relative");
    }

    private static SwapState Installed() => new(SwapStep.Installed, "1.1.0", "1.2.0", ["libSkiaSharp.dll"], ["libSkiaSharp.dll"]);

    private string InProgram(params string[] names) => Path.Combine([Program, .. names]);

    private void Next()
    {
        Directory.CreateDirectory(InProgram("DevOpsDeck-1.2.0"));
        File.WriteAllText(InProgram("DevOpsDeck-1.2.0", "DevOpsDeck.exe"), "new");
        File.WriteAllText(InProgram("DevOpsDeck-1.2.0", "libSkiaSharp.dll"), "new");
        File.WriteAllText(InProgram("DevOpsDeck.exe.new"), "new");
    }

    private UpdateSwap Swap(string runs = "1.1.0", Action<string>? done = null) => new(_folder.File("updates"), InProgram("DevOpsDeck.exe"), runs)
    {
        Launch = (_, _, _) => Task.FromResult<InstallerProcess?>(new InstallerProcess(_word)),
        Done = done,
    };

    private Update Offer()
    {
        var zip = UpdateUnpackerTests.Zip(("DevOpsDeck-1.2.0-win-x64/DevOpsDeck.exe", "new"), ("DevOpsDeck-1.2.0-win-x64/DevOpsDeck-1.2.0/libSkiaSharp.dll", "new"));
        File.WriteAllBytes(_folder.File("updates/DevOpsDeck-1.2.0-win-x64.zip"), zip);
        _ = UpdateVersion.TryParse("1.2.0", out var version);
        return new Update(version!, new UpdateManifestFile("win-x64", "DevOpsDeck-1.2.0-win-x64.zip", zip.Length, Convert.ToHexStringLower(SHA256.HashData(zip))), []);
    }
}
