using DevOpsDeck.App.Shared.Profiles;
using TUnit.Assertions.Enums;

namespace DevOpsDeck.App.Tests.Shared.Profiles;

/// <summary>Which branches a deploy mode's patterns allow, what a pattern may be, and what they read.</summary>
public class BranchPatternsTests
{
    [Test]
    [Arguments("main", "main", true)]
    [Arguments("main", "Main", false)]
    [Arguments("main", "main2", false)]
    [Arguments("main", "feature/main", false)]
    [Arguments("feature/*", "feature/a", true)]
    [Arguments("feature/*", "feature/a/b", true)]
    [Arguments("feature/*", "feature/", false)]
    [Arguments("feature/*", "feature", false)]
    [Arguments("feature/*", "my/feature/a", false)]
    [Arguments("release/*.x", "release/2.x", true)]
    [Arguments("release/*.x", "release/2.x.x", true)]
    [Arguments("release/*.x", "release/2.y", false)]
    [Arguments("*/hotfix/*", "team/hotfix/1", true)]
    [Arguments("*", "anything/at-all", true)]
    [Arguments("a.c", "abc", false)]
    [Arguments("a+", "aa", false)]
    public async Task A_pattern_matches_the_whole_name_and_only_the_star_is_special(string pattern, string name, bool expected) =>
        await Assert.That(BranchPatterns.Allows([pattern], name)).IsEqualTo(expected);

    [Test]
    [Arguments("feature/*")]
    [Arguments("a b")]
    [Arguments("a..b")]
    [Arguments("a\nb")]
    [Arguments("a@{1}")]
    [Arguments("a//b")]
    [Arguments("/a")]
    [Arguments("a:b")]
    [Arguments("a?b")]
    [Arguments("feature/a\u202Eb")]
    [Arguments("feature/a\u200Bb")]
    // Blank letters and marks, a character and a selector beyond U+FFFF, and half of a pair.
    [Arguments("feature/a\u3164b")]
    [Arguments("feature/a\u115Fb")]
    [Arguments("feature/a\uFFA0b")]
    [Arguments("feature/a\u2800b")]
    [Arguments("feature/a\u034Fb")]
    [Arguments("feature/a\uFE0Fb")]
    [Arguments("feature/a\U0001D173b")]
    [Arguments("feature/a\U000E0101b")]
    [Arguments("feature/a\U000E0041b")]
    [Arguments("feature/a\uFFFDb")]
    [Arguments("")]
    [Arguments(null)]
    public async Task What_no_branch_can_be_called_is_never_allowed(string? name) =>
        await Assert.That(BranchPatterns.Allows(["*"], name)).IsFalse();

    [Test]
    public async Task Half_of_a_surrogate_pair_is_never_allowed_and_a_whole_one_is_a_letter_like_any_other()
    {
        await Assert.That(BranchPatterns.Allows(["*"], "feature/a" + (char)0xD83D + "b")).IsFalse();
        await Assert.That(BranchPatterns.Allows(["*"], "feature/a" + (char)0xDE80)).IsFalse();
        await Assert.That(BranchPatterns.Allows(["feature/*"], "feature/\U0001F680-räksmörgås-中文")).IsTrue();
    }

    [Test]
    public async Task Without_patterns_nothing_is_allowed_and_a_bad_one_allows_nothing()
    {
        await Assert.That(BranchPatterns.Allows(null, "main")).IsFalse();
        await Assert.That(BranchPatterns.Allows([], "main")).IsFalse();
        await Assert.That(BranchPatterns.Allows([" "], "main")).IsFalse();
        await Assert.That(BranchPatterns.Problem("main")).IsNull();
        await Assert.That(BranchPatterns.Problem("feature/*")).IsNull();
        await Assert.That(BranchPatterns.Problem(" ")!).StartsWith("is empty");
        await Assert.That(BranchPatterns.Problem("refs/heads/main")!).StartsWith("is a full ref");
        await Assert.That(BranchPatterns.Problem("my branch")!).StartsWith("cannot be a branch's name");
        // Only a mode that offers branches allows any, whatever its list holds.
        await Assert.That(new DeployMode("Release", "tag", Branches: ["*"]).AllowsBranch("main")).IsFalse();
        await Assert.That(new DeployMode("Main", "refs/heads/main", Branches: ["*"]).AllowsBranch("main")).IsFalse();
        await Assert.That(new DeployMode("Trial", "branch").AllowsBranch("main")).IsFalse();
        await Assert.That(new DeployMode("Trial", "any", Branches: ["*"]).AllowsBranch("main")).IsTrue();
    }

    [Test]
    public async Task A_long_name_against_many_stars_is_answered_at_once()
    {
        var pattern = string.Concat(Enumerable.Repeat("a*", 40)) + "b";

        await Assert.That(BranchPatterns.Allows([pattern], new string('a', 5000))).IsFalse();
    }

    [Test]
    public async Task The_branches_are_read_by_what_the_patterns_start_with()
    {
        await Assert.That(BranchPatterns.Prefixes(["main", "release/*", "feature/*"])).IsEquivalentTo(["main", "release/", "feature/"], CollectionOrdering.Matching);
        await Assert.That(BranchPatterns.Prefixes(["release/*", "release/2.*", "release/3", "release/*"])).IsEquivalentTo(["release/"]);
        await Assert.That(BranchPatterns.Prefixes(["main", "*/hotfix"])).IsEquivalentTo([string.Empty]);
        await Assert.That(BranchPatterns.Prefixes(null)).IsEmpty();
    }
}
