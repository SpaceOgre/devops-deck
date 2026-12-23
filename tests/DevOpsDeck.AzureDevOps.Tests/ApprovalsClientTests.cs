using DevOpsDeck.AzureDevOps.Dtos;
using DevOpsDeck.AzureDevOps.Json;
using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

public class ApprovalsClientTests
{
    private static readonly Guid _approval = Guid.Parse("5a3c1e00-0000-4000-8000-00000000a001");

    [Test]
    public async Task ListPending_asks_for_pending_approvals_with_steps_and_permissions()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("approvals.json");

        await new ApprovalsClient(ado.Http).ListPendingAsync("Sample Project", 100);

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/pipelines/approvals?state=pending&$expand=steps%2Cpermissions&top=100&api-version=7.1");
    }

    [Test]
    public async Task ListPending_maps_steps_groups_permissions_and_the_run()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("approvals.json");

        var approvals = await new ApprovalsClient(ado.Http).ListPendingAsync("Sample Project", 100);

        var first = approvals[0];
        await Assert.That(first.Id).IsEqualTo(_approval);
        await Assert.That(first.Status).IsEqualTo(ApprovalStatus.Pending);
        await Assert.That(first.ExecutionOrder).IsEqualTo(ApprovalExecutionOrder.AnyOrder);
        await Assert.That(first.MinRequiredApprovers).IsEqualTo(2);
        await Assert.That(first.Instructions).IsEqualTo("Check the release notes first.");
        await Assert.That(first.BlockedApprovers!.Single().DisplayName).IsEqualTo("Alex Example");
        // An unknown permission name is ignored; the known ones are kept.
        await Assert.That(first.Permissions).IsEqualTo(ApprovalPermissions.View | ApprovalPermissions.Update);
        await Assert.That(first.Pipeline!.Id).IsEqualTo(44);
        await Assert.That(first.Pipeline.Name).IsEqualTo("orders-api Deploy");
        await Assert.That(first.Pipeline.Owner!.Id).IsEqualTo(9131);
        await Assert.That(first.Pipeline.Owner.Name).IsEqualTo("20261214.2");

        var group = first.Steps![0];
        await Assert.That(group.AssignedApprover!.IsContainer).IsTrue();
        await Assert.That(group.Status).IsEqualTo(ApprovalStatus.Pending);
        await Assert.That(group.Permissions).IsEqualTo(ApprovalPermissions.View | ApprovalPermissions.Update);
        var robin = first.Steps[1];
        await Assert.That(robin.AssignedApprover!.IsContainer).IsNull();
        await Assert.That(robin.Status).IsEqualTo(ApprovalStatus.Approved);
        await Assert.That(robin.Comment).IsEqualTo("Looks fine.");
        await Assert.That(robin.Permissions).IsEqualTo(ApprovalPermissions.View);

        // Numbers read too, and a bare approval has no steps nor pipeline.
        var second = approvals[1];
        await Assert.That(second.Status).IsEqualTo(ApprovalStatus.Pending);
        await Assert.That(second.ExecutionOrder).IsEqualTo(ApprovalExecutionOrder.InSequence);
        await Assert.That(second.Permissions).IsEqualTo(ApprovalPermissions.View | ApprovalPermissions.Update);
        await Assert.That(second.Steps).IsNull();
        await Assert.That(second.Pipeline).IsNull();
    }

    [Test]
    public async Task Get_reads_one_approval_with_its_steps()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{ "id": "5a3c1e00-0000-4000-8000-00000000a001", "status": "rejected", "steps": [] }""");

        var approval = await new ApprovalsClient(ado.Http).GetAsync("Sample Project", _approval);

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/pipelines/approvals/5a3c1e00-0000-4000-8000-00000000a001?$expand=steps&api-version=7.1");
        await Assert.That(approval.Status).IsEqualTo(ApprovalStatus.Rejected);
    }

    [Test]
    public async Task GetWithPermissions_reads_one_approval_with_its_steps_and_my_permissions()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson("""{ "id": "5a3c1e00-0000-4000-8000-00000000a001", "status": "pending", "steps": [], "permissions": "view, update" }""");

        var approval = await new ApprovalsClient(ado.Http).GetWithPermissionsAsync("Sample Project", _approval);

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/pipelines/approvals/5a3c1e00-0000-4000-8000-00000000a001?$expand=steps%2Cpermissions&api-version=7.1");
        await Assert.That(approval.Status).IsEqualTo(ApprovalStatus.Pending);
        await Assert.That(approval.Permissions.HasFlag(ApprovalPermissions.Update)).IsTrue();
    }

    [Test]
    public async Task Update_patches_a_list_of_answers()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("approvals.json");

        await new ApprovalsClient(ado.Http).UpdateAsync("Sample Project", ApprovalsClient.UpdateBody(_approval, ApprovalStatus.Approved, "  Checked.  "));

        var request = ado.SingleRequest;
        await Assert.That(request.Method).IsEqualTo(HttpMethod.Patch);
        await Assert.That(request.Uri.AbsoluteUri).IsEqualTo("https://dev.azure.com/contoso-test/Sample%20Project/_apis/pipelines/approvals?api-version=7.1");
        await Assert.That(request.ContentType).IsEqualTo("application/json");
        await Assert.That(request.Body).IsEqualTo(
            """[{"approvalId":"5a3c1e00-0000-4000-8000-00000000a001","status":"approved","comment":"Checked."}]""");
    }

    [Test]
    public async Task An_empty_comment_is_left_out_of_the_body()
    {
        var body = System.Text.Json.JsonSerializer.Serialize(
            ApprovalsClient.UpdateBody(_approval, ApprovalStatus.Rejected, " "),
            AdoJsonContext.Default.IReadOnlyListApprovalUpdateParameters);

        await Assert.That(body).IsEqualTo("""[{"approvalId":"5a3c1e00-0000-4000-8000-00000000a001","status":"rejected"}]""");
    }

    [Test]
    public async Task CheckSuite_uses_the_preview_version_and_reads_the_resource()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("check-suite.json");

        var suite = await new ApprovalsClient(ado.Http).GetCheckSuiteAsync("Sample Project", Guid.Parse("5a3c1e00-0000-4000-8000-00000000c001"));

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/pipelines/checks/runs/5a3c1e00-0000-4000-8000-00000000c001?$expand=resources&api-version=7.1-preview.1");
        var run = suite.CheckRuns!.Single();
        await Assert.That(run.Id).IsEqualTo(_approval);
        await Assert.That(run.Status).IsEqualTo(CheckRunStatus.Running);
        await Assert.That(run.CheckConfigurationRef!.Id).IsEqualTo(15);
        await Assert.That(run.CheckConfigurationRef.Type!.Name).IsEqualTo("Approval");
        await Assert.That(run.CheckConfigurationRef.Resource!.Name).IsEqualTo("Prod");
        await Assert.That(run.CheckConfigurationRef.Resource.Type).IsEqualTo("environment");
    }

    [Test]
    public async Task CheckConfiguration_reads_the_timeout_in_minutes()
    {
        var ado = new TestAdo();
        ado.Handler.RespondFixture("check-configuration.json");

        var configuration = await new ApprovalsClient(ado.Http).GetCheckConfigurationAsync("Sample Project", 15);

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri).IsEqualTo(
            "https://dev.azure.com/contoso-test/Sample%20Project/_apis/pipelines/checks/configurations/15?api-version=7.1-preview.1");
        await Assert.That(configuration.Timeout).IsEqualTo(4320);
    }

    [Test]
    [Arguments("view", ApprovalPermissions.View)]
    [Arguments("View, Update", ApprovalPermissions.View | ApprovalPermissions.Update)]
    [Arguments("3", ApprovalPermissions.View | ApprovalPermissions.Update)]
    [Arguments("resourceAdmin,somethingNew", ApprovalPermissions.ResourceAdmin)]
    [Arguments("", ApprovalPermissions.None)]
    [Arguments(null, ApprovalPermissions.None)]
    public async Task Permissions_read_names_or_numbers(string? text, ApprovalPermissions expected) =>
        await Assert.That(ApprovalPermissionsConverter.Parse(text)).IsEqualTo(expected);
}
