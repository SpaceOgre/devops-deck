using System.Text.Json;

namespace DevOpsDeck.App.Shared.Settings;

/// <summary>
/// Reads and writes <see cref="AppSettings"/> as JSON. A missing file gives the defaults; an unreadable one
/// gives the defaults and <see cref="LoadError"/>, so a damaged file never stops the app from starting.
/// Writes go to a temporary file first and replace the old one, so a crash never leaves half a file.
/// </summary>
public sealed class SettingsStore
{
    private readonly string _path;
    private readonly Lock _gate = new();
    private AppSettings? _current;
    private bool _isUnread;

    public SettingsStore(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _path = path;
    }

    /// <summary>Raised after <see cref="Save"/> or <see cref="Update"/> wrote new settings.</summary>
    public event EventHandler<AppSettings>? Changed;

    /// <summary>Why the file could not be read on the last load, or null.</summary>
    public string? LoadError { get; private set; }

    /// <summary>
    /// Whether the file is there, could not be read and was not saved since: <see cref="Current"/> are the defaults, and a
    /// save would replace what the person had. Only a press of theirs may do that, never something the app does by itself.
    /// </summary>
    public bool CouldNotRead
    {
        get
        {
            lock (_gate)
            {
                _current ??= Load();
                return _isUnread;
            }
        }
    }

    /// <summary>The settings, read from disk on first use.</summary>
    public AppSettings Current
    {
        get
        {
            lock (_gate)
            {
                return _current ??= Load();
            }
        }
    }

    /// <summary>Applies <paramref name="change"/> to the current settings and saves the result.</summary>
    public AppSettings Update(Func<AppSettings, AppSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        AppSettings updated;
        lock (_gate)
        {
            updated = change(_current ??= Load());
            Write(updated);
            _current = updated;
            _isUnread = false;
        }

        Changed?.Invoke(this, updated);
        return updated;
    }

    /// <summary>Saves <paramref name="settings"/>.</summary>
    public void Save(AppSettings settings) => Update(_ => settings);

    private AppSettings Load()
    {
        LoadError = null;
        if (!File.Exists(_path))
        {
            return AppSettings.Default;
        }

        try
        {
            using var stream = File.OpenRead(_path);
            return JsonSerializer.Deserialize(stream, SettingsJsonContext.Default.AppSettings) ?? AppSettings.Default;
        }
        catch (JsonException ex)
        {
            LoadError = $"The settings file {_path} is damaged (line {ex.LineNumber + 1}); the defaults are used until you save new settings.";
            _isUnread = true;
            return AppSettings.Default;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LoadError = $"The settings file {_path} could not be read: {ex.Message}";
            _isUnread = true;
            return AppSettings.Default;
        }
    }

    private void Write(AppSettings settings)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(_path));
        if (directory is not null)
        {
            Directory.CreateDirectory(directory);
        }

        var temporary = _path + ".tmp";
        using (var stream = File.Create(temporary))
        {
            JsonSerializer.Serialize(stream, settings, SettingsJsonContext.Default.AppSettings);
        }

        File.Move(temporary, _path, overwrite: true);
    }
}
