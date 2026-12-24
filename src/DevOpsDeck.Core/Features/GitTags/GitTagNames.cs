using System.Globalization;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Features.GitTags;

/// <summary>Which names a git tag can have, in words: git's own rules (git-check-ref-format) and the two Azure DevOps adds.</summary>
public static class GitTagNames
{
    /// <summary>The longest name Azure DevOps takes.</summary>
    public const int MaxLength = 250;

    private const string Refused = "~^:?*[\\";

    /// <summary>Why <paramref name="name"/> cannot be a tag's name, or null when it can. What is typed is not changed.</summary>
    public static string? Problem(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return "Give the tag a name.";
        }

        if (name.StartsWith("refs/", StringComparison.OrdinalIgnoreCase))
        {
            return $"Leave out {GitRefs.TagsPrefix}: only the tag's own name is typed.";
        }

        if (name.Any(char.IsWhiteSpace))
        {
            return "A tag's name has no spaces.";
        }

        if (name.Any(c => char.IsControl(c) || char.IsSurrogate(c) || CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.OtherNotAssigned))
        {
            return "The name has a character that cannot be seen, or that git does not take.";
        }

        if (name.FirstOrDefault(c => Refused.Contains(c, StringComparison.Ordinal)) is var refused and not '\0')
        {
            return $"A tag's name cannot have {refused}.";
        }

        if (name.Contains("..", StringComparison.Ordinal) || name.Contains("@{", StringComparison.Ordinal))
        {
            return $"A tag's name cannot have {(name.Contains("..", StringComparison.Ordinal) ? ".." : "@{")}.";
        }

        if (name[0] is '-' or '/' || name[^1] is '/' or '.' || name.Contains("//", StringComparison.Ordinal))
        {
            return "A tag's name cannot start with - or /, end with / or a full stop, or have // in it.";
        }

        if (name.Split('/').Any(part => part[0] == '.' || part.EndsWith(".lock", StringComparison.OrdinalIgnoreCase)))
        {
            return "No part of a tag's name can start with a full stop or end with .lock.";
        }

        return name.Length > MaxLength ? $"A tag's name has at most {MaxLength.ToString(CultureInfo.InvariantCulture)} characters."
            : GitClient.IsObjectId(name) ? "A name of 40 hexadecimal characters reads as a commit's id: choose another."
            : null;
    }
}
