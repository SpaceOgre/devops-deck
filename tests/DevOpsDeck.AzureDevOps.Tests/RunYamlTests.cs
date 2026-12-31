using System.Net;
using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

/// <summary>A run's YAML is its log 1, read whole or not at all.</summary>
public class RunYamlTests
{
    [Test]
    public async Task Reads_log_1_of_the_run_as_lines()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.OK, "stages:\r\n- stage: a\r\n", "text/plain");

        var lines = await new BuildClient(ado.Http).GetRunYamlAsync("Sample Project", 9117);

        await Assert.That(ado.SingleRequest.Uri.AbsoluteUri)
            .IsEqualTo("https://dev.azure.com/contoso-test/Sample%20Project/_apis/build/builds/9117/logs/1?api-version=7.1");
        await Assert.That(lines!).IsEquivalentTo(["stages:", "- stage: a"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    [Test]
    public async Task A_log_longer_than_the_limit_gives_nothing()
    {
        var ado = new TestAdo();
        ado.Handler.Respond(HttpStatusCode.OK, new string('x', (int)BuildClient.MostRunYamlBytes + 1) + "\n", "text/plain");

        await Assert.That(await new BuildClient(ado.Http).GetRunYamlAsync("Sample Project", 9117)).IsNull();
    }
}
