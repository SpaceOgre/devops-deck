using DevOpsDeck.App.Shared.Actions;
using DevOpsDeck.App.Shared.Connection;

namespace DevOpsDeck.App.Tests.Shared.Connection;

/// <summary>The one table of each write's scope (<see cref="WriteScopes"/>).</summary>
public class WriteScopesTests
{
    [Test]
    public async Task Every_direct_write_has_its_scope()
    {
        var missing = DirectActions.Names.Where(n => WriteScopes.For(n) is null);

        await Assert.That(string.Join(", ", missing)).IsEqualTo(string.Empty);
    }

    [Test]
    public async Task Its_scopes_are_listed_ones_that_write()
    {
        foreach (var write in WriteScopes.Names.Select(n => WriteScopes.For(n)!))
        {
            await Assert.That(TokenScopes.All).Contains(write.Scope);
            await Assert.That(write.Scope.Access).IsNotEqualTo("Read");
            await Assert.That(write.What).StartsWith("you ");
        }
    }

    [Test]
    public async Task Actions_that_write_nothing_are_not_in_it()
    {
        foreach (var name in new[] { "disconnect", "clear-cache", "open", "copy-path" })
        {
            await Assert.That(WriteScopes.For(name)).IsNull();
        }
    }
}
