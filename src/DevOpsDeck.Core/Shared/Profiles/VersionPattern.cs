namespace DevOpsDeck.App.Shared.Profiles;

/// <summary>
/// Checks a version pattern from a profile (<c>v{major}.{minor}.{patch}</c>, <c>release/{major}.{minor}</c>): literal text
/// and placeholders in braces. Only whether it can be read; matching tags against it is the Releases slice's.
/// </summary>
public static class VersionPattern
{
    /// <summary>The placeholders a pattern may hold.</summary>
    public static IReadOnlyList<string> Placeholders { get; } = ["major", "minor", "patch"];

    /// <summary>
    /// Null when <paramref name="pattern"/> has each of <paramref name="required"/> exactly once, no other placeholder,
    /// no stray brace and no two placeholders side by side (they could not be told apart); else why not, in words.
    /// </summary>
    public static string? Problem(string pattern, IReadOnlyCollection<string> required)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(required);
        var seen = new List<string>();
        var previousWasPlaceholder = false;
        for (var i = 0; i < pattern.Length; i++)
        {
            switch (pattern[i])
            {
                case '}':
                    return $"a '}}' at {i + 1} closes nothing";
                case '{':
                    var end = pattern.IndexOf('}', i + 1);
                    if (end < 0)
                    {
                        return $"the '{{' at {i + 1} is never closed";
                    }

                    var name = pattern[(i + 1)..end];
                    if (!Placeholders.Contains(name, StringComparer.Ordinal) || !required.Contains(name, StringComparer.Ordinal))
                    {
                        return $"{{{name}}} is not a placeholder here; use {string.Join(", ", required.Select(r => $"{{{r}}}"))}";
                    }

                    if (seen.Contains(name, StringComparer.Ordinal))
                    {
                        return $"{{{name}}} appears twice";
                    }

                    if (previousWasPlaceholder)
                    {
                        return $"{{{name}}} follows another placeholder with nothing between them";
                    }

                    seen.Add(name);
                    previousWasPlaceholder = true;
                    i = end;
                    break;
                default:
                    previousWasPlaceholder = false;
                    break;
            }
        }

        var missing = required.Where(r => !seen.Contains(r, StringComparer.Ordinal)).Select(r => $"{{{r}}}").ToList();
        return missing.Count > 0 ? $"it has no {string.Join(" or ", missing)}" : null;
    }
}
