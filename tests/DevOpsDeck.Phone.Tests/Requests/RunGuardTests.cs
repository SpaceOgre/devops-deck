using System.Net;
using System.Text;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;
using DevOpsDeck.Phone.Connection;
using DevOpsDeck.Phone.Requests;
using DevOpsDeck.Phone.Tests.Support;

namespace DevOpsDeck.Phone.Tests.Requests;

/// <summary>
/// Which run of a pipeline leaves the phone: only one the team profile of now deploys with, exactly as it does, also when the code above
/// allowed something else.
/// </summary>
public sealed class RunGuardTests
{
    private const string Base = "https://dev.azure.com/fabrikam-sample/";
    private const string Deploy = Base + "Sample%20Project/_apis/pipelines/51/runs?api-version=7.1";
    private const string Redeploy = Base + "Sample%20Project/_apis/pipelines/53/runs?api-version=7.1";
    private const string Tag = "refs/tags/v2.8.0";
    private const string Hotfix = """{"environment":"Hotfix","deployApi":"true","deployWeb":"true","includeDocs":"false"}""";
    private const string Again = """{"environment":"Prod","redeployOf":"9119","deployApi":"true","deployWeb":"false"}""";

    [Test]
    [Arguments(Deploy, Tag, Hotfix)]
    [Arguments(Deploy, "refs/tags/v2.6.0", """{"environment":"Release","deployApi":"false","deployWeb":"true","includeDocs":"true"}""")]
    [Arguments(Deploy, Tag, """{"environment":"Docs","deployApi":"false","deployWeb":"false","includeApiReference":"true"}""")]
    [Arguments(Redeploy, "refs/heads/main", Again)]
    public async Task What_the_profile_deploys_goes_once_and_its_check_too(string address, string refName, string parameters)
    {
        foreach (var isCheck in new[] { true, false })
        {
            await Assert.That(await SentAsync(address, Body(refName, parameters, isCheck))).IsEqualTo(1);
            await Assert.That(await SentAsync(address, Body(refName, parameters, isCheck), times: 2)).IsEqualTo(1);

            // Off, without a profile, and with one that has no deploy targets.
            await Assert.That(await SentAsync(address, Body(refName, parameters, isCheck), profile: null)).IsEqualTo(0);
            await Assert.That(await SentAsync(address, Body(refName, parameters, isCheck), profile: ConnectionProfile.None)).IsEqualTo(0);
            await Assert.That(await SentAsync(address, Body(refName, parameters, isCheck), isAllowed: false)).IsEqualTo(0);
        }
    }

