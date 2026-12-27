using System.Security.Cryptography;
using System.Text;
using DevOpsDeck.App.Shared.Updates;

namespace DevOpsDeck.App.Tests.Shared.Updates;

/// <summary>A key made for one test, and update files signed with it.</summary>
internal sealed class SignedUpdate : IDisposable
{
    public const string Hash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public UpdateKey Key => UpdateKey.FromPem(PublicPem);

    public string PublicPem => _key.ExportSubjectPublicKeyInfoPem();

    public string PrivatePem => _key.ExportPkcs8PrivateKeyPem();

    public static string Download(string version, string platform, long size = 1000) =>
        $$"""{"platform":"{{platform}}","name":"DevOpsDeck-{{version}}-{{platform}}.zip","size":{{size}},"sha256":"{{Hash}}"}""";

    /// <summary>The field that names the phone app's file.</summary>
    public static string Phone(string version, string? name = null, long size = 1000, string hash = Hash) =>
        $$"""{"name":"{{name ?? $"DevOpsDeck-{version}-android.apk"}}","size":{{size}},"sha256":"{{hash}}"}""";

    public static string Json(string version, string? files = null, string app = "DevOpsDeck", int format = 1, string news = """["One thing"]""", string? phone = null) =>
        $$"""{"app":"{{app}}","format":{{format}},"version":"{{version}}","files":[{{files ?? Download(version, "win-x64")}}],"new":{{news}}{{(phone is null ? string.Empty : $",\"phone\":{phone}")}}}""";

    public byte[] Sign(string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        var signature = _key.SignData(bytes, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        return [.. Encoding.UTF8.GetBytes($"DevOpsDeck update {Convert.ToBase64String(signature)}\n"), .. bytes];
    }

    public void Dispose() => _key.Dispose();
}
