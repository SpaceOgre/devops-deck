using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// That the person has just said who they are, for one answer to one approval. <see cref="ApprovalAnswers"/> makes one when
/// Android's question succeeds and at no other time, and <see cref="SendStep"/> uses it up. It ends by itself after
/// <see cref="GoodFor"/>, and at once when the app is left or locked.
/// </summary>
internal sealed class AnswerPermission(Guid approval, ApprovalStatus status, TimeProvider time)
{
    /// <summary>Long enough to read the approval once more over a slow connection, and no longer.</summary>
    internal static readonly TimeSpan GoodFor = TimeSpan.FromSeconds(60);

    internal const string GoneWords = "Nothing was sent: the app was left, or it took too long after you said who you are. Try again.";

    private readonly long _given = time.GetTimestamp();
    private bool _isOver;

    /// <summary>It was used: the answer has gone out, or is about to.</summary>
    internal bool WasUsed { get; private set; }

    /// <summary>The answer it was for does not go any more, or went.</summary>
    internal bool IsOver => _isOver;

    /// <summary>It is worth nothing from here on.</summary>
    internal void End() => _isOver = true;

    /// <summary>Whether it is for this answer and still good. Asked once: it is over after that, whatever was asked.</summary>
    internal bool TryUse(Guid id, ApprovalStatus answer)
    {
        var isGood = !_isOver && id == approval && answer == status && time.GetElapsedTime(_given) < GoodFor;
        (_isOver, WasUsed) = (true, isGood);
        return isGood;
    }
}
