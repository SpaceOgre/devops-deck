using System.Security.Cryptography;

namespace DevOpsDeck.App.Shared.Updates;

/// <summary>
/// The public half of the key that signs the updates (ECDSA on P-256 with SHA-256). Without a usable key nothing is
/// signed: <see cref="IsSet"/> is false and <see cref="Signed"/> answers false for everything.
/// </summary>
internal sealed class UpdateKey
{
    private const string Resource = "updates/update-key.pem";
    private const string P256 = "1.2.840.10045.3.1.7";

    private readonly ECParameters? _key;

    private UpdateKey(ECParameters? key) => _key = key;

    /// <summary>Whether there is a key at all: the file in the repository is a placeholder until the real key is made.</summary>
    public bool IsSet => _key is not null;

    /// <summary>The key compiled into the app. Nothing else can set it: no setting, argument or file.</summary>
    public static UpdateKey OfApp()
    {
        using var stream = typeof(UpdateKey).Assembly.GetManifestResourceStream(Resource);
        if (stream is null)
        {
            return new UpdateKey(null);
        }

        using var reader = new StreamReader(stream);
        return FromPem(reader.ReadToEnd());
    }

    /// <summary>The key in a <c>PUBLIC KEY</c> PEM text. Another kind of key, another curve or no key gives one that is not set.</summary>
    public static UpdateKey FromPem(string pem)
    {
        if (!PemEncoding.TryFind(pem, out var fields) || pem.AsSpan(fields.Label) is not "PUBLIC KEY")
        {
            return new UpdateKey(null);
        }

        try
        {
            using var key = ECDsa.Create();
            key.ImportFromPem(pem.AsSpan(fields.Location));
            var parameters = key.ExportParameters(includePrivateParameters: false);
            return new UpdateKey(parameters.Curve.IsNamed && parameters.Curve.Oid.Value == P256 ? parameters : null);
        }
        catch (CryptographicException)
        {
            return new UpdateKey(null);
        }
    }

    /// <summary>Whether <paramref name="signature"/> (DER, as openssl writes it) was made over exactly <paramref name="data"/> with this key's other half.</summary>
    public bool Signed(ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature)
    {
        if (_key is not { } parameters)
        {
            return false;
        }

        try
        {
            using var key = ECDsa.Create(parameters);
            return key.VerifyData(data, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }
}
