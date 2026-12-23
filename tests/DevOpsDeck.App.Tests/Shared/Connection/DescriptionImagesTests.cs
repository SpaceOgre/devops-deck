using System.Net;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.AzureDevOps.Auth;
using TUnit.Core.Executors;

namespace DevOpsDeck.App.Tests.Shared.Connection;

/// <summary>
/// <see cref="DescriptionImages"/>: the token goes with an image only to the connected organisation's own host; every
/// other image is read without it; downloads are bounded; and the rich fixture description (!4809) loads in full.
/// </summary>
public class DescriptionImagesTests
{
    private const string Token = "sample-token-not-real";
    private const string Attachment = "https://dev.azure.com/sample-org/Sample/_apis/git/repositories/r/pullRequests/1/attachments/a.png";

    [Test]
    public async Task An_organisation_image_is_read_with_the_token()
    {
        using var images = new Loader();

        using var stream = await images.Images.OpenAsync(new Uri(Attachment), CancellationToken.None);

        await Assert.That(stream.Length).IsEqualTo(Loader.Png.Length);
        await Assert.That(images.Organisation.Requests.Count).IsEqualTo(1);
        await Assert.That(images.Organisation.Requests[0].Authorization).IsNotNull();
        await Assert.That(images.Organisation.Requests[0].Authorization!.Scheme).IsEqualTo("Basic");
        await Assert.That(images.Anonymous.Requests).IsEmpty();
    }

    [Test]
    [Arguments("https://dev.azure.com.attacker.example/sample-org/a.png")]
    [Arguments("https://dev.azure.com@attacker.example/sample-org/a.png")]
    [Arguments("https://attacker.example/dev.azure.com/sample-org/a.png")]
    [Arguments("https://evil-dev.azure.com/sample-org/a.png")]
    [Arguments("https://dev.azure.com/other-org/_apis/a.png")]
    [Arguments("https://dev.azure.com/sample-org-2/_apis/a.png")]
    [Arguments("https://dev.azure.com/sample-org/../other-org/a.png")]
    [Arguments("http://dev.azure.com/sample-org/a.png")]
    [Arguments("https://dev.azure.com:8443/sample-org/a.png")]
    [Arguments("https://sample-org.visualstudio.com/a.png")]
    [Arguments("https://images.example.com/a.png")]
    public async Task Any_other_host_is_read_without_the_token(string address)
    {
        using var images = new Loader();
        var uri = new Uri(address);

        await Assert.That(images.Images.IsOrganisationImage(uri)).IsFalse();
        using var stream = await images.Images.OpenAsync(uri, CancellationToken.None);

        await Assert.That(images.Organisation.Requests).IsEmpty();
        await Assert.That(images.Anonymous.Requests.Count).IsEqualTo(1);
        await Assert.That(images.Anonymous.Requests[0].Authorization).IsNull();
        await Assert.That(images.Anonymous.Requests[0].AllHeaders).DoesNotContain(Token);
    }

    [Test]
    [Arguments("javascript:alert(1)")]
    [Arguments("file:///C:/secret.png")]
    [Arguments("data:image/png;base64,AAAA")]
    public async Task Other_schemes_are_refused_without_a_request(string address)
    {
        using var images = new Loader();

        await Assert.That(() => images.Images.OpenAsync(new Uri(address), CancellationToken.None)).Throws<NotSupportedException>();
        await Assert.That(images.Organisation.Requests).IsEmpty();
        await Assert.That(images.Anonymous.Requests).IsEmpty();
    }

    [Test]
    public async Task A_too_large_image_fails()
    {
        using var images = new Loader(anonymousBytes: new byte[DescriptionImages.MaxBytes + 1]);

        await Assert.That(() => images.Images.OpenAsync(new Uri("https://images.example.com/big.png"), CancellationToken.None))
            .Throws<HttpRequestException>();
    }

    [Test]
    public async Task A_failed_image_fails()
    {
        using var images = new Loader(anonymousStatus: HttpStatusCode.NotFound);

        await Assert.That(() => images.Images.OpenAsync(new Uri("https://images.example.com/gone.png"), CancellationToken.None))
            .Throws<HttpRequestException>();
    }

    [Test]
    public async Task A_slow_image_is_given_up_after_the_time_limit()
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        using var images = new Loader(time: time, hang: true);

        var load = images.Images.OpenAsync(new Uri("https://images.example.com/slow.png"), CancellationToken.None);
        await images.Anonymous.Started.Task;
        time.Advance(DescriptionImages.Timeout + TimeSpan.FromSeconds(1));

