using System.Net;

namespace DevOpsDeck.App.Shared.Updates;

/// <summary>
/// Reads from GitHub's releases: GET only, to <see cref="UpdateAddresses"/> only, each redirect checked before it is followed.
/// It has an HTTP client of its own that nothing else gets, and it takes no credential, header or request from outside, so
/// the Azure DevOps token cannot reach it.
/// </summary>
internal sealed class UpdateClient : IDisposable
{
    private const int MaxRedirects = 5;

    /// <summary>How long GitHub may be silent, at the start and between two parts of a download.</summary>
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly HttpMessageInvoker _http;
    private readonly TimeProvider _time;

    /// <param name="handler">What sends the requests; it must not follow redirects by itself.</param>
    /// <param name="time">The clock of <see cref="Patience"/>.</param>
    internal UpdateClient(HttpMessageHandler handler, TimeProvider time)
    {
        _http = new HttpMessageInvoker(handler);
        _time = time;
    }

    public static UpdateClient Create(TimeProvider time) =>
        new(
            new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                Credentials = null,
                PreAuthenticate = false,
            },
            time);

    /// <summary>Fixture mode's: never goes to the network.</summary>
    public static UpdateClient Offline(TimeProvider time) => new(new OfflineHandler(), time);

    /// <summary>The latest release's update file, cut one byte past the longest that is read; null when there is none.</summary>
    /// <remarks>
    /// An <see cref="HttpRequestException"/> with a status is an answer of GitHub's; without one there was no answer.
    /// </remarks>
    public async Task<byte[]?> ReadLatestAsync(CancellationToken cancellationToken)
    {
        using var silence = new Silence(_time, cancellationToken);
        using var response = await GetAsync(UpdateAddresses.Latest, silence);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        using var file = new MemoryStream();
        await CopyAsync(response, file, UpdateReader.MaxBytes + 1, null, silence);
        return file.ToArray();
    }

    /// <summary>Writes a version's download to <paramref name="to"/>, at most one byte past the size it should have.</summary>
    /// <param name="version">The version.</param>
    /// <param name="file">Its file, from the signed update file.</param>
    /// <param name="to">Where it goes.</param>
    /// <param name="progress">Told the bytes written so far.</param>
    /// <param name="cancellationToken">Stops it.</param>
    public async Task DownloadAsync(UpdateVersion version, UpdateManifestFile file, Stream to, IProgress<long>? progress, CancellationToken cancellationToken)
    {
        using var silence = new Silence(_time, cancellationToken);
        using var response = await GetAsync(UpdateAddresses.Download(version, file), silence);
        await CopyAsync(response, to, file.Size + 1, progress, silence);
    }

    public void Dispose() => _http.Dispose();

    private async Task<HttpResponseMessage> GetAsync(Uri address, Silence silence)
    {
        HttpStatusCode? last = null;
        for (var redirects = 0; redirects <= MaxRedirects; redirects++)
        {
            if (!UpdateAddresses.Allows(address))
            {
                throw new HttpRequestException("GitHub sent the request on to an address that is not on the list.", null, last);
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.UserAgent.ParseAdd(UpdateReader.App);
            var response = await silence.WithinAsync(token => _http.SendAsync(request, token));
            if (IsRedirect(response.StatusCode) && response.Headers.Location is { } location)
            {
                last = response.StatusCode;
                response.Dispose();
                address = new Uri(address, location);
                continue;
            }

            if (response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.NotFound)
            {
                return response;
            }

            var status = response.StatusCode;
            response.Dispose();
            throw new HttpRequestException("GitHub refused the request.", null, status);
        }

        throw new HttpRequestException("GitHub sent the request on too many times.", null, last);
    }

    private static bool IsRedirect(HttpStatusCode status) =>
        status is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

    // A failure to read is an HttpRequestException, so that an IOException is always one of writing.
    private static async Task CopyAsync(HttpResponseMessage response, Stream to, long most, IProgress<long>? progress, Silence silence)
    {
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new HttpRequestException("GitHub has no such file.", null, response.StatusCode);
        }

        var buffer = new byte[128 * 1024];
        await using var from = await silence.WithinAsync(response.Content.ReadAsStreamAsync);
        for (long written = 0; written < most;)
        {
            var wanted = (int)Math.Min(buffer.Length, most - written);
            int read;
            try
            {
                read = await silence.WithinAsync(token => from.ReadAsync(buffer.AsMemory(0, wanted), token).AsTask());
            }
            catch (IOException ex)
            {
                throw new HttpRequestException("GitHub's answer broke off.", ex);
            }

            if (read == 0)
            {
                return;
            }

            await to.WriteAsync(buffer.AsMemory(0, read), silence.Caller);
            written += read;
            progress?.Report(written);
        }
    }

    /// <summary>Gives each step <see cref="Patience"/>, so a slow download goes on and a silent one ends.</summary>
    private sealed class Silence(TimeProvider time, CancellationToken caller) : IDisposable
    {
        private readonly CancellationTokenSource _limit = new(Timeout.InfiniteTimeSpan, time);

        public CancellationToken Caller => caller;

        public async Task<T> WithinAsync<T>(Func<CancellationToken, Task<T>> step)
        {
            using var both = CancellationTokenSource.CreateLinkedTokenSource(caller, _limit.Token);
            _limit.CancelAfter(Patience);
            try
            {
                var result = await step(both.Token);
                _limit.CancelAfter(Timeout.InfiniteTimeSpan);
                return result;
            }
            catch (OperationCanceledException) when (!caller.IsCancellationRequested)
            {
                throw new HttpRequestException("GitHub did not answer in time.");
            }
        }

        public void Dispose() => _limit.Dispose();
    }

    private sealed class OfflineHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("Fixture mode has no network.");
    }
}
