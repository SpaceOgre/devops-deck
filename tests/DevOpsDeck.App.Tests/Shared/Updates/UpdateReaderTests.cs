using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using DevOpsDeck.App.Shared.Updates;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.Updates;

public sealed class UpdateReaderTests
{
    [Test]
    public async Task A_newer_signed_version_gives_this_platforms_download_and_what_is_new()
    {
        using var signed = new SignedUpdate();
        var json = SignedUpdate.Json("1.2.0", SignedUpdate.Download("1.2.0", "osx-arm64", 5) + "," + SignedUpdate.Download("1.2.0", "win-x64", 7), news: """["The wiki – to read", " ", "a\nb", "Cards"]""");

        var (result, update) = Read(signed.Sign(json), signed.Key);

        await Assert.That(result).IsEqualTo(UpdateResult.Newer);
        await Assert.That(update!.Version.ToString()).IsEqualTo("1.2.0");
        await Assert.That(update.File).IsEqualTo(new UpdateManifestFile("win-x64", "DevOpsDeck-1.2.0-win-x64.zip", 7, SignedUpdate.Hash));
        await Assert.That(update.New).IsEquivalentTo(["The wiki – to read", "Cards"]);
    }

    [Test]
    [Arguments("1.1.0", "1.1.0", UpdateResult.NotNewer)]
    [Arguments("1.0.9", "1.1.0", UpdateResult.NotNewer)]
    [Arguments("1.1.0-rc.2", "1.1.0", UpdateResult.NotNewer)]
    [Arguments("1.2.0-rc.1", "1.1.0", UpdateResult.Prerelease)]
    [Arguments("1.2.0-rc.2", "1.2.0-rc.1", UpdateResult.Newer)]
    [Arguments("1.2.0", "1.2.0-rc.1", UpdateResult.Newer)]
    public async Task Which_version_is_offered_depends_on_the_one_in_use(string offered, string current, UpdateResult expected)
    {
        using var signed = new SignedUpdate();

        var (result, update) = Read(signed.Sign(SignedUpdate.Json(offered)), signed.Key, current);

        await Assert.That(result).IsEqualTo(expected);
        await Assert.That(update is not null).IsEqualTo(expected == UpdateResult.Newer);
    }

    [Test]
    [Arguments("osx-arm64")]
    [Arguments("WIN-X64")]
    [Arguments(null)]
    public async Task Another_platforms_download_is_not_offered(string? platform)
    {
        using var signed = new SignedUpdate();

        await Assert.That(Read(signed.Sign(SignedUpdate.Json("1.2.0")), signed.Key, platform: platform)).IsEqualTo((UpdateResult.OtherPlatform, null));
    }

    /// <summary>
    /// The versions out there read by these rules: what they do not know beside the files is passed over, but a file that is no zip
    /// refuses everything. That is why the release names the phone app in a field of its own.
    /// </summary>
    [Test]
    public async Task The_phone_app_beside_the_files_changes_nothing_and_among_them_refuses_everything()
    {
        const string Apk = $$"""{"name":"DevOpsDeck-1.2.0-android.apk","size":5,"sha256":"{{SignedUpdate.Hash}}"}""";
        using var signed = new SignedUpdate();
        var beside = SignedUpdate.Json("1.2.0")[..^1] + $",\"phone\":{Apk}}}";
        var among = SignedUpdate.Json("1.2.0", SignedUpdate.Download("1.2.0", "win-x64") + ",{\"platform\":\"android\"," + Apk[1..]);

        await Assert.That(Read(signed.Sign(beside), signed.Key).Result).IsEqualTo(UpdateResult.Newer);
        await Assert.That(Read(signed.Sign(among), signed.Key).Result).IsEqualTo(UpdateResult.NotReadable);
    }

