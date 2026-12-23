using System.Net;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.AzureDevOps;

namespace DevOpsDeck.App.Tests.Shared.People;

/// <summary>
/// <see cref="IdentityNames"/> and <see cref="PullRequestMentions.ReadPeopleAsync"/>: people a pull request mentions and
/// does not carry are read by id once per connection (one request for all of them, at most the maximum), their
/// descriptors learned; a failure or an id not returned stays unknown for the run, quietly, logged once per kind without
/// an id or the token.
/// </summary>
public class IdentityNamesTests
{
    private static readonly Guid _sam = Guid.Parse("7b1d2e00-0000-4000-8000-0000000000a1");
    private static readonly Guid _gone = Guid.Parse("7b1d2e00-0000-4000-8000-0000000000a2");
    private static readonly Guid _known = Guid.Parse("7b1d2e00-0000-4000-8000-0000000000a3");

    private const string Answer = """
        {"count":1,"value":[{"id":"7b1d2e00-0000-4000-8000-0000000000a1","subjectDescriptor":"aad.c2Ft","providerDisplayName":"Sam Sample"}]}
        """;

    [Test]
    public async Task One_read_names_the_unknown_people_and_learns_their_descriptors()
    {
        using var setup = new AvatarSourceSetup();
        setup.Routes.Json("_apis/identities", Answer);
        var log = new MemoryLog();

        var read = await PullRequestMentions.ReadPeopleAsync(setup.Connection, [_sam, _known, _gone], [_known], log, CancellationToken.None);

        await Assert.That(read).IsTrue();
        await Assert.That(setup.Routes.Requests).Count().IsEqualTo(1);
        await Assert.That(setup.Routes.Requests[0].RequestUri!.AbsoluteUri).IsEqualTo(
            "https://vssps.dev.azure.com/sample-org/_apis/identities?identityIds=7b1d2e000000400080000000000000a1,7b1d2e000000400080000000000000a2&queryMembership=None&api-version=7.1");
        await Assert.That(setup.Connection.IdentityNames.Find(_sam)).IsEqualTo(new PersonKey(_sam.ToString("D"), "Sam Sample", false, "aad.c2Ft"));
        await Assert.That(setup.Connection.IdentityNames.Find(_gone)).IsNull();
        await Assert.That(setup.Connection.Descriptors.Find(_sam.ToString())).IsEqualTo("aad.c2Ft");

        // Every id was asked for once: none is asked for again, also the one not returned.
        await Assert.That(await PullRequestMentions.ReadPeopleAsync(setup.Connection, [_sam, _gone], [], log, CancellationToken.None)).IsFalse();
        await Assert.That(setup.Routes.Requests).Count().IsEqualTo(1);
        await Assert.That(log.Lines).IsEmpty();

        var people = PullRequestMentions.People(null, null, null, read: setup.Connection.IdentityNames);
        await Assert.That(people.Single().Text).IsEqualTo("@Sam Sample");
    }

    [Test]
    public async Task Nothing_is_read_when_everyone_is_known()
    {
        using var setup = new AvatarSourceSetup();

        var read = await PullRequestMentions.ReadPeopleAsync(setup.Connection, [_known], [_known], new MemoryLog(), CancellationToken.None);

        await Assert.That(read).IsFalse();
        await Assert.That(setup.Routes.Requests).IsEmpty();
    }

    [Test]
    public async Task At_most_the_maximum_is_asked_for_in_one_request()
    {
        using var setup = new AvatarSourceSetup();
        setup.Routes.Json("_apis/identities", """{"count":0,"value":[]}""");
        var many = Enumerable.Range(1, AdoOrganization.MaxIdentityIds + 5).Select(i => new Guid(i, 0, 0, new byte[8])).ToList();

        await PullRequestMentions.ReadPeopleAsync(setup.Connection, many, [], new MemoryLog(), CancellationToken.None);

        await Assert.That(setup.Routes.Requests).Count().IsEqualTo(1);
        await Assert.That(setup.Routes.Requests[0].RequestUri!.Query.Split(',')).Count().IsEqualTo(AdoOrganization.MaxIdentityIds);
    }

    [Test]
    [Arguments(HttpStatusCode.Unauthorized)]
    [Arguments(HttpStatusCode.Forbidden)]
    [Arguments(HttpStatusCode.InternalServerError)]
    public async Task A_failure_is_quiet_keeps_the_ids_unknown_and_is_logged_once_without_ids(HttpStatusCode status)
    {
        using var setup = new AvatarSourceSetup();
        setup.Routes.Json("_apis/identities", "{\"message\":\"refused " + _sam + " " + AvatarSourceSetup.Token + "\"}", status);
        var log = new MemoryLog();

        await PullRequestMentions.ReadPeopleAsync(setup.Connection, [_sam], [], log, CancellationToken.None);
        await PullRequestMentions.ReadPeopleAsync(setup.Connection, [_gone], [], log, CancellationToken.None);

        await Assert.That(setup.Connection.IdentityNames.Find(_sam)).IsNull();
        await Assert.That(setup.Routes.Requests).Count().IsEqualTo(2);
        await Assert.That(await PullRequestMentions.ReadPeopleAsync(setup.Connection, [_sam, _gone], [], log, CancellationToken.None)).IsFalse();
        await Assert.That(log.Lines).Count().IsEqualTo(1);
        await Assert.That(log.Lines[0]).Contains("Names of mentioned people");
        await Assert.That(log.Lines[0]).Contains(((int)status).ToString(System.Globalization.CultureInfo.InvariantCulture));
        await Assert.That(log.Lines[0]).DoesNotContain(_sam.ToString());
        await Assert.That(log.Lines[0]).DoesNotContain(_sam.ToString("N"));
        await Assert.That(log.Lines[0]).DoesNotContain(AvatarSourceSetup.Token);
    }

    [Test]
    public async Task A_new_connection_starts_empty()
    {
        using var setup = new AvatarSourceSetup();
        setup.Routes.Json("_apis/identities", Answer);
        await PullRequestMentions.ReadPeopleAsync(setup.Connection, [_sam], [], new MemoryLog(), CancellationToken.None);
        var first = setup.Connection;

        var second = new DevOpsDeck.App.Shared.Connection.ActiveConnection(first.Http, first.Project, first.ProjectId, first.Team, first.TeamId, first.UserId, first.Profile);

        await Assert.That(first.IdentityNames.Find(_sam)).IsNotNull();
        await Assert.That(second.IdentityNames.Find(_sam)).IsNull();
        await Assert.That(second.IdentityNames.Named()).IsEmpty();
    }
}
