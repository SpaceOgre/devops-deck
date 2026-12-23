using Avalonia.Controls;
using Avalonia.Threading;
using DevOpsDeck.App.Features.PullRequests;
using DevOpsDeck.App.Shared.Connection;
using DevOpsDeck.App.Shared.Design.Controls;
using DevOpsDeck.App.Shared.People;
using DevOpsDeck.App.Tests.Support;
using DevOpsDeck.App.UiTests.Support;

namespace DevOpsDeck.App.UiTests.Shared.People;

/// <summary>
/// <see cref="PersonDescriptors"/>: a connection learns people's subject descriptors from every answer it reads, ids
/// compared as GUIDs, bounded, fresh with each connection; a person sent without one takes the learned one, and an avatar
/// already on screen shows the picture once it is learned. No request is made for it.
/// </summary>
public class PersonDescriptorsTests
{
    private const string Ivo = "5a3c1e00-0000-4000-8000-000000000012";
    private const string IvoDescriptor = "aad.N2IxZDJlMDAtMDAwMC00MDAwLTkwMDAtMDAwMDAwMDAwMDEy";
    private const string Rui = "5a3c1e00-0000-4000-8000-000000000016";
    private const string RuiDescriptor = "aad.N2IxZDJlMDAtMDAwMC00MDAwLTkwMDAtMDAwMDAwMDAwMDE2";

    private static readonly byte[] _png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

    [Test]
    public async Task Ids_match_ignoring_case_and_only_a_sent_descriptor_is_kept()
    {
        var known = new PersonDescriptors();
        var raised = new List<string>();
        known.Learned += (_, id) => raised.Add(id);

        known.Learn(Ivo.ToUpperInvariant(), IvoDescriptor);
        known.Learn(Ivo, IvoDescriptor);
        known.Learn("not-a-guid", "aad.x");
        known.Learn(Guid.Empty.ToString(), "aad.x");
        known.Learn(Rui, " ");
        known.Learn(Rui, null);

        await Assert.That(known.Find(Ivo)).IsEqualTo(IvoDescriptor);
        await Assert.That(known.Find("{" + Ivo.ToUpperInvariant() + "}")).IsEqualTo(IvoDescriptor);
        await Assert.That(known.Find(Rui)).IsNull();
        await Assert.That(known.Count).IsEqualTo(1);
        await Assert.That(raised).IsEquivalentTo([Ivo]);

        known.Learn(Ivo, "aad.changed");
        await Assert.That(known.Find(Ivo)).IsEqualTo("aad.changed");
        await Assert.That(raised).Count().IsEqualTo(2);
    }

    [Test]
    public async Task Fill_gives_the_learned_descriptor_only_to_a_person_without_one()
    {
        var known = new PersonDescriptors();
        known.Learn(Ivo, IvoDescriptor);

        var bare = new PersonKey(Ivo.ToUpperInvariant(), "Ivo Sample");
        await Assert.That(known.Fill(bare).Descriptor).IsEqualTo(IvoDescriptor);
        await Assert.That(known.Fill(bare).HasPicture).IsTrue();

        var sent = bare with { Descriptor = "aad.sent" };
        await Assert.That(known.Fill(sent)).IsSameReferenceAs(sent);

        var nobody = new PersonKey(Rui, "Rui Sample");
        await Assert.That(known.Fill(nobody)).IsSameReferenceAs(nobody);

        var nameOnly = new PersonKey(null, "Ivo Sample");
        await Assert.That(known.Fill(nameOnly)).IsSameReferenceAs(nameOnly);
    }

    [Test]
    public async Task It_keeps_at_most_its_capacity_dropping_the_oldest()
    {
        var known = new PersonDescriptors();
        for (var i = 1; i <= PersonDescriptors.Capacity + 1; i++)
        {
            known.Learn($"5a3c1e00-0000-4000-8000-{i:D12}", "aad.P" + i);
        }

        await Assert.That(known.Count).IsEqualTo(PersonDescriptors.Capacity);
        await Assert.That(known.Find("5a3c1e00-0000-4000-8000-000000000001")).IsNull();
        await Assert.That(known.Find($"5a3c1e00-0000-4000-8000-{PersonDescriptors.Capacity + 1:D12}")).IsEqualTo("aad.P" + (PersonDescriptors.Capacity + 1));

        known.Clear();
        await Assert.That(known.Count).IsEqualTo(0);
    }

    [Test]
    public async Task A_reviewer_sent_without_a_descriptor_takes_the_one_another_payload_sent()
    {
        using var fixtures = new DefaultFixtures();

        var list = await LoadPullRequests.CreatedByMeAsync(fixtures.Connection, CancellationToken.None);
        var ivo = list.Items.Single(p => p.Id == 4821).Reviewers.Single(r => r.Name == "Ivo Sample");

        // The fixture sends Ivo Sample without a descriptor as a reviewer of !4821, and with one elsewhere in the list.
        await Assert.That(ivo.Descriptor).IsNull();
        await Assert.That(fixtures.Connection.Descriptors.Find(Ivo)).IsEqualTo(IvoDescriptor);
        var person = PullRequestPresenter.Reviewers(list.Items.Single(p => p.Id == 4821)).Single(r => r.Person!.Id == Ivo).Person!;
        await Assert.That(person.HasPicture).IsFalse();
        await Assert.That(fixtures.Connection.Descriptors.Fill(person).Descriptor).IsEqualTo(IvoDescriptor);
        await Assert.That(fixtures.Requests.Any(r => r.Contains("vssps", StringComparison.Ordinal))).IsFalse();
    }

