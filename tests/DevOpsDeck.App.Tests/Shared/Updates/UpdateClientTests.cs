using System.Net;
using DevOpsDeck.App.Shared.Updates;
using Microsoft.Extensions.Time.Testing;

namespace DevOpsDeck.App.Tests.Shared.Updates;

public sealed class UpdateClientTests : IDisposable
{
    private readonly GitHubReleases _gitHub = new();
    private readonly FakeTimeProvider _time = new();

    private UpdateClient Client => new(_gitHub, _time);

    public void Dispose() => _gitHub.Dispose();

    [Test]
    [Arguments("https://github.com/SpaceOgre/devops-deck/releases/latest/download/DevOpsDeck.update", true)]
    [Arguments("https://release-assets.githubusercontent.com/anything?signed=1", true)]
    [Arguments("http://github.com/SpaceOgre/devops-deck/releases/latest/download/DevOpsDeck.update", false)]
    [Arguments("https://github.com:8443/SpaceOgre/devops-deck/releases/latest/download/DevOpsDeck.update", false)]
    [Arguments("https://someone@github.com/SpaceOgre/devops-deck/releases/latest/download/DevOpsDeck.update", false)]
    [Arguments("https://github.com/SpaceOgre/devops-deck/releases/../../other/releases/file", false)]
    [Arguments("https://github.com/SomeoneElse/devops-deck/releases/latest/download/DevOpsDeck.update", false)]
    [Arguments("https://github.com/SpaceOgre/devops-deck/releases-other/file", false)]
    [Arguments("https://github.com.example.com/SpaceOgre/devops-deck/releases/file", false)]
    [Arguments("https://release-assets.githubusercontent.com.example.com/file", false)]
    [Arguments("https://raw.githubusercontent.com/file", false)]
    [Arguments("https://dev.azure.com/sample-org/_apis/projects", false)]
    [Arguments("https://release-assets.githubusercontent.com./file", false)]
    public async Task Only_the_releases_and_their_downloads_are_allowed(string address, bool allowed) =>
        await Assert.That(UpdateAddresses.Allows(new Uri(address))).IsEqualTo(allowed);

    [Test]
    public async Task The_latest_file_is_read_through_the_redirects_with_nothing_but_the_apps_name()
    {
        _gitHub.Serve(UpdateAddresses.Latest.AbsoluteUri, "update", [1, 2, 3]);

        var file = await Client.ReadLatestAsync(CancellationToken.None);

        await Assert.That(file!).IsEquivalentTo(new byte[] { 1, 2, 3 });
        await Assert.That(_gitHub.Asked).IsEquivalentTo([UpdateAddresses.Latest.AbsoluteUri, GitHubReleases.Assets + "update"]);
        foreach (var request in _gitHub.Requests)
        {
            await Assert.That(request.Method).IsEqualTo(HttpMethod.Get);
            await Assert.That(request.Content).IsNull();
            await Assert.That(string.Join(';', request.Headers.Select(h => $"{h.Key}={string.Join(',', h.Value)}"))).IsEqualTo("User-Agent=DevOpsDeck");
        }
    }

    [Test]
    [Arguments("https://example.com/file")]
    [Arguments("http://release-assets.githubusercontent.com/file")]
    [Arguments("https://dev.azure.com/sample-org/_apis/projects")]
    [Arguments("//example.com/file")]
    [Arguments("/SomeoneElse/other/releases/file")]
    public async Task A_redirect_to_another_address_is_not_followed(string to)
    {
        _gitHub.Redirect(UpdateAddresses.Latest.AbsoluteUri, to);

        await Assert.That(() => Client.ReadLatestAsync(CancellationToken.None)).Throws<HttpRequestException>();
        await Assert.That(_gitHub.Requests).Count().IsEqualTo(1);
    }

    [Test]
    public async Task Redirects_without_an_end_are_given_up()
    {
        _gitHub.Redirect(UpdateAddresses.Latest.AbsoluteUri, UpdateAddresses.Latest.AbsoluteUri);

        await Assert.That(() => Client.ReadLatestAsync(CancellationToken.None)).Throws<HttpRequestException>();
        await Assert.That(_gitHub.Requests).Count().IsEqualTo(6);
    }

    [Test]
    public async Task An_answer_is_read_no_further_than_one_byte_past_its_limit()
    {
        _gitHub.Serve(UpdateAddresses.Latest.AbsoluteUri, "update", new byte[UpdateReader.MaxBytes * 3]);
        var version = new UpdateVersion(new(1, 2, 0), string.Empty);
        var file = new UpdateManifestFile("win-x64", "DevOpsDeck-1.2.0-win-x64.zip", 1000, SignedUpdate.Hash);
        _gitHub.Serve(UpdateAddresses.Download(version, file).AbsoluteUri, "package", new byte[500_000]);
        using var to = new MemoryStream();

        await Client.DownloadAsync(version, file, to, null, CancellationToken.None);

        await Assert.That((await Client.ReadLatestAsync(CancellationToken.None))!.Length).IsEqualTo(UpdateReader.MaxBytes + 1);
        await Assert.That(to.Length).IsEqualTo(1001);
    }

    [Test]
    public async Task No_release_is_no_file_and_a_refusal_is_a_failure()
    {
        await Assert.That(await Client.ReadLatestAsync(CancellationToken.None)).IsNull();

        _gitHub.Answer(UpdateAddresses.Latest.AbsoluteUri, () => new HttpResponseMessage(HttpStatusCode.TooManyRequests));
        await Assert.That(() => Client.ReadLatestAsync(CancellationToken.None)).Throws<HttpRequestException>();
    }

    [Test]
    public async Task Silence_ends_the_request_and_closing_the_app_does_too()
    {
        _gitHub.Until = Task.Delay(Timeout.InfiniteTimeSpan);
        var silent = Client.ReadLatestAsync(CancellationToken.None);
        _time.Advance(UpdateClient.Patience);
        await Assert.That(() => silent).Throws<HttpRequestException>();

        using var closing = new CancellationTokenSource();
        var closed = Client.ReadLatestAsync(closing.Token);
        await closing.CancelAsync();
        await Assert.That(() => closed).Throws<OperationCanceledException>();
    }
}
