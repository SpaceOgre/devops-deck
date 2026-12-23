using System.Text.Json.Serialization;

namespace DevOpsDeck.App.Tests.Shared.Sync;

public sealed record Item(string Id, string Title);

public sealed record ItemList(IReadOnlyList<Item> Items);

public sealed record NumberedItem(int Id);

public sealed record ItemsAsText(string Items);

[JsonSerializable(typeof(ItemList))]
[JsonSerializable(typeof(Item))]
[JsonSerializable(typeof(NumberedItem))]
[JsonSerializable(typeof(ItemsAsText))]
internal sealed partial class SyncTestJsonContext : JsonSerializerContext;
