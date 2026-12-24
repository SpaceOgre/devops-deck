using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Shared.Updates;

/// <summary>
/// The settings as they were before a new version's first start, beside them: an older version never has to work with a file
/// it does not understand. Nothing else of the person's data is copied, put back or deleted.
/// </summary>
internal sealed class SettingsCopy(string settings)
{
    private readonly string _copy = settings + ".before-update";

    /// <summary>
    /// Copies them; false when there are none or they are damaged, and an earlier copy stays as it is. Settings that are there
    /// and cannot be copied throw: a new version must not come in over them.
    /// </summary>
    public bool Keep()
    {
        if (!File.Exists(settings))
        {
            return false;
        }

        // What cannot be read now is not damaged. While it is open here, no other program can lock or change it.
        FileStream? held = null;
        DiskRetry.Run(() => held = new FileStream(settings, FileMode.Open, FileAccess.Read, FileShare.Read));
        using var _ = held;
        if (new SettingsStore(settings).CouldNotRead)
        {
            return false;
        }

        Replace(settings, _copy);
        return true;
    }

    /// <summary>The settings are as they were. The copy stays, until <see cref="Delete"/>.</summary>
    public void PutBack() => Replace(_copy, settings);

    public void Delete() => DiskRetry.Run(() => File.Delete(_copy));

    private static void Replace(string from, string to)
    {
        var unfinished = to + ".part";
        DiskRetry.Copy(from, unfinished);
        DiskRetry.Run(() => File.Move(unfinished, to, overwrite: true));
    }
}
