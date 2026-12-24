using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using DevOpsDeck.App.Shared.Updates;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shell;

/// <summary>
/// An invented app (<c>tests/DevOpsDeck.SwapApp</c>) in a temporary folder, with data, a downloaded version and an instance
/// identity of its own: real processes that reach nothing of the app on this computer.
/// </summary>
internal sealed class SwapTrial : IDisposable
{
    public const string Settings = """{ "theme": "Dark" }""";

    private static readonly string _app = Path.Combine(AppContext.BaseDirectory, "swapapp", "DevOpsDeck.SwapApp.exe");

    private readonly TempFolder _folder = new();
    private readonly string _identity = $"DevOpsDeck.SwapTrial.{Guid.NewGuid():N}";
    private readonly Dictionary<string, string> _environment = [];
    private readonly EventWaitHandle _stop;

    /// <param name="next">How the new version behaves: <c>ok</c>, <c>crash</c>, <c>hang</c>.</param>
    public SwapTrial(string next = "ok")
    {
        _stop = new EventWaitHandle(false, EventResetMode.ManualReset, StopName);
        Directory.CreateDirectory(Program);
        Directory.CreateDirectory(Updates);
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
        File.WriteAllText(SettingsFile, Settings);
        File.WriteAllText(Drafts, "the user's words");
        File.WriteAllText(Path.Combine(Program, "notes.txt"), "not the app's");
        File.WriteAllBytes(Path.Combine(Program, SwapState.Exe), Exe("1.1.0 ok"));
        File.WriteAllText(Path.Combine(Program, "a.dll"), "1.1.0");
        File.WriteAllText(Path.Combine(Program, "b.dll"), "1.1.0");
        using var zip = ZipFile.Open(Path.Combine(Updates, "DevOpsDeck-1.2.0-win-x64.zip"), ZipArchiveMode.Create);
        Add(zip, SwapState.Exe, Exe($"1.2.0 {next}"));
        foreach (var name in (string[])["a.dll", "b.dll", "c.dll"])
        {
            Add(zip, name, "1.2.0"u8.ToArray());
        }
    }

    private string StopName => $"{_identity}.Stop";

    public string Program => _folder.File("program");

    public string Updates => _folder.File("updates");

    public string SettingsFile => _folder.File("data/settings.json");

    public string Drafts => _folder.File("data/drafts.json");

    public string[] Said => Lines("said.txt");

    public string[] Steps => Lines("steps.txt");

    public bool WasCut => File.Exists(_folder.File("cut"));

    public SwapState? State => new SwapFile(Updates).Read();

    /// <summary>For the processes started from now on, and those they start.</summary>
    public SwapTrial With(string name, string value)
    {
        _environment[name] = value;
        return this;
    }

    public void Without(string name) => _environment.Remove(name);

    /// <summary>Starts what is in the program's folder.</summary>
    public Process Start(params string[] arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(Program, SwapState.Exe), arguments) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = _folder.Path };
        start.Environment["SWAP_ROOT"] = _folder.Path;
        start.Environment["SWAP_IDENTITY"] = _identity;
        start.Environment["SWAP_STOP"] = StopName;
        foreach (var (name, value) in _environment)
        {
            start.Environment[name] = value;
        }

        return Process.Start(start)!;
    }

    /// <summary>Starts the old version, which prepares the new one, closes and hands over to it.</summary>
    public void Update()
    {
        using var _ = Start("update", "1.2.0");
    }

    public Task UntilSaidAsync(string line, int times = 1) => UntilAsync(() => Said.Count(l => l == line) >= times, $"'{line}'");

    /// <summary>Waits for <paramref name="met"/>; a failure says what the processes said and did.</summary>
    public async Task UntilAsync(Func<bool> met, string what)
    {
        try
        {
            await Wait.UntilAsync(met, what, limit: TimeSpan.FromMinutes(1));
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"{ex.Message} Said: {string.Join(" | ", Said)}. Steps: {string.Join(" | ", Steps)}.", ex);
        }
    }

    /// <summary>Lets the running version close, and waits until nothing runs from the folders.</summary>
    public async Task CloseAsync()
    {
        _stop.Set();
        await Wait.UntilAsync(() => Own().Count == 0, "the processes to close", limit: TimeSpan.FromMinutes(1));
        _stop.Reset();
    }

    /// <summary>What is wrong with the program's folder for <paramref name="version"/>; empty when it is whole.</summary>
    public IEnumerable<string> Wrong(string version)
    {
        var expected = new List<string> { "a.dll", "b.dll", "notes.txt", SwapState.Exe };
        if (version == "1.2.0")
        {
            expected.Add("c.dll");
        }

        var there = Directory.GetFiles(Program).Select(f => Path.GetFileName(f)!).ToList();
        return there.Except(expected).Select(f => $"{f} is left")
            .Concat(expected.Except(there).Select(f => $"{f} is missing"))
            .Concat(there.Where(f => f.EndsWith(".dll", StringComparison.Ordinal) && File.ReadAllText(Path.Combine(Program, f)) != version).Select(f => $"{f} is another version's"));
    }

    public void Dispose()
    {
        foreach (var process in Own())
        {
            process.Kill();
            process.WaitForExit();
        }

        _stop.Dispose();
        _folder.Dispose();
    }

    // Only those that run from this trial's folder: the user's own app has the same name.
    private List<Process> Own() => [.. Process.GetProcessesByName(UpdateReader.App).Where(p =>
    {
        try
        {
            return p.MainModule?.FileName.StartsWith(_folder.Path, StringComparison.OrdinalIgnoreCase) == true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    })];

    private string[] Lines(string name)
    {
        try
        {
            using var reader = new StreamReader(new FileStream(_folder.File(name), FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        }
        catch (IOException)
        {
            return [];
        }
    }

    private static byte[] Exe(string trailer) => [.. File.ReadAllBytes(_app), .. Encoding.UTF8.GetBytes("\n" + trailer)];

    private static void Add(ZipArchive zip, string name, byte[] bytes)
    {
        using var entry = zip.CreateEntry($"DevOpsDeck-1.2.0-win-x64/{name}", CompressionLevel.NoCompression).Open();
        entry.Write(bytes);
    }
}
