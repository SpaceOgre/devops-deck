using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.Phone.Writing;

/// <summary>
/// That the person has just said who they are, for one answer to one approval. <see cref="ApprovalAnswers"/> makes one when
/// Android's question succeeds and at no other time.
/// </summary>
internal sealed class AnswerPermission(Guid approval, ApprovalStatus status, TimeProvider time) : Permission<(Guid Approval, ApprovalStatus Status)>((approval, status), time)
{
    internal const string GoneWords = "Nothing was sent: the app was left, or it took too long after you said who you are. Try again.";

    internal bool TryUse(Guid id, ApprovalStatus answer) => TryUse((id, answer));
}
