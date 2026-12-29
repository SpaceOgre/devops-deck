namespace DevOpsDeck.App.Shared.AzureCli;

/// <summary>
/// What one stream of the Azure CLI wrote, up to a limit; the rest is read and dropped, so the process never waits for a reader.
/// After <see cref="End"/> it holds nothing, and nothing gets into it any more, also when a read is still on its way.
/// </summary>
internal sealed class AzureCliText(int most)
{
    private readonly Lock _gate = new();
    private readonly byte[] _bytes = new byte[most];
    private int _length;
    private bool _isEnded;

    /// <summary>What was written so far.</summary>
    public ReadOnlySpan<byte> Bytes
    {
        get
        {
            lock (_gate)
            {
                return _bytes.AsSpan(0, _length);
            }
        }
    }

    /// <summary>Whether there was more than the limit.</summary>
    public bool IsCut { get; private set; }

    /// <summary>Reads until the stream or this ends; never faults.</summary>
    public async Task ReadAsync(Stream from)
    {
        var part = new byte[4096];
        try
        {
            while (await from.ReadAsync(part).ConfigureAwait(false) is > 0 and var read && Add(part.AsSpan(0, read)))
            {
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // The process was ended.
        }
        finally
        {
            Array.Clear(part);
        }
    }

    /// <summary>Throws away what was written, and whatever comes.</summary>
    public void End()
    {
        lock (_gate)
        {
            _isEnded = true;
            _length = 0;
            Array.Clear(_bytes);
        }
    }

    // False: nobody wants more.
    private bool Add(ReadOnlySpan<byte> part)
    {
        lock (_gate)
        {
            if (_isEnded)
            {
                return false;
            }

            var fits = Math.Min(part.Length, _bytes.Length - _length);
            part[..fits].CopyTo(_bytes.AsSpan(_length));
            _length += fits;
            IsCut |= fits < part.Length;
            return true;
        }
    }
}
