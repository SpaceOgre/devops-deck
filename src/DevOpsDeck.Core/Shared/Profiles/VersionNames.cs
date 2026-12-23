using System.Globalization;
using System.Text;
using DevOpsDeck.AzureDevOps;
namespace DevOpsDeck.App.Shared.Profiles;

/// <summary>
/// Versions read from tag and branch names through the profile's patterns (<c>versioning.tag</c>,
/// <c>versioning.releaseBranch</c>): plain functions, the one version parser of the app, used by the Deployments slice
/// (a run's tag ref) and the Releases slice (the tag list, release branches). A pattern is literal text and
/// <c>{major}</c>, <c>{minor}</c>, <c>{patch}</c> placeholders (checked when the profile was read, <see cref="VersionPattern"/>);
/// literal text matches exactly (case counts, as in git), a placeholder matches 1 to 9 digits without a leading zero
/// (<c>0</c> itself is fine). A name that does not match is not a version and is ignored, never an error.
/// </summary>
public static class VersionNames
{
    private const int MaxDigits = 9;

    /// <summary>
    /// The version a tag names under <paramref name="pattern"/> (<c>v{major}.{minor}.{patch}</c>), with or without
    /// <c>refs/tags/</c>; null when it does not match.
    /// </summary>
    public static VersionNumber? TryParseTag(string pattern, string? tagName)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        if (string.IsNullOrEmpty(tagName))
        {
            return null;
        }

        var name = GitRefs.Tag(tagName);
        return Match(pattern, name) is { } parts && parts.Major is { } major && parts.Minor is { } minor && parts.Patch is { } patch
            ? new VersionNumber(major, minor, patch)
            : null;
    }

    /// <summary>
    /// The line a branch is the release branch of under <paramref name="pattern"/> (<c>release/{major}.{minor}</c>), with
    /// or without <c>refs/heads/</c>; null when it does not match.
    /// </summary>
    public static VersionLine? TryParseReleaseBranch(string pattern, string? branchName)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        if (string.IsNullOrEmpty(branchName))
        {
            return null;
        }

        var name = GitRefs.Branch(branchName);
        return Match(pattern, name) is { Patch: null } parts && parts.Major is { } major && parts.Minor is { } minor
            ? new VersionLine(major, minor)
            : null;
    }

    /// <summary>The tag name of <paramref name="version"/> under <paramref name="pattern"/> (<c>v2.8.0</c>), without <c>refs/tags/</c>.</summary>
    public static string TagName(string pattern, VersionNumber version) => Fill(pattern, version.Major, version.Minor, version.Patch);

    /// <summary>The release branch of <paramref name="line"/> under <paramref name="pattern"/> (<c>release/2.8</c>), without <c>refs/heads/</c>.</summary>
    public static string ReleaseBranch(string pattern, VersionLine line) => Fill(pattern, line.Major, line.Minor, null);

    /// <summary>
    /// The literal text a pattern starts with, up to its first placeholder (<c>v</c> for <c>v{major}.{minor}.{patch}</c>):
    /// what the tag list is narrowed to (<c>filter=tags/v</c>), so other tags are not read.
    /// </summary>
    public static string LiteralPrefix(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        var brace = pattern.IndexOf('{', StringComparison.Ordinal);
        return brace < 0 ? pattern : pattern[..brace];
    }

    /// <summary>
    /// The version a run built from: its <paramref name="sourceBranch"/> is a tag ref whose name matches
    /// <paramref name="versioning"/>'s tag pattern. Null without a versioning section, for a branch, or for a tag the
    /// pattern does not match.
    /// </summary>
    public static VersionNumber? FromRef(string? sourceBranch, VersioningSettings? versioning) =>
        versioning is not null && TagOfRef(sourceBranch) is { } tag ? TryParseTag(versioning.Tag, tag) : null;

    /// <summary>The tag's name when <paramref name="sourceBranch"/> is a tag ref (<c>refs/tags/v2.8.0</c> gives <c>v2.8.0</c>), else null.</summary>
    public static string? TagOfRef(string? sourceBranch) =>
        sourceBranch is not null
            && sourceBranch.StartsWith(GitRefs.TagsPrefix, StringComparison.OrdinalIgnoreCase)
            && sourceBranch.Length > GitRefs.TagsPrefix.Length
                ? sourceBranch[GitRefs.TagsPrefix.Length..]
                : null;

    // Walks the pattern: literal text must be there as written, a placeholder takes the digits up to the next literal.
    private static (int? Major, int? Minor, int? Patch)? Match(string pattern, string name)
    {
        int? major = null, minor = null, patch = null;
        var at = 0;
        for (var i = 0; i < pattern.Length; i++)
        {
            if (pattern[i] != '{')
            {
                if (at >= name.Length || name[at] != pattern[i])
                {
                    return null;
                }

                at++;
                continue;
            }

            var end = pattern.IndexOf('}', i + 1);
            if (end < 0)
            {
                return null;
            }

            var placeholder = pattern[(i + 1)..end];
            var start = at;
            while (at < name.Length && char.IsAsciiDigit(name[at]) && at - start < MaxDigits + 1)
            {
                at++;
            }

            var digits = name[start..at];
            if (digits.Length is 0 or > MaxDigits || (digits.Length > 1 && digits[0] == '0'))
            {
                return null;
            }

            var number = int.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture);
            switch (placeholder)
            {
                case "major" when major is null:
                    major = number;
                    break;
                case "minor" when minor is null:
                    minor = number;
                    break;
                case "patch" when patch is null:
                    patch = number;
                    break;
                default:
                    return null;
            }

            i = end;
        }

        return at == name.Length ? (major, minor, patch) : null;
    }

    private static string Fill(string pattern, int major, int minor, int? patch)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        var text = new StringBuilder(pattern.Length + 8);
        for (var i = 0; i < pattern.Length; i++)
        {
            var end = pattern[i] == '{' ? pattern.IndexOf('}', i + 1) : -1;
            if (end < 0)
            {
                text.Append(pattern[i]);
                continue;
            }

            int? value = pattern[(i + 1)..end] switch
            {
                "major" => major,
                "minor" => minor,
                "patch" => patch,
                _ => null,
            };
            if (value is { } number)
            {
                text.Append(number.ToString(CultureInfo.InvariantCulture));
            }
            else
            {
                text.Append(pattern, i, end - i + 1);
            }

            i = end;
        }

        return text.ToString();
    }
}