    /// <summary>Each allowed by the permit as it is: the guard refuses it all the same.</summary>
    [Test]
    [Arguments("another pipeline of the profile", Base + "Sample%20Project/_apis/pipelines/50/runs?api-version=7.1", Tag, Hotfix)]
    [Arguments("an app's own pipeline", Base + "Sample%20Project/_apis/pipelines/54/runs?api-version=7.1", Tag, Hotfix)]
    [Arguments("a pipeline nobody named", Base + "Sample%20Project/_apis/pipelines/7/runs?api-version=7.1", Tag, Hotfix)]
    [Arguments("the redeploy pipeline with a deploy", Redeploy, Tag, Hotfix)]
    [Arguments("the deploy pipeline with a redeploy", Deploy, "refs/heads/main", Again)]
    [Arguments("another project", Base + "Another%20Project/_apis/pipelines/51/runs?api-version=7.1", Tag, Hotfix)]
    [Arguments("another organisation", "https://dev.azure.com/another/Sample%20Project/_apis/pipelines/51/runs?api-version=7.1", Tag, Hotfix)]
    [Arguments("another version of the interface", Base + "Sample%20Project/_apis/pipelines/51/runs?api-version=7.2-preview.1", Tag, Hotfix)]
    [Arguments("a query with more in it", Deploy + "&pipelineVersion=3", Tag, Hotfix)]
    [Arguments("the old way to queue", Base + "Sample%20Project/_apis/build/builds?api-version=7.1", Tag, Hotfix)]
    [Arguments("a branch", Deploy, "refs/heads/main", Hotfix)]
    [Arguments("a pull request's code", Deploy, "refs/pull/4821/merge", Hotfix)]
    [Arguments("a tag that is no version", Deploy, "refs/tags/latest", Hotfix)]
    [Arguments("a tag that is more than a version", Deploy, "refs/tags/v2.8.0/../../heads/main", Hotfix)]
    [Arguments("no ref", Deploy, "", Hotfix)]
    [Arguments("the mode that deploys a branch", Deploy, Tag, """{"environment":"Trial","deployApi":"true","deployWeb":"true","includeDocs":"false"}""")]
    [Arguments("an environment that is none", Deploy, Tag, """{"environment":"Prod","deployApi":"true","deployWeb":"true","includeDocs":"false"}""")]
    [Arguments("the environment in other letters", Deploy, Tag, """{"environment":"hotfix","deployApi":"true","deployWeb":"true","includeDocs":"false"}""")]
    [Arguments("a parameter too many", Deploy, Tag, """{"environment":"Hotfix","deployApi":"true","deployWeb":"true","includeDocs":"false","skipTests":"true"}""")]
    [Arguments("a parameter too few", Deploy, Tag, """{"environment":"Hotfix","deployApi":"true","deployWeb":"true"}""")]
    [Arguments("a part that is neither", Deploy, Tag, """{"environment":"Hotfix","deployApi":"yes","deployWeb":"true","includeDocs":"false"}""")]
    [Arguments("a part that the mode sets", Deploy, Tag, """{"environment":"Docs","deployApi":"true","deployWeb":"false","includeApiReference":"true"}""")]
    [Arguments("no parameters", Deploy, Tag, "{}")]
    [Arguments("a redeploy to where there is none", Redeploy, "refs/heads/main", """{"environment":"Stage","redeployOf":"9119","deployApi":"true","deployWeb":"false"}""")]
    [Arguments("a redeploy of no run", Redeploy, "refs/heads/main", """{"environment":"Prod","redeployOf":"","deployApi":"true","deployWeb":"false"}""")]
    [Arguments("a redeploy of no number", Redeploy, "refs/heads/main", """{"environment":"Prod","redeployOf":"9119; rm","deployApi":"true","deployWeb":"false"}""")]
    [Arguments("a redeploy of run 0", Redeploy, "refs/heads/main", """{"environment":"Prod","redeployOf":"0","deployApi":"true","deployWeb":"false"}""")]
    [Arguments("a redeploy from another branch", Redeploy, "refs/heads/feature/x", Again)]
    [Arguments("a redeploy from a tag", Redeploy, Tag, Again)]
    public async Task What_the_profile_does_not_deploy_is_refused_even_when_it_was_allowed(string why, string address, string refName, string parameters)
    {
        await Assert.That(await SentAsync(address, Body(refName, parameters, isCheck: false))).IsEqualTo(0).Because(why);
        await Assert.That(await SentAsync(address, Body(refName, parameters, isCheck: true))).IsEqualTo(0).Because(why);
    }

