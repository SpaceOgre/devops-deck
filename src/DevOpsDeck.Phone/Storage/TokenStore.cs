using System.Text;
using DevOpsDeck.App.Shared.Secrets;

namespace DevOpsDeck.Phone.Storage;

/// <summary>
/// The token in one small file, encrypted by a key that never leaves the phone (<see cref="ITokenKeys"/>). One secret: its
/// name is bound to it, so it cannot be read under another. A new token gets a new key under the other of two names, and
/// the one before stays as it was until the new file is in its place: a phone that stops or fails in between still has a
/// token that works. A key that is gone, or a file of another phone, is a token that cannot be read: the app asks for a
/// new one. A key that may only be closed for now is said apart (<see cref="SecretStoreException.MayPass"/>).
/// </summary>
public sealed class TokenStore(string file, ITokenKeys keys) : ISecretStore
{
    // The file's first byte says which of them it needs.
    private static readonly string[] _names = ["devopsdeck-token-a", "devopsdeck-token-b"];

    public string Description => keys.Description;

    /// <summary>What is on the phone's storage, for the page of a fixture build that shows it; null when there is nothing.</summary>
    public byte[]? Stored => File.Exists(file) ? File.ReadAllBytes(file) : null;

    private string Half => file + ".new";

    public string? Read(string key)
    {
        try
        {
            if (Stored is not { Length: > 2 } stored)
            {
                return null;
            }

            // Which key, the length of the number used once, that number, then the encrypted token.
            var name = stored[0] < _names.Length ? _names[stored[0]] : throw new TokenKeyException("Not a file of this app.");
            var once = stored.AsSpan(2, stored[1]).ToArray();
            var plain = keys.Decrypt(name, once, stored[(2 + once.Length)..], Encoding.UTF8.GetBytes(key));
            var secret = Encoding.UTF8.GetString(plain);
            Array.Clear(plain);
            return secret;
        }
        catch (Exception ex) when (IsKnown(ex))
        {
            throw ex is TokenKeyException { MayPass: true } or IOException or UnauthorizedAccessException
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
            var which = Stored is [0, ..] ? 1 : 0;
            var (once, encrypted) = keys.Encrypt(_names[which], plain, Encoding.UTF8.GetBytes(key));
            using (var half = new FileStream(Half, FileMode.Create))
            {
                half.Write([(byte)which, (byte)once.Length, .. once, .. encrypted]);
                half.Flush(flushToDisk: true);
            }

            // From here on it is the new token. The key of the one before decrypts nothing any more.
            File.Move(Half, file, overwrite: true);
            Try(() => keys.Delete(_names[1 - which]));
        }
        catch (Exception ex) when (IsKnown(ex))
        {
            Try(() => File.Delete(Half));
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

        // Each on its own, whatever the one before did. Without its key a file is noise, and without its file a key decrypts
        // nothing: either of the two is enough.
        var areKeysGone = Try(() => keys.Delete(_names[0])) & Try(() => keys.Delete(_names[1]));
        var areFilesGone = Try(() => File.Delete(file)) & Try(() => File.Delete(Half));
        return areKeysGone || areFilesGone ? was : throw new SecretStoreException("Android could not remove the token.");
    }

    private static bool Try(Action act)
    {
        try
        {
            act();
            return true;
        }
        catch (Exception ex) when (IsKnown(ex))
        {
            return false;
        }
    }

    private static bool IsKnown(Exception ex) => ex is TokenKeyException or ArgumentException or IOException or UnauthorizedAccessException;
}

/// <summary>The keys of <see cref="TokenStore"/>: Android's Keystore, which makes them and never gives them out.</summary>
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
