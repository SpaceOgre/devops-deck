namespace DevOpsDeck.AzureDevOps.Tests;

public class AdoOrganizationTests
{
    [Test]
    [Arguments("https://dev.azure.com/contoso-test")]
    [Arguments("https://dev.azure.com/contoso-test/")]
    [Arguments("https://dev.azure.com/contoso-test/Sample%20Project")]
    [Arguments("https://dev.azure.com/contoso-test/Sample Project/_boards/board")]
    [Arguments("  https://DEV.AZURE.COM/contoso-test?view=x#top  ")]
    [Arguments("dev.azure.com/contoso-test")]
    public async Task Parses_dev_azure_com_form(string url)
    {
        var organization = AdoOrganization.Parse(url);

        await Assert.That(organization.Name).IsEqualTo("contoso-test");
        await Assert.That(organization.BaseUri.AbsoluteUri).IsEqualTo("https://dev.azure.com/contoso-test/");
    }

    [Test]
    [Arguments("https://contoso-test.visualstudio.com")]
    [Arguments("https://contoso-test.visualstudio.com/")]
    [Arguments("https://Contoso-Test.VisualStudio.com/Sample%20Project")]
    [Arguments("https://contoso-test.visualstudio.com/DefaultCollection/Sample%20Project/_git/repo")]
    [Arguments("contoso-test.visualstudio.com")]
    public async Task Parses_visualstudio_com_form(string url)
    {
        var organization = AdoOrganization.Parse(url);

        await Assert.That(organization.Name).IsEqualTo("contoso-test");
        await Assert.That(organization.BaseUri.AbsoluteUri).IsEqualTo("https://contoso-test.visualstudio.com/");
    }

    [Test]
    [Arguments("", "Enter your Azure DevOps organisation URL")]
    [Arguments("   ", "Enter your Azure DevOps organisation URL")]
    [Arguments("http://dev.azure.com/contoso-test", "must start with https://")]
    [Arguments("https://dev.azure.com", "Add your organisation name")]
    [Arguments("https://dev.azure.com/", "Add your organisation name")]
    [Arguments("https://github.com/contoso-test", "not an Azure DevOps organisation URL")]
    [Arguments("https://visualstudio.com", "not an Azure DevOps organisation URL")]
    [Arguments("https://a.b.visualstudio.com", "not an Azure DevOps organisation URL")]
    [Arguments("https://dev.azure.com.evil.test/contoso-test", "not an Azure DevOps organisation URL")]
    [Arguments("https://dev.azure.com/-bad", "not a valid organisation name")]
    [Arguments("https://dev.azure.com/bad_name", "not a valid organisation name")]
    [Arguments("https://exa mple", "not a valid URL")]
    [Arguments("https://a\u200D.test/x", "not an Azure DevOps organisation URL")]
    [Arguments("https://dev.azure.com\u200C/contoso-test", "not an Azure DevOps organisation URL")]
    [Arguments("https://dev.azure.com\u200D/contoso-test", "not an Azure DevOps organisation URL")]
    [Arguments("https://contoso\uFFFD.visualstudio.com/x", "not an Azure DevOps organisation URL")]
    public async Task Rejects_bad_input_with_a_clear_message(string url, string expected)
    {
        var parsed = AdoOrganization.TryParse(url, out var organization, out var error);

        await Assert.That(parsed).IsFalse();
        await Assert.That(organization).IsNull();
        await Assert.That(error).Contains(expected);
    }

    /// <summary>.NET makes an address of such a host and throws when its IDN form is read.</summary>
    [Test]
    [Arguments("\u200C")]
    [Arguments("\u200D")]
    [Arguments("\uFFFD")]
    public async Task A_host_that_is_none_owns_nothing_and_throws_nowhere(string odd)
    {
        var organization = AdoOrganization.Parse("https://dev.azure.com/contoso-test");
        foreach (var host in new[] { "dev.azure.com", AdoOrganization.IdentityServiceHost, AdoOrganization.SearchServiceHost })
        {
            var uri = new Uri($"https://{host}{odd}/contoso-test/x");
            await Assert.That(AdoOrganization.HostOf(uri)).IsNull();
            await Assert.That(organization.Owns(uri) || organization.IsGraphAvatar(uri) || organization.IsIdentitiesRead(uri) || organization.IsSearch(uri, "x")).IsFalse();
        }
    }

    [Test]
    public async Task Parse_throws_FormatException_with_the_message()
    {
        var exception = await Assert.That(() => AdoOrganization.Parse("https://example.test/x")).Throws<FormatException>();

        await Assert.That(exception!.Message).Contains("not an Azure DevOps organisation URL");
    }

    [Test]
    public async Task TryParse_accepts_null()
    {
        await Assert.That(AdoOrganization.TryParse(null, out _, out var error)).IsFalse();
        await Assert.That(error).IsNotNull();
    }
}
