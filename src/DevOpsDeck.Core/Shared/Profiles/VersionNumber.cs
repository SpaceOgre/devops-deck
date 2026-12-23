using System.Globalization;
using System.Text.Json.Serialization;

namespace DevOpsDeck.App.Shared.Profiles;

/// <summary>
/// A version, <c>major.minor.patch</c>, compared numerically (2.10.0 is above 2.9.0). Shared by the Deployments and Releases slices.
/// </summary>
/// <param name="Major">The major number.</param>
/// <param name="Minor">The minor number.</param>
/// <param name="Patch">The patch number.</param>
public readonly record struct VersionNumber(int Major, int Minor, int Patch) : IComparable<VersionNumber>
{
    /// <summary>The version line, <c>major.minor</c>: patches of one line share it.</summary>
    [JsonIgnore]
    public VersionLine Line => new(Major, Minor);

    /// <summary>Whether it starts its line (<c>x.y.0</c>): cut from the main branch, where a patch is cut from the line's release branch.</summary>
    [JsonIgnore]
    public bool IsLineStart => Patch == 0;

    public int CompareTo(VersionNumber other)
    {
        var major = Major.CompareTo(other.Major);
        if (major != 0)
        {
            return major;
        }

        var minor = Minor.CompareTo(other.Minor);
        return minor != 0 ? minor : Patch.CompareTo(other.Patch);
    }

    public static bool operator <(VersionNumber left, VersionNumber right) => left.CompareTo(right) < 0;

    public static bool operator >(VersionNumber left, VersionNumber right) => left.CompareTo(right) > 0;

    public static bool operator <=(VersionNumber left, VersionNumber right) => left.CompareTo(right) <= 0;

    public static bool operator >=(VersionNumber left, VersionNumber right) => left.CompareTo(right) >= 0;

    /// <summary><c>2.8.0</c>, without the tag's own text (that is <see cref="VersionNames.TagName"/>).</summary>
    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}.{Patch}");
}

/// <summary>A version line, <c>major.minor</c> (<c>2.8</c>): one per sprint when the profile says so.</summary>
/// <param name="Major">The major number.</param>
/// <param name="Minor">The minor number.</param>
public readonly record struct VersionLine(int Major, int Minor) : IComparable<VersionLine>
{
    /// <summary>The line's first version, <c>x.y.0</c>.</summary>
    [JsonIgnore]
    public VersionNumber Start => new(Major, Minor, 0);

    public int CompareTo(VersionLine other)
    {
        var major = Major.CompareTo(other.Major);
        return major != 0 ? major : Minor.CompareTo(other.Minor);
    }

    public static bool operator <(VersionLine left, VersionLine right) => left.CompareTo(right) < 0;

    public static bool operator >(VersionLine left, VersionLine right) => left.CompareTo(right) > 0;

    public static bool operator <=(VersionLine left, VersionLine right) => left.CompareTo(right) <= 0;

    public static bool operator >=(VersionLine left, VersionLine right) => left.CompareTo(right) >= 0;

    /// <summary><c>2.8</c>.</summary>
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}");
}
