using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using DevOpsDeck.App.Shared.Updates;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.SwapApp;

/// <summary>
/// An app of invented versions, which starts, updates and ends by the app's own classes. Which version an exe is, and how it
/// behaves, stands in a line after the end of the program: <c>1.2.0 crash</c>. The files in its folder hold the version they
/// belong to, and it starts only with its own. All it reads and writes is under the folder that <c>SWAP_ROOT</c> names.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class Program
{
    private static readonly string _root = Environment.GetEnvironmentVariable("SWAP_ROOT")!;
    private static readonly string _settings = Path.Combine(_root, "data", "settings.json");
    private static readonly string _identity = Environment.GetEnvironmentVariable("SWAP_IDENTITY")!;
    private static readonly EventWaitHandle _stop = new(false, EventResetMode.ManualReset, Environment.GetEnvironmentVariable("SWAP_STOP"));
    private static readonly string _exe = Environment.ProcessPath!;
    private static string _version = string.Empty;

    public static int Main(string[] args)
    {
        var own = File.ReadLines(_exe, Encoding.Latin1).Last().Split(' ');
        _version = own[0];
        var start = new AppStart(_exe, _version, Environment.GetEnvironmentVariable("SWAP_OWN_BUILD") is null, _settings, _identity, Tell, Done);
        if (args is [InstallerProcess.Argument])
        {
            if (own[1] == "silent-installer")
            {
                Say($"{_version} is silent");
                _ = _stop.WaitOne(TimeSpan.FromMinutes(5));
            }

            if (Environment.GetEnvironmentVariable("SWAP_HOLD") is not null)
            {
                Say($"{_version} gets ready");
                WaitForTest();
            }

            return own[1] is "no-installer" or "silent-installer"
                ? 1
                : start.Installer(TimeSpan.FromSeconds(Limit("SWAP_CLOSE", 20)), TimeSpan.FromSeconds(Limit("SWAP_START", 60)))?.Run(Console.In, Console.Out) ?? 1;
        }

        if (Environment.GetEnvironmentVariable("SWAP_SLOW") == _version && args.SequenceEqual(AppStart.AtAbout))
        {
            // The installer's start, held so that the test's is faster.
            Say($"{_version} is slow");
            WaitForTest();
        }

        return start.Run(() => args is ["click", var click] ? InstanceMessage.Open(click)! : InstanceMessage.Show, HandsOver, UseLibraries, () => Run(start, own[1], args));
    }

    // The real box, too, holds the process until the person closes it.
    private static void Tell(string text)
    {
        Say($"{_version} box: {text}");
        if (Environment.GetEnvironmentVariable("SWAP_BOX") is not null)
        {
            using var closed = EventWaitHandle.OpenExisting(Environment.GetEnvironmentVariable("SWAP_STOP") + ".Box");
            _ = closed.WaitOne(TimeSpan.FromMinutes(1));
        }
    }

    private static bool HandsOver(string message)
    {
        if (!SingleInstance.Send(_identity, message, SingleInstance.SendTimeout))
        {
            return false;
        }

        Say($"{_version} handed over");
        return true;
    }

    // As a native library of another version would stop the real app.
    private static string? UseLibraries()
    {
        var program = Path.GetDirectoryName(_exe)!;
        return NativeLibraries.Problem(program, _version)
            ?? (Directory.GetFiles(Path.Combine(program, AppFiles.FolderOf(_version)), "*.dll").Any(f => File.ReadAllText(f) != _version) ? "mixed" : null);
    }

    private static int Run(AppStart start, string behaviour, string[] args)
    {
        Say($"{_version} started {string.Join(' ', args)}".TrimEnd());
        switch (behaviour)
        {
            case "newer-settings":
                File.WriteAllText(_settings, $$"""{ "theme": { "{{_version}}": 1 } }""");
                return 3;
            case "crash":
                return 3;
            case "open-then-hang" when !File.Exists(Path.Combine(_root, "crashed")):
                File.WriteAllText(Path.Combine(_root, "crashed"), string.Empty);
                start.Update!.Opened();
                Say($"{_version} crashes");
                return 3;
            case "crash-once" when !File.Exists(Path.Combine(_root, "crashed")):
                File.WriteAllText(Path.Combine(_root, "crashed"), string.Empty);
                return 3;
            case "leave":
                return 0;
            case "sign-out":
                // What Windows ends a process with when the person signs out.
                return 0x40010004;
            case "hang" or "open-then-hang":
                // Longer than any limit of a test, and an end all the same.
                _ = _stop.WaitOne(TimeSpan.FromMinutes(5));
                return 0;
        }

        using var clicked = new ManualResetEventSlim();
        start.Instance?.Attach(request =>
        {
            Say($"{_version} received {request.ClickArguments ?? "show"}");
            clicked.Set();
        });
        var isWatched = start.Update?.IsWatched == true;
        if (isWatched)
        {
            start.Update!.Opened();
        }

        Say($"{_version} up");
        switch (behaviour)
        {
            case "crash-later":
                WaitForTest();
                return 3;
            case "close-soon":
                // The installer gives a click on once it has seen the window.
                _ = clicked.Wait(TimeSpan.FromMinutes(1));
                return 0;
            case "hang-later":
                // Past the installer's limit for a window.
                if (!_stop.WaitOne(TimeSpan.FromSeconds(Limit("SWAP_START", 60) + 1)))
                {
                    Say($"{_version} is still there");
                }

                _ = _stop.WaitOne(TimeSpan.FromMinutes(5));
                return 0;
        }

        var swap = new UpdateSwap(Path.Combine(_root, "updates"), _exe, _version)
        {
            Done = Done,
            Launch = (program, to, token) => InstallerProcess.StartAsync(program, to, TimeSpan.FromSeconds(Limit("SWAP_READY", 60)), token),
        };
        try
        {
            if (isWatched)
            {
                start.Update!.Confirm();
            }

            if (swap.Untold() is { } ended)
            {
                Say($"{_version} tells {ended.Outcome}{(ended.HasNewSettings ? " and new settings" : string.Empty)}");
                swap.Told();
            }

            swap.CleanUp(isWatched);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say($"{_version} could not clean up");
        }

        if (args is ["update", var then] && Prepare(swap) == PrepareResult.Prepared)
        {
            switch (then)
            {
                case "close":
                    start.OnExit(swap.LetGo);
                    return 0;
                case "lose-the-installer":
                    start.OnExit(() => false);
                    return 0;
                case "die":
                    Die();
                    break;
                case "stay":
                    swap.Cancel();
                    Say($"{_version} stays");
                    break;
            }
        }

        // Until the test is done with it.
        _ = _stop.WaitOne(TimeSpan.FromMinutes(5));
        return 0;
    }

    private static PrepareResult Prepare(UpdateSwap swap)
    {
        const string To = "1.2.0";
        const string Name = $"DevOpsDeck-{To}-win-x64.zip";
        var bytes = File.ReadAllBytes(Path.Combine(_root, "updates", Name));
        var file = new UpdateManifestFile("win-x64", Name, bytes.Length, Convert.ToHexStringLower(SHA256.HashData(bytes)));
        _ = UpdateVersion.TryParse(To, out var next);
        var result = swap.PrepareAsync(new Update(next!, file, []), CancellationToken.None).GetAwaiter().GetResult();
        Say($"{_version} {result}");
        return result;
    }

    private static double Limit(string name, double seconds) =>
        Environment.GetEnvironmentVariable(name) is { } text ? double.Parse(text, System.Globalization.CultureInfo.InvariantCulture) : seconds;

    // After each change: noted, and at the one the test names the disk is full, or the process waits for the test, or it is
    // gone, once, as by a power cut.
    private static void Done(string step)
    {
        Append("steps.txt", step);
        if (Is("SWAP_FAIL_AT"))
        {
            throw new IOException("As on a full disk.");
        }

        if (Is("SWAP_WAIT_AT"))
        {
            WaitForTest();
            if (Environment.GetEnvironmentVariable("SWAP_REFUSED") is not null)
            {
                // The test has put something in the way of what comes next.
                DiskRetry.GiveUpOnce();
            }
        }

        if (Is("SWAP_CUT_AT") && !File.Exists(Path.Combine(_root, "cut")))
        {
            File.WriteAllText(Path.Combine(_root, "cut"), step);
            Die();
        }

        bool Is(string name) => step == Environment.GetEnvironmentVariable(name);
    }

    private static void WaitForTest()
    {
        using var goOn = EventWaitHandle.OpenExisting(Environment.GetEnvironmentVariable("SWAP_STOP") + ".GoOn");
        _ = goOn.WaitOne(TimeSpan.FromMinutes(1));
    }

    private static void Die()
    {
        using var me = Process.GetCurrentProcess();
        me.Kill();
        me.WaitForExit();
    }

    private static void Say(string line) => Append("said.txt", line);

    private static void Append(string file, string line)
    {
        var bytes = Encoding.UTF8.GetBytes(line + "\n");
        DiskRetry.Run(() =>
        {
            using var stream = new FileStream(Path.Combine(_root, file), FileMode.Append, FileAccess.Write, FileShare.Read);
            stream.Write(bytes);
        }, TimeSpan.FromSeconds(10));
    }
}
