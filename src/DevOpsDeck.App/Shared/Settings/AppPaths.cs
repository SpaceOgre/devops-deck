namespace DevOpsDeck.App.Shared.Settings;

/// <summary>
/// Where the app keeps its files: <c>%APPDATA%/DevOpsDeck</c> on Windows,
/// <c>~/Library/Application Support/DevOpsDeck</c> on macOS, <c>$XDG_CONFIG_HOME/DevOpsDeck</c> elsewhere.
/// Fixture mode passes a temporary folder instead, so it never touches the user's files.
/// </summary>
public sealed class AppPaths
{
    public const string AppFolderName = "DevOpsDeck";

    public AppPaths(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        DataDirectory = dataDirectory;
    }

    /// <summary>The per-user folder for settings and the snapshot cache. Never holds a secret.</summary>
    public string DataDirectory { get; }

    /// <summary>The settings file: theme and the saved connection (no token).</summary>
    public string SettingsFile => Path.Combine(DataDirectory, "settings.json");

    /// <summary>The SQLite database with the last snapshot of every sync source.</summary>
    public string SnapshotDatabase => Path.Combine(DataDirectory, "snapshots.db");

    /// <summary>The comments written and not published, a file per connection: the user's own words, never cleared as a cache is.</summary>
    public string DraftsDirectory => Path.Combine(DataDirectory, "drafts");

    /// <summary>The folder of the log files (<c>devopsdeck.log</c> and the two before it).</summary>
    public string LogDirectory => Path.Combine(DataDirectory, "logs");

    /// <summary>The folder for the current user on this OS.</summary>
    public static AppPaths ForCurrentUser()
    {
        var root = OperatingSystem.IsMacOS()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support")
            : Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return new AppPaths(Path.Combine(root, AppFolderName));
    }
}
