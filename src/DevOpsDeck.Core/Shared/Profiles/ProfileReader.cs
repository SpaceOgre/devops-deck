using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace DevOpsDeck.App.Shared.Profiles;

/// <summary>
/// Reads a <c>*.profile.json</c> file. Unknown properties are ignored (newer files still load); a file that is not
/// JSON, has a value of the wrong type, misses something required or does not fit together (a target on an unknown
/// environment) gives one sentence saying where (the line, and the property's path) and what.
/// </summary>
public static class ProfileReader
{
    /// <summary>Reads the profile at <paramref name="path"/>.</summary>
    public static bool TryReadFile(string path, [NotNullWhen(true)] out Profile? profile, [NotNullWhen(false)] out string? error) =>
        TryReadFile(path, out profile, out _, out error);

    /// <summary>Reads the profile at <paramref name="path"/>, giving its text too (null when the file could not be read).</summary>
    public static bool TryReadFile(string path, [NotNullWhen(true)] out Profile? profile, out string? text, [NotNullWhen(false)] out string? error)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        text = null;
        string json;
        try
        {
            json = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            profile = null;
            error = $"{Path.GetFileName(path)} could not be read: {ex.Message}";
            return false;
        }

        text = json;
        return TryRead(json, Path.GetFileName(path), out profile, out error);
    }

    /// <summary>Reads a profile from <paramref name="json"/>; <paramref name="source"/> names it in errors.</summary>
    public static bool TryRead(string json, string source, [NotNullWhen(true)] out Profile? profile, [NotNullWhen(false)] out string? error)
    {
        profile = null;
        Profile? read;
        try
        {
            read = JsonSerializer.Deserialize(json, ProfileJsonContext.Default.Profile);
        }
        catch (JsonException ex)
        {
            error = Describe(source, ex);
            return false;
        }

        if (read is null)
        {
            error = $"{source} is empty: a profile is a JSON object with at least \"organizationUrl\".";
            return false;
        }

        error = ProfileValidation.Validate(read, source, ProfileLines.Read(json));
        if (error is not null)
        {
            return false;
        }

        profile = read;
        return true;
    }

    /// <summary>
    /// Reads <paramref name="json"/> as the profile editor does: the JSON error with its line, or every problem
    /// <see cref="ProfileValidation"/> finds, each with its line. <see cref="ProfileReading.Profile"/> is set when the text
    /// reads, also with problems (the forms show what it holds); <see cref="ProfileReading.IsValid"/> says whether it could
    /// be applied.
    /// </summary>
    internal static ProfileReading Check(string json, string source)
    {
        ArgumentNullException.ThrowIfNull(json);
        Profile? read;
        try
        {
            read = JsonSerializer.Deserialize(json, ProfileJsonContext.Default.Profile);
        }
        catch (JsonException ex)
        {
            return new ProfileReading.Unreadable(Describe(source, ex), ex.LineNumber is { } line ? (int)line + 1 : null);
        }

        if (read is null)
        {
            return new ProfileReading.Unreadable($"{source} is empty: a profile is a JSON object with at least \"organizationUrl\".", 1);
        }

        var lines = ProfileLines.Read(json);
        var problems = ProfileValidation.Problems(read, source, lines)
            .Select(p => new ProfileReading.Located(p, lines.LineOfNearest(p.Path)))
            .ToList();
        return new ProfileReading.Read(read, problems);
    }

    private static string Describe(string source, JsonException ex)
    {
        var line = ex.LineNumber is { } number ? $"line {number + 1}" : "somewhere";
        var path = string.IsNullOrEmpty(ex.Path) || ex.Path == "$" ? null : ex.Path.TrimStart('$', '.');

        // System.Text.Json says "could not be converted" for a value of the wrong type; anything else is a syntax error.
        var wrongType = ex.Message.StartsWith("The JSON value could not be converted", StringComparison.Ordinal);
        return path is null || !wrongType
            ? $"{source} is not valid JSON ({line})."
            : $"{source}, {line}: \"{path}\" has a value of the wrong type.";
    }
}

/// <summary>What <see cref="ProfileReader.Check"/> found: a text that does not read, or the profile it holds.</summary>
internal closed record ProfileReading
{
    /// <summary>The profile the text holds, when it reads as one (also with <see cref="Problems"/>).</summary>
    public Profile? Profile => this is Read read ? read.Held : null;

    /// <summary>Why the text does not read (not JSON, a value of the wrong type), or null.</summary>
    public string? JsonError => this is Unreadable not ? not.Why : null;

    /// <summary>The line of <see cref="JsonError"/>, when known.</summary>
    public int? JsonErrorLine => this is Unreadable not ? not.Line : null;

    /// <summary>What <see cref="ProfileValidation"/> found, each with its line.</summary>
    public IReadOnlyList<Located> Problems => this is Read read ? read.Found : [];

    /// <summary>Whether the text reads and holds together, so it could be applied.</summary>
    public bool IsValid => this is Read { Found.Count: 0 };

    /// <summary>A problem and its line.</summary>
    public sealed record Located(ProfileProblem Problem, int? Line);

    /// <summary>The text does not read.</summary>
    public sealed record Unreadable(string Why, int? Line) : ProfileReading;

    /// <summary>The text reads as a profile.</summary>
    public sealed record Read(Profile Held, IReadOnlyList<Located> Found) : ProfileReading;
}
