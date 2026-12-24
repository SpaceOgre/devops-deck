namespace DevOpsDeck.Phone.Requests;

/// <summary>
/// What <see cref="Writing.SendStep"/> allows <see cref="RequestGuard"/> to let out: one request, by its method, its address and
/// its body, once. Any write that is tried uses it up, also another one, which is refused.
/// </summary>
internal sealed class WritePermit
{
    private Allowed? _allowed;

    /// <summary>Allows this one request, in place of any other. Disposing takes it back when it was not used.</summary>
    internal IDisposable Allow(string method, Uri uri, byte[] body)
    {
        var allowed = new Allowed(this, method, uri.AbsoluteUri, body);
        Interlocked.Exchange(ref _allowed, allowed);
        return allowed;
    }

    /// <summary>Whether exactly this request was allowed. Asked once: nothing is allowed after it.</summary>
    internal bool Take(string method, Uri uri, ReadOnlySpan<byte> body) =>
        Interlocked.Exchange(ref _allowed, null) is { } allowed
        && string.Equals(allowed.Method, method, StringComparison.Ordinal)
        && string.Equals(allowed.Address, uri.AbsoluteUri, StringComparison.Ordinal)
        && body.SequenceEqual(allowed.Body);

    private sealed record Allowed(WritePermit Permit, string Method, string Address, byte[] Body) : IDisposable
    {
        public void Dispose() => Interlocked.CompareExchange(ref Permit._allowed, null, this);
    }
}