    /// <summary>The field is what makes a version one for the phone, and the name is worked out from the version.</summary>
    [Test]
    public async Task The_phone_is_offered_only_what_the_field_names()
    {
        using var signed = new SignedUpdate();
        var (result, update) = ReadForPhone(signed.Sign(SignedUpdate.Json("1.2.0", phone: SignedUpdate.Phone("1.2.0", size: 34_000_000))), signed.Key);

        await Assert.That(result).IsEqualTo(UpdateResult.Newer);
        await Assert.That((update!.Version.ToString(), update.Size, update.New.Single())).IsEqualTo(("1.2.0", 34_000_000L, "One thing"));
        await Assert.That(UpdateAddresses.PhoneDownload(update.Version).AbsoluteUri)
            .IsEqualTo("https://github.com/SpaceOgre/devops-deck/releases/download/v1.2.0/DevOpsDeck-1.2.0-android.apk");
        await Assert.That(ReadForPhone(signed.Sign(SignedUpdate.Json("1.2.0")), signed.Key).Result).IsEqualTo(UpdateResult.OtherPlatform);
        await Assert.That(ReadForPhone(signed.Sign(SignedUpdate.Json("1.2.0", phone: "null")), signed.Key).Result).IsEqualTo(UpdateResult.OtherPlatform);
    }

    [Test]
    public async Task A_phone_field_that_is_not_the_versions_own_is_refused_for_the_phone_alone()
    {
        using var signed = new SignedUpdate();
        string[] fields =
        [
            SignedUpdate.Phone("1.2.0", name: "DevOpsDeck-1.3.0-android.apk"),
            SignedUpdate.Phone("1.2.0", name: "../DevOpsDeck-1.2.0-android.apk"),
            SignedUpdate.Phone("1.2.0", name: "https://example.com/DevOpsDeck-1.2.0-android.apk"),
            SignedUpdate.Phone("1.2.0", name: "DevOpsDeck-1.2.0-win-x64.zip"),
            SignedUpdate.Phone("1.2.0", size: 0),
            SignedUpdate.Phone("1.2.0", size: UpdateReader.MaxPackageBytes + 1),
            SignedUpdate.Phone("1.2.0", hash: "AB"),
            SignedUpdate.Phone("1.2.0", hash: new string('A', 64)),
            "\"DevOpsDeck-1.2.0-android.apk\"",
            "{}",
        ];

        foreach (var field in fields)
        {
            var file = signed.Sign(SignedUpdate.Json("1.2.0", phone: field));
            await Assert.That(ReadForPhone(file, signed.Key).Result).IsEqualTo(UpdateResult.NotReadable).Because(field);
            await Assert.That(Read(file, signed.Key).Result).IsEqualTo(UpdateResult.Newer).Because(field);
        }
    }

    [Test]
    public async Task The_phone_follows_the_same_order_of_versions_and_the_same_signature()
    {
        using var signed = new SignedUpdate();
        using var other = new SignedUpdate();
        byte[] For(string version) => signed.Sign(SignedUpdate.Json(version, phone: SignedUpdate.Phone(version)));

        await Assert.That(ReadForPhone(For("1.1.0"), signed.Key).Result).IsEqualTo(UpdateResult.NotNewer);
        await Assert.That(ReadForPhone(For("1.0.9"), signed.Key).Result).IsEqualTo(UpdateResult.NotNewer);
        await Assert.That(ReadForPhone(For("1.2.0-rc.1"), signed.Key).Result).IsEqualTo(UpdateResult.Prerelease);
        await Assert.That(ReadForPhone(For("1.2.0-rc.1"), signed.Key, "1.1.0-rc.1").Result).IsEqualTo(UpdateResult.Newer);
        await Assert.That(ReadForPhone(For("1.2.0"), other.Key).Result).IsEqualTo(UpdateResult.NotSigned);
        await Assert.That(ReadForPhone(For("1.2.0"), UpdateKey.FromPem("none")).Result).IsEqualTo(UpdateResult.NoKey);
    }

