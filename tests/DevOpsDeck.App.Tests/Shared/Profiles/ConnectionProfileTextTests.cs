using DevOpsDeck.App.Shared.Profiles;

namespace DevOpsDeck.App.Tests.Shared.Profiles;

public class ConnectionProfileTextTests
{
    [Test]
    public async Task Without_the_sections_both_say_not_set()
    {
        await Assert.That(ConnectionProfileText.Deployments(ConnectionProfile.None)).IsEqualTo("not set");
        await Assert.That(ConnectionProfileText.Versioning(ConnectionProfile.None)).IsEqualTo("not set");
        await Assert.That(ConnectionProfileText.Summary(ConnectionProfile.None)).EndsWith("Deployments: not set. Versioning: not set.");
    }

    [Test]
    public async Task Targets_are_counted_with_their_distinct_environments()
    {
        var one = new ConnectionProfile(Deployments: new DeploymentSettings([new DeployTarget("web", "Test", [50], "s")]));
        var several = new ConnectionProfile(Deployments: new DeploymentSettings(
        [
            new DeployTarget("orders-api", "Test", [51], "deploy_test"),
            new DeployTarget("orders-api docs", "test", [51], "deploy_test"),
            new DeployTarget("orders-api", "Prod", [51], "deploy_prod"),
        ]));

        await Assert.That(ConnectionProfileText.Deployments(one)).IsEqualTo("1 target on 1 environment");
        await Assert.That(ConnectionProfileText.Deployments(several)).IsEqualTo("3 targets on 2 environments");
        await Assert.That(ConnectionProfileText.Deployments(new ConnectionProfile(Deployments: new DeploymentSettings([])))).IsEqualTo("not set");
    }

    [Test]
    public async Task Versioning_names_the_pattern_and_the_repository()
    {
        var profile = new ConnectionProfile(Versioning: new VersioningSettings("orders-api", "v{major}.{minor}.{patch}"));

        await Assert.That(ConnectionProfileText.Versioning(profile)).IsEqualTo("v{major}.{minor}.{patch} on orders-api");
        await Assert.That(ConnectionProfileText.Summary(profile)).Contains("Versioning: v{major}.{minor}.{patch} on orders-api.");
    }
}
