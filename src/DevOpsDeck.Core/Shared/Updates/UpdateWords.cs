using System.Globalization;

namespace DevOpsDeck.App.Shared.Updates;

/// <summary>What both apps say of a new version, in one place so they cannot differ.</summary>
internal static class UpdateWords
{
    private const double Megabyte = 1024 * 1024;

    public const string LookForNewVersions = "Look for new versions";

    public const string LookNow = "Look now";

    public const string NoAnswerTitle = "Could not look for a new version";

    public const string NoAnswer = "GitHub did not answer, or refused. Look again later.";

    public const string NotTrustedTitle = "The newest version could not be checked";

    public const string NotTrusted = "Its signature is not the one this app knows, so it is not offered.";

    public const string NotReadableTitle = "The newest version could not be read";

    public const string NotReadable = "This version of the app does not know its form. Get the new version in the browser.";

    public const string OnlyDownloaded = "Updates are for downloaded versions only";

    public const string CannotUpdate = "This version cannot update itself";

    public static string IsOut(string version) => $"Version {version} is out";

    public static string Everything(string version) => $"Everything in {version}";

    public static string BuiltFromSource(string version) => $"Version {version}, built from the source";

    /// <summary>"34 MB", at least 1.</summary>
    public static string Size(long bytes) => string.Create(CultureInfo.InvariantCulture, $"{Math.Max(1, Math.Round(bytes / Megabyte))} MB");

    public static string Have(string current, long size) => $"You have {current}. The download is {Size(size)}.";

    /// <summary>"today at 10:34" or "12 Dec at 10:34", in the clock's time zone.</summary>
    public static string Moment(DateTimeOffset at, TimeProvider time)
    {
        var local = TimeZoneInfo.ConvertTime(at, time.LocalTimeZone);
        var day = local.Date == TimeZoneInfo.ConvertTime(time.GetUtcNow(), time.LocalTimeZone).Date ? "today" : local.ToString("d MMM", CultureInfo.InvariantCulture);
        return $"{day} at {local.ToString("HH:mm", CultureInfo.InvariantCulture)}";
    }
}
