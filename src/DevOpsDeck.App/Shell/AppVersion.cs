using System.Reflection;
using DevOpsDeck.App.Shared.About;

namespace DevOpsDeck.App.Shell;

/// <summary>The app's name and version, as shown in the title bar and in Settings.</summary>
public static class AppVersion
{
    public static string AppName => "DevOpsDeck";

    public static string Current { get; } = Read(typeof(AppVersion).Assembly);

    /// <summary>
    /// Whether release.yml built this copy (<c>-p:ReleaseBuild=true</c>, which nothing else sets). Only such a copy looks for
    /// updates: one built from the source is its owner's, and is never replaced.
    /// </summary>
    public static bool IsRelease { get; } = IsReleaseBuild(typeof(AppVersion).Assembly);

    /// <summary>What the log's first line says after the version of such a copy; release.yml looks for it in the exe it made.</summary>
    internal const string ReleaseMark = " (release build)";

    internal static bool IsReleaseBuild(Assembly assembly) =>
        assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Any(a => a is { Key: "ReleaseBuild", Value: "true" });

    /// <summary>The version and the commit it was built from, for Settings › About.</summary>
    public static AboutVersion Build { get; } = AboutVersion.Of(typeof(AppVersion).Assembly);

    internal static string Read(Assembly assembly) => AboutVersion.Of(assembly).Version;
}
