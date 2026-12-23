using System.Text;
using System.Text.Json;

namespace DevOpsDeck.App.Shared.Profiles;

/// <summary>
/// Where each property and array element of a profile starts, by path (<c>deployments.targets[2].environment</c>,
/// lower case, as names are matched ignoring case), so a validation error can name its line. System.Text.Json gives a
/// line only for its own errors; this reads the same text once more, with the same comment and trailing comma rules.
/// </summary>
internal sealed class ProfileLines
{
    private readonly Dictionary<string, int> _lines = new(StringComparer.Ordinal);

    private ProfileLines()
    {
    }

    /// <summary>The 1-based line where <paramref name="path"/> starts, or null when the text does not have it.</summary>
    public int? LineOf(string path) => _lines.TryGetValue(path.ToLowerInvariant(), out var line) ? line : null;

    /// <summary>
    /// The line of <paramref name="path"/>, else of the nearest entry or section holding it
    /// (<c>versioning.tag</c> left out: the line of <c>versioning</c>); null when the text has none of them.
    /// </summary>
    public int? LineOfNearest(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var current = path;
        while (current.Length > 0)
        {
            if (LineOf(current) is { } line)
            {
                return line;
            }

            var cut = Math.Max(current.LastIndexOf('.'), current.LastIndexOf('['));
            current = cut <= 0 ? string.Empty : current[..cut];
        }

        return null;
    }

    /// <summary>Indexes <paramref name="json"/>; text that does not read gives an index with what came before the fault.</summary>
    public static ProfileLines Read(string json)
    {
        var lines = new ProfileLines();
        var bytes = Encoding.UTF8.GetBytes(json);
        var newlines = new List<long>();
        for (var i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] == (byte)'\n')
            {
                newlines.Add(i);
            }
        }

        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        });

        // Each open object or array: its path, and for an array the next element's index.
        var frames = new List<(string Path, bool IsArray, int Next)>();
        string? property = null;
        try
        {
            while (reader.Read())
            {
                var line = LineAt(newlines, reader.TokenStartIndex);
                switch (reader.TokenType)
                {
                    case JsonTokenType.PropertyName:
                        property = reader.GetString();
                        lines.Add(Join(frames, property), line);
                        break;
                    case JsonTokenType.StartObject or JsonTokenType.StartArray:
                        var path = ValuePath(frames, ref property, lines, line);
                        frames.Add((path, reader.TokenType == JsonTokenType.StartArray, 0));
                        break;
                    case JsonTokenType.EndObject or JsonTokenType.EndArray:
                        frames.RemoveAt(frames.Count - 1);
                        break;
                    default:
                        ValuePath(frames, ref property, lines, line);
                        break;
                }
            }
        }
        catch (JsonException)
        {
            // The reader already said where the text fails; the lines up to there still help.
        }

        return lines;
    }

    private static string ValuePath(List<(string Path, bool IsArray, int Next)> frames, ref string? property, ProfileLines lines, int line)
    {
        if (frames.Count == 0)
        {
            return string.Empty;
        }

        var top = frames[^1];
        if (top.IsArray)
        {
            frames[^1] = top with { Next = top.Next + 1 };
            var element = $"{top.Path}[{top.Next}]";
            lines.Add(element, line);
            return element;
        }

        var path = Join(frames, property);
        property = null;
        return path;
    }

    private static string Join(List<(string Path, bool IsArray, int Next)> frames, string? property)
    {
        var parent = frames.Count == 0 ? string.Empty : frames[^1].Path;
        return parent.Length == 0 ? property ?? string.Empty : $"{parent}.{property}";
    }

    private void Add(string path, int line) => _lines.TryAdd(path.ToLowerInvariant(), line);

    private static int LineAt(List<long> newlines, long offset)
    {
        var index = newlines.BinarySearch(offset);
        return (index < 0 ? ~index : index) + 1;
    }
}
