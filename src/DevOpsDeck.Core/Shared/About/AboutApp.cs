using System.Reflection;

namespace DevOpsDeck.App.Shared.About;

/// <summary>
/// The addresses of the project on GitHub: the one place the repository is named. The browser opens them on a tap; the app
/// asks nothing of them (the updates have their own list, built on this: <c>UpdateAddresses</c>).
/// </summary>
public static class ProjectAddresses
{
    public const string Site = "github.com";

    public const string RepositoryPath = "/SpaceOgre/devops-deck";

    public static Uri Repository { get; } = new($"https://{Site}{RepositoryPath}");

    /// <summary>Every version.</summary>
    public static Uri Releases { get; } = new($"https://{Site}{RepositoryPath}/releases");

    /// <summary>GitHub's page for a new issue, with nothing filled in through the address.</summary>
    public static Uri NewIssue { get; } = new($"https://{Site}{RepositoryPath}/issues/new");

    /// <summary>A version's own page.</summary>
    public static Uri Release(string version) => new($"{Releases.AbsoluteUri}/tag/v{version}");

    /// <summary>"What is new": a released version's own page; a copy built from the source has none, so the list.</summary>
    public static Uri WhatIsNew(string version, bool isRelease) => isRelease ? Release(version) : Releases;
}

/// <summary>Which build runs.</summary>
/// <param name="Version">The version, without the commit.</param>
/// <param name="Commit">The commit it was built from, in seven characters; null when the build does not say.</param>
public sealed record AboutVersion(string Version, string? Commit)
{
    private const int CommitLength = 7;

    /// <summary>"Version 1.0.0".</summary>
    public string Title => $"Version {Version}";

    /// <summary>"commit 2453aa1", or null.</summary>
    public string? CommitText => Commit is null ? null : $"commit {Commit}";

    /// <summary>From an assembly's informational version, "1.0.0+2453aa1b8d95…".</summary>
    public static AboutVersion Of(string? informational, string fallback = "0.0.0")
    {
        if (string.IsNullOrWhiteSpace(informational))
        {
            return new(fallback, null);
        }

        var plus = informational.IndexOf('+', StringComparison.Ordinal);
        if (plus < 0)
        {
            return new(informational, null);
        }

        var built = informational[(plus + 1)..];
        var isCommit = built.Length >= CommitLength && built.Take(CommitLength).All(char.IsAsciiHexDigit);
        return new(plus == 0 ? fallback : informational[..plus], isCommit ? built[..CommitLength] : null);
    }

    /// <summary>
    /// Whether release.yml built that copy (<c>-p:ReleaseBuild=true</c>, which nothing else sets): only such a copy looks for
    /// new versions.
    /// </summary>
    public static bool IsReleaseBuild(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        return assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Any(a => a is { Key: "ReleaseBuild", Value: "true" });
    }

    public static AboutVersion Of(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        return Of(
            assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
            assembly.GetName().Version?.ToString(3) ?? "0.0.0");
    }
}

/// <summary>
/// The text of "Copy version details", for a problem report: the app, the build, the system and on a phone its maker and
/// model. It takes nothing else, so no organisation, project, name, address, path or setting can be in it.
/// </summary>
public static class VersionDetails
{
    /// <param name="app">"DevOpsDeck for Windows".</param>
    /// <param name="version">The build.</param>
    /// <param name="system">The system and its version.</param>
    /// <param name="device">The phone's maker and model; null on a computer.</param>
    public static string Text(string app, AboutVersion version, string system, string? device = null)
    {
        ArgumentNullException.ThrowIfNull(version);
        List<string> lines = [app, $"Version: {version.Version}"];
        if (version.Commit is { } commit)
        {
            lines.Add($"Commit: {commit}");
        }

        lines.Add($"System: {system}");
        if (device is not null)
        {
            lines.Add($"Device: {device}");
        }

        return string.Join('\n', lines);
    }
}

/// <summary>What both apps' About says, in one place so they cannot differ.</summary>
public static class AboutWords
{
    public const string Name = "DevOpsDeck";

    public const string Unofficial = "An unofficial app for Azure DevOps. It is not made by, affiliated with or endorsed by Microsoft.";

    public const string WhatIsNew = "What is new";

    public const string WhatIsNewUnder = "What this version can do, on GitHub";

    public const string OnGitHub = "On GitHub";

    public const string SourceCode = "Source code";

    public const string SourceCodeUnder = "Open source under the MIT licence";

    public const string Report = "Report a problem";

    public const string ReportUnder = "On GitHub, where everyone can read it: write nothing from your work";

    public const string Licences = "Licences";

    public const string LicencesUnder = "The app's own, and those of the work of others in it";

    public const string Copy = "Copy version details";

    public const string Copied = "Copied the version details";

    public const string LeavesComputer = "What leaves this computer";

    public const string LeavesPhone = "What leaves this phone";

    private const string Only = "Your token and your work go only to your Azure DevOps organisation and Microsoft's own services for it.";

    /// <summary>
    /// Checked against the code: the token's hosts (docs/agents/platform.md), "Send to Claude", and pictures in a text, which
    /// the desktop app reads from any site without the token (docs/agents/markdown.md).
    /// </summary>
    public const string ComputerSends = Only + " A text goes to Claude only when you press Send to Claude. A picture that a text links to on another site is fetched from there, without the token.";

    public const string ComputerAlso = "A downloaded version asks GitHub for new versions, without the token. No usage data is collected.";

    /// <summary>The phone loads no picture from another site; its sharing and copying are the person's own.</summary>
    public const string PhoneSends = Only + " A link or text goes to another app only when you open, share or copy it.";

    public const string PhoneAlso = ComputerAlso;
}
