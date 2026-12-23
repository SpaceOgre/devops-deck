using DevOpsDeck.App.Shared.Notifications;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>An <see cref="INotifier"/> that keeps every notification it is given.</summary>
internal sealed class RecordingNotifier : INotifier
{
    public NotifierStatus Status { get; set; } = new(false, "Recording only.");

    public List<NotificationToast> Shown { get; } = [];

    public int Refreshes { get; private set; }

    public int Clears { get; private set; }

    public void Show(NotificationToast toast) => Shown.Add(toast);

    public void RefreshStatus() => Refreshes++;

    public void Clear() => Clears++;
}

/// <summary>An <see cref="INotificationRegistrar"/> that records calls and never touches the registry.</summary>
internal sealed class FakeRegistrar : INotificationRegistrar
{
    public bool CanRegister { get; set; } = true;

    public RegistrationOutcome? Outcome { get; private set; }

    /// <summary>What the next <see cref="Register"/> answers (another instance, a failure).</summary>
    public RegistrationOutcome Next { get; set; } = RegistrationOutcome.Written;

    public int Registrations { get; private set; }

    public int Unregistrations { get; private set; }

    public RegistrationOutcome Register()
    {
        Registrations++;
        Outcome = Next;
        return Next;
    }

    public IReadOnlyList<string> Unregister()
    {
        Unregistrations++;
        Outcome = null;
        return ["keys"];
    }
}

/// <summary>An <see cref="IToastPlatform"/> that records what would be shown; never a toast.</summary>
internal sealed class RecordingToastPlatform : IToastPlatform
{
    public List<(string Xml, string Tag, string Group, DateTimeOffset ExpiresAt, bool SuppressPopup)> Shown { get; } = [];

    public ToastSettingReading Setting { get; set; } = new(ToastSetting.Enabled);

    /// <summary>When set, every call fails with it (an HRESULT from Windows).</summary>
    public ToastPlatformException? Failure { get; set; }

    public int Clears { get; private set; }

    public void Show(string xml, string tag, string group, DateTimeOffset expiresAt, bool suppressPopup)
    {
        if (Failure is { } failure)
        {
            throw failure;
        }

        Shown.Add((xml, tag, group, expiresAt, suppressPopup));
    }

    public ToastSettingReading ReadSetting() => Setting;

    public void Clear()
    {
        if (Failure is { } failure)
        {
            throw failure;
        }

        Clears++;
    }
}

/// <summary>An <see cref="IUserRegistry"/> in memory: HKCU for tests.</summary>
internal sealed class FakeUserRegistry : IUserRegistry
{
    public Dictionary<(string Key, string Name), string> Values { get; } = [];

    public HashSet<string> Keys { get; } = new(StringComparer.OrdinalIgnoreCase);

    public int Writes { get; private set; }

    public string? GetString(string subKey, string? name) =>
        Values.TryGetValue((subKey.ToUpperInvariant(), name ?? string.Empty), out var value) ? value : null;

    public void SetString(string subKey, string? name, string value)
    {
        Writes++;
        var path = subKey;
        while (path.Length > 0)
        {
            Keys.Add(path);
            var slash = path.LastIndexOf('\\');
            path = slash < 0 ? string.Empty : path[..slash];
        }

        Values[(subKey.ToUpperInvariant(), name ?? string.Empty)] = value;
    }

    public bool KeyExists(string subKey) => Keys.Contains(subKey);

    public void DeleteTree(string subKey)
    {
        Keys.RemoveWhere(k => k.Equals(subKey, StringComparison.OrdinalIgnoreCase) || k.StartsWith(subKey + "\\", StringComparison.OrdinalIgnoreCase));
        var upper = subKey.ToUpperInvariant();
        foreach (var key in Values.Keys.Where(k => string.Equals(k.Key, upper, StringComparison.Ordinal) || k.Key.StartsWith(upper + "\\", StringComparison.Ordinal)).ToList())
        {
            Values.Remove(key);
        }
    }
}
