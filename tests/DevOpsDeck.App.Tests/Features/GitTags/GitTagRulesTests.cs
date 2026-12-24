using DevOpsDeck.App.Features.GitTags;
using DevOpsDeck.AzureDevOps.Dtos;
using Microsoft.Extensions.Time.Testing;

namespace DevOpsDeck.App.Tests.Features.GitTags;

/// <summary>What git takes as a tag's name, and what a commit's build is said to be from the runs that were read.</summary>
public class GitTagRulesTests
{
    private const string Commit = "5d1e7a20b3c4d5e6f708192a3b4c5d6e7f8091a2";
    private static readonly DateTimeOffset _at = new(2026, 12, 14, 9, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task A_name_git_refuses_is_refused_in_words_and_others_are_not()
    {
        foreach (var name in new[] { "v2.9.0", "release-9", "nightly/2026-12-14", "ångström", "a.b", new string('a', 250), "v1@2" })
        {
            await Assert.That(GitTagNames.Problem(name)).IsNull();
        }

        foreach (var name in new[]
        {
            "", " ", "v 9", "a\tb", "a\u0007", "a\u200Bb", "a~1", "a^", "a:b", "a?", "a*", "a[0]", "a\\b", "a..b", "a@{1}", "-a", "/a", "a/", "a.", "a//b",
            ".a", "a/.b", "a.lock", "a.lock/b", "refs/tags/v1", new string('a', 251), Commit,
        })
        {
            await Assert.That(GitTagNames.Problem(name)).IsNotNull();
        }
    }

    [Test]
    public async Task A_commits_build_is_the_newest_finished_run_of_each_pipeline_and_a_failed_one_wins()
    {
        await Assert.That(Of(Run(1, 41, BuildResult.Succeeded), Run(2, 41, BuildResult.Failed), Run(3, 41, BuildResult.Succeeded)).State).IsEqualTo(CommitBuildState.Passed);
        var failed = Of(Run(1, 41, BuildResult.Failed), Run(2, 42, BuildResult.Succeeded));
        await Assert.That((failed.State, failed.Pipeline, failed.IsDoubtful)).IsEqualTo((CommitBuildState.Failed, "Pipeline 41", true));
        // One still going: nothing is called passed yet, but a failure stays one.
        await Assert.That(Of(Run(1, 41, BuildResult.Succeeded), Run(2, 42, null)).State).IsEqualTo(CommitBuildState.Running);
        await Assert.That(Of(Run(1, 41, BuildResult.Failed), Run(2, 42, null)).State).IsEqualTo(CommitBuildState.Failed);
        await Assert.That(Of(Run(1, 41, BuildResult.Canceled)).State).IsEqualTo(CommitBuildState.Cancelled);
        await Assert.That(Of(Run(1, 41, BuildResult.PartiallySucceeded)).State).IsEqualTo(CommitBuildState.PartlyPassed);
    }

    [Test]
    public async Task No_build_is_said_only_when_it_is_known()
    {
        var other = Run(1, 41, BuildResult.Succeeded) with { SourceVersion = new string('b', 40) };
        await Assert.That(CommitBuild.Of(Commit, _at, null).State).IsEqualTo(CommitBuildState.NotRead);
        await Assert.That(CommitBuild.Of(Commit, _at, new BranchRuns([other], IsAll: true)).State).IsEqualTo(CommitBuildState.None);
        // Not every run was read: known for a commit newer than the oldest run, not for an older one.
        var some = new BranchRuns([other], IsAll: false);
        await Assert.That(CommitBuild.Of(Commit, _at.AddHours(1), some).State).IsEqualTo(CommitBuildState.None);
        await Assert.That(CommitBuild.Of(Commit, _at.AddDays(-1), some).State).IsEqualTo(CommitBuildState.NotRead);
        await Assert.That(CommitBuild.Of(Commit, null, some).State).IsEqualTo(CommitBuildState.NotRead);
    }

    [Test]
    public async Task Passed_is_said_only_when_every_run_since_the_commit_was_read()
    {
        // A failed run of it may be older than the oldest that was read.
        await Assert.That(CommitBuild.Of(Commit, _at, new BranchRuns([Run(5, 41, BuildResult.Succeeded)], IsAll: false)).State).IsEqualTo(CommitBuildState.NotRead);
        await Assert.That(CommitBuild.Of(Commit, _at, new BranchRuns([Run(5, 41, BuildResult.Succeeded), Run(-5, 41, BuildResult.Failed) with { SourceVersion = "b" }], IsAll: false)).State)
            .IsEqualTo(CommitBuildState.Passed);
        // One that failed is said all the same.
        await Assert.That(CommitBuild.Of(Commit, _at, new BranchRuns([Run(5, 41, BuildResult.Failed)], IsAll: false)).State).IsEqualTo(CommitBuildState.Failed);
    }

    [Test]
    public async Task A_deploy_run_is_no_build_unless_a_push_starts_its_pipeline()
    {
        var deploy = Run(2, 51, BuildResult.Failed) with { Reason = BuildReason.Manual };
        var deploys = new HashSet<int> { 51 };
        await Assert.That(CommitBuild.Of(Commit, _at, new BranchRuns([deploy, Run(1, 41, BuildResult.Succeeded)], true, deploys)).State).IsEqualTo(CommitBuildState.Passed);
        await Assert.That(CommitBuild.Of(Commit, _at, new BranchRuns([deploy], true, deploys)).State).IsEqualTo(CommitBuildState.None);
        await Assert.That(CommitBuild.Of(Commit, _at, new BranchRuns([deploy, Run(1, 51, BuildResult.Succeeded)], true, deploys)).State).IsEqualTo(CommitBuildState.Failed);
    }

    [Test]
    public async Task The_words_name_the_pipeline_only_of_a_build_to_doubt()
    {
        var time = new FakeTimeProvider(_at.AddHours(2));
        await Assert.That(Of(Run(1, 41, BuildResult.Succeeded)).Text(time)).IsEqualTo("Build passed 09:01");
        await Assert.That(Of(Run(1, 41, BuildResult.Failed)).Text(time)).IsEqualTo("Build failed 09:01 (Pipeline 41)");
        await Assert.That(Of(Run(1, 41, null)).Text(time)).IsEqualTo("Build running since 09:01 (Pipeline 41)");
        time.Advance(TimeSpan.FromDays(1));
        await Assert.That(Of(Run(1, 41, BuildResult.Succeeded)).Text(time)).IsEqualTo("Build passed 14 Dec 09:01");
    }

    private static CommitBuild Of(params Build[] runs) => CommitBuild.Of(Commit, _at, new BranchRuns(runs, IsAll: true));

    private static Build Run(int id, int pipeline, BuildResult? result) => new(
        id, null, result is null ? BuildStatus.InProgress : BuildStatus.Completed, result ?? BuildResult.None, _at.AddMinutes(id), _at.AddMinutes(id),
        result is null ? null : _at.AddMinutes(id), "refs/heads/main", Commit, BuildReason.IndividualCI, null, new DefinitionReference(pipeline, $"Pipeline {pipeline}", null), null, null);
}
