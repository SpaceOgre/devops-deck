namespace DevOpsDeck.Phone.Writing;

/// <summary>A file that was chosen in Android's picker.</summary>
/// <param name="Name">What Android calls it.</param>
/// <param name="Content">The file, or its first bytes and one more than may be; null when it could not be read.</param>
public sealed record ChosenFile(string? Name, ReadOnlyMemory<byte>? Content);

/// <summary>The person called it off.</summary>
internal sealed record ReadCalledOff;

/// <summary>It was not there in time.</summary>
internal sealed record ReadTookTooLong;

/// <summary>What came of reading a chosen file.</summary>
internal union ReadEnded(ChosenFile, ReadCalledOff, ReadTookTooLong);

/// <summary>
/// The reading of a file that was chosen, from the moment the picker said so: a photo that is only in the cloud is fetched first,
/// by another app, which takes as long as it likes.
/// </summary>
#pragma warning disable CA1001 // Neither source holds anything of the system's, and a reader that hangs may still look at them.
internal sealed class ImageRead
#pragma warning restore CA1001
{
    /// <summary>The longest that it may take.</summary>
    internal static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    private readonly CancellationTokenSource _calledOff = new();
    private readonly CancellationTokenSource _ends;
    private readonly Task<ChosenFile> _reading;

    /// <param name="read">Reads it, on another thread; what it is given ends it.</param>
    /// <param name="time">The clock.</param>
    internal ImageRead(Func<CancellationToken, ChosenFile> read, TimeProvider time)
    {
        var limit = new CancellationTokenSource(Limit, time);
        _ends = CancellationTokenSource.CreateLinkedTokenSource(_calledOff.Token, limit.Token);
        _reading = Task.Run(() => read(_ends.Token));
    }

    /// <summary>Ends when the person calls it off, also when the file is there and being made ready.</summary>
    internal CancellationToken CalledOff => _calledOff.Token;

    internal void CallOff() => _calledOff.Cancel();

    /// <summary>Waits for it, and not longer than it may take: a reader that hangs is left alone.</summary>
    internal async Task<ReadEnded> WaitAsync()
    {
        try
        {
            var file = await _reading.WaitAsync(_ends.Token);
            return CalledOff.IsCancellationRequested ? new ReadCalledOff() : file;
        }
        catch (OperationCanceledException)
        {
            return CalledOff.IsCancellationRequested ? new ReadCalledOff() : new ReadTookTooLong();
        }
#pragma warning disable CA1031 // What another app gives can fail in any way it likes.
        catch (Exception)
#pragma warning restore CA1031
        {
            return new ChosenFile(null, null);
        }
    }
}
