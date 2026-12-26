using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;
using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Shared.Updates;

/// <summary>
/// A version of this app, <c>1.2.0</c> or a prerelease <c>1.2.0-rc.1</c>, in Semantic Versioning's order: a prerelease is
/// below its release, and its parts are compared as numbers where both are numbers.
/// </summary>
/// <param name="Number">The three numbers.</param>
/// <param name="Suffix">What follows the hyphen, <c>rc.1</c>; empty for a release.</param>
internal sealed partial record UpdateVersion(VersionNumber Number, string Suffix) : IComparable<UpdateVersion>
{
    public bool IsPrerelease => Suffix.Length > 0;

    /// <summary>Reads exactly the form release.yml accepts for a tag, without the <c>v</c>; anything else is no version.</summary>
    public static bool TryParse(string? text, [NotNullWhen(true)] out UpdateVersion? version)
    {
        version = null;
        var match = Form().Match(text ?? "");
        if (!match.Success || !Part("major", out var major) || !Part("minor", out var minor) || !Part("patch", out var patch))
        {
            return false;
        }

        version = new UpdateVersion(new VersionNumber(major, minor, patch), match.Groups["suffix"].Value);
        return true;

        bool Part(string name, out int number) => int.TryParse(match.Groups[name].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out number);
    }

    public int CompareTo(UpdateVersion? other)
    {
        if (other is null)
        {
            return 1;
        }

        var number = Number.CompareTo(other.Number);
        if (number != 0 || Suffix == other.Suffix)
        {
            return number;
        }

        return (IsPrerelease, other.IsPrerelease) switch
        {
            (false, _) => 1,
            (_, false) => -1,
            _ => CompareSuffixes(Suffix.Split('.'), other.Suffix.Split('.')),
        };
    }

    public override string ToString() => IsPrerelease ? $"{Number}-{Suffix}" : Number.ToString();

    private static int CompareSuffixes(string[] left, string[] right)
    {
        for (var i = 0; i < Math.Min(left.Length, right.Length); i++)
        {
            var part = ComparePart(left[i], right[i]);
            if (part != 0)
            {
                return part;
            }
        }

        return left.Length.CompareTo(right.Length);
    }

    // Numbers have no leading zero, so the longer one is the larger one, whatever its length. A number is below a word.
    private static int ComparePart(string left, string right) =>
        (left.All(char.IsAsciiDigit), right.All(char.IsAsciiDigit)) switch
        {
            (true, true) when left.Length != right.Length => left.Length.CompareTo(right.Length),
            (true, false) => -1,
            (false, true) => 1,
            _ => string.CompareOrdinal(left, right),
        };

    [GeneratedRegex(
        @"\A(?<major>0|[1-9][0-9]*)\.(?<minor>0|[1-9][0-9]*)\.(?<patch>0|[1-9][0-9]*)(?:-(?<suffix>(?:0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*)(?:\.(?:0|[1-9][0-9]*|[0-9]*[A-Za-z-][0-9A-Za-z-]*))*))?\z",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Form();
}
