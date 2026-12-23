using DevOpsDeck.AzureDevOps.Tests.Support;

namespace DevOpsDeck.AzureDevOps.Tests;

/// <summary>
/// <see cref="AdoHttp.OnSignInName"/>: every person an answer carries with an id and a <c>uniqueName</c> is reported as it
/// is read, never a group and never an artifact address; nothing when no sink is set.
/// </summary>
public class SignInNamesSeenTests
{
    private const string Reviewers = """
        {
          "count": 4,
          "value": [
            { "id": "5a3c1e00-0000-4000-8000-000000000011", "displayName": "Noor Sample", "uniqueName": "noor@example.test", "vote": 0 },
            { "id": "5a3c1e00-0000-4000-8000-000000000901", "displayName": "[Sample Project]\\Team", "uniqueName": "[Sample Project]\\Team", "isContainer": true, "vote": 0 },
            { "id": "5a3c1e00-0000-4000-8000-000000000902", "displayName": "Build Service", "uniqueName": "vstfs:///Framework/Generic/5a3c1e00", "vote": 0 },
            { "id": "5a3c1e00-0000-4000-8000-000000000903", "displayName": "No Name", "vote": 0 }
          ]
        }
        """;

    [Test]
    public async Task People_with_a_sign_in_name_are_reported_and_groups_and_artifact_addresses_are_not()
    {
        var ado = new TestAdo();
        var seen = new List<(string, string)>();
        ado.Http.OnSignInName = (id, name) => seen.Add((id, name));
        ado.Handler.RespondJson(Reviewers);

        await new GitClient(ado.Http).ListReviewersAsync("Sample", Guid.Parse("5a3c1e00-0000-4000-8000-000000000501"), 4821);

        await Assert.That(seen).IsEquivalentTo(new List<(string, string)> { ("5a3c1e00-0000-4000-8000-000000000011", "noor@example.test") });
    }

    [Test]
    public async Task Nothing_is_reported_without_a_sink_and_a_sink_that_throws_never_fails_the_read()
    {
        var ado = new TestAdo();
        ado.Handler.RespondJson(Reviewers).RespondJson(Reviewers);
        var git = new GitClient(ado.Http);

        var read = await git.ListReviewersAsync("Sample", Guid.Parse("5a3c1e00-0000-4000-8000-000000000501"), 4821);
        ado.Http.OnSignInName = (_, _) => throw new InvalidOperationException("sink");
        var again = await git.ListReviewersAsync("Sample", Guid.Parse("5a3c1e00-0000-4000-8000-000000000501"), 4821);

        await Assert.That(read).Count().IsEqualTo(4);
        await Assert.That(again).Count().IsEqualTo(4);
    }
}
