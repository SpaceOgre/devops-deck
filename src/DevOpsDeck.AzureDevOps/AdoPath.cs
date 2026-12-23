namespace DevOpsDeck.AzureDevOps;

/// <summary>Builds API paths from names that users type, such as projects and teams.</summary>
public static class AdoPath
{
    /// <summary>
    /// Escapes one path segment: spaces, non-ASCII letters (<c>Åland Team</c>), <c>#</c>, <c>?</c>, <c>%</c>
    /// and <c>/</c> are percent-encoded, so a name can never change the path it is put in.
    /// </summary>
    public static string Segment(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return Uri.EscapeDataString(value);
    }
}
