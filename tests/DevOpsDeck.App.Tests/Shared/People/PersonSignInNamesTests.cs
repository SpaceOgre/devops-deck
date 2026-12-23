using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Tests.Support;

namespace DevOpsDeck.App.Tests.Shared.People;

/// <summary>
/// <see cref="PersonSignInNames"/>: a connection learns people's sign-in names from the answers it reads (no request of
/// its own), ids compared as GUIDs, bounded, fresh with each connection; and what a person's card gets from it through
/// <see cref="AvatarSource.Facts"/>: the sign-in name only when an answer carried it, never a group's, and whether it is
/// the signed-in user.
/// </summary>
public class PersonSignInNamesTests
{
    private const string Noor = "5a3c1e00-0000-4000-8000-000000000011";
    private const string Ivo = "5a3c1e00-0000-4000-8000-000000000012";
    private const string Team = "5a3c1e00-0000-4000-8000-000000000901";

    [Test]
    public async Task Ids_match_ignoring_case_and_only_a_sent_name_is_kept()
    {
        var names = new PersonSignInNames();
        names.Learn(Noor.ToUpperInvariant(), " noor@example.test ");
        names.Learn("not-a-guid", "x@example.test");
        names.Learn(Guid.Empty.ToString(), "x@example.test");
        names.Learn(Ivo, " ");
        names.Learn(Ivo, null);

        await Assert.That(names.Find(Noor)).IsEqualTo("noor@example.test");
        await Assert.That(names.Find("{" + Noor + "}")).IsEqualTo("noor@example.test");
        await Assert.That(names.Find(Ivo)).IsNull();
        await Assert.That(names.Find(null)).IsNull();
        await Assert.That(names.Count).IsEqualTo(1);

        names.Learn(Noor, "noor.sample@example.test");
        await Assert.That(names.Find(Noor)).IsEqualTo("noor.sample@example.test");
        await Assert.That(names.Count).IsEqualTo(1);
    }

    [Test]
    public async Task It_keeps_at_most_its_capacity_dropping_the_oldest()
    {
        var names = new PersonSignInNames();
        for (var i = 1; i <= PersonSignInNames.Capacity + 1; i++)
        {
            names.Learn($"5a3c1e00-0000-4000-8000-{i:D12}", $"p{i}@example.test");
        }

        await Assert.That(names.Count).IsEqualTo(PersonSignInNames.Capacity);
        await Assert.That(names.Find("5a3c1e00-0000-4000-8000-000000000001")).IsNull();
        await Assert.That(names.Find($"5a3c1e00-0000-4000-8000-{PersonSignInNames.Capacity + 1:D12}")).IsNotNull();
    }

    [Test]
    public async Task Reviewers_and_the_signed_in_user_are_learned_from_the_answers_read_and_a_group_is_not()
    {
        using var fixtures = new DefaultFixtures();
        var connection = fixtures.Connection;

        await LoadPullRequests.CreatedByMeAsync(connection, CancellationToken.None);
        await connection.Core.GetConnectionDataAsync(CancellationToken.None);

        await Assert.That(connection.SignInNames.Find(Noor)).IsEqualTo("noor@example.test");
        await Assert.That(connection.SignInNames.Find(Ivo)).IsEqualTo("ivo@example.test");
        await Assert.That(connection.SignInNames.Find(DefaultFixtures.Me.ToString())).IsEqualTo("alex.example@example.test");
        await Assert.That(connection.SignInNames.Find(Team)).IsNull();
        await Assert.That(fixtures.Requests.Any(r => r.Contains("vssps", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    public async Task A_card_gets_the_sign_in_name_only_when_carried_never_a_groups_and_knows_the_signed_in_user()
    {
        using var test = new AvatarSourceSetup();
        test.Connection.SignInNames.Learn(Noor, "noor@example.test");
        test.Connection.SignInNames.Learn(Team, "team@example.test");

        var noor = test.Source.Facts(new PersonKey(Noor, "Noor Sample"));
        var ivo = test.Source.Facts(new PersonKey(Ivo, "Ivo Sample"));
        var team = test.Source.Facts(new PersonKey(Team, "Team", IsGroup: true));
        var nameOnly = test.Source.Facts(PersonKey.NameOnly("Build"));

        await Assert.That(noor).IsEqualTo(new PersonFacts("noor@example.test", false));
        await Assert.That(ivo).IsEqualTo(PersonFacts.None);
        await Assert.That(team.SignInName).IsNull();
        await Assert.That(nameOnly).IsEqualTo(PersonFacts.None);
        await Assert.That(test.Routes.Requests).IsEmpty();
    }

    [Test]
    public async Task The_signed_in_user_is_marked_as_me()
    {
        using var fixtures = new DefaultFixtures();
        using var source = new AvatarSource(() => fixtures.Connection, fixtures.Snapshots, fixtures.Time, AvatarSourceSetup.Decode);

        await Assert.That(source.Facts(new PersonKey(DefaultFixtures.Me.ToString().ToUpperInvariant(), "Alex Example")).IsMe).IsTrue();
        await Assert.That(source.Facts(new PersonKey(Noor, "Noor Sample")).IsMe).IsFalse();
    }
}
