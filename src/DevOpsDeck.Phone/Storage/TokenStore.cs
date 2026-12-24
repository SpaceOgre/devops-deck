using System.Text;
using DevOpsDeck.App.Shared.Secrets;

namespace DevOpsDeck.Phone.Storage;

/// <summary>
/// The token in one small file (<see cref="EncryptedFile"/>). One secret: its name is bound to it, so it cannot be read under
/// another. A key that is gone, or a file of another phone, is a token that cannot be read: the app asks for a new one. A key
/// that may only be closed for now is said apart (<see cref="SecretStoreException.MayPass"/>).
/// </summary>
public sealed class TokenStore(string file, ITokenKeys keys) : ISecretStore
{
    private readonly EncryptedFile _file = new(file, keys, "devopsdeck-token");

    public string Description => keys.Description;

    /// <summary>What is on the phone's storage, for the page of a fixture build that shows it; null when there is nothing.</summary>
    public byte[]? Stored => _file.Stored;

    public string? Read(string key)
    {
        try
        {
            if (_file.Read(key) is not { } plain)
            {
                return null;
            }

            var secret = Encoding.UTF8.GetString(plain);
            Array.Clear(plain);
            return secret;
        }
        catch (Exception ex) when (EncryptedFile.IsKnown(ex))
        {
            throw EncryptedFile.MayPass(ex)
                ? new SecretStoreException("Android could not decrypt the stored token just now.") { MayPass = true }
                : new SecretStoreException("Android can no longer decrypt the stored token.");
        }
    }

    public void Write(string key, string secret)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentException.ThrowIfNullOrEmpty(secret);
        var plain = Encoding.UTF8.GetBytes(secret);
        try
        {
            _file.Write(key, plain);
        }
        catch (Exception ex) when (EncryptedFile.IsKnown(ex))
        {
            throw new SecretStoreException("Android could not store the token.");
        }
        finally
        {
            Array.Clear(plain);
        }
    }

    public bool Delete(string key)
    {
        var was = File.Exists(file);
        return _file.Delete() ? was : throw new SecretStoreException("Android could not remove the token.");
    }
}

/// <summary>The keys of <see cref="EncryptedFile"/>: Android's Keystore, which makes them and never gives them out.</summary>
public interface ITokenKeys
{
    /// <summary>Where they are, in words for the person.</summary>
    string Description { get; }

    /// <summary>Encrypts with a new key, which takes the place of any other called <paramref name="name"/>.</summary>
    /// <param name="name">The key's name.</param>
    /// <param name="plain">What to encrypt.</param>
    /// <param name="about">What it is for: it is not in the answer, and decrypting needs the same.</param>
    /// <exception cref="TokenKeyException">It could not be done.</exception>
    (byte[] Once, byte[] Encrypted) Encrypt(string name, byte[] plain, byte[] about);

    /// <exception cref="TokenKeyException">The key is gone, or this was not encrypted by it or not for this.</exception>
    byte[] Decrypt(string name, byte[] once, byte[] encrypted, byte[] about);

    /// <summary>Deletes a key; nothing when there is none.</summary>
    /// <exception cref="TokenKeyException">It could not be done.</exception>
    void Delete(string name);
}

/// <summary>A key could not be made, used or deleted. Its message names no secret.</summary>
public sealed class TokenKeyException(string message) : Exception(message)
{
    /// <summary>The key may work a little later: the phone may only be locked.</summary>
    public bool MayPass { get; init; }
}