    /// <summary>Another form of the body than the client writes.</summary>
    [Test]
    [Arguments("")]
    [Arguments("{}")]
    [Arguments("[]")]
    [Arguments("null")]
    [Arguments("""{"previewRun":true}""")]
    [Arguments("""{"previewRun":false,"resources":{"repositories":{"self":{"refName":"refs/tags/v2.8.0"}}},"templateParameters":HOTFIX}""")]
    [Arguments("""{"previewRun":"true","resources":{"repositories":{"self":{"refName":"refs/tags/v2.8.0"}}},"templateParameters":HOTFIX}""")]
    [Arguments("""{"previewRun":true,"previewRun":false,"resources":{"repositories":{"self":{"refName":"refs/tags/v2.8.0"}}},"templateParameters":HOTFIX}""")]
    [Arguments("""{"previewRun":true,"PreviewRun":false,"resources":{"repositories":{"self":{"refName":"refs/tags/v2.8.0"}}},"templateParameters":HOTFIX}""")]
    [Arguments("""{"yamlOverride":"steps: []","resources":{"repositories":{"self":{"refName":"refs/tags/v2.8.0"}}},"templateParameters":HOTFIX}""")]
    [Arguments("""{"stagesToSkip":["deploy_test"],"resources":{"repositories":{"self":{"refName":"refs/tags/v2.8.0"}}},"templateParameters":HOTFIX}""")]
    [Arguments("""{"variables":{"x":{"value":"y"}},"resources":{"repositories":{"self":{"refName":"refs/tags/v2.8.0"}}},"templateParameters":HOTFIX}""")]
    [Arguments("""{"resources":{"repositories":{"self":{"refName":"refs/tags/v2.8.0","version":"abc"}}},"templateParameters":HOTFIX}""")]
    [Arguments("""{"resources":{"repositories":{"self":{"refName":"refs/tags/v2.8.0"},"other":{"refName":"refs/heads/main"}}},"templateParameters":HOTFIX}""")]
    [Arguments("""{"resources":{"pipelines":{"x":{"version":"1"}},"repositories":{"self":{"refName":"refs/tags/v2.8.0"}}},"templateParameters":HOTFIX}""")]
    [Arguments("""{"resources":{"repositories":{"self":{"refName":"refs/tags/v2.8.0"}}},"templateParameters":{"environment":"Hotfix","Environment":"Release","deployApi":"true","deployWeb":"true","includeDocs":"false"}}""")]
    [Arguments("""{"resources":{"repositories":{"self":{"refName":"refs/tags/v2.8.0"}}},"templateParameters":{"environment":"Hotfix","deployApi":true,"deployWeb":"true","includeDocs":"false"}}""")]
    [Arguments("""{"resources":{"repositories":{"self":{"refName":"refs/tags/v2.8.0"}}},"templateParameters":HOTFIX} {}""")]
    public async Task Another_form_is_refused_even_when_it_was_allowed(string body) =>
        await Assert.That(await SentAsync(Deploy, body.Replace("HOTFIX", Hotfix, StringComparison.Ordinal))).IsEqualTo(0);

    /// <summary>A check that was allowed does not let the run go, and the other way round; nor another version, or another method.</summary>
    [Test]
    public async Task Another_run_than_the_allowed_one_is_refused()
    {
        var run = Body(Tag, Hotfix, isCheck: false);
        await Assert.That(await SentAsync(Deploy, run, allowed: Body(Tag, Hotfix, isCheck: true))).IsEqualTo(0);
        await Assert.That(await SentAsync(Deploy, Body(Tag, Hotfix, isCheck: true), allowed: run)).IsEqualTo(0);
        await Assert.That(await SentAsync(Deploy, Body("refs/tags/v2.7.1", Hotfix, isCheck: false), allowed: run)).IsEqualTo(0);
        await Assert.That(await SentAsync(Deploy, run, method: "PUT")).IsEqualTo(0);
        await Assert.That(await SentAsync(Deploy, run, method: "PATCH")).IsEqualTo(0);
    }

    private const string Stage = Base + "Sample%20Project/_apis/build/builds/9109/stages/deploy_prod?api-version=7.1";
    private const string Retry = """{"state":"retry","forceRetryAllJobs":true,"retryDependencies":false}""";

