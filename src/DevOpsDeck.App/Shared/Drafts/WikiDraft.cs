using System.Text.Json.Serialization;

namespace DevOpsDeck.App.Shared.Drafts;

/// <summary>Which page a text is of: one text for each on this computer.</summary>
/// <param name="ProjectId">The project.</param>
/// <param name="WikiId">The wiki.</param>
/// <param name="Branch">The branch, or null when the wiki names none.</param>
/// <param name="Path">The page's path, also of one that is not there yet.</param>
public sealed record WikiDraftKey(Guid ProjectId, Guid WikiId, string? Branch, string Path)
{
    internal string FileName => DraftFiles.NameOf($"{ProjectId:D}/{WikiId:D}/{Branch}/{Path}");
}

/// <summary>A wiki page's text written and not saved, with what it was written from.</summary>
public sealed record WikiDraft
{
    /// <summary>The page.</summary>
    public required WikiDraftKey Page { get; init; }

    /// <summary>Whether the page is not there yet: saving creates it.</summary>
    public bool IsNew { get; init; }

    /// <summary>The page's text as it was read; empty for a new page.</summary>
    public required string Base { get; init; }

    /// <summary>That text's version, which a save names; null for a new page.</summary>
    public string? Version { get; init; }

    /// <summary>What was written, with the line endings of the box.</summary>
    public required string Text { get; init; }

    /// <summary>The names of the pictures added and not uploaded, whose files are beside it.</summary>
    public IReadOnlyList<string> Pictures { get; init; } = [];

    /// <summary>
    /// What was last sent without a clear answer, on disk before the request goes out; null once it is answered. The page then says
    /// whether it arrived.
    /// </summary>
    public string? Sent { get; init; }

    /// <summary>When it was last written.</summary>
    public DateTimeOffset At { get; init; }
}

/// <summary>One text on disk. A change an older version cannot read raises <see cref="CurrentVersion"/>.</summary>
internal sealed record WikiDraftFile(int Version, WikiDraft? Draft)
{
    public const int CurrentVersion = 1;
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(WikiDraftFile))]
internal sealed partial class WikiDraftJsonContext : JsonSerializerContext;
