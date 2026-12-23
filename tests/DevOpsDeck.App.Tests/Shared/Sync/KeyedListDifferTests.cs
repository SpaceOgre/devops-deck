using System.Collections.ObjectModel;
using System.Collections.Specialized;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.App.Tests.Shared.Sync;

public class KeyedListDifferTests
{
    [Test]
    public async Task Adds_removes_moves_and_updates_in_place()
    {
        var target = Rows("a", "b", "c", "d");
        var b = target[1];
        var events = Watch(target);

        KeyedListDiffer.Apply(target, [Data("c", "C2"), Data("b"), Data("e")], r => r.Id, d => d.Id, Create, (r, d) => r.Title = d.Title);

        await Assert.That(target.Select(r => r.Id)).IsEquivalentTo(["c", "b", "e"], TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(target[1]).IsSameReferenceAs(b);
        await Assert.That(target[0].Title).IsEqualTo("C2");
        await Assert.That(events).DoesNotContain(NotifyCollectionChangedAction.Reset);
    }

    [Test]
    public async Task The_same_list_changes_nothing()
    {
        var target = Rows("a", "b", "c");
        var events = Watch(target);

        KeyedListDiffer.Apply(target, [Data("a"), Data("b"), Data("c")], r => r.Id, d => d.Id, Create, (r, d) => r.Title = d.Title);

        await Assert.That(events).IsEmpty();
    }

    [Test]
    public async Task An_empty_target_is_filled_and_an_empty_source_clears()
    {
        var target = new ObservableCollection<Row>();

        KeyedListDiffer.Apply(target, [Data("a"), Data("b")], r => r.Id, d => d.Id, Create, (r, d) => r.Title = d.Title);
        await Assert.That(target.Select(r => r.Id)).IsEquivalentTo(["a", "b"], TUnit.Assertions.Enums.CollectionOrdering.Matching);

        KeyedListDiffer.Apply(target, Array.Empty<Item>(), r => r.Id, d => d.Id, Create, (r, d) => r.Title = d.Title);
        await Assert.That(target).IsEmpty();
    }

    [Test]
    public async Task A_new_row_is_updated_before_it_is_put_in()
    {
        var target = Rows("a");
        var titles = new List<string>();
        target.CollectionChanged += (_, e) => titles.AddRange(e.NewItems!.Cast<Row>().Select(r => r.Title));

        KeyedListDiffer.ApplyRows(target, [Data("a", "A2"), Data("b", "B")], r => r.Id, d => d.Id, id => new Row(id), (r, d) => r.Title = d.Title);

        await Assert.That(titles).IsEquivalentTo(["B"]);
        await Assert.That(target[0].Title).IsEqualTo("A2");
    }

    [Test]
    public async Task Duplicate_keys_are_refused()
    {
        var target = Rows("a");

        await Assert.That(() => KeyedListDiffer.Apply(target, [Data("x"), Data("x")], r => r.Id, d => d.Id, Create, (_, _) => { }))
            .Throws<ArgumentException>();
    }

    [Test]
    [Arguments(1)]
    [Arguments(2)]
    [Arguments(3)]
    [Arguments(4)]
    [Arguments(5)]
    public async Task Any_shuffle_ends_in_the_source_order(int seed)
    {
        var random = new Random(seed);
        var target = Rows([.. Enumerable.Range(0, 30).Select(i => $"k{i}")]);
        var source = Enumerable.Range(0, 40)
            .Where(_ => random.Next(3) > 0)
            .Select(i => Data($"k{i}", $"t{random.Next(5)}"))
            .OrderBy(_ => random.Next())
            .ToList();
        var originals = target.ToDictionary(r => r.Id);

        KeyedListDiffer.Apply(target, source, r => r.Id, d => d.Id, Create, (r, d) => r.Title = d.Title);

        await Assert.That(target.Select(r => r.Id)).IsEquivalentTo(source.Select(d => d.Id), TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(target.Select(r => r.Title)).IsEquivalentTo(source.Select(d => d.Title), TUnit.Assertions.Enums.CollectionOrdering.Matching);
        foreach (var row in target.Where(r => originals.ContainsKey(r.Id)))
        {
            await Assert.That(row).IsSameReferenceAs(originals[row.Id]);
        }
    }

    [Test]
    public async Task Immutable_items_are_replaced_only_when_they_changed()
    {
        var target = new ObservableCollection<Item>([new("a", "A"), new("b", "B")]);
        var events = Watch(target);

        KeyedListDiffer.Apply(target, [new Item("a", "A"), new Item("b", "B2")], i => i.Id);

        await Assert.That(target[1].Title).IsEqualTo("B2");
        await Assert.That(events).IsEquivalentTo([NotifyCollectionChangedAction.Replace]);
    }

    private static Item Data(string id, string? title = null) => new(id, title ?? id.ToUpperInvariant());

    private static Row Create(Item item) => new(item.Id) { Title = item.Title };

    private static ObservableCollection<Row> Rows(params string[] ids) => new(ids.Select(id => new Row(id) { Title = id.ToUpperInvariant() }));

    private static List<NotifyCollectionChangedAction> Watch<T>(ObservableCollection<T> collection)
    {
        var events = new List<NotifyCollectionChangedAction>();
        collection.CollectionChanged += (_, e) => events.Add(e.Action);
        return events;
    }

    private sealed class Row(string id)
    {
        public string Id { get; } = id;

        public string Title { get; set; } = string.Empty;
    }
}
