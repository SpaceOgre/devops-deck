using DevOpsDeck.Phone.Fixtures;
using DevOpsDeck.Phone.Storage;
using DevOpsDeck.Phone.Tests.Support;
using Microsoft.Extensions.Time.Testing;

namespace DevOpsDeck.Phone.Tests.Storage;

public sealed class KeptTextsTests : IDisposable
{
    private const string Secret = "an invented comment to look for";

    private static readonly Guid _me = Guid.Parse("5a3c1e00-0000-4000-8000-000000000001");
    private static readonly KeptFor _item = new("https://dev.azure.com/fabrikam-sample/", _me, Guid.Empty, CommentOn.WorkItem, 4101);

    private readonly string _folder = Directory.CreateTempSubdirectory("devopsdeck-phone-").FullName;
    private readonly InventedKeys _keys = new();
    private readonly FakeTimeProvider _time = new();

    private string File => Path.Combine(_folder, "comments");

    [Test]
    public async Task One_is_there_at_the_next_start_and_in_no_file_as_it_is()
    {
        var texts = Open();
        texts.Keep(_item, new KeptText(Secret, MayHaveBeenSent: true));
        await Assert.That(texts.Flush()).IsTrue();
        await Assert.That(PlainText.Find(_folder, Secret)).Satisfies(f => f is { Found.Count: 0, Read: 1 });

        var next = Open();
        await Assert.That(next.Find(_item)).IsNull();
        await next.LoadAsync();
        await Assert.That(next.Find(_item)).IsEqualTo(new KeptText(Secret, MayHaveBeenSent: true));
        await Assert.That(next.Find(_item with { On = CommentOn.PullRequest })).IsNull();
    }

    /// <summary>What the version before people were suggested wrote: all of it is there, and names nobody.</summary>
    [Test]
    public async Task One_of_the_version_before_people_were_kept_is_read()
    {
        var old = $$$"""[{"For":{"Organisation":"{{{_item.Organisation}}}","User":"{{{_me}}}","ProjectId":"{{{Guid.Empty}}}","On":0,"Id":4101},"Text":{"Text":"{{{Secret}}}","MayHaveBeenSent":true}}]""";
        new EncryptedFile(File, _keys, "devopsdeck-comments").Write("comments that are not sent", System.Text.Encoding.UTF8.GetBytes(old));
        var texts = Open();
        await texts.LoadAsync();
        await Assert.That(texts.Find(_item)).IsEqualTo(new KeptText(Secret, MayHaveBeenSent: true));
        await Assert.That(texts.Find(_item)!.People).IsEmpty();
    }

    [Test]
    public async Task One_on_a_kind_of_thing_it_does_not_know_is_as_not_kept_and_the_others_are_read()
    {
        var one = $$$"""{"For":{"Organisation":"{{{_item.Organisation}}}","User":"{{{_me}}}","ProjectId":"{{{Guid.Empty}}}","On":99,"Id":4101},"Text":{"Text":"gone"}}""";
        var other = one.Replace("\"On\":99", "\"On\":0", StringComparison.Ordinal).Replace("gone", Secret, StringComparison.Ordinal);
        new EncryptedFile(File, _keys, "devopsdeck-comments").Write("comments that are not sent", System.Text.Encoding.UTF8.GetBytes($"[{one},{other}]"));

        var texts = Open();
        await texts.LoadAsync();

        await Assert.That(texts.Find(_item)!.Text).IsEqualTo(Secret);
        await Assert.That(texts.Find(_item with { On = (CommentOn)99 })).IsNull();
    }

