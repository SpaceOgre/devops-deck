using System.Text.Json;
using System.Text.Json.Serialization;

namespace DevOpsDeck.App.Shared.Updates;

/// <summary>How far an update is. Written to the disk before what it names begins.</summary>
internal enum SwapStep
{
    /// <summary>The app unpacks the new version into its folder.</summary>
    Unpacking,

    /// <summary>It is unpacked, and the installer waits for the app to close or does not run yet.</summary>
    Prepared,

    /// <summary>The old exe is kept, and the new one takes its place now or has it: the version that runs says which.</summary>
    Replacing,

    /// <summary>The new version did not start, and the old exe takes its place back now or has it.</summary>
    PuttingBack,

    /// <summary>The new version works. What is left is to delete the old one.</summary>
    Installed,

    /// <summary>The old version is the one in use; <see cref="SwapState.Outcome"/> says why. What is left is to delete the new one.</summary>
    Ended,
}

/// <summary>Why the old version is still, or again, in use.</summary>
internal enum SwapOutcome
{
    /// <summary>It was interrupted.</summary>
    None,

    /// <summary>The person kept the app open, or closed it in another way.</summary>
    Cancelled,

    /// <summary>Another process holds the exe: a second DevOpsDeck, or a scanner.</summary>
    InUse,

    /// <summary>The program's folder did not take the new exe.</summary>
    NotWritten,

    /// <summary>The new version was in place, and two starts of it were seen to fail.</summary>
    DidNotStart,
}

/// <summary>
/// What a start has to know of an update that is under way or was cut short. It names everything that may be deleted for it:
/// the two versions' folders, by their versions, and the files in them.
/// </summary>
/// <param name="Step">How far it is.</param>
/// <param name="From">The version in use before.</param>
/// <param name="To">The new version.</param>
/// <param name="OldFiles">The files in the old version's folder.</param>
/// <param name="NewFiles">The files in the new version's folder.</param>
/// <param name="HasSettings">Whether the settings were copied before the new version came in.</param>
/// <param name="Outcome">Why it ended with the old version.</param>
/// <param name="IsTold">Whether the person was told of that.</param>
internal sealed record SwapState(
    SwapStep Step,
    string From,
    string To,
    IReadOnlyList<string> OldFiles,
    IReadOnlyList<string> NewFiles,
    bool HasSettings = false,
    SwapOutcome Outcome = SwapOutcome.None,
    bool IsTold = false)
{
    /// <summary>
    /// Whether a name is that of a file in a folder and nothing more: no other folder, drive, stream or device, and none that
    /// Windows would read as another name.
    /// </summary>
    public static bool IsFileName(string? name) =>
        name is { Length: > 0 and <= 120 }
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or ' ')
        && name[0] is not ('.' or ' ')
        && name[^1] is not ('.' or ' ')
        && !_devices.Contains(name.Split('.')[0].TrimEnd(), StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether all it names stays in the program's folder: the file is only a file on the disk.</summary>
    [JsonIgnore]
    public bool IsWhole =>
        IsVersion(From) && IsVersion(To) && From != To
        && OldFiles is not null && OldFiles.All(IsFileName)
        && NewFiles is not null && NewFiles.All(IsFileName);

    // Its text becomes a folder's name, a line in the log and one on the screen.
    private static bool IsVersion(string? text) => UpdateVersion.TryParse(text, out var version) && version.ToString() == text;

    private static readonly string[] _devices =
        ["CON", "PRN", "AUX", "NUL", .. Enumerable.Range(0, 10).SelectMany(i => new[] { $"COM{i}", $"LPT{i}" })];
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(SwapState))]
internal sealed partial class SwapJsonContext : JsonSerializerContext;

/// <summary><see cref="SwapState"/> on the disk, beside the exe: whoever can write it can replace the exe too.</summary>
internal sealed class SwapFile(string program)
{
    public const string Name = UpdateReader.App + "-update.json";
    private const string LockName = UpdateReader.App + "-update.lock";

    private readonly string _path = Path.Combine(program, Name);

    /// <summary>One look at the disk: every start of a released app asks.</summary>
    public bool Exists => File.Exists(_path);

    /// <summary>The state, or null when there is none that can be used, or it cannot be read now.</summary>
    public SwapState? Read()
    {
        try
        {
            return Exists ? ReadThere() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The state that is there; null when it is no state. One that cannot be read throws: that says nothing of it.</summary>
    public SwapState? ReadThere()
    {
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllBytes(_path), SwapJsonContext.Default.SwapState) is { IsWhole: true } state ? state : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Written beside it, flushed to the disk and renamed: a cut leaves the state before or this one, whole.</summary>
    public void Write(SwapState state)
    {
        var unfinished = _path + ".part";
        using (var stream = new FileStream(unfinished, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, state, SwapJsonContext.Default.SwapState);
            stream.Flush(flushToDisk: true);
        }

        DiskRetry.Run(() => File.Move(unfinished, _path, overwrite: true));
    }

    public void Delete() => DiskRetry.Run(() => File.Delete(_path));

    /// <summary>
    /// The one update at a time in this folder, whoever runs the app from it and in whichever Windows session: held until it is
    /// disposed or the process is gone. Null when another process holds it, or the folder cannot be written.
    /// </summary>
    public IDisposable? TryHold()
    {
        try
        {
            return new FileStream(Path.Combine(program, LockName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
