using System.Globalization;

namespace DevOpsDeck.Phone.PullRequests;

/// <summary>The words over a file or a log, also those only a screen reader says.</summary>
public static class CodeBarWords
{
    /// <summary>A path's name and its folder, without the slash at the start; an empty folder is none.</summary>
    public static (string Name, string? Folder, string Whole) Path(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var whole = path.TrimStart('/');
        var slash = whole.LastIndexOf('/');
        return (whole[(slash + 1)..], slash > 0 ? whole[..slash] : null, whole);
    }

    /// <summary><c>1 of 45</c>, or <c>Files</c> while the file's place is not known.</summary>
    public static string Files(int index, int count) =>
        index < 0 ? "Files" : string.Create(CultureInfo.InvariantCulture, $"{index + 1} of {count}");

    /// <summary>What a screen reader calls the button with <see cref="Files"/>.</summary>
    public static string AllFiles(int index, int count) => index < 0 ? "All files" : $"File {Files(index, count)}, all files";

    /// <summary>The way back from a pull request's file, which names the pull request.</summary>
    public static string BackTo(int pullRequest) => string.Create(CultureInfo.InvariantCulture, $"Back, !{pullRequest}");

    /// <summary>A switch with its state.</summary>
    public static string Switch(string name, bool isOn) => $"{name}, {(isOn ? "on" : "off")}";
}
