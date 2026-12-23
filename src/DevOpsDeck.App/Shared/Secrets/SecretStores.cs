namespace DevOpsDeck.App.Shared.Secrets;

/// <summary>Picks the credential store of the OS the app runs on.</summary>
public static class SecretStores
{
    /// <summary>The prefix every key gets in the OS store, so the app's entries are easy to find and remove.</summary>
    public const string Service = "DevOpsDeck";

    public static ISecretStore ForCurrentOs()
    {
        if (OperatingSystem.IsWindows())
        {
            return new WindowsCredentialStore();
        }

        if (OperatingSystem.IsMacOS())
        {
            return new MacKeychainStore();
        }

        throw new PlatformNotSupportedException("DevOpsDeck stores its token in Windows Credential Manager or the macOS Keychain; this OS has neither.");
    }
}
