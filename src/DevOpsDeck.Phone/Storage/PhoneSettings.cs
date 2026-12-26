using System.Text.Json;
using System.Text.Json.Serialization;
using DevOpsDeck.App.Shared.Settings;
using DevOpsDeck.Phone.Connection;

namespace DevOpsDeck.Phone.Storage;

public enum ThemeChoice
{
    AsThePhone,
    Light,
    Dark,
}

/// <summary>What the person chose, and what the phone is connected to. Never the token.</summary>
public sealed record PhoneSettings
{
    public PhoneConnection? Connection { get; init; }

    /// <summary>Android asks who it is when the app is opened, and after a minute away from it (<see cref="LockRule"/>).</summary>
    public bool AskFingerprint { get; init; }

    /// <summary>Nothing of the app in the list of recent apps, and no screenshots.</summary>
    public bool HideContent { get; init; }

    public ThemeChoice Theme { get; init; }

    /// <summary>Keep the lists between two starts (<see cref="ListStore"/>).</summary>
    public bool RememberLists { get; init; } = true;

    /// <summary>
    /// Everything was to be removed while an answer to an approval was on its way, and nobody has heard what became of it. With a
    /// connection the removing is not done yet: the next start does it. Without one it is said, until the phone is connected again.
    /// </summary>
    public bool LeftUnheard { get; init; }

    /// <summary>
    /// Votes, auto-complete, publishing drafts, descriptions and pictures of pull requests from the phone. Off until the person turns it on, and again for another organisation, person
    /// or project.
    /// </summary>
    public bool ChangePullRequests { get; init; }

    /// <summary>The pipelines hidden from the list of runs, per project, by the desktop's rules; null: none.</summary>
    public IReadOnlyList<HiddenPipelines>? HiddenPipelines { get; init; }

    /// <summary>What a check and the writes showed of the stored token; null when nothing is known. Never the token.</summary>
    public TokenNotes? AboutToken { get; init; }
}

public enum SettingsState
{
    /// <summary>There is no file: the app was not used before.</summary>
    None,

    Read,

    /// <summary>There is a file, and it could not be read now. Another try may work, so nothing is deleted for it.</summary>
    Unreadable,
}

/// <summary>The settings as a small file in the app's private folder that no backup takes.</summary>
public sealed class SettingsFile(string file)
{
    /// <summary>
    /// The settings, and whether that is what the file says. One that cannot be read asks who it is before anything else:
    /// it may have said so, and a damaged file must not open what was closed.
    /// </summary>
    public (PhoneSettings Settings, SettingsState State) Read()
    {
        if (!File.Exists(file))
        {
            return (new PhoneSettings(), SettingsState.None);
        }

        try
        {
            if (JsonSerializer.Deserialize(File.ReadAllBytes(file), SettingsJsonContext.Default.PhoneSettings) is { } settings)
            {
                return (settings, SettingsState.Read);
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // Said by the state.
        }

        return (new PhoneSettings { AskFingerprint = true }, SettingsState.Unreadable);
    }

    public void Write(PhoneSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var half = file + ".new";
        using (var stream = new FileStream(half, FileMode.Create))
        {
            JsonSerializer.Serialize(stream, settings, SettingsJsonContext.Default.PhoneSettings);

            // Else a phone that stops now can have the new name without what is in the file.
            stream.Flush(flushToDisk: true);
        }

        File.Move(half, file, overwrite: true);
    }
}

[JsonSourceGenerationOptions(RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true, UseStringEnumConverter = true, Converters =
    [
        typeof(StoredTheme),
        typeof(StoredPartState),
    ])]
[JsonSerializable(typeof(PhoneSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;
