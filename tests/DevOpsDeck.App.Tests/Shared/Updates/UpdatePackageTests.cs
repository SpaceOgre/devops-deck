using System.Security.Cryptography;
using DevOpsDeck.App.Shared.Updates;

namespace DevOpsDeck.App.Tests.Shared.Updates;

public sealed class UpdatePackageTests
{
    // Longer than the buffer it is read with, so that the hash is over several reads.
    private static readonly byte[] _content = [.. Enumerable.Range(0, 400_000).Select(i => (byte)(i * 31 >> 3))];

    [Test]
    public async Task Only_the_published_bytes_pass()
    {
        byte[] changed = [.. _content];
        changed[^1] ^= 1;

        await Assert.That(await CheckAsync(_content)).IsEqualTo(UpdatePackageResult.AsPublished);
        await Assert.That(await CheckAsync(changed)).IsEqualTo(UpdatePackageResult.OtherContent);
        await Assert.That(await CheckAsync(_content[..^1])).IsEqualTo(UpdatePackageResult.OtherSize);
        await Assert.That(await CheckAsync([])).IsEqualTo(UpdatePackageResult.OtherSize);
        await Assert.That(await CheckAsync([.. _content, 0])).IsEqualTo(UpdatePackageResult.OtherSize);
    }

    [Test]
    public async Task A_longer_file_is_read_no_further_than_one_byte_past_its_size()
    {
        using var package = new MemoryStream([.. _content, .. _content]);

        await Assert.That(await UpdatePackage.CheckAsync(package, Expected(), CancellationToken.None)).IsEqualTo(UpdatePackageResult.OtherSize);
        await Assert.That(package.Position).IsEqualTo(_content.Length + 1);
    }

    private static async Task<UpdatePackageResult> CheckAsync(byte[] bytes)
    {
        using var package = new MemoryStream(bytes);
        return await UpdatePackage.CheckAsync(package, Expected(), CancellationToken.None);
    }

    private static UpdateManifestFile Expected() =>
        new("win-x64", "DevOpsDeck-1.2.0-win-x64.zip", _content.Length, Convert.ToHexStringLower(SHA256.HashData(_content)));
}
