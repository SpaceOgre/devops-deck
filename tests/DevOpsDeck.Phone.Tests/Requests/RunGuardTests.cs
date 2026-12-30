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

    private const string Refs = Base + "Sample%20Project/_apis/git/repositories/orders-api/refs?api-version=7.1";
    private const string None = "0000000000000000000000000000000000000000";
    private const string Commit = "8a0b1c2d3e4f5061728394a5b6c7d8e9f0a1b2c3";
    private const string NewTag = "{\"name\":\"refs/tags/v2.8.1\",\"oldObjectId\":\"" + None + "\",\"newObjectId\":\"" + Commit + "\"}";

    /// <summary>One new tag of a version, in the profile's repository, goes once.</summary>
    [Test]
    public async Task A_new_version_is_tagged_once()
    {
        await Assert.That(await SentAsync(Refs, $"[{NewTag}]")).IsEqualTo(1);
        await Assert.That(await SentAsync(Refs, $"[{NewTag}]", times: 2)).IsEqualTo(1);
        await Assert.That(await SentAsync(Refs, $"[{NewTag}]", isAllowed: false)).IsEqualTo(0);
        await Assert.That(await SentAsync(Refs, $"[{NewTag}]", profile: null)).IsEqualTo(0);
        await Assert.That(await SentAsync(Refs, $"[{NewTag}]", ConnectionProfile.None)).IsEqualTo(0);
        await Assert.That(await SentAsync(Refs, $"[{NewTag}]", Profile() with { Versioning = null })).IsEqualTo(0);
        foreach (var method in new[] { "PUT", "PATCH", "DELETE" })
        {
            await Assert.That(await SentAsync(Refs, $"[{NewTag}]", method: method)).IsEqualTo(0);
        }

        // Another commit or version than the permitted one, though either could be permitted.
        foreach (var other in new[] { NewTag.Replace(Commit, new string('b', 40), StringComparison.Ordinal), NewTag.Replace("v2.8.1", "v2.9.0", StringComparison.Ordinal) })
        {
            await Assert.That(await SentAsync(Refs, $"[{other}]")).IsEqualTo(1);
            await Assert.That(await SentAsync(Refs, $"[{other}]", allowed: $"[{NewTag}]")).IsEqualTo(0);
        }
    }

    [Test]
    [Arguments("another repository", "Sample%20Project/_apis/git/repositories/docs-site/refs?api-version=7.1")]
    [Arguments("the repository in other letters", "Sample%20Project/_apis/git/repositories/Orders-API/refs?api-version=7.1")]
    [Arguments("the repository by its id", "Sample%20Project/_apis/git/repositories/5a3c1e00-0000-4000-8000-000000000501/refs?api-version=7.1")]
    [Arguments("a way out of the repository", "Sample%20Project/_apis/git/repositories/orders-api%2F..%2Fdocs-site/refs?api-version=7.1")]
    [Arguments("another project", "Another%20Project/_apis/git/repositories/orders-api/refs?api-version=7.1")]
    [Arguments("the refs without a project", "_apis/git/repositories/orders-api/refs?api-version=7.1")]
    [Arguments("a tag with a text", "Sample%20Project/_apis/git/repositories/orders-api/annotatedtags?api-version=7.1")]
    [Arguments("pushes", "Sample%20Project/_apis/git/repositories/orders-api/pushes?api-version=7.1")]
    [Arguments("one ref", "Sample%20Project/_apis/git/repositories/orders-api/refs/tags?api-version=7.1")]
    [Arguments("a query with more in it", "Sample%20Project/_apis/git/repositories/orders-api/refs?api-version=7.1&projectId=x")]
    [Arguments("a filter", "Sample%20Project/_apis/git/repositories/orders-api/refs?filter=heads/main&api-version=7.1")]
    public async Task Another_address_for_a_tag_is_refused_even_when_it_was_allowed(string why, string address) =>
        await Assert.That(await SentAsync(Base + address, $"[{NewTag}]")).IsEqualTo(0).Because(why);

    /// <summary>The address moves, deletes and creates every kind of ref: only the body says which.</summary>
    [Test]
    [Arguments("a branch", "refs/tags/v2.8.1", "refs/heads/v2.8.1")]
    [Arguments("a name without its kind", "refs/tags/v2.8.1", "v2.8.1")]
    [Arguments("the kind in other letters", "refs/tags/v2.8.1", "refs/Tags/v2.8.1")]
    [Arguments("a tag that is no version", "v2.8.1", "latest")]
    [Arguments("a version of another form", "v2.8.1", "2.8.1")]
    [Arguments("a version with more behind it", "v2.8.1", "v2.8.1-rc.1")]
    [Arguments("a version written in another way", "v2.8.1", "v2.08.1")]
    [Arguments("the version in other letters", "v2.8.1", "V2.8.1")]
    [Arguments("a way out", "v2.8.1", "v2.8.1/../../heads/main")]
    [Arguments("no name", "refs/tags/v2.8.1", "")]
    [Arguments("a move", "\"oldObjectId\":\"0000000000000000000000000000000000000000\"", "\"oldObjectId\":\"5d1e7a20b3c4d5e6f708192a3b4c5d6e7f8091a2\"")]
    [Arguments("no old id", "\"oldObjectId\":\"0000000000000000000000000000000000000000\",", "")]
    [Arguments("an old id that is empty", "\"oldObjectId\":\"0000000000000000000000000000000000000000\"", "\"oldObjectId\":\"\"")]
    [Arguments("a short old id", "\"oldObjectId\":\"0000000000000000000000000000000000000000\"", "\"oldObjectId\":\"0\"")]
    [Arguments("a delete", "8a0b1c2d3e4f5061728394a5b6c7d8e9f0a1b2c3", "0000000000000000000000000000000000000000")]
    [Arguments("a short commit", "8a0b1c2d3e4f5061728394a5b6c7d8e9f0a1b2c3", "8a0b1c2d")]
    [Arguments("a commit that is a name", "8a0b1c2d3e4f5061728394a5b6c7d8e9f0a1b2c3", "refs/heads/main")]
    [Arguments("a commit that is a number", "\"8a0b1c2d3e4f5061728394a5b6c7d8e9f0a1b2c3\"", "1")]
    [Arguments("more in it", "{\"name\"", "{\"isLocked\":true,\"name\"")]
    [Arguments("a name twice", "{\"name\"", "{\"name\":\"refs/heads/main\",\"name\"")]
    [Arguments("a repository of its own", "{\"name\"", "{\"repositoryId\":\"5a3c1e00-0000-4000-8000-000000000504\",\"name\"")]
    public async Task Another_change_of_a_ref_is_refused_even_when_it_was_allowed(string why, string part, string instead)
    {
        await Assert.That(NewTag).Contains(part);
        await Assert.That(await SentAsync(Refs, $"[{NewTag.Replace(part, instead, StringComparison.Ordinal)}]")).IsEqualTo(0).Because(why);
    }

    [Test]
    [Arguments("")]
    [Arguments("[]")]
    [Arguments("{}")]
    [Arguments("null")]
    [Arguments("NEW")]
    [Arguments("[NEW,NEW]")]
    [Arguments("[NEW,{\"name\":\"refs/heads/main\",\"oldObjectId\":\"8a0b1c2d3e4f5061728394a5b6c7d8e9f0a1b2c3\",\"newObjectId\":\"0000000000000000000000000000000000000000\"}]")]
    [Arguments("[[NEW]]")]
    [Arguments("[null]")]
    [Arguments("[NEW] []")]
    [Arguments("{\"value\":[NEW]}")]
    public async Task More_or_less_than_one_tag_is_refused_even_when_it_was_allowed(string body) =>
        await Assert.That(await SentAsync(Refs, body.Replace("NEW", NewTag, StringComparison.Ordinal))).IsEqualTo(0);

    private const string Trial = """{"environment":"Trial","deployApi":"true","deployWeb":"false","includeDocs":"false"}""";
    private const string OnCommit = "4c1d9e2a0b1c2d3e4f5061728394a5b6c7d8e9f0";

    /// <summary>A branch that a mode of the profile allows, with that mode's parameters and at a named commit, goes once.</summary>
    [Test]
    [Arguments("refs/heads/main")]
    [Arguments("refs/heads/release/2.8")]
    [Arguments("refs/heads/feature/export-retry")]
    public async Task A_branch_of_the_profile_goes_once_at_its_commit(string refName)
    {
        foreach (var isCheck in new[] { true, false })
        {
            var body = BranchBody(refName, OnCommit, Trial, isCheck);
            await Assert.That(await SentAsync(Deploy, body)).IsEqualTo(1);
            await Assert.That(await SentAsync(Deploy, body, times: 2)).IsEqualTo(1);
            await Assert.That(await SentAsync(Deploy, body, isAllowed: false)).IsEqualTo(0);
            await Assert.That(await SentAsync(Deploy, body, profile: null)).IsEqualTo(0);
            await Assert.That(await SentAsync(Deploy, body, ConnectionProfile.None)).IsEqualTo(0);

            // Another commit or branch than the permitted one, though either could be permitted; and a check is no run.
            await Assert.That(await SentAsync(Deploy, body, allowed: BranchBody(refName, Commit, Trial, isCheck))).IsEqualTo(0);
            await Assert.That(await SentAsync(Deploy, body, allowed: BranchBody("refs/heads/release/2.7", OnCommit, Trial, isCheck))).IsEqualTo(0);
            await Assert.That(await SentAsync(Deploy, body, allowed: BranchBody(refName, OnCommit, Trial, !isCheck))).IsEqualTo(0);
        }
    }

    /// <summary>Each allowed by the permit as it is, as a run and as its check.</summary>
    [Test]
    [Arguments("a branch without a commit", Deploy, "refs/heads/main", null, Trial)]
    [Arguments("a branch no mode allows", Deploy, "refs/heads/hotfix/1", OnCommit, Trial)]
    [Arguments("the branch in other letters", Deploy, "refs/heads/Main", OnCommit, Trial)]
    [Arguments("the kind in other letters", Deploy, "refs/Heads/main", OnCommit, Trial)]
    [Arguments("a branch without its kind", Deploy, "main", OnCommit, Trial)]
    [Arguments("a branch that only starts as an allowed one", Deploy, "refs/heads/main2", OnCommit, Trial)]
    [Arguments("no name", Deploy, "refs/heads/", OnCommit, Trial)]
    [Arguments("the start of a pattern alone", Deploy, "refs/heads/feature/", OnCommit, Trial)]
    [Arguments("a way out", Deploy, "refs/heads/feature/../main", OnCommit, Trial)]
    [Arguments("the pattern itself", Deploy, "refs/heads/feature/*", OnCommit, Trial)]
    [Arguments("a space", Deploy, "refs/heads/feature/a b", OnCommit, Trial)]
    [Arguments("a space after it", Deploy, "refs/heads/main ", OnCommit, Trial)]
    [Arguments("a control character", Deploy, "refs/heads/feature/a\\u0007b", OnCommit, Trial)]
    [Arguments("a line break", Deploy, "refs/heads/feature/a\\nb", OnCommit, Trial)]
    [Arguments("a character that turns the writing", Deploy, "refs/heads/feature/a\\u202Eb", OnCommit, Trial)]
    [Arguments("a character without a width", Deploy, "refs/heads/feature/a\\u200Bb", OnCommit, Trial)]
    [Arguments("a blank letter", Deploy, "refs/heads/feature/a\\u3164b", OnCommit, Trial)]
    [Arguments("a pull request's code", Deploy, "refs/pull/4821/merge", OnCommit, Trial)]
    [Arguments("a tag at a commit", Deploy, Tag, OnCommit, Hotfix)]
    [Arguments("a tag at a commit in the mode of a branch", Deploy, Tag, OnCommit, Trial)]
    [Arguments("a tag in the mode of a branch", Deploy, Tag, null, Trial)]
    [Arguments("a branch in the mode of a version", Deploy, "refs/heads/main", OnCommit, Hotfix)]
    [Arguments("a parameter too many", Deploy, "refs/heads/main", OnCommit, """{"environment":"Trial","deployApi":"true","deployWeb":"true","includeDocs":"false","skipTests":"true"}""")]
    [Arguments("a parameter too few", Deploy, "refs/heads/main", OnCommit, """{"environment":"Trial","deployApi":"true","deployWeb":"true"}""")]
    [Arguments("a part that is neither", Deploy, "refs/heads/main", OnCommit, """{"environment":"Trial","deployApi":"yes","deployWeb":"true","includeDocs":"false"}""")]
    [Arguments("no parameters", Deploy, "refs/heads/main", OnCommit, "{}")]
    [Arguments("a short commit", Deploy, "refs/heads/main", "4c1d9e2", Trial)]
    [Arguments("a commit with a digit too many", Deploy, "refs/heads/main", OnCommit + "0", Trial)]
    [Arguments("a commit in large letters", Deploy, "refs/heads/main", "4C1D9E2A0B1C2D3E4F5061728394A5B6C7D8E9F0", Trial)]
    [Arguments("a commit in mixed letters", Deploy, "refs/heads/main", "4C1d9e2a0b1c2d3e4f5061728394a5b6c7d8e9f0", Trial)]
    [Arguments("a commit of other characters", Deploy, "refs/heads/main", "gc1d9e2a0b1c2d3e4f5061728394a5b6c7d8e9f0", Trial)]
    [Arguments("the commit of nothing", Deploy, "refs/heads/main", None, Trial)]
    [Arguments("an empty commit", Deploy, "refs/heads/main", "", Trial)]
    [Arguments("a commit that is a name", Deploy, "refs/heads/main", "refs/heads/main", Trial)]
    [Arguments("the redeploy pipeline", Redeploy, "refs/heads/main", OnCommit, Trial)]
    [Arguments("a redeploy at a commit", Redeploy, "refs/heads/main", OnCommit, Again)]
    [Arguments("another pipeline of the profile", Base + "Sample%20Project/_apis/pipelines/50/runs?api-version=7.1", "refs/heads/main", OnCommit, Trial)]
    [Arguments("an app's own pipeline", Base + "Sample%20Project/_apis/pipelines/54/runs?api-version=7.1", "refs/heads/main", OnCommit, Trial)]
    [Arguments("an app's own pipeline without parameters", Base + "Sample%20Project/_apis/pipelines/54/runs?api-version=7.1", "refs/heads/main", OnCommit, "{}")]
    [Arguments("another project", Base + "Another%20Project/_apis/pipelines/51/runs?api-version=7.1", "refs/heads/main", OnCommit, Trial)]
    [Arguments("another organisation", "https://dev.azure.com/another/Sample%20Project/_apis/pipelines/51/runs?api-version=7.1", "refs/heads/main", OnCommit, Trial)]
    [Arguments("a query with more in it", Deploy + "&pipelineVersion=3", "refs/heads/main", OnCommit, Trial)]
    public async Task Another_branch_run_is_refused_even_when_it_was_allowed(string why, string address, string refName, string? commit, string parameters)
    {
        foreach (var isCheck in new[] { true, false })
        {
            var body = commit is null ? Body(refName, parameters, isCheck) : BranchBody(refName, commit, parameters, isCheck);
            await Assert.That(await SentAsync(address, body)).IsEqualTo(0).Because(why);
        }
    }

    /// <summary>Another form of a branch's body: a further field, a second repository, a value of another kind.</summary>
    [Test]
    [Arguments("""{"resources":{"repositories":{"self":{"refName":"refs/heads/main","version":"COMMIT","token":"x"}}},"templateParameters":TRIAL}""")]
    [Arguments("""{"resources":{"repositories":{"self":{"refName":"refs/heads/main","version":"COMMIT","version":"COMMIT"}}},"templateParameters":TRIAL}""")]
    [Arguments("""{"resources":{"repositories":{"self":{"refName":"refs/heads/feature/x","refName":"refs/heads/main","version":"COMMIT"}}},"templateParameters":TRIAL}""")]
    [Arguments("""{"resources":{"repositories":{"self":{"refName":"refs/heads/main","Version":"COMMIT"}}},"templateParameters":TRIAL}""")]
    [Arguments("""{"resources":{"repositories":{"self":{"refName":"refs/heads/main","version":null}}},"templateParameters":TRIAL}""")]
    [Arguments("""{"resources":{"repositories":{"self":{"refName":"refs/heads/main","version":1}}},"templateParameters":TRIAL}""")]
    [Arguments("""{"resources":{"repositories":{"self":{"refName":"refs/heads/main","version":["COMMIT"]}}},"templateParameters":TRIAL}""")]
    [Arguments("""{"resources":{"repositories":{"self":{"version":"COMMIT"}}},"templateParameters":TRIAL}""")]
    [Arguments("""{"resources":{"repositories":{"self":{"refName":"refs/heads/main","version":"COMMIT"},"other":{"refName":"refs/heads/main","version":"COMMIT"}}},"templateParameters":TRIAL}""")]
    [Arguments("""{"resources":{"repositories":{"other":{"refName":"refs/heads/main","version":"COMMIT"}}},"templateParameters":TRIAL}""")]
    [Arguments("""{"resources":{"pipelines":{"x":{"version":"1"}},"repositories":{"self":{"refName":"refs/heads/main","version":"COMMIT"}}},"templateParameters":TRIAL}""")]
    [Arguments("""{"variables":{"x":{"value":"y"}},"resources":{"repositories":{"self":{"refName":"refs/heads/main","version":"COMMIT"}}},"templateParameters":TRIAL}""")]
    [Arguments("""{"stagesToSkip":["deploy_test"],"resources":{"repositories":{"self":{"refName":"refs/heads/main","version":"COMMIT"}}},"templateParameters":TRIAL}""")]
    [Arguments("""{"yamlOverride":"steps: []","resources":{"repositories":{"self":{"refName":"refs/heads/main","version":"COMMIT"}}},"templateParameters":TRIAL}""")]
    [Arguments("""{"previewRun":false,"resources":{"repositories":{"self":{"refName":"refs/heads/main","version":"COMMIT"}}},"templateParameters":TRIAL}""")]
    [Arguments("""{"resources":{"repositories":{"self":{"refName":"refs/heads/main","version":"COMMIT"}}}}""")]
    [Arguments("""{"resources":{"repositories":{"self":{"refName":"refs/heads/main","version":"COMMIT"}}},"templateParameters":TRIAL} {}""")]
    public async Task Another_form_with_a_branch_is_refused_even_when_it_was_allowed(string body) =>
        await Assert.That(await SentAsync(Deploy, body.Replace("TRIAL", Trial, StringComparison.Ordinal).Replace("COMMIT", OnCommit, StringComparison.Ordinal))).IsEqualTo(0);

    /// <summary>A mode with one full ref lets out that branch alone, at a commit; a ref that is no plain branch lets out nothing.</summary>
    [Test]
    public async Task A_mode_with_a_branch_of_its_own_lets_out_that_one_alone()
    {
        var profile = With(new DeployMode("Nightly", "refs/heads/main", Of("Nightly"), ["Test"]));
        const string nightly = """{"environment":"Nightly","deployApi":"true","deployWeb":"true","includeDocs":"false"}""";
        foreach (var isCheck in new[] { true, false })
        {
            await Assert.That(await SentAsync(Deploy, BranchBody("refs/heads/main", OnCommit, nightly, isCheck), profile)).IsEqualTo(1);
            await Assert.That(await SentAsync(Deploy, Body("refs/heads/main", nightly, isCheck), profile)).IsEqualTo(0);
            await Assert.That(await SentAsync(Deploy, BranchBody("refs/heads/main", OnCommit, Trial, isCheck), profile)).IsEqualTo(0);
            foreach (var other in new[] { "refs/heads/Main", "refs/heads/main2", "refs/heads/release/2.8", "refs/heads/", "refs/tags/main", "refs/tags/v2.8.0" })
            {
                await Assert.That(await SentAsync(Deploy, BranchBody(other, OnCommit, nightly, isCheck), profile)).IsEqualTo(0).Because(other);
                await Assert.That(await SentAsync(Deploy, Body(other, nightly, isCheck), profile)).IsEqualTo(0).Because(other);
            }

            foreach (var odd in new[] { "refs/heads/", "refs/heads/feature/*", "refs/heads/a..b", "refs/heads/a b", "refs/pull/1/merge", "refs/tags/v2.8.0", "main", "refs/Heads/main" })
            {
                await Assert.That(await SentAsync(Deploy, BranchBody(odd, OnCommit, nightly, isCheck), With(new DeployMode("Nightly", odd, Of("Nightly"), ["Test"])))).IsEqualTo(0).Because(odd);
                await Assert.That(await SentAsync(Deploy, Body(odd, nightly, isCheck), With(new DeployMode("Nightly", odd, Of("Nightly"), ["Test"])))).IsEqualTo(0).Because(odd);
            }
        }
    }

    /// <summary>Where a pattern and a full ref allow the same branch, the parameters say which mode it is, and each keeps its own branches.</summary>
    [Test]
    public async Task The_parameters_say_which_of_two_modes_it_is()
    {
        var profile = With(new DeployMode("Nightly", "refs/heads/main", Of("Nightly"), ["Test"]), new DeployMode("Trial", "branch", Of("Trial"), ["Test"], Branches: ["*"]));
        var nightly = Trial.Replace("Trial", "Nightly", StringComparison.Ordinal);
        await Assert.That(await SentAsync(Deploy, BranchBody("refs/heads/main", OnCommit, nightly, isCheck: false), profile)).IsEqualTo(1);
        await Assert.That(await SentAsync(Deploy, BranchBody("refs/heads/main", OnCommit, Trial, isCheck: false), profile)).IsEqualTo(1);
        await Assert.That(await SentAsync(Deploy, BranchBody("refs/heads/feature/x", OnCommit, Trial, isCheck: false), profile)).IsEqualTo(1);
        await Assert.That(await SentAsync(Deploy, BranchBody("refs/heads/feature/x", OnCommit, nightly, isCheck: false), profile)).IsEqualTo(0);
    }

    /// <summary>A mode that takes either lets out a version without a commit and an allowed branch with one, and not the other way round.</summary>
    [Test]
    public async Task A_mode_with_versions_and_branches_keeps_their_two_forms_apart()
    {
        var profile = With(new DeployMode("Trial", "any", Of("Trial"), ["Test"], Branches: ["main", "v*"]));
        await Assert.That(await SentAsync(Deploy, Body(Tag, Trial, isCheck: false), profile)).IsEqualTo(1);
        await Assert.That(await SentAsync(Deploy, BranchBody("refs/heads/v2.8.0", OnCommit, Trial, isCheck: false), profile)).IsEqualTo(1);
        await Assert.That(await SentAsync(Deploy, BranchBody(Tag, OnCommit, Trial, isCheck: false), profile)).IsEqualTo(0);
        await Assert.That(await SentAsync(Deploy, Body("refs/heads/v2.8.0", Trial, isCheck: false), profile)).IsEqualTo(0);

        // Without versions there are only its branches, and without branches named there is none.
        await Assert.That(await SentAsync(Deploy, Body(Tag, Trial, isCheck: false), profile with { Versioning = null })).IsEqualTo(0);
        await Assert.That(await SentAsync(Deploy, BranchBody("refs/heads/main", OnCommit, Trial, isCheck: false), profile with { Versioning = null })).IsEqualTo(1);
        await Assert.That(await SentAsync(Deploy, BranchBody("refs/heads/main", OnCommit, Trial, isCheck: false), With(new DeployMode("Trial", "branch", Of("Trial"), ["Test"])))).IsEqualTo(0);
    }

    private static Dictionary<string, string> Of(string environment) => new() { ["environment"] = environment };

    private static ConnectionProfile With(params DeployMode[] modes) =>
        Profile() is var profile ? profile with { Deployments = profile.Deployments! with { Deploy = profile.Deployments.Deploy! with { Modes = modes } } } : profile;

    private static string BranchBody(string refName, string commit, string parameters, bool isCheck) =>
        Body(refName + "\",\"version\":\"" + commit, parameters, isCheck);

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
