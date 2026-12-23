using DevOpsDeck.App.Shared.Profiles;
using DevOpsDeck.AzureDevOps.Dtos;

namespace DevOpsDeck.App.Tests.Shared.Profiles;

public class ProfileReaderTests
{
    [Test]
    public async Task The_example_profile_reads()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "profiles", "example.profile.json");

        var ok = ProfileReader.TryReadFile(path, out var profile, out var error);

        await Assert.That(error).IsNull();
        await Assert.That(ok).IsTrue();
        await Assert.That(profile!.Project).IsEqualTo("Sample Project");
        await Assert.That(profile.Team).IsEqualTo("Sample Project Team");
        await Assert.That(profile.Environments!.Select(e => e.Name!)).IsEquivalentTo(["Test", "Prod", "Demo"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(profile.MergeQueue!.StatusContext).IsEqualTo("release-train/position");
        await Assert.That(profile.Release!.ReleasingDays).IsEqualTo(4);
        var kept = profile.ConnectionProfile;
        await Assert.That(kept.HasDeployments).IsTrue();
        await Assert.That(kept.HasVersioning).IsTrue();
        await Assert.That(ConnectionProfileText.Deployments(kept)).IsEqualTo("9 targets on 3 environments");
        await Assert.That(ConnectionProfileText.Versioning(kept)).IsEqualTo("v{major}.{minor}.{patch} on orders-api");
        await Assert.That(profile.PullRequests!.DefaultMergeStrategy).IsEqualTo(PullRequestMergeStrategy.Squash);
    }

    [Test]
    [Arguments("squash", PullRequestMergeStrategy.Squash)]
    [Arguments("noFastForward", PullRequestMergeStrategy.NoFastForward)]
    [Arguments("rebase", PullRequestMergeStrategy.Rebase)]
    [Arguments("rebaseMerge", PullRequestMergeStrategy.RebaseMerge)]
    public async Task The_default_merge_strategy_reads_by_name(string name, PullRequestMergeStrategy expected)
    {
        var json = $$"""{ "organizationUrl": "https://dev.azure.com/o", "pullRequests": { "defaultMergeStrategy": "{{name}}" } }""";

        var ok = ProfileReader.TryRead(json, "p.json", out var profile, out _);

        await Assert.That(ok).IsTrue();
        await Assert.That(profile!.PullRequests!.DefaultMergeStrategy).IsEqualTo(expected);
    }

    [Test]
    public async Task Without_a_pull_request_section_there_is_no_default_merge_strategy()
    {
        var ok = ProfileReader.TryRead("""{ "organizationUrl": "https://dev.azure.com/o" }""", "p.json", out var profile, out _);

        await Assert.That(ok).IsTrue();
        await Assert.That(profile!.PullRequests?.DefaultMergeStrategy).IsNull();
    }

    [Test]
    public async Task Only_the_organisation_is_required_and_unknown_properties_are_ignored()
    {
        var ok = ProfileReader.TryRead("""{ "organizationUrl": "https://sample-org.visualstudio.com", "laterFeature": { "x": 1 } }""", "p.json", out var profile, out _);

        await Assert.That(ok).IsTrue();
        await Assert.That(profile!.Environments).IsNull();
    }

    [Test]
    [Arguments("{ \"project\": \"P\" }", "has no \"organizationUrl\"")]
    [Arguments("{ \"organizationUrl\": \"https://example.com/x\" }", "not an Azure DevOps organisation URL")]
    [Arguments("{ \"organizationUrl\": \"https://dev.azure.com/o\",\n  \"environments\": [ { \"name\": \"Test\", \"pipelineId\": \"seven\" } ] }", "p.json, line 2: \"environments[0].pipelineId\" has a value of the wrong type")]
    [Arguments("{ \"organizationUrl\": ", "p.json is not valid JSON (line 1)")]
    [Arguments("{ \"organizationUrl\": \"https://dev.azure.com/o\", \"environments\": [ { \"name\": \"Test\", \"pipelineId\": 3 } ] }", "has no \"stageIdentifier\"")]
    [Arguments("{ \"organizationUrl\": \"https://dev.azure.com/o\", \"environments\": [ { \"name\": \"Test\", \"pipelineId\": 3, \"stageIdentifier\": \"s\", \"colour\": \"orange\" } ] }", "\"environments[0].colour\" (Test) must look like")]
    [Arguments("{ \"organizationUrl\": \"https://dev.azure.com/o\", \"mergeQueue\": { \"priorityLabel\": \"p\" } }", "no \"statusContext\"")]
    [Arguments("{ \"organizationUrl\": \"https://dev.azure.com/o\", \"pullRequests\": { \"defaultMergeStrategy\": \"fastForward\" } }", "\"pullRequests.defaultMergeStrategy\" must be \"squash\", \"noFastForward\", \"rebase\" or \"rebaseMerge\"")]
    [Arguments("{ \"organizationUrl\": \"https://dev.azure.com/o\",\n \"mergeQueue\": { \"statusContext\": \"a/b\",\n \"joinedBy\": \"label\" } }", "line 3: \"mergeQueue.joinedBy\" must be \"autoComplete\"")]
    [Arguments("{ \"organizationUrl\": \"https://dev.azure.com/o\",\n \"mergeQueue\": { \"statusContext\": \"a/b\",\n \"waitingActivity\": \"(?<place>x)\" } }", "\"mergeQueue.waitingActivity\": it has no use for the named part \"place\"")]
    [Arguments("{ \"organizationUrl\": \"https://dev.azure.com/o\",\n \"mergeQueue\": { \"statusContext\": \"a/b\",\n \"waitingActivity\": \"[\" } }", "line 3: \"mergeQueue.waitingActivity\": it cannot be read at character")]
    [Arguments("{ \"organizationUrl\": \"https://dev.azure.com/o\",\n \"mergeQueue\": { \"statusContext\": \"a/b\",\n \"statuses\": [ { \"text\": \"^x\" } ] } }", "line 3: \"mergeQueue.statuses[0]\" needs \"means\": \"placed\", \"waiting\", \"left\" or \"removed\"")]
    [Arguments("{ \"organizationUrl\": \"https://dev.azure.com/o\",\n \"mergeQueue\": { \"statusContext\": \"a/b\",\n \"statuses\": [ null ] } }", "\"mergeQueue.statuses[0]\" needs \"means\"")]
    [Arguments("{ \"organizationUrl\": \"https://dev.azure.com/o\",\n \"mergeQueue\": { \"statusContext\": \"a/b\",\n \"statuses\": [ { \"means\": \"left\", \"state\": \"broken\" } ] } }", "\"mergeQueue.statuses[0].state\" must be \"pending\", \"succeeded\" or \"failed\"")]
    [Arguments("{ \"organizationUrl\": \"https://dev.azure.com/o\",\n \"mergeQueue\": { \"statusContext\": \"a/b\",\n \"statuses\": [ { \"means\": \"left\" } ] } }", "has no \"text\" and no \"state\"")]
    [Arguments("{ \"organizationUrl\": \"https://dev.azure.com/o\",\n \"mergeQueue\": { \"statusContext\": \"a/b\",\n \"statuses\": [ { \"means\": \"left\", \"text\": \" \" } ] } }", "\"mergeQueue.statuses[0].text\": it is empty")]
    [Arguments("{ \"organizationUrl\": \"https://dev.azure.com/o\",\n \"mergeQueue\": { \"statusContext\": \"a/b\",\n \"statuses\": [ { \"means\": \"left\", \"text\": \"^x\" },\n { \"means\": \"waiting\", \"text\": \"(?=x)\" } ] } }", "line 4: \"mergeQueue.statuses[1].text\": it looks ahead or behind")]
    [Arguments("{ \"organizationUrl\": \"https://dev.azure.com/o\",\n \"mergeQueue\": { \"statusContext\": \"a/b\",\n \"statuses\": [ { \"means\": \"waiting\", \"text\": \"(?<spot>x)\" } ] } }", "the named part \"spot\" is not one of \"place\", \"suffix\", \"priority\" or \"activity\"")]
    [Arguments("{ \"organizationUrl\": \"https://dev.azure.com/o\",\n \"mergeQueue\": { \"statusContext\": \"a/b\",\n \"statuses\": [ { \"means\": \" placed \", \"state\": \"succeeded\" } ] } }", "means \"placed\", so its \"text\" needs the part (?<place>\\\\d+)")]
    [Arguments("{ \"organizationUrl\": \"https://dev.azure.com/o\",\n \"mergeQueue\": { \"statusContext\": \"a/b\",\n \"statuses\": [ { \"means\": \"placed\", \"text\": \"^Car\" } ] } }", "means \"placed\", so its \"text\" needs the part (?<place>")]
    [Arguments("null", "is empty")]
    public async Task A_bad_profile_says_where_and_what(string json, string expected)
    {
        var ok = ProfileReader.TryRead(json, "p.json", out _, out var error);

        await Assert.That(ok).IsFalse();
        await Assert.That(error).Contains(expected);
    }

    [Test]
    public async Task A_merge_queue_has_at_most_50_statuses_of_1000_characters()
    {
        static string With(int entries, int length) =>
            "{ \"organizationUrl\": \"https://dev.azure.com/o\",\n \"mergeQueue\": { \"statusContext\": \"a/b\",\n \"statuses\": [ "
            + string.Join(",", Enumerable.Repeat($"{{ \"means\": \" left \", \"text\": \"{new string('x', length)}\" }}", entries)) + " ] } }";

        await Assert.That(ProfileReader.TryRead(With(50, 1000), "p.json", out _, out _)).IsTrue();
        await Assert.That(ProfileReader.TryRead(With(51, 1), "p.json", out _, out var many)).IsFalse();
        await Assert.That(many).Contains("line 3: \"mergeQueue.statuses\" has 51 entries; at most 50 are read.");
        await Assert.That(ProfileReader.TryRead(With(1, 1001), "p.json", out _, out var isLong)).IsFalse();
        await Assert.That(isLong).Contains("line 3: \"mergeQueue.statuses[0].text\": it has 1001 characters; at most 1000 are allowed");
    }

    [Test]
    public async Task A_missing_file_says_so()
    {
        var ok = ProfileReader.TryReadFile(Path.Combine(Path.GetTempPath(), "no-such-dir-devopsdeck", "x.profile.json"), out _, out var error);

        await Assert.That(ok).IsFalse();
        await Assert.That(error).Contains("could not be read");
    }
}