    [Test]
    public async Task One_changed_byte_anywhere_is_refused()
    {
        using var signed = new SignedUpdate();
        var file = signed.Sign(SignedUpdate.Json("1.2.0"));
        var line = Array.IndexOf(file, (byte)'\n');
        List<int> accepted = [];

        for (var i = 0; i < file.Length; i++)
        {
            byte[] changed = [.. file];
            changed[i] ^= 1;
            if (Read(changed, signed.Key).Result != UpdateResult.NotSigned)
            {
                accepted.Add(i);
            }
        }

        await Assert.That(line).IsGreaterThan(80);
        await Assert.That(accepted).IsEmpty();
    }

    [Test]
    public async Task What_is_added_cut_off_or_signed_by_another_key_is_refused()
    {
        using var signed = new SignedUpdate();
        using var other = new SignedUpdate();
        var file = signed.Sign(SignedUpdate.Json("1.2.0"));
        var json = file[(Array.IndexOf(file, (byte)'\n') + 1)..];
        byte[][] wrong =
        [
            [], [.. file, (byte)' '], file[..^1], [.. "\n"u8, .. file], json, [.. "\n"u8, .. json],
            [.. "DevOpsDeck update \n"u8, .. json], [.. "DevOpsDeck update AAAA\n"u8, .. json],
            [.. "DevOpsDeck update "u8, .. Encoding.ASCII.GetBytes(Convert.ToBase64String(new byte[5000])), .. "\n"u8, .. json],
            other.Sign(SignedUpdate.Json("1.2.0")),
        ];

        foreach (var (i, bytes) in wrong.Index())
        {
            await Assert.That(Read(bytes, signed.Key)).IsEqualTo((UpdateResult.NotSigned, null)).Because($"case {i}");
        }
    }

    [Test]
    public async Task A_file_over_the_limit_is_not_read()
    {
        using var signed = new SignedUpdate();
        var room = UpdateReader.MaxBytes - signed.Sign(SignedUpdate.Json("1.2.0")).Length - 10;

        // A signature's length differs by a few bytes from one to the next, so the space added stays clear of the limit.
        await Assert.That(Read(signed.Sign(SignedUpdate.Json("1.2.0") + new string(' ', room)), signed.Key).Result).IsEqualTo(UpdateResult.Newer);
        await Assert.That(Read(signed.Sign(SignedUpdate.Json("1.2.0") + new string(' ', room + 30)), signed.Key)).IsEqualTo((UpdateResult.TooLarge, null));
    }

    [Test]
    public async Task What_is_signed_and_not_understood_is_refused()
    {
        using var signed = new SignedUpdate();
        var good = SignedUpdate.Download("1.2.0", "win-x64");
        string[] wrong =
        [
            "", "null", "[]", "{}", "not JSON",
            SignedUpdate.Json("1.2.0", app: "AnotherApp"),
            SignedUpdate.Json("1.2.0", format: 2),
            SignedUpdate.Json("1.2"),
            SignedUpdate.Json("1.2.0", "null"),
            SignedUpdate.Json("1.2.0", good + "," + good),
            SignedUpdate.Json("1.2.0", SignedUpdate.Download("1.1.0", "win-x64")),
            SignedUpdate.Json("1.2.0", good.Replace("DevOpsDeck-1", "../DevOpsDeck-1", StringComparison.Ordinal)),
            SignedUpdate.Json("1.2.0", SignedUpdate.Download("1.2.0", "../win")),
            SignedUpdate.Json("1.2.0", SignedUpdate.Download("1.2.0", "win-x64", 0)),
            SignedUpdate.Json("1.2.0", SignedUpdate.Download("1.2.0", "win-x64", -1)),
            SignedUpdate.Json("1.2.0", SignedUpdate.Download("1.2.0", "win-x64", UpdateReader.MaxPackageBytes + 1)),
            SignedUpdate.Json("1.2.0", good.Replace(SignedUpdate.Hash, SignedUpdate.Hash.ToUpperInvariant(), StringComparison.Ordinal)),
            SignedUpdate.Json("1.2.0", good.Replace(SignedUpdate.Hash, SignedUpdate.Hash[1..], StringComparison.Ordinal)),
            SignedUpdate.Json("1.2.0", good.Replace("\"size\":1000,", "", StringComparison.Ordinal)),
            SignedUpdate.Json("1.2.0", news: "null"),
            SignedUpdate.Json("1.2.0").Replace("\"format\":1", "\"format\":1,\"format\":1", StringComparison.Ordinal),
        ];

        foreach (var json in wrong)
        {
            await Assert.That(Read(signed.Sign(json), signed.Key)).IsEqualTo((UpdateResult.NotReadable, null)).Because(json);
        }
    }