    [Test]
    public async Task A_person_mention_takes_the_learned_descriptor_for_its_avatar()
    {
        using var fixtures = new DefaultFixtures();
        var list = await LoadPullRequests.CreatedByMeAsync(fixtures.Connection, CancellationToken.None);
        var pr = list.Items.Single(p => p.Id == 4821);

        var without = PullRequestMentions.People(pr, null, null).Single(p => p.Person.Id == Ivo);
        var with = PullRequestMentions.People(pr, null, null, learned: fixtures.Connection.Descriptors).Single(p => p.Person.Id == Ivo);

        await Assert.That(without.HasPicture).IsFalse();
        await Assert.That(with.HasPicture).IsTrue();
        await Assert.That(with.Person.Descriptor).IsEqualTo(IvoDescriptor);
    }

    [Test]
    public async Task Thread_identities_work_items_and_the_signed_in_user_are_learned()
    {
        using var fixtures = new DefaultFixtures();
        var connection = fixtures.Connection;

        await connection.Git.ListThreadsAsync(connection.Project, Guid.Parse("5a3c1e00-0000-4000-8000-000000000501"), 4821, CancellationToken.None);
        var items = await connection.WorkItems.GetBatchAsync([4101, 4110], ["System.AssignedTo"], CancellationToken.None);
        var data = await connection.Core.GetConnectionDataAsync(CancellationToken.None);

        await Assert.That(connection.Descriptors.Find(Rui)).IsEqualTo(RuiDescriptor);
        foreach (var item in items)
        {
            var assignee = item.Fields!["System.AssignedTo"];
            await Assert.That(connection.Descriptors.Find(assignee.GetProperty("id").GetString()))
                .IsEqualTo(assignee.GetProperty("descriptor").GetString());
        }

        await Assert.That(connection.Descriptors.Find(data.AuthenticatedUser.Id.ToString())).IsEqualTo(data.AuthenticatedUser.SubjectDescriptor);
    }

    [Test]
    public async Task A_new_connection_on_the_same_transport_starts_empty_and_learns_on_its_own()
    {
        using var fixtures = new DefaultFixtures();
        var first = fixtures.Connection;
        await LoadPullRequests.CreatedByMeAsync(first, CancellationToken.None);
        await Assert.That(first.Descriptors.Find(Ivo)).IsNotNull();

        // What Clear stored lists does: the same transport, a new connection.
        var second = new ActiveConnection(first.Http, first.Project, first.ProjectId, first.Team, first.TeamId, first.UserId, first.Profile);
        await Assert.That(second.Descriptors.Count).IsEqualTo(0);

        first.Descriptors.Clear();
        await LoadPullRequests.CreatedByMeAsync(second, CancellationToken.None);
        await Assert.That(second.Descriptors.Find(Ivo)).IsEqualTo(IvoDescriptor);
        await Assert.That(first.Descriptors.Count).IsEqualTo(0);
    }

    [Test]
    public async Task The_avatar_source_resolves_learned_descriptors_and_says_when_one_is_learned()
    {
        using var test = new AvatarSourceSetup();
        test.Routes.Json(At(IvoDescriptor), AvatarJson(_png));
        var bare = new PersonKey(Ivo, "Ivo Sample");
        var raised = new List<string>();
        test.Source.DescriptorLearned += (_, id) => raised.Add(id);

        await Assert.That(test.Source.Resolve(bare)).IsSameReferenceAs(bare);
        await Assert.That(await test.Source.GetAsync(bare, CancellationToken.None)).IsNull();
        await Assert.That(test.Routes.Requests).IsEmpty();

        test.Connection.Descriptors.Learn(Ivo.ToUpperInvariant(), IvoDescriptor);

        await Assert.That(raised).IsEquivalentTo([Ivo]);
        await Assert.That(test.Source.Resolve(bare).Descriptor).IsEqualTo(IvoDescriptor);
        await Assert.That(await test.Source.GetAsync(bare, CancellationToken.None)).IsNotNull();
        await Assert.That(test.Source.Peek(bare)).IsNotNull();
        await Assert.That(test.Routes.Requests).Count().IsEqualTo(1);
    }

    [Test]
    public async Task An_avatar_on_screen_shows_the_picture_once_the_descriptor_is_learned()
    {
        var seen = await HeadlessApp.RunAsync(async () =>
        {
            using var test = new AvatarSourceSetup();
            test.Routes.Json(At(IvoDescriptor), AvatarJson(_png));
            var avatar = new Avatar { Person = new PersonKey(Ivo, "Ivo Sample") };
            var window = new Window { Width = 200, Height = 200, Content = avatar };
            Avatar.SetSource(window, test.Source);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            await test.Source.WhenIdleAsync();
            var before = avatar.Image;
            var requestsBefore = test.Routes.Requests.Count;

            test.Connection.Descriptors.Learn(Ivo, IvoDescriptor);
            Dispatcher.UIThread.RunJobs();
            await test.Source.WhenIdleAsync();
            Dispatcher.UIThread.RunJobs();
            var after = avatar.Image;
            window.Close();
            return (before, requestsBefore, after, requests: test.Routes.Requests.Count);
        });

        await Assert.That(seen.before).IsNull();
        await Assert.That(seen.requestsBefore).IsEqualTo(0);
        await Assert.That(seen.after).IsNotNull();
        await Assert.That(seen.requests).IsEqualTo(1);
    }

    private static string At(string descriptor) => "_apis/graph/Subjects/" + Uri.EscapeDataString(descriptor) + "/avatars";

    private static string AvatarJson(byte[] bytes) =>
        $$"""{"isAutoGenerated":false,"size":"large","value":"{{Convert.ToBase64String(bytes)}}"}""";
}
