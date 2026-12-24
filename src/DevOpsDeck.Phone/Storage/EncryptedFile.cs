using System.Text;

namespace DevOpsDeck.Phone.Storage;

/// <summary>
/// One small file, encrypted by a key that never leaves the phone (<see cref="ITokenKeys"/>). What it is for is bound to it, so
/// it cannot be read as anything else. Every write makes a new key under the other of two names, and the one before stays as
/// it was until the new file is in its place: a phone that stops or fails in between still has what it had.
/// </summary>
/// <param name="path">The file.</param>
/// <param name="keys">Android's Keystore.</param>
/// <param name="name">What its two keys are called, before <c>-a</c> and <c>-b</c>: no other file's.</param>
internal sealed class EncryptedFile(string path, ITokenKeys keys, string name)
{
    // The file's first byte says which of them it needs.
    private readonly string[] _names = [name + "-a", name + "-b"];

    /// <summary>What is on the phone's storage; null when there is nothing.</summary>
    internal byte[]? Stored => File.Exists(path) ? File.ReadAllBytes(path) : null;

    private string Half => path + ".new";

    /// <summary>Something went wrong with the file or its key, not with the app.</summary>
    internal static bool IsKnown(Exception ex) => ex is TokenKeyException or ArgumentException or IOException or UnauthorizedAccessException;

    /// <summary>It may work a little later: the phone may only be locked.</summary>
    internal static bool MayPass(Exception ex) => ex is TokenKeyException { MayPass: true } or IOException or UnauthorizedAccessException;

    /// <summary>What was written for <paramref name="about"/>, which the caller clears; null when nothing is stored. Throws what <see cref="IsKnown"/> knows.</summary>
    internal byte[]? Read(string about)
    {
        if (Stored is not { Length: > 2 } stored)
        {
            return null;
        }

        // Which key, the length of the number used once, that number, then what is encrypted.
        var key = stored[0] < _names.Length ? _names[stored[0]] : throw new TokenKeyException("Not a file of this app.");
        var once = stored.AsSpan(2, stored[1]).ToArray();
        return keys.Decrypt(key, once, stored[(2 + once.Length)..], Encoding.UTF8.GetBytes(about));
    }

    /// <summary>Stores it in place of what was there, or throws what <see cref="IsKnown"/> knows and leaves that.</summary>
    internal void Write(string about, byte[] plain)
    {
        try
        {
            var which = Stored is [0, ..] ? 1 : 0;
            var (once, encrypted) = keys.Encrypt(_names[which], plain, Encoding.UTF8.GetBytes(about));
            using (var half = new FileStream(Half, FileMode.Create))
            {
                half.Write([(byte)which, (byte)once.Length, .. once, .. encrypted]);
                half.Flush(flushToDisk: true);
            }

            // From here on it is what is stored. The key of the one before decrypts nothing any more.
            File.Move(Half, path, overwrite: true);
            Try(() => keys.Delete(_names[1 - which]));
        }
        catch (Exception ex) when (IsKnown(ex))
        {
            Try(() => File.Delete(Half));
            throw;
        }
    }

    /// <summary>
    /// Deletes the file and its keys, each on its own, whatever the one before did. Without its key a file is noise, and without
    /// its file a key decrypts nothing: it is false only when both are still there.
    /// </summary>
    internal bool Delete()
    {
        var areKeysGone = Try(() => keys.Delete(_names[0])) & Try(() => keys.Delete(_names[1]));
        var areFilesGone = Try(() => File.Delete(path)) & Try(() => File.Delete(Half));
        return areKeysGone || areFilesGone;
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
}
