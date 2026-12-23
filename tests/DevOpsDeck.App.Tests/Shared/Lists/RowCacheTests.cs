using DevOpsDeck.App.Shared.Lists;

namespace DevOpsDeck.App.Tests.Shared.Lists;

public class RowCacheTests
{
    [Test]
    public async Task A_row_is_made_once_and_kept_until_its_key_is_gone()
    {
        var made = new List<string>();
        var rows = new RowCache<string, object>(StringComparer.OrdinalIgnoreCase);
        object Make(string key)
        {
            made.Add(key);
            return new object();
        }

        var a = rows.Get("a", Make);
        rows.Get("b", Make);

        // The keys kept are compared as the rows' are.
        rows.Keep(["A"]);
        await Assert.That(rows.Get("a", Make)).IsSameReferenceAs(a);
        await Assert.That(rows.Count).IsEqualTo(1);
        await Assert.That(rows.TryGetValue("b", out _)).IsFalse();
        await Assert.That(made).IsEquivalentTo(["a", "b"]);
    }
}