        await Assert.That(() => load).Throws<OperationCanceledException>();
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task The_fixture_attachment_is_answered_through_the_connection()
    {
        using var fixtures = new DefaultFixtures();
        using var offline = DevOpsDeck.App.Shell.ImageHttp.CreateOfflineClient();
        var images = new DescriptionImages(fixtures.Connection.Http, offline);
        var attachment = new Uri(fixtures.Connection.Http.Organization.BaseUri,
            "5a3c1e00-0000-4000-8000-000000000101/_apis/git/repositories/5a3c1e00-0000-4000-8000-000000000501/pullRequests/4809/attachments/retry-pipeline.png");

        using var stream = await images.OpenAsync(attachment, CancellationToken.None);
        var header = new byte[8];
        await stream.ReadExactlyAsync(header);

        await Assert.That(header[1..4]).IsEquivalentTo("PNG"u8.ToArray());
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();
        await Assert.That(() => images.OpenAsync(new Uri("https://images.example.com/fabrikam-sample/export-throughput.png"), CancellationToken.None))
            .Throws<HttpRequestException>();
    }

    [Test]
    [TestExecutor<DedicatedThreadExecutor>]
    public async Task Selecting_the_rich_pull_request_loads_its_whole_description_and_opens_only_web_links()
    {
        using var fixtures = new DefaultFixtures();
        using var test = fixtures.Services();
        using var panel = new PullRequestPanel(fixtures.Connection, test.Services, showOther: true);
        await panel.WhenLoadedAsync();

        await Assert.That(panel.StartAction(PullRequestPanel.SelectPullRequestAction + "!4809")).IsTrue();
        await panel.WhenLoadedAsync();

        var description = panel.Detail.Selected!.Description;
        await Assert.That(panel.Detail.Selected.Id).IsEqualTo(4809);
        await Assert.That(description.Length).IsGreaterThan(2000);
        await Assert.That(description).Contains("retry-pipeline.png =560x");
        await Assert.That(panel.Detail.DescriptionImages).IsNotNull();
        await Assert.That(fixtures.Handler.Unmapped).IsEmpty();

        await panel.Detail.OpenLinkCommand.ExecuteAsync(new Uri("https://example.com/docs"));
        await panel.Detail.OpenLinkCommand.ExecuteAsync(new Uri("javascript:alert(1)"));
        await panel.Detail.OpenLinkCommand.ExecuteAsync(new Uri("file:///C:/Windows/notepad.exe"));
        await panel.Detail.OpenLinkCommand.ExecuteAsync(null);

        await Assert.That(test.Launcher.Opened.Select(u => u.AbsoluteUri)).IsEquivalentTo(["https://example.com/docs"]);
        await Assert.That(panel.StartAction(PullRequestPanel.SelectPullRequestAction + "1")).IsFalse();
    }

    /// <summary>A loader over two recording handlers: the organisation's transport and the anonymous client.</summary>
    private sealed class Loader : IDisposable
    {
        public static readonly byte[] Png = [0x89, (byte)'P', (byte)'N', (byte)'G', 1, 2, 3];

        private readonly HttpClient _organisation;
        private readonly HttpClient _anonymous;

        public Loader(byte[]? anonymousBytes = null, HttpStatusCode anonymousStatus = HttpStatusCode.OK, TimeProvider? time = null, bool hang = false)
        {
            Organisation = new Recorder(Png, HttpStatusCode.OK, hang: false);
            Anonymous = new Recorder(anonymousBytes ?? Png, anonymousStatus, hang);
            _organisation = new HttpClient(Organisation);
            _anonymous = new HttpClient(Anonymous);
            var ado = new AdoHttp(_organisation, AdoOrganization.Parse("https://dev.azure.com/sample-org"), new PatCredential(Token));
            Images = new DescriptionImages(ado, _anonymous, time);
        }

        public Recorder Organisation { get; }

        public Recorder Anonymous { get; }

        public DescriptionImages Images { get; }

        public void Dispose()
        {
            _organisation.Dispose();
            _anonymous.Dispose();
        }
    }

    private sealed record Seen(Uri Uri, System.Net.Http.Headers.AuthenticationHeaderValue? Authorization, string AllHeaders);

    private sealed class Recorder(byte[] bytes, HttpStatusCode status, bool hang) : HttpMessageHandler
    {
        public List<Seen> Requests { get; } = [];

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(new Seen(request.RequestUri!, request.Headers.Authorization, request.Headers.ToString()));
            Started.TrySetResult();
            if (hang)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            var content = new ByteArrayContent(bytes);
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
            return new HttpResponseMessage(status) { Content = content };
        }
    }
}
