using DevOpsDeck.App.Shared.Settings;

namespace DevOpsDeck.App.Shared.Updates;

/// <summary>
/// The settings as they were before a new version's first start, beside them: an older version never has to work with a file
/// it does not understand. Nothing else of the person's data is copied, put back or deleted.
/// </summary>
internal sealed class SettingsCopy(string settings)
{
    private readonly string _copy = settings + ".before-update";

    /// <summary>Copies them; false when there are none or they cannot be read, and an earlier copy stays as it is.</summary>
    public bool Keep()
    {
        try
        {
            if (!File.Exists(settings) || new SettingsStore(settings).CouldNotRead)
            {
                return false;
            }

            Replace(settings, _copy);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public void PutBack()
    {
        if (File.Exists(_copy))
        {
            Replace(_copy, settings);
            Delete();
        }
    }

    public void Delete() => DiskRetry.Run(() => File.Delete(_copy));

    private static void Replace(string from, string to)
    {
        var unfinished = to + ".part";
        DiskRetry.Run(() => File.Copy(from, unfinished, overwrite: true));
        DiskRetry.Run(() => File.Move(unfinished, to, overwrite: true));
    }
}
