namespace DevOpsDeck.AzureDevOps.Tests;

public class GitRefsTests
{
    [Test]
    [Arguments(null, null, null)]
    [Arguments("", "", "")]
    [Arguments("main", "main", "main")]
    [Arguments("refs/heads/", "", "refs/heads/")]
    [Arguments("refs/heads/a/b", "a/b", "refs/heads/a/b")]
    [Arguments("refs/heads/fix/refs/heads/x", "fix/refs/heads/x", "refs/heads/fix/refs/heads/x")]
    [Arguments("refs/tags/v1", "refs/tags/v1", "v1")]
    [Arguments("refs/pull/4821/merge", "refs/pull/4821/merge", "refs/pull/4821/merge")]
    [Arguments("REFS/HEADS/x", "REFS/HEADS/x", "REFS/HEADS/x")]
    public async Task Only_the_prefix_is_cut_and_its_case_counts(string? refName, string? branch, string? tag)
    {
        await Assert.That(GitRefs.Branch(refName)).IsEqualTo(branch);
        await Assert.That(GitRefs.Tag(refName)).IsEqualTo(tag);
    }

    [Test]
    public async Task A_caller_may_ignore_the_prefix_s_case()
    {
        await Assert.That(GitRefs.Branch("REFS/HEADS/x", StringComparison.OrdinalIgnoreCase)).IsEqualTo("x");
    }
}
