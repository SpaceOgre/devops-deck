using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using DevOpsDeck.App.Shared.Updates;
using DevOpsDeck.App.Shell;

namespace DevOpsDeck.SwapApp;

/// <summary>
/// An app of invented versions. Which one an exe is, and how it behaves, stands in a line after the end of the program:
/// <c>1.2.0 crash</c>. Its other files hold the version they belong to, and it starts only with its own, as a native library of
/// another version would stop the real app. All it reads and writes is under the folder that <c>SWAP_ROOT</c> names.
/// </summary>
internal static class Program
{
    private const int Mixed = 9;

    private static readonly string _root = Environment.GetEnvironmentVariable("SWAP_ROOT")!;
    private static readonly string _updates = Path.Combine(_root, "updates");
    private static readonly string _settings = Path.Combine(_root, "data", "settings.json");
    private static readonly string _identity = Environment.GetEnvironmentVariable("SWAP_IDENTITY")!;
    private static readonly EventWaitHandle _stop = new(false, EventResetMode.ManualReset, Environment.GetEnvironmentVariable("SWAP_STOP"));
    private static readonly string _exe = Environment.ProcessPath!;

    public static int Main(string[] args)
    {
        var own = File.ReadLines(_exe, Encoding.Latin1).Last().Split(' ');
        var (version, behaviour) = (own[0], own[1]);
        DiskRetry.Limit = TimeSpan.FromSeconds(Limit("SWAP_DISK", 10));
        if (args is [UpdateInstaller.Argument])
        {
            return new UpdateInstaller(_updates, _settings, _identity, Done)
            {
                CloseLimit = TimeSpan.FromSeconds(Limit("SWAP_CLOSE", 20)),
                StartLimit = TimeSpan.FromSeconds(Limit("SWAP_START", 60)),
            }.Run(_exe);
        }

        var instance = SingleInstance.TryClaim(_identity);
        var isOnly = instance is not null;
        if (instance is null)
        {
            var message = args is ["click", var click] ? InstanceMessage.Open(click)! : InstanceMessage.Show;
            if (SingleInstance.Send(_identity, message, SingleInstance.SendTimeout))
            {
                Say($"{version} handed over");
                return 0;
            }
        }

        var update = new UpdateStart(_updates, _settings, Path.GetDirectoryName(_exe)!, version, Done);
        if (!update.GoesOn(isOnly))
        {
            instance?.Dispose();
            return 0;
        }

        // The other files are loaded from here on.
        if (Directory.GetFiles(Path.GetDirectoryName(_exe)!, "*.dll").Any(f => File.ReadAllText(f) != version))
        {
            Say($"{version} mixed");
            return Mixed;
        }

        Say($"{version} started {string.Join(' ', args)}".TrimEnd());
        if (behaviour == "newer-settings")
        {
            File.WriteAllText(_settings, $$"""{ "theme": { "{{version}}": 1 } }""");
        }

        switch (behaviour)
        {
            case "crash" or "newer-settings":
                return 3;
            case "leave":
                return 0;
            case "hang":
                // Longer than any limit of a test, and an end all the same.
                _ = _stop.WaitOne(TimeSpan.FromMinutes(5));
                return 0;
        }

        instance?.Attach(request => Say($"{version} received {request.ClickArguments ?? "show"}"));
        if (update.IsFirst)
        {
            update.Confirm();
        }

        Say($"{version} up");
        if (args is ["update", var to])
        {
            Prepare(version, to);
            instance?.Dispose();
            return UpdateInstaller.Launch(_updates) ? 0 : 4;
        }

        // Until the test is done with it.
        _ = _stop.WaitOne(TimeSpan.FromMinutes(5));
        return 0;
    }

    private static void Prepare(string from, string to)
    {
        var name = $"DevOpsDeck-{to}-win-x64.zip";
        var bytes = File.ReadAllBytes(Path.Combine(_updates, name));
        var file = new UpdateManifestFile("win-x64", name, bytes.Length, Convert.ToHexStringLower(SHA256.HashData(bytes)));
        _ = UpdateVersion.TryParse(from, out var current);
        _ = UpdateVersion.TryParse(to, out var next);
        Say($"{from} {new UpdateSwap(_updates, _exe).PrepareAsync(new Update(next!, file, []), current!, CancellationToken.None).GetAwaiter().GetResult()}");
    }

    private static double Limit(string name, double seconds) =>
        Environment.GetEnvironmentVariable(name) is { } text ? double.Parse(text, System.Globalization.CultureInfo.InvariantCulture) : seconds;

    // After each change: noted, and at the one the test names the process is gone, once, as by a power cut.
    private static void Done(string step)
    {
        Append("steps.txt", step);
        if (step == Environment.GetEnvironmentVariable("SWAP_CUT_AT") && !File.Exists(Path.Combine(_root, "cut")))
        {
            File.WriteAllText(Path.Combine(_root, "cut"), step);
            using var me = Process.GetCurrentProcess();
            me.Kill();
            me.WaitForExit();
        }
    }

    private static void Say(string line) => Append("said.txt", line);

    private static void Append(string file, string line)
    {
        var bytes = Encoding.UTF8.GetBytes(line + "\n");
        DiskRetry.Run(() =>
        {
            using var stream = new FileStream(Path.Combine(_root, file), FileMode.Append, FileAccess.Write, FileShare.Read);
            stream.Write(bytes);
        });
    }
}