    /// <summary>A stage of the profile that may be rolled back runs again once, while there is a profile that says so.</summary>
    [Test]
    public async Task A_stage_of_the_profile_runs_again_once()
    {
        await Assert.That(await SentAsync(Stage, Retry, method: "PATCH")).IsEqualTo(1);
        await Assert.That(await SentAsync(Stage, Retry, method: "PATCH", times: 2)).IsEqualTo(1);
        await Assert.That(await SentAsync(Stage, Retry, profile: null, method: "PATCH")).IsEqualTo(0);
        await Assert.That(await SentAsync(Stage, Retry, profile: ConnectionProfile.None, method: "PATCH")).IsEqualTo(0);
        await Assert.That(await SentAsync(Stage, Retry, method: "PATCH", isAllowed: false)).IsEqualTo(0);

        // The jobs of a pipeline without stages have an address of their own, and only for a target that has them.
        var jobs = Stage.Replace("deploy_prod", "__default", StringComparison.Ordinal);
        var profile = Profile();
        await Assert.That(await SentAsync(jobs, Retry, method: "PATCH")).IsEqualTo(0);
        var deployments = profile.Deployments!;
        await Assert.That(await SentAsync(jobs, Retry, profile with { Deployments = deployments with { Targets = [profile.Targets[1] with { Stage = "__default" }] } }, method: "PATCH")).IsEqualTo(1);
        await Assert.That(await SentAsync(Stage, Retry, profile with { Deployments = deployments with { Targets = [.. profile.Targets.Select(t => t with { Rollback = false })] } }, method: "PATCH")).IsEqualTo(0);

        // Two targets share the stage and neither says whether it may: that is not a yes.
        var one = profile.Targets.First(t => t.Stage == "deploy_prod") with { Rollback = null };
        await Assert.That(await SentAsync(Stage, Retry, profile with { Deployments = deployments with { Targets = [one, one with { App = "orders-api docs" }] } }, method: "PATCH")).IsEqualTo(0);
        await Assert.That(await SentAsync(Stage, Retry, profile with { Deployments = deployments with { Targets = [one] } }, method: "PATCH")).IsEqualTo(1);
    }

    /// <summary>Each allowed by the permit as it is.</summary>
    [Test]
    [Arguments("a stage that is no target's", "Sample%20Project/_apis/build/builds/9109/stages/build?api-version=7.1")]
    [Arguments("the stage in other letters", "Sample%20Project/_apis/build/builds/9109/stages/DEPLOY_PROD?api-version=7.1")]
    [Arguments("another stage that Azure DevOps names itself", "Sample%20Project/_apis/build/builds/9109/stages/__other?api-version=7.1")]
    [Arguments("a stage with a way out", "Sample%20Project/_apis/build/builds/9109/stages/deploy_prod%2F..%2Fbuild?api-version=7.1")]
    [Arguments("no stage", "Sample%20Project/_apis/build/builds/9109/stages/?api-version=7.1")]
    [Arguments("the run itself", "Sample%20Project/_apis/build/builds/9109?api-version=7.1")]
    [Arguments("no run", "Sample%20Project/_apis/build/builds/latest/stages/deploy_prod?api-version=7.1")]
    [Arguments("more in the address", "Sample%20Project/_apis/build/builds/9109/stages/deploy_prod/jobs?api-version=7.1")]
    [Arguments("another project", "Another%20Project/_apis/build/builds/9109/stages/deploy_prod?api-version=7.1")]
    [Arguments("another version of the interface", "Sample%20Project/_apis/build/builds/9109/stages/deploy_prod?api-version=7.2-preview.1")]
    [Arguments("a query with more in it", "Sample%20Project/_apis/build/builds/9109/stages/deploy_prod?api-version=7.1&force=true")]
    public async Task Another_address_for_a_stage_is_refused_even_when_it_was_allowed(string why, string address) =>
        await Assert.That(await SentAsync(Base + address, Retry, method: "PATCH")).IsEqualTo(0).Because(why);

