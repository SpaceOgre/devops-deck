namespace DevOpsDeck.AzureDevOps;

/// <summary>
/// How many requests the transports that share it sent to Azure DevOps lately, retries included: a number and nothing about
/// any of them. Counted by the second, so it holds no more than <see cref="Seconds"/> numbers however many are sent. Safe
/// from any thread.
/// </summary>
/// <param name="time">The clock it goes by.</param>
public sealed class AdoRequestCount(TimeProvider time)
{
    /// <summary>How far back <see cref="Lately"/> looks: five minutes.</summary>
    public const int Seconds = 300;

    private readonly Lock _gate = new();
    private readonly long[] _second = new long[Seconds];
    private readonly int[] _count = new int[Seconds];

    /// <summary>The requests sent in the last <see cref="Seconds"/> seconds.</summary>
    public int Lately
    {
        get
        {
            var now = Now();
            lock (_gate)
            {
                var sum = 0;
                for (var i = 0; i < Seconds; i++)
                {
                    if (_second[i] > now - Seconds)
                    {
                        sum += _count[i];
                    }
                }

                return sum;
            }
        }
    }

    internal void Add()
    {
        var now = Now();
        var slot = (int)(now % Seconds);
        lock (_gate)
        {
            if (_second[slot] != now)
            {
                (_second[slot], _count[slot]) = (now, 0);
            }

            _count[slot]++;
        }
    }

    private long Now() => time.GetUtcNow().ToUnixTimeSeconds();
}
