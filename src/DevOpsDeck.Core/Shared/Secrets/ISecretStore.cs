namespace DevOpsDeck.App.Shared.Secrets;

/// <summary>
/// Keeps secrets (the personal access token) in the OS credential store: Windows Credential Manager or the
/// macOS Keychain. Secrets never go to a file or a log.
/// </summary>
public interface ISecretStore
{
    /// <summary>Where secrets are kept, in words for the user (<c>Windows Credential Manager</c>).</summary>
    string Description { get; }

    /// <summary>The secret stored under <paramref name="key"/>, or null when there is none.</summary>
    string? Read(string key);

    /// <summary>Stores <paramref name="secret"/> under <paramref name="key"/>, replacing any earlier one.</summary>
    void Write(string key, string secret);

    /// <summary>Deletes the secret under <paramref name="key"/>; false when there was none.</summary>
    bool Delete(string key);
}

/// <summary>A failure of the OS credential store, with a message safe to show (it never contains the secret).</summary>
public sealed class SecretStoreException(string message) : Exception(message)
{
    /// <summary>The same may work a little later: the secret may still be there.</summary>
    public bool MayPass { get; init; }
}
