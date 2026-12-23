using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Shared.Connection;

/// <summary>Reads a profile file the user picks (Settings › Team profile, Connect), and what the file dialog shows.</summary>
public static class ImportProfile
{
    /// <summary>The file dialog's title.</summary>
    public const string DialogTitle = "Import a DevOpsDeck profile";

    public const string FilterName = "DevOpsDeck profile";

    public static IReadOnlyList<string> Patterns { get; } = ["*.profile.json", "*.json"];

    /// <summary>Reads the profile at <paramref name="path"/> and its text, which the connection keeps with it.</summary>
    public static bool TryRead(string path, out Profile? profile, out string? text, out string? error) =>
        ProfileReader.TryReadFile(path, out profile, out text, out error);
}
