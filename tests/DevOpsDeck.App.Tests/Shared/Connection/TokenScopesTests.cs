using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Tests.Shared.Connection;

public class TokenScopesTests
{
    [Test]
    public async Task Each_scope_is_listed_once_with_the_needed_ones_first_and_says_what_is_missing_without_it()
    {
        var all = TokenScopes.All;

        await Assert.That(all.Select(s => s.Scope).Distinct().Count()).IsEqualTo(all.Count);
        await Assert.That(all.Where(s => !s.IsOptional).Select(s => s.Label))
            .IsEquivalentTo(["Code (Read & write)", "Build (Read & execute)", "Work Items (Read & write)", "Project and Team (Read)"]);
        await Assert.That(all.SkipWhile(s => !s.IsOptional).All(s => s.IsOptional)).IsTrue();
        await Assert.That(all.Where(s => s.IsOptional).Select(s => s.Label)).IsEquivalentTo(
            ["Pipeline Resources (Use)", "Identity (Read)", "Graph (Read)", "Test Management (Read)", "Wiki (Read)", "Wiki (Read & write)", "Variable Groups (Read)", "Variable Groups (Read, create & manage)", "Code (Read, write & manage)"]);
        await Assert.That(all.All(s => s.Without.Length > 0 && s.Note.EndsWith(s.Without, StringComparison.Ordinal))).IsTrue();
    }
}
