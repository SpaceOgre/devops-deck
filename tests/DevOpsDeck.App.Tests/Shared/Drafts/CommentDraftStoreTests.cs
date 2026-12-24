using DevOpsDeck.App.Shared.Drafts;
using DevOpsDeck.App.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace DevOpsDeck.App.Tests.Shared.Drafts;

/// <summary>The drafts on disk: never lost, and never ready to be sent again while one may have arrived.</summary>
public sealed class CommentDraftStoreTests : IDisposable
{
    private const string Organisation = "https://dev.azure.com/sample/";
    private static readonly Guid _repository = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private readonly TempFolder _folder = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero));
    private readonly MemoryLog _log = new();

    public void Dispose() => _folder.Dispose();

    [Test]
    public async Task What_was_saved_is_there_after_a_restart()
    {
        var draft = Draft("Why **three** retries?") with
        {
            Kind = CommentDraftKind.Line,
            Lines = new DraftLines("/src/A.cs", false, 42, 1, 43, 9, 3, 1, 4, "one\ntwo", IsUnique: true),
            Mentions = [new DraftMention(4, Guid.NewGuid(), "Ada Sample")],
        };
        Open().Save(draft);

        await Assert.That(Open().All.Single()).IsEquivalentTo(draft);
        await Assert.That(Open().Problem).IsNull();
    }

    [Test]
    public async Task Drafts_are_kept_apart_by_pull_request_repository_and_organisation()
    {
        var store = new CommentDraftStore(_folder.Path, _time, _log);
        var drafts = store.For(Organisation);
        drafts.Save(Draft("one"));
        drafts.Save(Draft("two") with { PullRequestId = 4822 });
        drafts.Save(Draft("three") with { RepositoryId = Guid.NewGuid(), Project = "Other project" });
        store.For("https://dev.azure.com/other/").Save(Draft("four"));

        await Assert.That(drafts.On(null, _repository, 4821).Single().Text).IsEqualTo("one");
        await Assert.That(drafts.On(null, _repository, 4822).Single().Text).IsEqualTo("two");
        await Assert.That(drafts.All.Count).IsEqualTo(3);
        await Assert.That(store.For("https://dev.azure.com/other/").All.Single().Text).IsEqualTo("four");
        await Assert.That(ReferenceEquals(drafts, store.For(Organisation.ToUpperInvariant()))).IsTrue();
    }

    [Test]
    public async Task A_draft_edited_keeps_its_place()
    {
        var first = Draft("one");
        var drafts = Open();
        drafts.Save(first);
        drafts.Save(Draft("two"));
        drafts.Save(first with { Text = "one, again" });

        await Assert.That(string.Join("|", drafts.All.Select(d => d.Text))).IsEqualTo("one, again|two");
    }

    [Test]
    public async Task Being_sent_is_on_disk_before_the_request_and_reads_as_unknown_after_a_crash()
    {
        var draft = Draft("text");
        var drafts = Open();
        drafts.Save(draft);

        await Assert.That(drafts.BeginSending(draft.Id, "sent text", onFile: false)?.State).IsEqualTo(CommentDraftState.Sending);

        // The app closed here: another run reads the file.
        var after = Open();
        var found = after.All.Single();
        await Assert.That(found.State).IsEqualTo(CommentDraftState.Unknown);
        await Assert.That(found.Text).IsEqualTo("text");
        await Assert.That(found.Sends.Single().Text).IsEqualTo("sent text");
        await Assert.That(found.Sends.Single().At).IsEqualTo(_time.GetUtcNow());
        await Assert.That(after.BeginSending(draft.Id, "sent text", onFile: false)).IsNull();
        await Assert.That(after.All.Single().State).IsEqualTo(CommentDraftState.Unknown);
    }

    [Test]
    public async Task Nothing_changes_a_draft_while_it_is_being_sent()
    {
        var draft = Draft("text");
        var drafts = Open();
        drafts.Save(draft);
        drafts.BeginSending(draft.Id, "text", onFile: false);

        await Assert.That(drafts.BeginSending(draft.Id, "text", onFile: false)).IsNull();
        await Assert.That(() => drafts.Save(draft)).Throws<DraftsNotSavedException>();
        await Assert.That(() => drafts.Discard(draft.Id)).Throws<DraftsNotSavedException>();
        await Assert.That(drafts.All.Single().State).IsEqualTo(CommentDraftState.Sending);
    }

    [Test]
    public async Task An_answer_settles_the_draft_on_disk()
    {
        Guid[] ids = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];
        var drafts = Open();
        foreach (var id in ids)
        {
            drafts.Save(Draft("text") with { Id = id });
            drafts.BeginSending(id, "text", onFile: true);
        }

        drafts.Published(ids[0]);
        drafts.Refused(ids[1], "The thread was deleted.");
        drafts.Unanswered(ids[2]);

        foreach (var seen in (ConnectionDrafts[])[drafts, Open()])
        {
            await Assert.That(seen.Find(ids[0])).IsNull();
            await Assert.That(seen.Find(ids[1])!.State).IsEqualTo(CommentDraftState.Kept);
            await Assert.That(seen.Find(ids[1])!.Refusal).IsEqualTo("The thread was deleted.");
            await Assert.That(seen.Find(ids[1])!.Sends).IsEmpty();
            await Assert.That(seen.Find(ids[2])!.State).IsEqualTo(CommentDraftState.Unknown);
            await Assert.That(seen.Find(ids[2])!.Sends.Single().OnFile).IsTrue();
        }
    }

    [Test]
    public async Task An_unclear_sending_stays_known_through_later_ones()
    {
        var draft = Draft("text");
        var drafts = Open();
        drafts.Save(draft);
        drafts.BeginSending(draft.Id, "first", onFile: false);
        drafts.Unanswered(draft.Id);
        drafts.Save(drafts.All.Single() with { State = CommentDraftState.Kept });
        drafts.BeginSending(draft.Id, "second", onFile: false);
        drafts.Refused(draft.Id, "Too many requests.");
        await Assert.That(Open().All.Single().Sends.Select(s => s.Text)).IsEquivalentTo(["first"]);

        drafts.BeginSending(draft.Id, "third", onFile: false);
        drafts.Unanswered(draft.Id);
        await Assert.That(string.Join("|", Open().All.Single().Sends.Select(s => s.Text))).IsEqualTo("first|third");
    }

    [Test]
    public async Task Each_person_has_their_own()
    {
        var (me, other) = (Guid.NewGuid(), Guid.NewGuid());
        var drafts = Open();
        drafts.Save(Draft("mine") with { AuthorId = me });
        drafts.Save(Draft("theirs") with { AuthorId = other });
        drafts.Save(Draft("not known whose"));

        await Assert.That(string.Join("|", drafts.On(me, _repository, 4821).Select(d => d.Text))).IsEqualTo("mine|not known whose");
        await Assert.That(string.Join("|", drafts.On(other, _repository, 4821).Select(d => d.Text))).IsEqualTo("theirs|not known whose");
        await Assert.That(string.Join("|", drafts.On(null, _repository, 4821).Select(d => d.Text))).IsEqualTo("not known whose");
        await Assert.That(Open().All.Count).IsEqualTo(3);
    }

    [Test]
    [Arguments("not json at all")]
    [Arguments("")]
    [Arguments("null")]
    [Arguments("{\"version\":1}")]
    [Arguments("{\"version\":1,\"drafts\":[{\"text\":\"half a draft\"}]}")]
    [Arguments("{\"version\":1,\"drafts\":[null]}")]
    public async Task A_file_that_cannot_be_read_is_set_aside_whole(string broken)
    {
        var path = FilePath();
        await File.WriteAllTextAsync(path, broken);
        var drafts = Open();

        await Assert.That(drafts.All).IsEmpty();
        await Assert.That(drafts.Problem!).Contains("could not be read");
        drafts.Save(Draft("new"));

        var aside = Directory.GetFiles(_folder.Path).Single(f => f != path);
        await Assert.That(await File.ReadAllTextAsync(aside)).IsEqualTo(broken);
        await Assert.That(drafts.Problem!).Contains(aside);
        await Assert.That(drafts.HasSetAside).IsTrue();
        await Assert.That(Open().All.Single().Text).IsEqualTo("new");
        await Assert.That(_log.ToString()).DoesNotContain(_folder.Path);
    }

    [Test]
    [Arguments("{\"version\":2,\"drafts\":[]}")]
    [Arguments("{\"version\":2,\"drafts\":{\"another\":\"shape\"}}")]
    public async Task A_newer_versions_file_is_left_as_it_is(string newer)
    {
        await File.WriteAllTextAsync(FilePath(), newer);
        var drafts = Open();

        await Assert.That(drafts.Problem!).Contains("newer version");
        await Assert.That(() => drafts.Save(Draft("new"))).Throws<DraftsNotSavedException>();
        await Assert.That(drafts.All).IsEmpty();
        await Assert.That(await File.ReadAllTextAsync(FilePath())).IsEqualTo(newer);
        await Assert.That(Directory.GetFiles(_folder.Path).Length).IsEqualTo(1);
    }

    [Test]
    public async Task A_save_that_does_not_reach_the_disk_says_so_and_changes_nothing()
    {
        var draft = Draft("one");
        var drafts = Open();
        drafts.Save(draft);
        using (Blocked())
        {
            await Assert.That(() => drafts.Save(Draft("two"))).Throws<DraftsNotSavedException>();
            await Assert.That(() => drafts.Discard(draft.Id)).Throws<DraftsNotSavedException>();
            await Assert.That(() => drafts.BeginSending(draft.Id, "one", onFile: false)).Throws<DraftsNotSavedException>();
        }

        await Assert.That(drafts.All.Single()).IsEquivalentTo(draft);
        await Assert.That(Open().All.Single()).IsEquivalentTo(draft);

        // Not left as being sent either: it can go out once the disk takes the mark.
        await Assert.That(drafts.BeginSending(draft.Id, "one", onFile: false)).IsNotNull();
    }

    [Test]
    public async Task An_answer_the_disk_did_not_take_holds_in_this_run_and_is_unknown_in_the_next()
    {
        var draft = Draft("one");
        var drafts = Open();
        drafts.Save(draft);
        drafts.BeginSending(draft.Id, "one", onFile: false);
        using (Blocked())
        {
            drafts.Published(draft.Id);
        }

        await Assert.That(drafts.All).IsEmpty();
        var next = Open();
        await Assert.That(next.All.Single().State).IsEqualTo(CommentDraftState.Unknown);

        // The other run wrote the file: this one still knows that the draft arrived.
        next.Save(Draft("two"));
        await Assert.That(drafts.All.Single().Text).IsEqualTo("two");
        drafts.Save(Draft("three"));
        await Assert.That(string.Join("|", Open().All.Select(d => d.Text))).IsEqualTo("two|three");
    }

    [Test]
    public async Task Two_windows_of_the_app_see_each_others_drafts()
    {
        var (one, two) = (Open(), Open());
        one.Save(Draft("one"));
        two.Save(Draft("two"));
        one.Save(Draft("three"));

        await Assert.That(string.Join("|", two.All.Select(d => d.Text))).IsEqualTo("one|two|three");
    }

    [Test]
    public async Task A_file_someone_deleted_does_not_take_the_drafts_in_memory()
    {
        var drafts = Open();
        drafts.Save(Draft("one"));
        File.Delete(FilePath());
        drafts.Save(Draft("two"));

        await Assert.That(Open().All.Count).IsEqualTo(2);
    }

    [Test]
    public async Task Deleting_a_connections_drafts_leaves_the_other_connections()
    {
        await File.WriteAllTextAsync(FilePath(), "broken");
        var store = new CommentDraftStore(_folder.Path, _time, _log);
        store.For(Organisation).Save(Draft("one"));
        store.For("https://dev.azure.com/other/").Save(Draft("two"));

        await Assert.That(store.For(Organisation).DeleteAll()).IsTrue();

        await Assert.That(store.For(Organisation).All).IsEmpty();
        await Assert.That(store.For(Organisation).Problem).IsNull();
        await Assert.That(Directory.GetFiles(_folder.Path).Length).IsEqualTo(1);
        await Assert.That(new CommentDraftStore(_folder.Path, _time, _log).For("https://dev.azure.com/other/").All.Count).IsEqualTo(1);
    }

    [Test]
    public async Task A_change_is_told_once()
    {
        var drafts = Open();
        var told = 0;
        drafts.Changed += (_, _) => told++;
        var draft = Draft("one");
        drafts.Save(draft);
        drafts.Discard(draft.Id);
        drafts.Discard(draft.Id);

        await Assert.That(told).IsEqualTo(2);
    }

    private ConnectionDrafts Open() => new CommentDraftStore(_folder.Path, _time, _log).For(Organisation);

    // Where the store writes this connection's file, learned from the store itself.
    private string FilePath()
    {
        if (Directory.GetFiles(_folder.Path) is [var only])
        {
            return only;
        }

        var drafts = Open();
        var draft = Draft("find the name");
        drafts.Save(draft);
        return Directory.GetFiles(_folder.Path).Single();
    }

    // A folder where the temporary file goes: no write can succeed, on any system.
    private Unblock Blocked()
    {
        var folder = FilePath() + ".tmp";
        Directory.CreateDirectory(folder);
        return new Unblock(folder);
    }

    private sealed record Unblock(string Folder) : IDisposable
    {
        public void Dispose() => Directory.Delete(Folder);
    }

    private static CommentDraft Draft(string text) => new()
    {
        Id = Guid.NewGuid(),
        Project = "Sample",
        RepositoryId = _repository,
        PullRequestId = 4821,
        Kind = CommentDraftKind.New,
        Text = text,
        SavedAt = new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero),
    };
}
