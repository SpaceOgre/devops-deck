using System.Net;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.App.Shared.Updates;
using DevOpsDeck.App.Tests.Support;
using Microsoft.Extensions.Time.Testing;
using TUnit.Core.Enums;

namespace DevOpsDeck.App.Tests.Shared.Updates;

/// <summary>When GitHub is asked, what is offered, downloaded and kept: over an invented GitHub, with a key made for the test.</summary>
public sealed class UpdateServiceTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly SignedUpdate _key = new();
    private readonly GitHubReleases _gitHub = new();
    private readonly MemoryLog _log = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero));

    private string Updates => _folder.File("updates");

    private string Zip => Path.Combine(Updates, "DevOpsDeck-1.2.0-win-x64.zip");

    public void Dispose()
    {
        _key.Dispose();
        _gitHub.Dispose();
        _folder.Dispose();
    }

    private string Exe => _folder.File("program/DevOpsDeck.exe");

    private UpdateService Service(string version = "1.1.0", bool isRelease = true, UpdateKey? key = null, string platform = "win-x64") =>
        new(new SettingsStore(_folder.File("settings.json")), new UpdateFolder(Updates), new UpdateClient(_gitHub, _time), () => key ?? _key.Key, version, isRelease, platform, _time, _log)
        {
            Swap = Swap(Exe),
        };

    private UpdateSwap Swap(string exe, bool isOnly = true, bool hasInstaller = true) => new(Updates, exe, "1.1.0")
    {
        IsOnly = isOnly,
        Launch = (_, _, _) => Task.FromResult(hasInstaller ? new InstallerProcess(TextWriter.Null) : null),
    };

    // The timer's callback comes back to this thread first.
    private async Task PassAsync(UpdateService service, TimeSpan time)
    {
        _time.Advance(time);
        await Task.Yield();
        await service.LastCheck;
    }

    [Test]
    public Task It_looks_once_a_day_also_over_restarts_and_not_before_its_time() => OneThread.RunAsync(async () =>
    {
        using (var first = Service())
        {
            first.Start();
            await PassAsync(first, UpdateService.After - TimeSpan.FromSeconds(1));
            await Assert.That(_gitHub.Requests).IsEmpty();

            await PassAsync(first, TimeSpan.FromSeconds(1));
            await Assert.That(_gitHub.Requests).Count().IsEqualTo(1);
            await PassAsync(first, TimeSpan.FromHours(20));
            await Assert.That(_gitHub.Requests).Count().IsEqualTo(1);
        }

        using var second = Service();
        second.Start();
        await PassAsync(second, UpdateService.After);
        await Assert.That(_gitHub.Requests).Count().IsEqualTo(1);
        await PassAsync(second, TimeSpan.FromHours(4));
        await Assert.That(_gitHub.Requests).Count().IsEqualTo(2);
    });

    [Test]
    public Task A_look_that_was_refused_counts_and_only_one_asked_for_says_so() => OneThread.RunAsync(async () =>
    {
        _gitHub.Answer(UpdateAddresses.Latest.AbsoluteUri, () => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        using var service = Service();
        service.Start();
        await PassAsync(service, UpdateService.After);
        await PassAsync(service, TimeSpan.FromHours(20));

        await Assert.That(_gitHub.Requests).Count().IsEqualTo(1);
        await Assert.That(service.State.Problem).IsEqualTo(UpdateProblem.None);

        await service.LookNowAsync();
        await Assert.That(service.State.Problem).IsEqualTo(UpdateProblem.NoAnswer);
    });

    [Test]
    [Arguments("own build")]
    [Arguments("no key")]
    [Arguments("turned off")]
    public Task Nothing_is_asked_by_a_build_from_the_source_without_a_key_or_turned_off(string why) => OneThread.RunAsync(async () =>
    {
        _gitHub.Publish(_key, "1.2.0");
        using var service = Service(isRelease: why != "own build", key: why == "no key" ? UpdateKey.FromPem("none") : null);
        if (why == "turned off")
        {
            service.SetLook(false);
        }
        else
        {
            await service.LookNowAsync();
            await service.DownloadAsync();
        }

        service.Start();
        await PassAsync(service, UpdateService.After);
        await PassAsync(service, TimeSpan.FromDays(3));

        await Assert.That(_gitHub.Requests).IsEmpty();
        await Assert.That(Directory.Exists(Updates)).IsFalse();
    });

    [Test]
    public Task A_new_version_is_told_once_and_not_downloaded_before_it_is_asked_for() => OneThread.RunAsync(async () =>
    {
        _gitHub.Publish(_key, "1.2.0");
        var told = 0;
        using (var first = Service())
        {
            first.Found += (_, _) => told++;
            first.Start();
            await PassAsync(first, UpdateService.After);
            await PassAsync(first, TimeSpan.FromDays(1));

            await Assert.That(first.State.Phase).IsEqualTo(UpdatePhase.Out);
            await Assert.That(first.State.Offer!.New).IsEquivalentTo(["One thing"]);
        }

        using var second = Service();
        second.Found += (_, _) => told++;
        second.Start();
        await PassAsync(second, UpdateService.After);

        // Offered again from the disk: two looks, two requests each, and none for the download.
        await Assert.That(second.State.Phase).IsEqualTo(UpdatePhase.Out);
        await Assert.That(told).IsEqualTo(1);
        await Assert.That(_gitHub.Requests).Count().IsEqualTo(4);
        await Assert.That(File.Exists(Zip)).IsFalse();
    });

    /// <summary>A scanner holds a new file for a moment. It must not cost the person the version until the next look.</summary>
    [Test]
    [Arguments("DevOpsDeck.update", false)]
    [Arguments("DevOpsDeck-1.2.0-win-x64.zip", false)]
    [Arguments("DevOpsDeck.update.part", true)]
    public Task What_was_kept_is_shown_although_another_program_held_a_file(string name, bool atOnce) => OneThread.RunAsync(async () =>
    {
        _gitHub.Publish(_key, "1.2.0");
        using (var first = Service())
        {
            await first.LookNowAsync();
            await first.DownloadAsync();
        }

        var asked = _gitHub.Requests.Count;
        using var second = Service();
        second.Start();
        using (new FileStream(Path.Combine(Updates, name), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            await PassAsync(second, UpdateService.After);
            await Assert.That(second.State.Phase).IsEqualTo(atOnce ? UpdatePhase.Ready : UpdatePhase.None);
        }

        await PassAsync(second, UpdateService.After);
        await Assert.That(second.State.Phase).IsEqualTo(UpdatePhase.Ready);
        await Assert.That(_gitHub.Requests).Count().IsEqualTo(asked);
    });

    [Test]
    public Task Whoever_waits_for_the_last_check_waits_for_the_one_that_works() => OneThread.RunAsync(async () =>
    {
        _gitHub.Publish(_key, "1.2.0");
        var answer = new TaskCompletionSource();
        _gitHub.Until = answer.Task;
        using var service = Service();
        service.Start();

        // Many hours at once: the checks after the first find it at work.
        _time.Advance(TimeSpan.FromHours(5));
        await Task.Yield();
        await Assert.That(service.LastCheck.IsCompleted).IsFalse();

        answer.SetResult();
        await service.LastCheck;
        await Assert.That(service.State.Phase).IsEqualTo(UpdatePhase.Out);
    });

    [Test]
    public Task A_download_is_ready_once_checked_and_still_after_a_restart() => OneThread.RunAsync(async () =>
    {
        _gitHub.Publish(_key, "1.2.0");
        using (var first = Service())
        {
            await first.LookNowAsync();
            await first.DownloadAsync();
            await Assert.That(first.State.Phase).IsEqualTo(UpdatePhase.Ready);
            await Assert.That(await File.ReadAllBytesAsync(Zip)).IsEquivalentTo(GitHubReleases.Package);

            // Looking again keeps it.
            await first.LookNowAsync();
            await Assert.That(first.State.Phase).IsEqualTo(UpdatePhase.Ready);
        }

        var asked = _gitHub.Requests.Count;
        using var second = Service();
        second.Start();
        await PassAsync(second, UpdateService.After);
        await Assert.That(second.State.Phase).IsEqualTo(UpdatePhase.Ready);
        await Assert.That(_gitHub.Requests).Count().IsEqualTo(asked);
    });

    [Test]
    public Task A_download_changed_on_the_disk_is_not_ready_after_a_restart() => OneThread.RunAsync(async () =>
    {
        _gitHub.Publish(_key, "1.2.0");
        using (var first = Service())
        {
            await first.LookNowAsync();
            await first.DownloadAsync();
        }

        byte[] changed = [.. GitHubReleases.Package];
        changed[5] ^= 1;
        await File.WriteAllBytesAsync(Zip, changed);

        using var second = Service();
        second.Start();
        await PassAsync(second, UpdateService.After);
        await Assert.That(second.State.Phase).IsEqualTo(UpdatePhase.Out);
        await Assert.That(File.Exists(Zip)).IsFalse();
    });

    [Test]
    [Arguments("changed", nameof(UpdateProblem.NotAsPublished))]
    [Arguments("longer", nameof(UpdateProblem.NotAsPublished))]
    [Arguments("shorter", nameof(UpdateProblem.NotAsPublished))]
    [Arguments("missing", nameof(UpdateProblem.BrokeOff))]
    public Task A_download_that_is_not_the_published_one_is_deleted(string kind, string problem) => OneThread.RunAsync(async () =>
    {
        byte[] changed = [.. GitHubReleases.Package];
        changed[^1] ^= 1;
        _gitHub.Publish(_key, "1.2.0", kind switch
        {
            "changed" => changed,
            "longer" => [.. GitHubReleases.Package, 0],
            _ => GitHubReleases.Package[..^1],
        });
        if (kind == "missing")
        {
            _gitHub.Answer(GitHubReleases.Assets + "package", () => new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        using var service = Service();
        await service.LookNowAsync();
        await service.DownloadAsync();

        await Assert.That(service.State.Phase).IsEqualTo(UpdatePhase.Out);
        await Assert.That(service.State.Problem.ToString()).IsEqualTo(problem);
        await Assert.That(Directory.GetFiles(Updates).Select(f => Path.GetFileName(f))).IsEquivalentTo([UpdateAddresses.FileName]);
    });

    [Test]
    public Task Stop_ends_the_download_and_keeps_nothing_of_it() => OneThread.RunAsync(async () =>
    {
        _gitHub.Publish(_key, "1.2.0");
        using var service = Service();
        await service.LookNowAsync();
        _gitHub.Until = Task.Delay(Timeout.InfiniteTimeSpan);
        var download = service.DownloadAsync();
        await Assert.That(service.State.Phase).IsEqualTo(UpdatePhase.Downloading);

        service.StopDownload();
        await download.WaitAsync(Wait.Limit);

        await Assert.That(service.State).IsEqualTo(service.State with { Phase = UpdatePhase.Out, Problem = UpdateProblem.None });
        await Assert.That(Directory.GetFiles(Updates)).Count().IsEqualTo(1);
    });

    [Test]
    [Arguments("1.1.0", null)]
    [Arguments("1.0.9", null)]
    [Arguments("1.2.0-rc.1", null)]
    [Arguments("other key", nameof(UpdateProblem.NotTrusted))]
    public Task An_older_same_or_unsigned_version_is_not_offered(string kind, string? problem) => OneThread.RunAsync(async () =>
    {
        using var other = new SignedUpdate();
        _gitHub.Publish(problem is null ? _key : other, problem is null ? kind : "1.2.0");
        using var service = Service();

        await service.LookNowAsync();
        await service.DownloadAsync();

        await Assert.That(service.HasOffer).IsFalse();
        await Assert.That(service.State.Problem.ToString()).IsEqualTo(problem ?? nameof(UpdateProblem.None));
        await Assert.That(service.State.Answer).IsEqualTo(problem is null ? UpdateAnswer.NothingNewer : UpdateAnswer.None);
        await Assert.That(_gitHub.Requests).Count().IsEqualTo(2);
    });

    [Test]
    public Task A_skipped_version_stays_away_until_the_user_looks_or_a_newer_one_is_out() => OneThread.RunAsync(async () =>
    {
        _gitHub.Publish(_key, "1.2.0");
        using var service = Service();
        await service.LookNowAsync();
        await service.DownloadAsync();
        service.Skip();
        await Assert.That(service.HasOffer).IsFalse();
        await Assert.That(Directory.GetFiles(Updates)).IsEmpty();

        service.Start();
        await PassAsync(service, UpdateService.After);
        await PassAsync(service, TimeSpan.FromDays(2));
        await Assert.That(service.HasOffer).IsFalse();

        _gitHub.Publish(_key, "1.3.0");
        await PassAsync(service, TimeSpan.FromDays(1));
        await Assert.That(service.State.Offer!.Version.ToString()).IsEqualTo("1.3.0");

        service.Skip();
        await service.LookNowAsync();
        await Assert.That(service.HasOffer).IsTrue();
    });

    [Test]
    public Task By_itself_it_downloads_only_once_that_is_turned_on() => OneThread.RunAsync(async () =>
    {
        _gitHub.Publish(_key, "1.2.0");
        using var service = Service();
        await service.SetDownloadAsync(true);
        service.Start();
        await PassAsync(service, UpdateService.After);

        await Assert.That(service.State.Phase).IsEqualTo(UpdatePhase.Ready);
    });

    [Test]
    public Task The_download_of_an_older_offer_goes_when_a_newer_one_is_downloaded() => OneThread.RunAsync(async () =>
    {
        _gitHub.Publish(_key, "1.2.0");
        using var service = Service();
        await service.LookNowAsync();
        await service.DownloadAsync();
        await File.WriteAllTextAsync(Path.Combine(Updates, "mine.txt"), "not the app's");
        _gitHub.Publish(_key, "1.3.0");

        await service.LookNowAsync();
        await Assert.That(service.State.Phase).IsEqualTo(UpdatePhase.Out);
        await service.DownloadAsync();

        await Assert.That(Directory.GetFiles(Updates).Select(f => Path.GetFileName(f)))
            .IsEquivalentTo([UpdateAddresses.FileName, "DevOpsDeck-1.3.0-win-x64.zip", "mine.txt"]);
    });

    [Test]
    public Task What_is_installed_since_is_cleared_without_a_request() => OneThread.RunAsync(async () =>
    {
        _gitHub.Publish(_key, "1.2.0");
        using (var old = Service())
        {
            await old.LookNowAsync();
            await old.DownloadAsync();
        }

        var asked = _gitHub.Requests.Count;
        using var installed = Service("1.2.0");
        installed.Start();
        await PassAsync(installed, UpdateService.After);

        await Assert.That(installed.HasOffer).IsFalse();
        await Assert.That(Directory.GetFiles(Updates)).IsEmpty();
        await Assert.That(_gitHub.Requests).Count().IsEqualTo(asked);
    });

    [Test]
    [Arguments("damaged")]
    [Arguments("locked")]
    public Task Settings_that_could_not_be_read_are_left_as_they_are(string kind) => OneThread.RunAsync(async () =>
    {
        _gitHub.Publish(_key, "1.2.0");
        var path = _folder.File("settings.json");
        const string Text = """{ "theme": "Dark", "updates": { "look": false } """;
        await File.WriteAllTextAsync(path, kind == "damaged" ? Text : Text + "}");
        using var service = Service();
        using (kind == "locked" ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None) : null)
        {
            // Read now, while it is locked.
            await Assert.That(service.Options.Look).IsTrue();
        }

        service.Start();
        await PassAsync(service, UpdateService.After);
        await PassAsync(service, TimeSpan.FromDays(3));
        await Assert.That(_gitHub.Requests).IsEmpty();

        // Asked for, it looks and still keeps to itself what it learned; only a choice is saved.
        await service.LookNowAsync();
        await Assert.That(service.HasOffer).IsTrue();
        await Assert.That(await File.ReadAllTextAsync(path)).StartsWith(Text);
        service.Skip();
        await Assert.That(new SettingsStore(path).Current.Updates!.Skipped).IsEqualTo("1.2.0");
    });

    [Test]
    public Task Settings_that_cannot_be_saved_stop_nothing() => OneThread.RunAsync(async () =>
    {
        _gitHub.Publish(_key, "1.2.0");
        using var service = Service();
        Directory.CreateDirectory(_folder.File("settings.json.tmp"));

        await service.LookNowAsync();
        await service.LookNowAsync();
        await Assert.That(service.State.Phase).IsEqualTo(UpdatePhase.Out);
        await service.DownloadAsync();
        await Assert.That(service.State.Phase).IsEqualTo(UpdatePhase.Ready);
        service.Skip();
        await Assert.That(service.HasOffer).IsFalse();
        await Assert.That(service.Options.Skipped).IsEqualTo("1.2.0");
        await Assert.That(_log.Lines).Contains("Warning updates: The settings could not be saved: UnauthorizedAccessException.");
    });

    [Test]
    public Task Without_an_answer_it_looks_again_after_four_hours() => OneThread.RunAsync(async () =>
    {
        _gitHub.Answer(UpdateAddresses.Latest.AbsoluteUri, () => throw new HttpRequestException("no network"));
        using var service = Service();
        service.Start();
        await PassAsync(service, UpdateService.After);
        await PassAsync(service, TimeSpan.FromHours(3));
        await Assert.That(_gitHub.Requests).Count().IsEqualTo(1);

        _gitHub.Publish(_key, "1.2.0");
        await PassAsync(service, TimeSpan.FromHours(1));
        await Assert.That(service.HasOffer).IsTrue();
        await PassAsync(service, TimeSpan.FromHours(20));
        await Assert.That(_gitHub.Requests).Count().IsEqualTo(3);
    });

    [Test]
    [Arguments("later form", nameof(UpdateProblem.NotReadable))]
    [Arguments("too large", nameof(UpdateProblem.NotReadable))]
    [Arguments("no network", nameof(UpdateProblem.NoAnswer))]
    [Arguments("other key", nameof(UpdateProblem.NotTrusted))]
    [Arguments("no release", nameof(UpdateProblem.None))]
    [Arguments("other platform", nameof(UpdateProblem.None))]
    public Task A_look_that_finds_nothing_to_offer_keeps_a_checked_download(string kind, string problem) => OneThread.RunAsync(async () =>
    {
        using var other = new SignedUpdate();
        var latest = UpdateAddresses.Latest.AbsoluteUri;
        _gitHub.Publish(_key, "1.2.0");
        using var service = Service();
        await service.LookNowAsync();
        await service.DownloadAsync();
        _ = kind switch
        {
            "later form" => _gitHub.Serve(latest, "update", _key.Sign(SignedUpdate.Json("1.3.0", format: 2))),
            "too large" => _gitHub.Serve(latest, "update", new byte[UpdateReader.MaxBytes + 1]),
            "no network" => _gitHub.Answer(latest, () => throw new HttpRequestException("no network")),
            "other key" => _gitHub.Publish(other, "1.3.0"),
            "no release" => _gitHub.Answer(latest, () => new HttpResponseMessage(HttpStatusCode.NotFound)),
            _ => _gitHub.Serve(latest, "update", _key.Sign(SignedUpdate.Json("1.3.0", SignedUpdate.Download("1.3.0", "osx-arm64")))),
        };

        await service.LookNowAsync();

        await Assert.That(service.State.Phase).IsEqualTo(UpdatePhase.Ready);
        await Assert.That(File.Exists(Zip)).IsTrue();
        await Assert.That(service.State.Problem.ToString()).IsEqualTo(problem);
        await Assert.That(service.State.Answer).IsEqualTo(kind switch
        {
            "no release" => UpdateAnswer.NoRelease,
            "other platform" => UpdateAnswer.OtherPlatform,
            _ => UpdateAnswer.None,
        });
    });

    [Test]
    [RunOn(OS.Windows)]
    [Arguments("look")]
    [Arguments("install")]
    public Task A_download_deleted_since_is_not_ready_any_more(string by) => OneThread.RunAsync(async () =>
    {
        _gitHub.Publish(_key, "1.2.0");
        using var service = Service();
        await service.LookNowAsync();
        await service.DownloadAsync();
        await Assert.That(service.State.Phase).IsEqualTo(UpdatePhase.Ready);
        Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(Exe)!, "DevOpsDeck-1.1.0"));
        File.Delete(Zip);

        if (by == "look")
        {
            await service.LookNowAsync();
        }
        else
        {
            await service.InstallAsync(() => Task.CompletedTask);
        }

        await Assert.That(service.State.Phase).IsEqualTo(UpdatePhase.Out);
        await Assert.That(service.State.Problem).IsEqualTo(UpdateProblem.Gone);
    });

    [Test]
    public Task Look_now_right_after_the_start_finds_the_download_of_before() => OneThread.RunAsync(async () =>
    {
        _gitHub.Publish(_key, "1.2.0");
        using (var first = Service())
        {
            await first.LookNowAsync();
            await first.DownloadAsync();
        }

        using var second = Service();
        await second.LookNowAsync();

        await Assert.That(second.State.Phase).IsEqualTo(UpdatePhase.Ready);
    });

    [Test]
    public Task What_an_interrupted_run_left_is_deleted_and_its_download_starts_again() => OneThread.RunAsync(async () =>
    {
        _gitHub.Publish(_key, "1.2.0");
        using (var first = Service())
        {
            await first.LookNowAsync();
        }

        await File.WriteAllTextAsync(Zip + ".part", "half");
        await File.WriteAllTextAsync(Path.Combine(Updates, UpdateAddresses.FileName + ".part"), "half");
        using (var second = Service())
        {
            second.Start();
            await PassAsync(second, UpdateService.After);
            await Assert.That(second.State.Phase).IsEqualTo(UpdatePhase.Out);
            await Assert.That(Directory.GetFiles(Updates)).Count().IsEqualTo(1);
            _gitHub.Until = Task.Delay(Timeout.InfiniteTimeSpan);
            var asked = _gitHub.Requests.Count;
            var download = second.SetDownloadAsync(true);
            await Wait.UntilAsync(() => _gitHub.Requests.Count > asked, "the download's request");

            // The run ends in the middle of it. The file is let go of on another thread: the next run cannot begin while the
            // process that held it is still there, so wait for that.
            second.Dispose();
            await download.WaitAsync(Wait.Limit);
        }

        _gitHub.Until = Task.CompletedTask;
        using var third = Service();
        third.Start();
        await PassAsync(third, UpdateService.After);
        await Assert.That(third.State.Phase).IsEqualTo(UpdatePhase.Ready);
    });

    [Test]
    public Task A_mac_is_told_and_downloads_nothing() => OneThread.RunAsync(async () =>
    {
        _gitHub.Serve(UpdateAddresses.Latest.AbsoluteUri, "update", _key.Sign(SignedUpdate.Json("1.2.0", SignedUpdate.Download("1.2.0", "osx-arm64"))));
        using var service = Service(platform: "osx-arm64");
        await service.LookNowAsync();
        await service.SetDownloadAsync(true);
        await service.LookNowAsync();

        await Assert.That(service.State.Ability).IsEqualTo(UpdateAbility.Tells);
        await Assert.That(service.State.Phase).IsEqualTo(UpdatePhase.Out);
        await Assert.That(_gitHub.Requests).Count().IsEqualTo(4);
    });

    [Test]
    public Task The_log_has_versions_and_results_and_no_address_or_text() => OneThread.RunAsync(async () =>
    {
        _gitHub.Publish(_key, "1.2.0");
        using var service = Service();
        await service.LookNowAsync();
        await service.DownloadAsync();
        _gitHub.Redirect(UpdateAddresses.Latest.AbsoluteUri, "https://example.com/?secret=1");
        await service.LookNowAsync();

        await Assert.That(_log.Lines).IsEquivalentTo([
            "Info updates: Looked: Newer 1.2.0.",
            "Info updates: Downloaded 1.2.0: AsPublished.",
            "Warning updates: Looked: no file (Found).",
        ]);
    });

    [Test]
    [RunOn(OS.Windows)]
    public Task Restart_unpacks_waits_for_what_is_being_sent_and_then_closes() => OneThread.RunAsync(async () =>
    {
        using var service = await ReadyAsync(UpdateUnpackerTests.Zip(("DevOpsDeck-1.2.0-win-x64/DevOpsDeck.exe", "new")));
        var closes = 0;
        service.Installing += (_, _) => closes++;
        var sending = new TaskCompletionSource();
        var asked = new TaskCompletionSource<bool>();

        var install = service.InstallAsync(() =>
        {
            asked.SetResult(true);
            return sending.Task;
        });
        await Wait.ForAsync(asked.Task, "the wait for what is being sent");
        await Assert.That((closes, service.State.IsInstalling, service.State.IsIdle)).IsEqualTo((0, true, false));
        await Assert.That(new SwapFile(Path.GetDirectoryName(Exe)!).Read()!.Step).IsEqualTo(SwapStep.Prepared);

        sending.SetResult();
        await install;
        await Assert.That(closes).IsEqualTo(1);
        await Assert.That(await File.ReadAllTextAsync(Exe)).IsEqualTo("old");
    });

    [Test]
    [RunOn(OS.Windows)]
    public Task A_second_window_offers_and_installs_nothing() => OneThread.RunAsync(async () =>
    {
        using var service = await ReadyAsync(UpdateUnpackerTests.Zip(("DevOpsDeck-1.2.0-win-x64/DevOpsDeck.exe", "new")), isOnly: false);
        var closes = 0;
        service.Installing += (_, _) => closes++;
        await service.InstallAsync(() => Task.CompletedTask);

        await Assert.That((service.CanInstall, closes, Directory.Exists(Path.Combine(Path.GetDirectoryName(Exe)!, "DevOpsDeck-1.2.0")))).IsEqualTo((false, 0, false));
    });

    [Test]
    [RunOn(OS.Windows)]
    [Arguments("not a zip", nameof(UpdateProblem.NotInstallable))]
    [Arguments("changed", nameof(UpdateProblem.Gone))]
    [Arguments("other name", nameof(UpdateProblem.NotHere))]
    [Arguments("no folder", nameof(UpdateProblem.NotHere))]
    [Arguments("not writable", nameof(UpdateProblem.NotSaved))]
    [Arguments("folder taken", nameof(UpdateProblem.FolderTaken))]
    [Arguments("another offer", nameof(UpdateProblem.Gone))]
    [Arguments("offer not signed", nameof(UpdateProblem.Gone))]
    [Arguments("no installer", nameof(UpdateProblem.NotInstalled))]
    public Task What_cannot_be_installed_says_so_and_closes_nothing(string kind, string problem) => OneThread.RunAsync(async () =>
    {
        using var service = await ReadyAsync(
            kind == "not a zip" ? null : UpdateUnpackerTests.Zip(("DevOpsDeck-1.2.0-win-x64/DevOpsDeck.exe", "new")),
            kind == "other name" ? _folder.File("program/Deck.exe") : kind == "no folder" ? _folder.File("nowhere/DevOpsDeck.exe") : Exe,
            hasInstaller: kind != "no installer");
        var closes = 0;
        service.Installing += (_, _) => closes++;
        var program = Path.GetDirectoryName(Exe)!;
        var offer = Path.Combine(Updates, UpdateAddresses.FileName);
        switch (kind)
        {
            case "changed":
                await File.AppendAllTextAsync(Zip, "x");
                break;
            case "not writable":
                Directory.CreateDirectory(Path.Combine(program, SwapFile.Name + ".part"));
                break;
            case "folder taken":
                Directory.CreateDirectory(Path.Combine(program, "DevOpsDeck-1.2.0"));
                break;
            case "another offer":
                // Signed too, and yet not the one that the person said yes to.
                await File.WriteAllBytesAsync(offer, _key.Sign(SignedUpdate.Json("1.3.0", SignedUpdate.Download("1.3.0", "win-x64"))));
                break;
            case "offer not signed":
                await File.AppendAllTextAsync(offer, " ");
                break;
        }

        await service.InstallAsync(() => Task.CompletedTask);

        await Assert.That(service.State.Problem.ToString()).IsEqualTo(problem);
        await Assert.That((closes, service.State.IsIdle, IsPrepared())).IsEqualTo((0, true, false));

        bool IsPrepared() => new SwapFile(program).Read()?.Step is SwapStep.Prepared or SwapStep.Unpacking;
    });

    [Test]
    [Arguments(nameof(SwapOutcome.DidNotStart), nameof(UpdateProblem.PutBack), "1.2.0")]
    [Arguments(nameof(SwapOutcome.InUse), nameof(UpdateProblem.InUse), null)]
    [Arguments(nameof(SwapOutcome.NotWritten), nameof(UpdateProblem.NotInstalled), null)]
    [Arguments(nameof(SwapOutcome.SettingsNotCopied), nameof(UpdateProblem.SettingsNotCopied), null)]
    [Arguments(nameof(SwapOutcome.None), nameof(UpdateProblem.NotInstalled), null)]
    public Task An_exchange_that_ended_with_the_old_version_is_told_once_and_a_look_leaves_it(string outcome, string problem, string? skipped) => OneThread.RunAsync(async () =>
    {
        _gitHub.Publish(_key, "1.2.0");
        Directory.CreateDirectory(Path.GetDirectoryName(Exe)!);
        new SwapFile(Path.GetDirectoryName(Exe)!).Write(new SwapState(SwapStep.Ended, "1.1.0", "1.2.0", [], [], Outcome: Enum.Parse<SwapOutcome>(outcome), HasNewSettings: skipped is not null));
        using (var service = Service())
        {
            service.Start();
            await Assert.That(service.State.HasNewSettings).IsEqualTo(skipped is not null);
            await Assert.That(service.State.Problem.ToString()).IsEqualTo(problem);
            await service.LastCheck;
            await PassAsync(service, TimeSpan.FromMinutes(1));
            await Assert.That(_gitHub.Requests).IsNotEmpty();
            await Assert.That(service.State.Problem.ToString()).IsEqualTo(problem);
            await Assert.That(service.State.Failed).IsEqualTo(skipped);
            await Assert.That(service.HasOffer).IsEqualTo(skipped is null);
            await Assert.That(service.IsUntold).IsTrue();
        }

        // Nobody had the card before them: it is said again, and once more by the window when it still is not seen.
        using (var again = Service())
        {
            var said = 0;
            again.Found += (_, _) => said++;
            again.Start();
            await again.LastCheck;
            await Assert.That((again.State.Problem.ToString(), said)).IsEqualTo((problem, 0));
            await PassAsync(again, UpdateService.After);
            await Assert.That(said).IsEqualTo(1);
            again.ProblemShown();
            await again.LastTold;
            await Assert.That((again.State.Problem.ToString(), again.IsUntold)).IsEqualTo((problem, false));
        }

        using var next = Service();
        next.Start();
        await Assert.That(next.State.Problem).IsEqualTo(UpdateProblem.None);
    });

    private async Task<UpdateService> ReadyAsync(byte[]? zip, string? exe = null, bool isOnly = true, bool hasInstaller = true)
    {
        Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(Exe)!, "DevOpsDeck-1.1.0"));
        await File.WriteAllTextAsync(Exe, "old");
        _gitHub.Publish(_key, "1.2.0", signed: zip);
        var service = new UpdateService(
            new SettingsStore(_folder.File("settings.json")), new UpdateFolder(Updates), new UpdateClient(_gitHub, _time), () => _key.Key, "1.1.0", isRelease: true, "win-x64", _time, _log)
        {
            Swap = Swap(exe ?? Exe, isOnly, hasInstaller),
        };
        await service.LookNowAsync();
        await service.DownloadAsync();
        await Assert.That(service.State.Phase).IsEqualTo(UpdatePhase.Ready);
        return service;
    }
}