    [Test]
    public async Task A_field_a_later_version_adds_is_ignored()
    {
        using var signed = new SignedUpdate();

        var json = SignedUpdate.Json("1.2.0").Replace("\"format\":1", "\"format\":1,\"later\":{\"a\":[1]}", StringComparison.Ordinal);

        await Assert.That(Read(signed.Sign(json), signed.Key).Result).IsEqualTo(UpdateResult.Newer);
    }

    [Test]
    public async Task Only_a_P256_public_key_is_a_key()
    {
        using var signed = new SignedUpdate();
        using var otherCurve = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        using var rsa = RSA.Create(2048);
        string[] wrong =
        [
            "", "text", signed.PrivatePem, otherCurve.ExportSubjectPublicKeyInfoPem(), rsa.ExportSubjectPublicKeyInfoPem(),
            "-----BEGIN PUBLIC KEY-----\nAAAA\n-----END PUBLIC KEY-----",
        ];
        var file = signed.Sign(SignedUpdate.Json("1.2.0"));

        await Assert.That(UpdateKey.FromPem("A note above it.\n" + signed.PublicPem).IsSet).IsTrue();
        foreach (var pem in wrong)
        {
            await Assert.That(UpdateKey.FromPem(pem).IsSet).IsFalse();
            await Assert.That(Read(file, UpdateKey.FromPem(pem))).IsEqualTo((UpdateResult.NoKey, null));
        }
    }

    /// <summary>Without a usable key the app could never be offered a later version. Fails when the file is a private key or a broken one.</summary>
    [Test]
    public async Task The_apps_own_key_is_a_usable_public_key()
    {
        var pem = await File.ReadAllTextAsync(Path.Combine(AppSources.Root(), "src/DevOpsDeck.Core/Shared/Updates/update-key.pem"));
        using var signed = new SignedUpdate();

        await Assert.That(pem).DoesNotContain("PRIVATE");
        await Assert.That(UpdateKey.OfApp().IsSet).IsTrue();
        await Assert.That(Read(signed.Sign(SignedUpdate.Json("1.2.0")), UpdateKey.OfApp()).Update).IsNull();
    }

    [Test]
    public async Task A_platform_has_the_name_of_its_zip()
    {
        await Assert.That(UpdatePlatform.Of("win", Architecture.X64)).IsEqualTo("win-x64");
        await Assert.That(UpdatePlatform.Of("osx", Architecture.Arm64)).IsEqualTo("osx-arm64");
        await Assert.That(UpdatePlatform.Of("win", Architecture.Arm64)).IsNull();
        await Assert.That(UpdatePlatform.Of(null, Architecture.X64)).IsNull();
    }

    private static (UpdateResult Result, PhoneUpdate? Update) ReadForPhone(byte[] file, UpdateKey key, string current = "1.1.0") =>
        UpdateReader.ReadForPhone(file, key, UpdateVersion.TryParse(current, out var version) ? version : throw new ArgumentException(current));

    private static (UpdateResult Result, Update? Update) Read(byte[] file, UpdateKey key, string current = "1.1.0", string? platform = "win-x64") =>
        UpdateReader.Read(file, key, UpdateVersion.TryParse(current, out var version) ? version : throw new ArgumentException(current), platform);
}
