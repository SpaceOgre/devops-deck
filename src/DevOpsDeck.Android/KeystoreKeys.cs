using Android.Security.Keystore;
using DevOpsDeck.Phone.Storage;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;

namespace DevOpsDeck.PhoneUi;

/// <summary>
/// Keys of AES-256 in GCM that Android's Keystore makes and never gives out: what they encrypt is of no use on another
/// phone or to another app. A key needs no fingerprint of its own: asking who it is (<see cref="Fingerprint"/>) closes the
/// app's screens, not the key. But it decrypts only while the phone is unlocked.
/// </summary>
internal sealed class KeystoreKeys : ITokenKeys
{
    private const string Provider = "AndroidKeyStore";
    private const string Method = "AES/GCM/NoPadding";
    private const int KeyBits = 256;
    private const int TagBits = 128;

    public string Description => "Android's Keystore";

    public (byte[] Once, byte[] Encrypted) Encrypt(string name, byte[] plain, byte[] about) => Known(() =>
    {
        using var cipher = Cipher.GetInstance(Method)!;
        cipher.Init(CipherMode.EncryptMode, New(name));
        cipher.UpdateAAD(about);
        var encrypted = cipher.DoFinal(plain)!;
        return (cipher.GetIV()!, encrypted);
    });

    public byte[] Decrypt(string name, byte[] once, byte[] encrypted, byte[] about) => Known(() =>
    {
        using var cipher = Cipher.GetInstance(Method)!;
        cipher.Init(CipherMode.DecryptMode, Store().GetKey(name, null) ?? throw new TokenKeyException("The key is gone."), new GCMParameterSpec(TagBits, once));
        cipher.UpdateAAD(about);
        return cipher.DoFinal(encrypted)!;
    });

    public void Delete(string name) => Known(() =>
    {
        Store().DeleteEntry(name);
        return true;
    });

    private static T Known<T>(Func<T> act)
    {
        try
        {
            return act();
        }
        catch (Java.Lang.Exception ex)
        {
            // What was encrypted by another key stays so. Anything else may be the phone that is locked, or a passing error.
            throw new TokenKeyException("Android's Keystore refused.") { MayPass = ex is not (AEADBadTagException or KeyPermanentlyInvalidatedException) };
        }
    }

    private static KeyStore Store()
    {
        var store = KeyStore.GetInstance(Provider)!;
        store.Load(null);
        return store;
    }

    private static IKey New(string name)
    {
        using var maker = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, Provider)!;
        maker.Init(new KeyGenParameterSpec.Builder(name, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt)
            .SetBlockModes(KeyProperties.BlockModeGcm)
            .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)
            .SetKeySize(KeyBits)
            .SetUnlockedDeviceRequired(true)
            .Build());
        return maker.GenerateKey()!;
    }
}
