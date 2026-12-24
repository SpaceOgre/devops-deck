namespace DevOpsDeck.Phone.Team;

/// <summary>
/// One read of a page at a time. Coming back while one runs waits for that one, which may have asked for next to nothing;
/// pulling down reads everything, so it starts when that one is over. Used from the UI thread.
/// </summary>
/// <param name="read">Reads what is due, or everything when it was pulled down.</param>
internal sealed class ReadTurn(Func<bool, Task> read)
{
    private Task _running = Task.CompletedTask;
    private bool _isPulled;
    private Task? _after;

    internal Task Start(bool pulled)
    {
        if (!_running.IsCompleted)
        {
            return !pulled || _isPulled ? _running : _after ??= AfterAsync(_running);
        }

        _isPulled = pulled;
        return _running = read(pulled);
    }

    private async Task AfterAsync(Task running)
    {
        try
        {
            await running;
        }
        finally
        {
            _after = null;
        }

        await Start(pulled: true);
    }
}
