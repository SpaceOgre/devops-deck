using DevOpsDeck.App.Shared.Design;
using DevOpsDeck.App.Shared.People;

namespace DevOpsDeck.App.Features.Pipelines;

/// <summary>One approver and their answer, as a line with a dot: <c>Robin Sample · pending</c>.</summary>
/// <param name="Status">The dot: approved, waiting, neutral.</param>
/// <param name="Text">Who and their answer, when and their comment.</param>
/// <param name="Person">
/// Whose avatar: the member who answered for a group, else the approver (a group shows the group icon).
/// </param>
public sealed record ApproverRow(StatusKind Status, string Text, PersonKey? Person = null);
