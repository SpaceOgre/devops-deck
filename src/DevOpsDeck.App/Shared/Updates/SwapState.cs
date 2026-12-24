using System.Text.Json;
using System.Text.Json.Serialization;

namespace DevOpsDeck.App.Shared.Updates;

/// <summary>How far the exchange of the program's files is. Written to the disk before what it names begins.</summary>
internal enum SwapStep
{
    /// <summary>The new version is unpacked beside the program, which is untouched.</summary>
    Prepared,

    /// <summary>The files are being replaced, the exe last: while the exe is the old one, some others may be new.</summary>
    Replacing,

    /// <summary>All files are the new version's, which has not drawn its first frame yet.</summary>
    Placed,

    /// <summary>The old version is being put back, the exe first: once the exe is the old one, some others may still be new.</summary>
    PuttingBack,

    /// <summary>Over, and the old version is the one in use; <see cref="SwapState.Outcome"/> says why.</summary>
    Ended,
}

/// <summary>Why the old version is still, or again, in use.</summary>
internal enum SwapOutcome
{
    /// <summary>It was interrupted; the download is still good.</summary>
    None,

    /// <summary>Another process runs from the program's folder.</summary>
    InUse,

    /// <summary>The program's folder did not take the files.</summary>
    NotWritten,

    /// <summary>The new version was in place and did not get to its first frame.</summary>
    DidNotStart,
}

/// <summary>What whichever version starts next has to know of an exchange that is under way or was cut short.</summary>
/// <param name="Step">How far it is.</param>
/// <param name="Program">The program's folder.</param>
/// <param name="From">The version in use before.</param>
/// <param name="To">The new version.</param>
/// <param name="Next">The new version's folder, by its name in the updates' folder.</param>
/// <param name="Before">The folder of the files that are replaced, by its name there.</param>
/// <param name="Files">The new version's files.</param>
/// <param name="Added">Those of them that the old version had not.</param>
/// <param name="IsTried">Whether the new version was started from its place.</param>
/// <param name="HasSettings">Whether the settings were copied before that start.</param>
/// <param name="Outcome">Why it ended with the old version.</param>
internal sealed record SwapState(
    SwapStep Step,
    string Program,
    string From,
    string To,
    string Next,
    string Before,
    IReadOnlyList<string> Files,
    IReadOnlyList<string>? Added = null,
    bool IsTried = false,
    bool HasSettings = false,
    SwapOutcome Outcome = SwapOutcome.None)
{
    /// <summary>The program's exe: the one file with the app's own code, and so what decides which version starts.</summary>
    public const string Exe = UpdateReader.App + ".exe";

    /// <summary>Whether files may still be exchanged: nothing of it may be cleaned up.</summary>
    [JsonIgnore]
    public bool IsUnderWay => Step is SwapStep.Replacing or SwapStep.Placed or SwapStep.PuttingBack;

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

    /// <summary>Whether every name in it stays where it belongs: the file is only a file on the disk.</summary>
    [JsonIgnore]
    public bool IsWhole =>
        Path.IsPathFullyQualified(Program ?? string.Empty)
        && IsFileName(Next) && IsFileName(Before)
        && Files is { Count: > 0 } && Files.All(IsFileName) && Files.Contains(Exe)
        && (Added ?? []).All(Files.Contains);

    private static readonly string[] _devices =
        ["CON", "PRN", "AUX", "NUL", .. Enumerable.Range(0, 10).SelectMany(i => new[] { $"COM{i}", $"LPT{i}" })];
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(SwapState))]
internal sealed partial class SwapJsonContext : JsonSerializerContext;

/// <summary><see cref="SwapState"/> on the disk: <c>swap.json</c> in the updates' folder.</summary>
internal sealed class SwapFile(string updates)
{
    public const string Name = "swap.json";

    private readonly string _path = Path.Combine(updates, Name);

    /// <summary>One look at the disk: every start of the app asks.</summary>
    public bool Exists => File.Exists(_path);

    /// <summary>The state, or null when there is none that can be used.</summary>
    public SwapState? Read()
    {
        try
        {
            return Exists && JsonSerializer.Deserialize(File.ReadAllBytes(_path), SwapJsonContext.Default.SwapState) is { IsWhole: true } state ? state : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Written beside it, flushed to the disk and renamed: a cut leaves the state before or this one, whole.</summary>
    public void Write(SwapState state)
    {
        Directory.CreateDirectory(updates);
        var unfinished = _path + ".part";
        using (var stream = new FileStream(unfinished, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, state, SwapJsonContext.Default.SwapState);
            stream.Flush(flushToDisk: true);
        }

        DiskRetry.Run(() => File.Move(unfinished, _path, overwrite: true));
    }

    public void Delete() => DiskRetry.Run(() => File.Delete(_path));
}
