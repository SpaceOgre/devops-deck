using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DevOpsDeck.App.Shared.Lists;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.Phone.Connection;

namespace DevOpsDeck.Phone.Team;

/// <summary>A team profile as the phone keeps it: the file's text, what the file was called, and when it was chosen.</summary>
public sealed record KeptProfile(string FileName, DateTimeOffset Added, string Text);

/// <summary>
/// The team profile that was chosen, checked for the connection there is now. It is read by the desktop's reader with the
/// desktop's checks, and it is used only when it is for this organisation, project and team.
/// </summary>
public sealed record TeamProfile
{
    /// <summary>More than any real one, and little enough to read at a start.</summary>
    public const int MaxBytes = 512 * 1024;

    /// <summary>What a profile would give, while there is none.</summary>
    public const string Offer = "With your team's profile, a file exported on the computer, Pipelines also shows deployments and releases.";

    public static string NotReadable(PhoneOs os) => $"{os.Name} could not open the file. Copy it to this phone and choose it there.";

    public const string TooLarge = "The file is too large for a team profile. Nothing was changed.";

    private readonly string _fileName;

    private TeamProfile(string name, string fileName, DateTimeOffset added, ConnectionProfile? used, string? problem)
    {
        Name = name;
        _fileName = fileName;
        Added = added;
        Used = used;
        Problem = problem;
    }

    /// <summary>The name in it, else the file's.</summary>
    public string Name { get; }

    public DateTimeOffset Added { get; }

    /// <summary>What it says, or null while it is not used (<see cref="Problem"/>).</summary>
    public ConnectionProfile? Used { get; }

    /// <summary>Why it is not used, or null.</summary>
    public string? Problem { get; }

    /// <summary>What it has: <c>3 environments, 7 deploy targets.</c>, and which of the two tabs it does not give.</summary>
    public string? Has => Used is not { } used ? null : string.Join(' ', new[]
    {
        $"{WordText.Count(used.EnvironmentList.Count, "environment")}, {WordText.Count(used.Targets.Count, "deploy target")}.",
        used.HasDeployments ? null : "Without deploy targets there is no Deployments tab.",
        used.HasVersioning ? null : "It does not say how versions are tagged, so there is no Releases tab.",
    }.OfType<string>());

    /// <summary><c>From web.profile.json, 24 Dec 09:12</c>.</summary>
    public string From(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        return $"From {_fileName}, {Trouble.Clock(Added, time)}";
    }

    /// <summary>What was kept, for the connection of now; one that does not fit it any more is kept and not used.</summary>
    internal static TeamProfile Of(KeptProfile kept, PhoneConnection connection) =>
        TryRead(kept.Text, kept.FileName, out var profile, out var error)
            ? new(NameOf(profile, kept.FileName), kept.FileName, kept.Added, Mismatch(profile, connection) is null ? profile.ConnectionProfile : null, Mismatch(profile, connection))
            : new(kept.FileName, kept.FileName, kept.Added, null, error);

    /// <summary>The text of a file that was chosen, when it is a profile for <paramref name="connection"/>.</summary>
    /// <param name="fileName">What the file is called.</param>
    /// <param name="content">The file, or its first <see cref="MaxBytes"/> and one more.</param>
    /// <param name="connection">What the phone is connected to.</param>
    /// <param name="holdsToken">Whether a text has the phone's token in it.</param>
    /// <param name="text">The text to keep.</param>
    /// <param name="error">Why it is refused, in words.</param>
    internal static bool TryAccept(string fileName, byte[] content, PhoneConnection connection, Func<string, bool> holdsToken, [NotNullWhen(true)] out string? text, [NotNullWhen(false)] out string? error)
    {
        (text, error) = (null, null);
        if (content.Length > MaxBytes)
        {
            error = TooLarge;
            return false;
        }

        var read = TextOf(content);
        if (!TryRead(read, fileName, out var profile, out error))
        {
            return false;
        }

        error = holdsToken(read) ? $"{fileName} has your token in it. Take it out on the computer: a profile never holds the token." : Mismatch(profile, connection);
        text = error is null ? read : null;
        return error is null;
    }

