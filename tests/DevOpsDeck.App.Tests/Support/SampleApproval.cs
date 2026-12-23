using DevOpsDeck.App.Features.Pipelines;

namespace DevOpsDeck.App.Tests.Support;

/// <summary>An invented deploy approval for tests of what its pane says.</summary>
internal static class SampleApproval
{
    /// <summary>Waiting for me, read in full, with nothing to warn of and no target known.</summary>
    public static ApprovalSnapshot Pending { get; } = new(
        Guid.Parse("5a3c1e00-0000-4000-8000-00000000a900"), ApproverStatus.Pending, new DateTimeOffset(2026, 12, 14, 7, 0, 0, TimeSpan.Zero), null,
        "orders-api Deploy", "Deploy to Test", "deploy_test", null, "Test", "environment", 17, null, 1, false, null, [], false,
        [new ApproverSnapshot("Alex Example", null, false, ApproverStatus.Pending, null, null)], true, false, null, null)
    { Details = ApprovalReadState.Read };

    /// <summary><see cref="Pending"/>, taking orders-api on Test from one version to a newer one.</summary>
    public static ApprovalSnapshot Between(string running, string coming) => Pending with
    {
        Targets =
        [
            new ApprovalTarget("orders-api", "Test")
            {
                Now = new ApprovalVersion(running, true), Comes = new ApprovalVersion(coming, true), Change = ApprovalChange.Newer, HasContents = true,
            },
        ],
    };
}
