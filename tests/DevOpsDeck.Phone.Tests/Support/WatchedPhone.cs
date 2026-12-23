using System.Net;
using Microsoft.Extensions.Time.Testing;

namespace DevOpsDeck.Phone.Tests.Support;

/// <summary>The invented phone with a clock the test moves and a note of every path it asks for.</summary>
internal sealed class WatchedPhone
{
    private readonly List<string> _asked = [];

    /// <summary>9:00 on the invented organisation's day.</summary>
    public FakeTimeProvider Time { get; } = new(new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero));

    /// <summary>What was asked for since the last time this was cleared.</summary>
    public IReadOnlyList<string> Asked
    {
        get
        {
            lock (_asked)
            {
                return [.. _asked];
            }
        }
    }

    public static HttpResponseMessage Wait()
    {
        var answer = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        answer.Headers.RetryAfter = new(TimeSpan.FromMinutes(10));
        return answer;
    }

    /// <summary>Everything in the files of <paramref name="folder"/>, as text.</summary>
    public static string TextIn(string folder)
    {
        var all = new System.Text.StringBuilder();
        foreach (var file in Directory.Exists(folder) ? Directory.GetFiles(folder, "*", SearchOption.AllDirectories) : [])
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            all.Append(reader.ReadToEnd());
        }

        return all.ToString();
    }

    public void Clear()
    {
        lock (_asked)
        {
            _asked.Clear();
        }
    }

    /// <param name="answer">What a path is answered with, or null for the invented answer.</param>
    /// <param name="around">Around the invented network, or null.</param>
    public InventedPhone Open(Func<string, HttpResponseMessage?>? answer = null, Func<HttpMessageHandler, HttpMessageHandler>? around = null) => new(time: Time, network: inner => new FailingNetwork(around?.Invoke(inner) ?? inner)
    {
        Answer = r =>
        {
            Note(r);
            return answer?.Invoke(r.RequestUri!.AbsolutePath);
        },
    });

    /// <summary>One that answers nothing before <paramref name="until"/>.</summary>
    public InventedPhone OpenWaiting(Task until) => new(time: Time, network: inner => new WaitingNetwork(inner, r =>
    {
        Note(r);
        return until;
    }));

    private void Note(HttpRequestMessage request)
    {
        lock (_asked)
        {
            _asked.Add($"{request.Method} {Uri.UnescapeDataString(request.RequestUri!.AbsolutePath)}");
        }
    }
}
