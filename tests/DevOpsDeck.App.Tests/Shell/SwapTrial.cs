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

    // What a published version has in its folder.
    private static readonly string[] _files = [.. AppFiles.Libraries, .. AppFiles.Texts];

    private readonly EventWaitHandle _goOn;
    private readonly EventWaitHandle _box;

    /// <param name="next">How the new version behaves: <c>ok</c>, <c>crash</c>, <c>hang</c>.</param>
    public SwapTrial(string next = "ok")
    {
        _stop = new EventWaitHandle(false, EventResetMode.ManualReset, StopName);
        _goOn = new EventWaitHandle(false, EventResetMode.ManualReset, StopName + ".GoOn");
        _box = new EventWaitHandle(false, EventResetMode.ManualReset, StopName + ".Box");
        Program = _folder.File("program");
        Directory.CreateDirectory(Program);
        Directory.CreateDirectory(Updates);
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
        File.WriteAllText(SettingsFile, Settings);
        File.WriteAllText(Drafts, "the user's words");
        File.WriteAllText(Path.Combine(Program, "notes.txt"), "not the app's");
        File.WriteAllBytes(Path.Combine(Program, AppFiles.Exe), Exe("1.1.0 ok"));
        Directory.CreateDirectory(Path.Combine(Program, AppFiles.FolderOf("1.1.0")));
        foreach (var name in _files)
        {
            File.WriteAllText(Path.Combine(Program, AppFiles.FolderOf("1.1.0"), name), "1.1.0");
        }

        using var zip = ZipFile.Open(Path.Combine(Updates, "DevOpsDeck-1.2.0-win-x64.zip"), ZipArchiveMode.Create);
        Add(zip, AppFiles.Exe, Exe($"1.2.0 {next}"));
        foreach (var name in _files.Append("new.dll"))
        {
            Add(zip, $"{AppFiles.FolderOf("1.2.0")}/{name}", "1.2.0"u8.ToArray());
        }
    }

    /// <summary>As an instance of another folder that answers nobody: its place is taken until this is disposed.</summary>
    public IDisposable TakePlace() => new Mutex(false, $@"Local\{_identity}");

    private string StopName => $"{_identity}.Stop";

    public string Program { get; private set; }

    public string Updates => _folder.File("updates");

    public string SettingsFile => _folder.File("data/settings.json");

    public string Drafts => _folder.File("data/drafts.json");

    public string[] Said => Lines("said.txt");

    public string[] Steps => Lines("steps.txt");

    public bool WasCut => File.Exists(_folder.File("cut"));

    public SwapState? State => new SwapFile(Program).Read();

    /// <summary>The version whose exe is in its place.</summary>
    public string InPlace => File.ReadLines(Path.Combine(Program, AppFiles.Exe), Encoding.Latin1).Last().Split(' ')[0];

    /// <summary>For the processes started from now on, and those they start.</summary>
    public SwapTrial With(string name, string value)
    {
        _environment[name] = value;
        return this;
    }

    public void Without(string name) => _environment.Remove(name);

    /// <summary>The person moves the app's folder.</summary>
    public void Move()
    {
        var to = _folder.File("moved");
        DiskRetry.Run(() => Directory.Move(Program, to));
        Program = to;
    }

    /// <summary>Lets go on what waits at the step that <c>SWAP_WAIT_AT</c> names.</summary>
    public void GoOn() => _goOn.Set();

    public const string Taken = "taken";

    /// <summary>A scanner takes the exe away. A running one can be renamed, not deleted.</summary>
    public void TakeExe() => DiskRetry.Run(() => File.Move(Path.Combine(Program, AppFiles.Exe), Path.Combine(Program, Taken)));

    public void GiveExeBack() => DiskRetry.Run(() => File.Move(Path.Combine(Program, Taken), Path.Combine(Program, AppFiles.Exe)));

    /// <summary>Holds a file as another program does, once nobody else does.</summary>
    public static FileStream Open(string path, FileAccess access, FileShare share)
    {
        FileStream? held = null;
        DiskRetry.Run(() => held = new FileStream(path, FileMode.Open, access, share));
        return held!;
    }

    /// <summary>What waits, waits again.</summary>
    public void Hold() => _goOn.Reset();

    /// <summary>The person closes the message that <c>SWAP_BOX</c> keeps open.</summary>
    public void CloseBox() => _box.Set();

    /// <summary>Starts what is in the program's folder.</summary>
    public Process Start(params string[] arguments) => StartExe(AppFiles.Exe, arguments);

    /// <summary>Starts an exe by hand: nobody gives it a word.</summary>
    /// <param name="exe">Its path in the program's folder.</param>
    /// <param name="arguments">Its arguments.</param>
    public Process StartExe(string exe, params string[] arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(Program, exe), arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, WorkingDirectory = _folder.Path };
        start.Environment["SWAP_ROOT"] = _folder.Path;
        start.Environment["SWAP_IDENTITY"] = _identity;
        start.Environment["SWAP_STOP"] = StopName;
        foreach (var (name, value) in _environment)
        {
            start.Environment[name] = value;
        }

        var process = Process.Start(start)!;
        process.StandardInput.Close();
        return process;
    }

    /// <summary>Starts the old version, which prepares the new one, and then closes to let the installer work, or does <paramref name="then"/>.</summary>
    public void Update(string then = "close")
    {
        using var _ = Start("update", then);
    }

    public Task UntilSaidAsync(string line, int times = 1) => UntilAsync(() => Said.Count(l => l == line) >= times, $"'{line}'");

    /// <summary>Waits until the process was cut off at the step that <c>SWAP_CUT_AT</c> names.</summary>
    public Task UntilCutAsync() => UntilAsync(() => WasCut, "the cut");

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
        _goOn.Set();
        _box.Set();
        await Wait.UntilAsync(() => Own().Count == 0, "the processes to close", limit: TimeSpan.FromMinutes(1));
        _stop.Reset();
    }

    /// <summary>What is wrong with the version whose exe is in its place; empty when it has all its files and only those.</summary>
    public IEnumerable<string> Broken()
    {
        if (!File.Exists(Path.Combine(Program, AppFiles.Exe)))
        {
            return ["no exe"];
        }

        var version = InPlace;
        var folder = Path.Combine(Program, AppFiles.FolderOf(version));
        return _files.Where(f => !File.Exists(Path.Combine(folder, f)) || File.ReadAllText(Path.Combine(folder, f)) != version).Select(f => $"{version} has no {f} of its own");
    }

    /// <summary>What is wrong with the program's folder once <paramref name="version"/> is alone in it; empty when all is as it was unpacked.</summary>
    public IEnumerable<string> Wrong(string version)
    {
        var expected = _files.Concat(version == "1.2.0" ? ["new.dll"] : []).Select(f => $"{AppFiles.FolderOf(version)}{Path.DirectorySeparatorChar}{f}").Concat(["notes.txt", AppFiles.Exe]).ToList();
        var there = Directory.GetFiles(Program, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(Program, f)).ToList();
        return Broken().Concat(InPlace == version ? [] : [$"{InPlace} is in place"])
            .Concat(there.Except(expected).Select(f => $"{f} is left"))
            .Concat(expected.Except(there).Select(f => $"{f} is missing"))
            .Concat(Directory.GetDirectories(Program).Where(d => Path.GetFileName(d) != AppFiles.FolderOf(version)).Select(d => $"{Path.GetFileName(d)} is left"));
    }

    public void Dispose()
    {
        foreach (var process in Own())
        {
            process.Kill();
            process.WaitForExit();
        }

        _stop.Dispose();
        _goOn.Dispose();
        _box.Dispose();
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