    [Test]
    [Arguments("")]
    [Arguments("{}")]
    [Arguments("""{"state":"retry"}""")]
    [Arguments("""{"state":"cancel","forceRetryAllJobs":true,"retryDependencies":false}""")]
    [Arguments("""{"state":"Retry","forceRetryAllJobs":true,"retryDependencies":false}""")]
    [Arguments("""{"state":1,"forceRetryAllJobs":true,"retryDependencies":false}""")]
    [Arguments("""{"state":"retry","forceRetryAllJobs":false,"retryDependencies":false}""")]
    [Arguments("""{"state":"retry","forceRetryAllJobs":true,"retryDependencies":true}""")]
    [Arguments("""{"state":"retry","forceRetryAllJobs":true}""")]
    [Arguments("""{"state":"retry","forceRetryAllJobs":true,"retryDependencies":false,"skipChecks":true}""")]
    [Arguments("""{"state":"retry","state":"cancel","forceRetryAllJobs":true,"retryDependencies":false}""")]
    [Arguments("""{"state":"retry","forceRetryAllJobs":true,"retryDependencies":false} {}""")]
    public async Task Another_body_for_a_stage_is_refused_even_when_it_was_allowed(string body) =>
        await Assert.That(await SentAsync(Stage, body, method: "PATCH")).IsEqualTo(0);

    /// <summary>A stage is a plain name also when the profile says otherwise.</summary>
    [Test]
    public async Task A_stage_that_is_no_name_is_refused_though_the_profile_has_it()
    {
        var profile = Profile();
        var odd = profile with { Deployments = profile.Deployments! with { Targets = [profile.Targets[1] with { Stage = "a/../b" }] } };
        await Assert.That(await SentAsync(Stage.Replace("deploy_prod", "a%2F..%2Fb", StringComparison.Ordinal), Retry, odd, method: "PATCH")).IsEqualTo(0);
    }

    /// <summary>The run and the stage are the permitted ones: every other is refused, also one the profile has.</summary>
    [Test]
    public async Task Another_stage_or_run_than_the_allowed_one_is_refused()
    {
        foreach (var other in new[] { Stage.Replace("9109", "9080", StringComparison.Ordinal), Stage.Replace("deploy_prod", "deploy_demo", StringComparison.Ordinal) })
        {
            await Assert.That(await SentAsync(other, Retry, method: "PATCH")).IsEqualTo(1);
            await Assert.That(await SentAsync(other, Retry, method: "PATCH", allowedAt: Stage)).IsEqualTo(0);
        }

        await Assert.That(await SentAsync(Stage, Retry, method: "POST")).IsEqualTo(0);
        await Assert.That(await SentAsync(Stage, Retry, method: "PUT")).IsEqualTo(0);
    }

    private static string Body(string refName, string parameters, bool isCheck) =>
        "{" + (isCheck ? "\"previewRun\":true," : string.Empty) + "\"resources\":{\"repositories\":{\"self\":{\"refName\":\"" + refName + "\"}}},\"templateParameters\":" + parameters + "}";

    private static Task<int> SentAsync(string address, string body, string? allowed = null, string method = "POST", int times = 1, bool isAllowed = true, string? allowedAt = null) =>
        SentAsync(address, body, Profile(), allowed, method, times, isAllowed, allowedAt);

    // How many of them went, of one that the permit allows.
    private static async Task<int> SentAsync(string address, string body, ConnectionProfile? profile, string? allowed = null, string method = "POST", int times = 1, bool isAllowed = true, string? allowedAt = null)
    {
        var permit = new WritePermit();
        using var network = new StubNetwork(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var client = PhoneSession.ClientFor(Organisation(), "Sample Project", network, permit, () => profile);
        using var permitted = isAllowed ? permit.Allow(method, new Uri(allowedAt ?? address), Encoding.UTF8.GetBytes(allowed ?? body)) : null;
        for (var i = 0; i < times; i++)
        {
            using var request = new HttpRequestMessage(new HttpMethod(method), address) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            try
            {
                using var sent = await client.SendAsync(request);
            }
            catch (RequestRefusedException)
            {
            }
        }

        return network.Sent;
    }

    private static ConnectionProfile Profile() =>
        ProfileReader.TryReadFile(Path.Combine(InventedPhone.Fixtures("default"), "team.profile.json"), out var profile, out var error)
            ? profile.ConnectionProfile : throw new InvalidOperationException(error);

    private static AdoOrganization Organisation() =>
        AdoOrganization.TryParse(Base, out var organisation, out var error) ? organisation : throw new InvalidOperationException(error);
}
