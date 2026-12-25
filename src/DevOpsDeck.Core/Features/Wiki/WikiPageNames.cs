using System.Globalization;

namespace DevOpsDeck.App.Features.Wiki;

/// <summary>
/// What a wiki page may be called ("Wiki file and folder structure" and "Wiki Git repositories" on Microsoft Learn): checked before
/// anything is sent, so a new page never lands on one that is there.
/// </summary>
public static class WikiPageNames
{
    /// <summary>The most characters of a page's file with its folders.</summary>
    public const int MaxFileLength = 235;

    // Names Windows keeps for itself: a clone of the wiki could not hold such a file.
    private static readonly HashSet<string> _reserved =
    [
        with(StringComparer.OrdinalIgnoreCase),
        "AUX", "CON", "NUL", "PRN",
        .. Enumerable.Range(0, 10).SelectMany(n => new[] { $"COM{n}", $"LPT{n}" }),
    ];

    /// <summary>Why <paramref name="title"/> cannot be the title of a new page, or null.</summary>
    /// <param name="wiki">The wiki.</param>
    /// <param name="title">The title, as it is sent.</param>
    /// <param name="parent">The path of the page it goes under, or the root.</param>
    /// <param name="beside">The titles of the pages there.</param>
    public static string? Problem(WikiSource wiki, string title, string parent, IEnumerable<string> beside)
    {
        ArgumentNullException.ThrowIfNull(wiki);
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(beside);
        if (title.Length == 0)
        {
            return "Give the page a title.";
        }

        if (title.Trim() != title)
        {
            return "A title cannot start or end with a space.";
        }

        if (title.AsSpan().IndexOfAny('/', '\\', '#') is var sign and >= 0)
        {
            return $"A title cannot have {title[sign]} in it.";
        }

        if (title.Any(c => char.IsControl(c) || char.IsSurrogate(c)))
        {
            return "A title cannot have line breaks, emoji or other signs that are no letters in it.";
        }

        if (title.StartsWith('.') || title.EndsWith('.'))
        {
            return "A title cannot start or end with a full stop.";
        }

        if (_reserved.Contains(title))
        {
            return $"Windows keeps the name {title} for itself, so a page cannot have it.";
        }

        // Azure DevOps tells them apart by case; Windows, and a reader, do not.
        if (beside.FirstOrDefault(b => string.Equals(b, title, StringComparison.OrdinalIgnoreCase)) is { } same)
        {
            return $"There is a page {same} there already.";
        }

        return FileOf(wiki, PathOf(parent, title)).TrimStart('/').Length is var length && length > MaxFileLength
            ? string.Create(CultureInfo.InvariantCulture, $"The title with those of the pages above it is {length - MaxFileLength} characters too long.")
            : null;
    }

    /// <summary>The path of the page <paramref name="title"/> under <paramref name="parent"/>.</summary>
    public static string PathOf(string parent, string title)
    {
        ArgumentNullException.ThrowIfNull(parent);
        return $"{parent.TrimEnd('/')}/{title}";
    }

    /// <summary>
    /// The page's file in the repository, as Azure DevOps names it: a space is a hyphen, a hyphen and the signs Windows does not
    /// take in a name are escaped (<see cref="WikiAddress.PagePath"/> is the way back).
    /// </summary>
    public static string FileOf(WikiSource wiki, string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return WikiFiles.InRepository(wiki, string.Concat(path.Select(c => c switch
        {
            ' ' => "-",
            '-' => "%2D",
            ':' or '<' or '>' or '*' or '?' or '|' or '"' => $"%{(int)c:X2}",
            _ => c.ToString(),
        })) + ".md");
    }
}
