namespace DevOpsDeck.Phone.Writing;

/// <summary>What a permission is, whatever it is for.</summary>
internal abstract class Permission
{
    /// <summary>It was used: the write has gone out, or is about to.</summary>
    internal bool WasUsed { get; private protected set; }

    /// <summary>The write it was for does not go any more, or went.</summary>
    internal bool IsOver { get; private protected set; }

    /// <summary>It is worth nothing from here on.</summary>
    internal void End() => IsOver = true;
}

/// <summary>
/// That the person has just said yes to one write. Whoever asked them makes one at that moment and at no other time, and
/// <see cref="SendStep"/> uses it up. It ends by itself after <see cref="GoodFor"/>, and at once when the app is left or locked.
/// </summary>
/// <typeparam name="TWrite">What the write is, with everything that must not be another.</typeparam>
internal abstract class Permission<TWrite>(TWrite of, TimeProvider time) : Permission
    where TWrite : struct, IEquatable<TWrite>
{
    /// <summary>Long enough to read once more what it is about over a slow connection, and no longer.</summary>
    internal static readonly TimeSpan GoodFor = TimeSpan.FromSeconds(60);

    private readonly long _given = time.GetTimestamp();

    /// <summary>Whether it is for this write and still good. Asked once: it is over after that, whatever was asked.</summary>
    protected bool TryUse(TWrite write)
    {
        var isGood = !IsOver && of.Equals(write) && time.GetElapsedTime(_given) < GoodFor;
        (IsOver, WasUsed) = (true, isGood);
        return isGood;
    }
}