    [Test]
    public async Task It_is_written_by_itself_a_moment_after_the_first_change()
    {
        var written = new TaskCompletionSource();
        _keys.Made = written.SetResult;
        var texts = Open();
        texts.Keep(_item, new KeptText("a"));
        texts.Keep(_item, new KeptText(Secret));
        await Assert.That(System.IO.File.Exists(File)).IsFalse();
        _time.Advance(KeptTexts.SaveAfter);
        await written.Task.WaitAsync(TimeSpan.FromSeconds(30));

        // Waits until that is done, and writes nothing more: the key would be made twice.
        await Assert.That(texts.Flush()).IsTrue();
        var next = Open();
        await next.LoadAsync();
        await Assert.That(next.Find(_item)!.Text).IsEqualTo(Secret);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Emptied_or_sent_it_leaves_no_file_and_no_key(bool isEmptied)
    {
        var texts = Open();
        texts.Keep(_item, new KeptText(Secret));
        _ = texts.Flush();
        texts.Keep(_item, isEmptied ? new KeptText(string.Empty) : null);
        await Assert.That(texts.Flush()).IsTrue();
        await Assert.That(Directory.GetFiles(_folder)).IsEmpty();
        await Assert.That(_keys.Names).IsEmpty();
    }

    [Test]
    public async Task Turned_off_it_is_in_memory_only()
    {
        var texts = Open();
        texts.Keep(_item, new KeptText(Secret));
        _ = texts.Flush();
        texts.Turn(false);
        await Assert.That(Directory.GetFiles(_folder)).IsEmpty();
        await Assert.That(texts.Find(_item)!.Text).IsEqualTo(Secret);
        texts.Keep(_item, new KeptText(Secret + "!"));
        await Assert.That(texts.Flush()).IsTrue();
        await Assert.That(Directory.GetFiles(_folder)).IsEmpty();

        texts.Turn(true);
        await Assert.That(Directory.GetFiles(_folder)).IsEquivalentTo([File]);

        // A start without them deletes what an earlier one could not.
        _ = Open(isOn: false);
        await Assert.That(Directory.GetFiles(_folder)).IsEmpty();
    }

    /// <summary>The phone is locked: what is in the file is not lost to what is written meanwhile, and both are there later.</summary>
    [Test]
    public async Task A_file_that_cannot_be_read_just_now_is_not_written_over()
    {
        var first = Open();
        first.Keep(_item, new KeptText(Secret));
        _ = first.Flush();

        _keys.AreClosed = true;
        var texts = Open();
        await texts.LoadAsync();
        texts.Keep(_item with { Id = 4102 }, new KeptText("another"));
        await Assert.That(texts.Flush()).IsFalse();
        _keys.AreClosed = false;
        await Assert.That(texts.Flush()).IsTrue();
        await Assert.That(texts.Find(_item)!.Text).IsEqualTo(Secret);

        var next = Open();
        await next.LoadAsync();
        await Assert.That(next.Find(_item)!.Text).IsEqualTo(Secret);
        await Assert.That(next.Find(_item with { Id = 4102 })!.Text).IsEqualTo("another");
    }

    /// <summary>The same item was written on before its file could be read: the newer text wins, and the warning stays.</summary>
    [Test]
    public async Task What_may_have_been_sent_still_counts_for_a_newer_text()
    {
        var first = Open();
        first.Keep(_item, new KeptText(Secret, MayHaveBeenSent: true));
        _ = first.Flush();
        var texts = Open();
        texts.Keep(_item, new KeptText("newer"));
        await texts.LoadAsync();
        await Assert.That(texts.Find(_item)).IsEqualTo(new KeptText("newer", MayHaveBeenSent: true));
    }

    /// <summary>The token became another person's while the file could not be read: what was in it goes when it can.</summary>
    [Test]
    public async Task Another_persons_go_also_from_a_file_that_is_read_later()
    {
        var first = Open();
        first.Keep(_item, new KeptText(Secret));
        _ = first.Flush();
        _keys.AreClosed = true;
        var texts = Open();
        texts.KeepOnlyOf(_item.Organisation, Guid.NewGuid());
        await Assert.That(Directory.GetFiles(_folder)).IsEquivalentTo([File]);
        _keys.AreClosed = false;
        await texts.LoadAsync();
        await Assert.That(texts.Find(_item)).IsNull();
        await Assert.That(texts.Flush()).IsTrue();
        await Assert.That(Directory.GetFiles(_folder)).IsEmpty();
    }

    /// <summary>Never by itself: only when the person says so is a file given up that may be readable later.</summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task What_cannot_be_read_is_given_up_only_when_told(bool canBeReadAfterAll)
    {
        var first = Open();
        first.Keep(_item, new KeptText(Secret));
        _ = first.Flush();
        var other = _item with { Id = 4102 };
        _keys.AreClosed = true;
        var texts = Open();
        texts.Keep(other, new KeptText("newer"));
        await Assert.That(texts.Flush()).IsFalse();
        await Assert.That(texts.IsUnreadable).IsTrue();
        _keys.AreClosed = !canBeReadAfterAll;
        texts.GiveUpStored();
        _keys.AreClosed = false;
        await Assert.That(texts.IsUnreadable).IsFalse();
        await Assert.That(texts.Flush()).IsTrue();
        var next = Open();
        await next.LoadAsync();
        await Assert.That(next.Find(other)!.Text).IsEqualTo("newer");
        await Assert.That(next.Find(_item)?.Text).IsEqualTo(canBeReadAfterAll ? Secret : null);
    }

    /// <summary>What was emptied or sent before the file could be read does not come back from it.</summary>
    [Test]
    public async Task What_was_sent_meanwhile_stays_away()
    {
        var first = Open();
        first.Keep(_item, new KeptText(Secret));
        _ = first.Flush();
        var texts = Open();
        texts.Keep(_item, null);
        await texts.LoadAsync();
        await Assert.That(texts.Find(_item)).IsNull();
        await Assert.That(texts.Flush()).IsTrue();
        await Assert.That(Directory.GetFiles(_folder)).IsEmpty();
    }

    [Test]
    public async Task Without_its_key_it_begins_anew()
    {
        var first = Open();
        first.Keep(_item, new KeptText(Secret));
        _ = first.Flush();
        _keys.Forget();
        var texts = Open();
        await texts.LoadAsync();
        await Assert.That(texts.Find(_item)).IsNull();
        texts.Keep(_item, new KeptText("new"));
        await Assert.That(texts.Flush()).IsTrue();
    }

    [Test]
    public async Task Another_person_gets_none_and_the_same_one_keeps_them_in_another_project()
    {
        var texts = Open();
        var other = _item with { ProjectId = Guid.NewGuid() };
        texts.Keep(_item, new KeptText(Secret));
        texts.Keep(other, new KeptText("other"));
        texts.KeepOnlyOf(_item.Organisation, _me);
        await Assert.That(texts.Find(_item)).IsNotNull();
        await Assert.That(texts.Find(other)).IsNotNull();
        texts.KeepOnlyOf(_item.Organisation, Guid.NewGuid());
        await Assert.That(texts.Find(_item)).IsNull();
        await Assert.That(Directory.GetFiles(_folder)).IsEmpty();
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private KeptTexts Open(bool isOn = true) => new(File, _keys, _time, isOn);
}