    /// <summary>
    /// Which of the phone's projects a profile names, with its organisation; null when it names none of them, or cannot be read. Whether it
    /// also fits that project's team is not looked at.
    /// </summary>
    internal static PhoneConnection? NamedIn(string text, string fileName, IEnumerable<PhoneConnection> projects) =>
        TryRead(text, fileName, out var profile, out _) && profile.Project is { Length: > 0 } project
            ? projects.FirstOrDefault(p => string.Equals(p.Project, project, StringComparison.OrdinalIgnoreCase) && OtherOrganisation(profile, p) is null)
            : null;

    /// <summary>A profile that names a project of the phone's organisation that the phone does not have can wait for it; else null.</summary>
    internal static WaitingProfile? WaitingIn(string text, string fileName, IReadOnlyList<PhoneConnection> projects) =>
        TryRead(text, fileName, out var profile, out _) && profile.Project is { Length: > 0 } project
            && projects.All(p => OtherOrganisation(profile, p) is null && !string.Equals(p.Project, project, StringComparison.OrdinalIgnoreCase)) ? new(NameOf(profile, fileName), project) : null;

    /// <summary>A file as the desktop reads it: by its byte order mark, else UTF-8.</summary>
    internal static string TextOf(byte[] content)
    {
        using var reader = new StreamReader(new MemoryStream(content), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    /// <summary>A file's name as it may be shown: one line, not too long.</summary>
    internal static string Plain(string? fileName)
    {
        var name = new string([.. (fileName ?? string.Empty).Where(c => !char.IsControl(c) && char.GetUnicodeCategory(c) != UnicodeCategory.Format)]).Trim();
        return name.Length == 0 ? "The file" : name.Length > 80 ? $"{name[..79]}…" : name;
    }

    private static string NameOf(Profile profile, string fileName) => string.IsNullOrWhiteSpace(profile.Name) ? fileName : profile.Name.Trim();

    private static bool TryRead(string text, string fileName, [NotNullWhen(true)] out Profile? profile, [NotNullWhen(false)] out string? error)
    {
        try
        {
            return ProfileReader.TryRead(text, fileName, out profile, out error);
        }
#pragma warning disable CA1031 // A file can hold anything: whatever it does to the reader is a line on the screen, never a crash.
        catch (Exception)
#pragma warning restore CA1031
        {
            (profile, error) = (null, $"{fileName} is not a team profile the app can read.");
            return false;
        }
    }

    // The same three as the desktop's editor: a profile of another team would say wrong things about this one.
    private static string? Mismatch(Profile profile, PhoneConnection connection)
    {
        if (OtherOrganisation(profile, connection) is { } other)
        {
            return other;
        }

        if (profile.Project is { Length: > 0 } project && !string.Equals(project, connection.Project, StringComparison.OrdinalIgnoreCase))
        {
            return $"This profile is for the project {project}, and the phone is connected to {connection.Project}.";
        }

        return profile.Team is { Length: > 0 } team && !string.Equals(team, connection.Team, StringComparison.OrdinalIgnoreCase)
            ? $"This profile is for the team {team}, and the phone is connected to {connection.Team}."
            : null;
    }

    private static string? OtherOrganisation(Profile profile, PhoneConnection connection) =>
        AdoOrganization.TryParse(profile.OrganizationUrl, out var organisation, out _)
            && AdoOrganization.TryParse(connection.Organisation, out var connected, out _)
            && !string.Equals(organisation.Name, connected.Name, StringComparison.OrdinalIgnoreCase)
            ? $"This profile is for the organisation {organisation.Name}, and the phone is connected to {connected.Name}."
            : null;
}

/// <summary>A project's profile as one small file in the app's private folder that no backup takes.</summary>
internal sealed class ProfileFile(string file)
{
    /// <summary>What was kept; null when there is none, or it cannot be read.</summary>
    public KeptProfile? Read()
    {
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize(File.ReadAllBytes(file), KeptProfileJsonContext.Default.KeptProfile) : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void Write(KeptProfile profile)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var half = file + ".new";
        using (var stream = new FileStream(half, FileMode.Create))
        {
            JsonSerializer.Serialize(stream, profile, KeptProfileJsonContext.Default.KeptProfile);
            stream.Flush(flushToDisk: true);
        }

        File.Move(half, file, overwrite: true);
    }

    public void Delete()
    {
        if (Directory.Exists(Path.GetDirectoryName(file)))
        {
            File.Delete(file + ".new");
            File.Delete(file);
        }
    }
}

[JsonSourceGenerationOptions(RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true)]
[JsonSerializable(typeof(KeptProfile))]
internal sealed partial class KeptProfileJsonContext : JsonSerializerContext;
