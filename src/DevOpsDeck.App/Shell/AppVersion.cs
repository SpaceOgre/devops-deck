using System.Reflection;

namespace DevOpsDeck.App.Shell;

/// <summary>The app's name and version, as shown in the title bar and in Settings.</summary>
public static class AppVersion
{
    public static string AppName => "DevOpsDeck";

    public static string Current { get; } = Read(typeof(AppVersion).Assembly);

    internal static string Read(Assembly assembly)
    {
        var informational = assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion;

        if (!string.IsNullOrWhiteSpace(informational))
        {
            // Strip SourceLink's "+<commit>" build metadata.
            var plus = informational.IndexOf('+', StringComparison.Ordinal);
            return plus > 0 ? informational[..plus] : informational;
        }

        return assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    }
}
