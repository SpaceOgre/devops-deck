using DevOpsDeck.App.Shared.Checkouts;

namespace DevOpsDeck.App.Tests.Shared.Checkouts;

public class GitRemoteTests
{
    [Test]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api")]
    [Arguments("https://fabrikam-sample@dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api")]
    [Arguments("https://dev.azure.com/Fabrikam-Sample/sample%20project/_git/Orders-API")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api.git")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api/")]
    [Arguments("https://fabrikam-sample.visualstudio.com/Sample%20Project/_git/orders-api")]
    [Arguments("https://fabrikam-sample.visualstudio.com/DefaultCollection/Sample%20Project/_git/orders-api")]
    [Arguments("git@ssh.dev.azure.com:v3/fabrikam-sample/Sample%20Project/orders-api")]
    [Arguments("ssh://git@ssh.dev.azure.com:22/v3/fabrikam-sample/Sample%20Project/orders-api")]
    [Arguments("fabrikam-sample@vs-ssh.visualstudio.com:v3/fabrikam-sample/Sample%20Project/orders-api")]
    public async Task Every_form_of_the_remote_names_the_repository(string url)
    {
        var remote = GitRemote.TryParse(url);

        await Assert.That(remote?.Names("fabrikam-sample", "Sample Project", "orders-api")).IsTrue();
    }

    [Test]
    public async Task The_short_form_is_a_repository_named_like_its_project()
    {
        var remote = GitRemote.TryParse("https://dev.azure.com/fabrikam-sample/_git/orders-api")!;

        await Assert.That(remote.Names("fabrikam-sample", "orders-api", "orders-api")).IsTrue();
        await Assert.That(remote.Names("fabrikam-sample", "Sample Project", "orders-api")).IsFalse();
    }

    [Test]
    [Arguments("https://dev.azure.com.evil.example/fabrikam-sample/Sample%20Project/_git/orders-api")]
    [Arguments("https://evildev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api")]
    [Arguments("https://dev-azure.com/fabrikam-sample/Sample%20Project/_git/orders-api")]
    [Arguments("https://fabrikam-sample.visualstudio.com.evil.example/Sample%20Project/_git/orders-api")]
    [Arguments("https://fabrikam-samplevisualstudio.com/Sample%20Project/_git/orders-api")]
    [Arguments("https://github.com/fabrikam-sample/orders-api")]
    [Arguments("git@ssh.dev.azure.com.evil.example:v3/fabrikam-sample/Sample%20Project/orders-api")]
    [Arguments("git@evil.example:v3/fabrikam-sample/Sample%20Project/orders-api")]
    [Arguments("file:///D:/src/orders-api")]
    [Arguments("D:\\src\\orders-api")]
    [Arguments("https://dev.azure.com/fabrikam-sample/Sample%20Project/_git/orders-api?x=1")]
    [Arguments("")]
    public async Task A_look_alike_or_another_form_is_refused(string url)
    {
        await Assert.That(GitRemote.TryParse(url)).IsNull();
    }

    [Test]
    public async Task Another_organisation_project_or_repository_does_not_match()
    {
        var remote = GitRemote.TryParse(TestClones.Remote)!;

        await Assert.That(remote.Names("other", "Sample Project", "orders-api")).IsFalse();
        await Assert.That(remote.Names("fabrikam-sample", "Other", "orders-api")).IsFalse();
        await Assert.That(remote.Names("fabrikam-sample", "Sample Project", "billing-web")).IsFalse();
    }
}
