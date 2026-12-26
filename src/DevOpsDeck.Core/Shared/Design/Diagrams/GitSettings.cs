using System.Text.Json;
using System.Text.RegularExpressions;

namespace DevOpsDeck.App.Shared.Design.Diagrams;

/// <summary>The settings of a git graph that say what is drawn, as a line <c>%%{init: {'gitGraph': {…}}}%%</c> gives them.</summary>
internal sealed partial class GitSettings
{
    // Those that change only room and size.
    private static readonly string[] _looks = ["titleTopMargin", "diagramPadding", "nodeLabel", "arrowMarkerAbsolute", "useMaxWidth", "useWidth"];

    private readonly SortedSet<string> _notFollowed = new(StringComparer.Ordinal);

    public string MainName { get; private set; } = "main";

    public double MainOrder { get; private set; }

    public bool ShowsLanes { get; private set; } = true;

    public bool ShowsNames { get; private set; } = true;

    /// <summary>What is not done as they ask, by its name in <see cref="DiagramSource"/>.</summary>
    public IEnumerable<string> NotFollowed => _notFollowed;

    /// <summary>Takes a line of settings; false for one that cannot be read whole. Of two the later one counts.</summary>
    public bool Take(string line)
    {
        if (Line().Match(line) is not { Success: true } match)
        {
            return false;
        }

        try
        {
            // Mermaid reads either quotes so.
            using var settings = JsonDocument.Parse(match.Groups["json"].Value.Replace('\'', '"'));
            return settings.RootElement.ValueKind == JsonValueKind.Object && settings.RootElement.EnumerateObject().All(TakeOne);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private bool TakeOne(JsonProperty setting)
    {
        if (setting.Name != "gitGraph")
        {
            _notFollowed.Add("look");
            return true;
        }

        return setting.Value.ValueKind == JsonValueKind.Object && setting.Value.EnumerateObject().All(TakeOwn);
    }

    private bool TakeOwn(JsonProperty setting)
    {
        var value = setting.Value;
        switch (setting.Name)
        {
            case "mainBranchName" when value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } name:
                MainName = name;
                return true;
            case "mainBranchOrder" when value.ValueKind == JsonValueKind.Number:
                MainOrder = value.GetDouble();
                return true;
            case "showBranches" when value.ValueKind is JsonValueKind.True or JsonValueKind.False:
                ShowsLanes = value.GetBoolean();
                return true;
            case "showCommitLabel" when value.ValueKind is JsonValueKind.True or JsonValueKind.False:
                ShowsNames = value.GetBoolean();
                return true;
            case "rotateCommitLabel" when value.ValueKind is JsonValueKind.True or JsonValueKind.False:
                Mark("turned", value.GetBoolean());
                return true;
            case "parallelCommits" when value.ValueKind is JsonValueKind.True or JsonValueKind.False:
                Mark("parallel", value.GetBoolean());
                return true;
            default:
                return _looks.Contains(setting.Name);
        }
    }

    private void Mark(string what, bool isAsked)
    {
        _notFollowed.Remove(what);
        if (isAsked)
        {
            _notFollowed.Add(what);
        }
    }

    [GeneratedRegex(@"^%%\{\s*init(?:ialize)?\s*:\s*(?<json>\{.*\})\s*\}%%$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();
}
