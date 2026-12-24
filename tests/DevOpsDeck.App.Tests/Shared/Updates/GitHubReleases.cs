using System.Net;
using System.Security.Cryptography;
using DevOpsDeck.App.Shared.Updates;

namespace DevOpsDeck.App.Tests.Shared.Updates;

/// <summary>GitHub's releases as the app meets them, invented: github.com sends each download on to the downloads' host.</summary>
internal sealed class GitHubReleases : HttpMessageHandler
{
    public const string Assets = "https://release-assets.githubusercontent.com/github-production-release-asset/1/";

    public static byte[] Package { get; } = [.. Enumerable.Range(0, 300_000).Select(i => (byte)(i * 7 >> 2))];

    private readonly Dictionary<string, Func<HttpResponseMessage>> _answers = new(StringComparer.Ordinal);

    public List<HttpRequestMessage> Requests { get; } = [];

    public IEnumerable<string> Asked => Requests.Select(r => r.RequestUri!.AbsoluteUri);

    /// <summary>Held until this completes, for every request.</summary>
    public Task Until { get; set; } = Task.CompletedTask;

    /// <summary>Publishes a version whose signed file names <paramref name="signed"/> or <see cref="Package"/>; <paramref name="package"/> is what the download holds.</summary>
    public GitHubReleases Publish(SignedUpdate key, string version, byte[]? package = null, byte[]? signed = null)
    {
        signed ??= Package;
        var name = $"DevOpsDeck-{version}-win-x64.zip";
        var file = $$"""{"platform":"win-x64","name":"{{name}}","size":{{signed.Length}},"sha256":"{{Convert.ToHexStringLower(SHA256.HashData(signed))}}"}""";
        Serve(UpdateAddresses.Latest.AbsoluteUri, "update", key.Sign(SignedUpdate.Json(version, file)));
        return Serve($"https://github.com/SpaceOgre/devops-deck/releases/download/v{version}/{name}", "package", package ?? signed);
    }

    public GitHubReleases Serve(string address, string asset, byte[] bytes)
    {
        Redirect(address, Assets + asset);
        return Answer(Assets + asset, () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
    }

    public GitHubReleases Redirect(string address, string to) => Answer(address, () =>
    {
        var answer = new HttpResponseMessage(HttpStatusCode.Found);
        answer.Headers.Location = new Uri(to, UriKind.RelativeOrAbsolute);
        return answer;
    });

    public GitHubReleases Answer(string address, Func<HttpResponseMessage> answer)
    {
        _answers[address] = answer;
        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add(request);
        await Until.WaitAsync(cancellationToken);
        return _answers.TryGetValue(request.RequestUri!.AbsoluteUri, out var answer) ? answer() : new HttpResponseMessage(HttpStatusCode.NotFound);
    }
}
