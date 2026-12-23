namespace DevOpsDeck.AzureDevOps.Tests;

public class AdoApiVersionTests
{
    [Test]
    public async Task Default_is_7_1()
    {
        await Assert.That(AdoApiVersion.Default).IsEqualTo("7.1");
    }
}
