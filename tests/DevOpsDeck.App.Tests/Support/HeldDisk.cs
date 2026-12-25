using System.Buffers;
using DevOpsDeck.App.Shared.Drafts;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>Holds the disk of a connection's wiki texts, as a slow one would: a picture whose bytes do not come before <see cref="Release"/>.</summary>
internal sealed class HeldDisk : MemoryManager<byte>
{
    private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ManualResetEventSlim _released = new();
    private readonly Task _write;

    private HeldDisk(ConnectionWikiDrafts drafts) =>
        _write = Task.Run(() => drafts.SavePicture(new WikiDraftKey(Guid.NewGuid(), Guid.NewGuid(), null, "/held"), "held.png", Memory));

    public static async Task<HeldDisk> OfAsync(ConnectionWikiDrafts drafts)
    {
        var held = new HeldDisk(drafts);
        await Wait.UntilAsync(() => held._reached.Task.IsCompleted);
        return held;
    }

    public Task ReleaseAsync()
    {
        _released.Set();
        return _write;
    }

    public override Span<byte> GetSpan()
    {
        _reached.TrySetResult();
        _released.Wait();
        return new byte[1];
    }

    public override Memory<byte> Memory => CreateMemory(1);

    public override MemoryHandle Pin(int elementIndex = 0) => throw new NotSupportedException();

    public override void Unpin()
    {
    }

    protected override void Dispose(bool disposing) => _released.Set();
}
