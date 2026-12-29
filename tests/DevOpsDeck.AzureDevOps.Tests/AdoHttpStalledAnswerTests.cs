using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Threading.Channels;
using DevOpsDeck.AzureDevOps.Auth;
using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;
using DevOpsDeck.AzureDevOps.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace DevOpsDeck.AzureDevOps.Tests;

/// <summary>
/// Once the headers are there, each wait for more of the body has a limit (<see cref="AdoHttpOptions.AnswerPatience"/>):
/// an answer that stops coming fails as a time-out, and one that keeps coming, however slowly, arrives whole. The clock is
/// a fake one, moved only while the body is waited for.
/// </summary>
public class AdoHttpStalledAnswerTests
{
    private static readonly TimeSpan _patience = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan _almost = TimeSpan.FromSeconds(59);

    // Real time, and only so that a wait which is never met fails instead of hanging the run.
    private static readonly TimeSpan _giveUp = TimeSpan.FromSeconds(30);
    private const string Projects = """{"count":1,"value":[{"id":"5a3c1e00-0000-4000-8000-000000000101","name":"Sample"}]}""";

    [Test]
    [Arguments("json")]
    [Arguments("bounded")]
    [Arguments("log")]
    [Arguments("bytes")]
    [Arguments("file")]
    [Arguments("error")]
    public async Task An_answer_that_stops_coming_fails_as_a_time_out(string read)
    {
        var sent = new Sent(read == "error" ? HttpStatusCode.InternalServerError : HttpStatusCode.OK);
        var call = Call(sent.Http, read);
        sent.Body.Send("{");
        await sent.Body.WaitsForMore();
        await sent.Body.WaitsForMore();

        sent.Time.Advance(_patience);

        var failure = await Assert.That(() => call.WaitAsync(_giveUp)).Throws<AdoApiException>();
        await Assert.That(failure!.Kind).IsEqualTo(AdoErrorKind.Network);
        await Assert.That(failure.Message).StartsWith("Azure DevOps did not answer in time (dev.azure.com).");
        await Assert.That(failure.StatusCode).IsNull();
    }

    [Test]
    public async Task An_answer_that_keeps_coming_arrives_however_long_it_takes()
    {
        var sent = new Sent(HttpStatusCode.OK);
        var call = sent.Http.GetListAsync("_apis/projects", AdoJsonContext.Default.AdoListTeamProjectReference);
        var pieces = Projects.Chunk(10).Select(c => new string(c)).ToList();

        // Each piece arrives just inside the limit, and all of them together take many times as long.
        for (var i = 0; i < pieces.Count; i++)
        {
            await sent.Body.WaitsForMore();
            sent.Time.Advance(_almost);
            sent.Body.Send(pieces[i]);
        }

        sent.Body.End();

        await Assert.That((await call.WaitAsync(_giveUp)).Single().Name).IsEqualTo("Sample");
        await Assert.That(pieces.Count).IsGreaterThan(5);
    }

    [Test]
    public async Task A_write_whose_answer_stops_coming_may_have_arrived()
    {
        var sent = new Sent(HttpStatusCode.OK);
        var call = new ApprovalsClient(sent.Http).UpdateAsync("Sample", ApprovalsClient.UpdateBody(Guid.Empty, ApprovalStatus.Approved, null));
        await sent.Body.WaitsForMore();

        sent.Time.Advance(_patience);

        var failure = await Assert.That(() => call.WaitAsync(_giveUp)).Throws<AdoApiException>();
        await Assert.That(failure!.WriteMayHaveArrived).IsTrue();
        await Assert.That(failure.WriteWasAccepted).IsFalse();
        await Assert.That(sent.Requests).IsEqualTo(1);
    }

    [Test]
    public async Task A_caller_that_stops_waiting_is_cancelled_not_timed_out()
    {
        var sent = new Sent(HttpStatusCode.OK);
        using var stop = new CancellationTokenSource();
        var call = sent.Http.GetListAsync("_apis/projects", AdoJsonContext.Default.AdoListTeamProjectReference, cancellationToken: stop.Token);
        await sent.Body.WaitsForMore();

        await stop.CancelAsync();

        await Assert.That(() => call.WaitAsync(_giveUp)).Throws<OperationCanceledException>();
    }

    private static Task Call(AdoHttp http, string read) => read switch
    {
        "bounded" => http.GetBoundedAsync("_apis/projects", AdoJsonContext.Default.AdoListTeamProjectReference, 1024),
        "log" => http.GetTextTailAsync("_apis/log", new TextTailLimits(MaxLines: 10, MaxKeptBytes: 1024, MaxLineChars: 100, MaxDownloadBytes: 1024)),
        "bytes" => http.GetBytesAsync("_apis/blob", null, 1024),
        "file" => http.GetFileAsync(new Uri("https://dev.azure.com/contoso-test/_apis/attachments/1"), 1024),
        _ => http.GetListAsync("_apis/projects", AdoJsonContext.Default.AdoListTeamProjectReference),
    };

    // One request answered with these headers and a body the test hands over piece by piece.
    private sealed class Sent : HttpMessageHandler
    {
        private readonly HttpStatusCode _status;

        public Sent(HttpStatusCode status)
        {
            _status = status;
            Http = new AdoHttp(
                new HttpClient(this),
                AdoOrganization.Parse("https://dev.azure.com/contoso-test"),
                new PatCredential(TestAdo.Pat),
                new AdoHttpOptions { TimeProvider = Time, AnswerPatience = _patience });
        }

        public AdoHttp Http { get; }

        public FakeTimeProvider Time { get; } = new();

        public Pieces Body { get; } = new();

        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            var content = new StreamContent(Body);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            return Task.FromResult(new HttpResponseMessage(_status) { Content = content, RequestMessage = request });
        }
    }

    private sealed class Pieces : Stream
    {
        private readonly Channel<byte[]> _pieces = Channel.CreateUnbounded<byte[]>();
        private readonly Channel<bool> _waits = Channel.CreateUnbounded<bool>();
        private byte[] _rest = [];

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public void Send(string text) => _pieces.Writer.TryWrite(Encoding.UTF8.GetBytes(text));

        public void End() => _pieces.Writer.Complete();

        // Until the next wait for a piece has begun: the clock is moved only then, so that wait's own limit sees it.
        public Task<bool> WaitsForMore() => _waits.Reader.ReadAsync().AsTask().WaitAsync(_giveUp);

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_rest.Length == 0)
            {
                _waits.Writer.TryWrite(true);
                if (!await _pieces.Reader.WaitToReadAsync(cancellationToken))
                {
                    return 0;
                }

                _pieces.Reader.TryRead(out _rest!);
            }

            var count = Math.Min(buffer.Length, _rest.Length);
            _rest.AsMemory(0, count).CopyTo(buffer);
            _rest = _rest[count..];
            return count;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
