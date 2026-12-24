using System.Collections.Concurrent;
using System.Security.Cryptography;
using DevOpsDeck.Phone.Storage;

namespace DevOpsDeck.Phone.Tests.Support;

/// <summary>Android's Keystore as the token's file sees it: a key is made under a name and never given out.</summary>
internal sealed class InventedKeys : ITokenKeys
{
    private const int OnceLength = 12;
    private const int TagLength = 16;

    // The comments are encrypted on another thread than the token.
    private readonly ConcurrentDictionary<string, byte[]> _keys = [];

    public string Description => "invented keys";

    public IReadOnlyCollection<string> Names => [.. _keys.Keys];

    /// <summary>What happens when a key was made, before anything is written with it.</summary>
    public Action? Made { get; set; }

    /// <summary>What happens instead of deleting the key of this name.</summary>
    public Action<string>? Deleting { get; set; }

    /// <summary>The phone is locked: the keys are there and decrypt nothing now.</summary>
    public bool AreClosed { get; set; }

    /// <summary>How often a token was asked for, whether it could be read or not.</summary>
    public int Decrypted { get; private set; }

    public void Forget() => _keys.Clear();

    public (byte[] Once, byte[] Encrypted) Encrypt(string name, byte[] plain, byte[] about)
    {
        _keys[name] = RandomNumberGenerator.GetBytes(32);
        Made?.Invoke();
        using var cipher = new AesGcm(_keys[name], TagLength);
        var once = RandomNumberGenerator.GetBytes(OnceLength);
        var encrypted = new byte[plain.Length + TagLength];
        cipher.Encrypt(once, plain, encrypted.AsSpan(0, plain.Length), encrypted.AsSpan(plain.Length), about);
        return (once, encrypted);
    }

    public byte[] Decrypt(string name, byte[] once, byte[] encrypted, byte[] about)
    {
        Decrypted++;
        if (AreClosed)
        {
            throw new TokenKeyException("The phone is locked.") { MayPass = true };
        }

        try
        {
            using var cipher = new AesGcm(_keys.GetValueOrDefault(name) ?? throw new TokenKeyException("The key is gone."), TagLength);
            var plain = new byte[encrypted.Length - TagLength];
            cipher.Decrypt(once, encrypted.AsSpan(0, plain.Length), encrypted.AsSpan(plain.Length), plain, about);
            return plain;
        }
        catch (Exception ex) when (ex is CryptographicException or OverflowException)
        {
            throw new TokenKeyException("Not by this key.");
        }
    }

    public void Delete(string name)
    {
        Deleting?.Invoke(name);
        _ = _keys.TryRemove(name, out _);
    }
}
