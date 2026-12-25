using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using DevOpsDeck.App.Shared.Design.Markdown;

namespace DevOpsDeck.App.Shared.Mentions;

/// <summary>A person chosen in a message: where their <c>@Name</c> stands in the text typed.</summary>
public readonly record struct MentionRange(int Start, int Length, Guid Id, string Name)
{
    public int End => Start + Length;
}

/// <summary>What the key that is about to change the text does, so the change is placed where it happens.</summary>
public enum TextEditKind
{
    Insert,
    Backspace,
    Delete,
}

/// <summary>
/// A message being typed and the people chosen in it, as tracked ranges: the box shows <c>@Name</c>,
/// <see cref="Encode"/> gives what is sent (<c>@&lt;GUID&gt;</c>). Every change of the text goes through
/// <see cref="Update"/>: ranges before it stay, ranges after it move, a range changed inside becomes plain text. A name
/// typed by hand is never a range. Undo and redo bring back the ranges the text had, unless it has had different ones:
/// then none, since which was meant cannot be told. A cut or copied mention pasted again stays one. A wrong mention is
/// public, so in doubt a name is plain text. No Avalonia types.
/// </summary>
/// <param name="clip">What was cut or copied, shared with other texts; null: this text's alone.</param>
public sealed class MentionDraft(MentionClip? clip = null)
{
    private readonly MentionClip _clip = clip ?? new MentionClip();

    // Every state the text has left, by a hash of the text: each different set of ranges it had.
    private readonly Dictionary<string, List<MentionRange[]>> _seen = new(StringComparer.Ordinal);

    // The text a mention was chosen in, by its hash: what it was before does not speak against the choice.
    private readonly List<(string From, MentionRange Chosen)> _chosen = [];
    private string? _left;
    private List<MentionRange> _ranges = [];
    private (int Start, int End, TextEditKind Kind)? _expected;
    private bool _restoring;
    private bool _pasting;

    /// <summary>Raised after a change of the text: where, how much was removed and how much inserted.</summary>
    public event Action<int, int, int>? Edited;

    /// <summary>Raised when a mention is chosen: what is sent changed although the text did not.</summary>
    public event Action? Marked;

    public string Text { get; private set; } = string.Empty;

    /// <summary>The chosen mentions in text order, whether or not they are read as mentions where they stand.</summary>
    public IReadOnlyList<MentionRange> Ranges => _ranges;

    /// <summary>
    /// The mentions that are sent as mentions: not followed straight by a letter or a digit, and shown as a mention by
    /// the Markdown parser the preview renders with (so not in code, a link's text or a comment, and not glued to a word
    /// before it). One that is not is sent as the name shown, and counts again when the text around it is put right.
    /// </summary>
    public IReadOnlyList<MentionRange> Active
    {
        get
        {
            var candidates = _ranges
                .Where(r => r.End >= Text.Length || !(Rune.TryGetRuneAt(Text, r.End, out var next) && Rune.IsLetterOrDigit(next)))
                .ToList();
            if (candidates.Count == 0)
            {
                return [];
            }

            // The message as it would be sent, with a stand-in id for each, so two mentions of one person are told apart.
            var shown = Shown(Write(candidates, StandIn));
            return [.. candidates.Where((_, i) => shown.Contains(StandIn(default, i)))];
        }
    }

    private static Guid StandIn(MentionRange range, int index) => new(index + 1, 0x6d65, 0x6e74, 0, 0, 0, 0, 0, 0, 0, 1);

    private static HashSet<Guid> Shown(string markdown)
    {
        try
        {
            return [.. MarkdownMentions.FindPeople(markdown)];
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Text the parser gives up on (nested too deep): no mention is certain.
            return [];
        }
    }

    private string Write(List<MentionRange> ranges, Func<MentionRange, int, Guid> id)
    {
        var written = new StringBuilder(Text.Length);
        var from = 0;
        for (var i = 0; i < ranges.Count; i++)
        {
            written.Append(Text, from, ranges[i].Start - from).Append(MarkdownMentions.Written(id(ranges[i], i)));
            from = ranges[i].End;
        }

        return written.Append(Text, from, Text.Length - from).ToString();
    }

    /// <summary>The text as sent: each active mention as <c>@&lt;GUID&gt;</c>.</summary>
    public string Encode()
    {
        var active = Active;
        return active.Count == 0 ? Text : Write([.. active], (range, _) => range.Id);
    }

    /// <summary>
    /// Begins with a text that was kept and the people chosen in it. One whose place does not hold exactly their <c>@Name</c>,
    /// or that is over another, is left out: the name is then plain text.
    /// </summary>
    public void Restore(string text, IEnumerable<MentionRange> ranges)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(ranges);
        Settle(keepPaste: false);
        _seen.Clear();
        _chosen.Clear();
        _left = null;
        Text = text;
        _ranges = [];
        foreach (var range in ranges.OrderBy(r => r.Start))
        {
            var shown = "@" + range.Name;
            if (range.Id != Guid.Empty && range.Name is { Length: > 0 } && range.Length == shown.Length
                && range.Start >= (_ranges.Count == 0 ? 0 : _ranges[^1].End) && range.Start <= text.Length - shown.Length
                && text.AsSpan(range.Start, shown.Length).SequenceEqual(shown))
            {
                _ranges.Add(range);
            }
        }
    }

    /// <summary>The next change happens at this selection (or caret, when both are equal).</summary>
    public void Expect(int selectionStart, int selectionEnd, TextEditKind kind)
    {
        _expected = (Math.Min(selectionStart, selectionEnd), Math.Max(selectionStart, selectionEnd), kind);
        _restoring = false;
        _pasting = false;
    }

    /// <summary>The next change is an undo or a redo.</summary>
    public void ExpectUndoRedo()
    {
        _expected = null;
        _pasting = false;
        _restoring = true;
    }

    /// <summary>The next change is a paste over this selection.</summary>
    public void ExpectPaste(int selectionStart, int selectionEnd)
    {
        Expect(selectionStart, selectionEnd, TextEditKind.Insert);
        _pasting = true;
    }

    /// <summary>The selection is copied or cut: remembers the mentions wholly inside it, for a paste of the same text.</summary>
    public void Copy(int selectionStart, int selectionEnd)
    {
        var start = Math.Clamp(Math.Min(selectionStart, selectionEnd), 0, Text.Length);
        var end = Math.Clamp(Math.Max(selectionStart, selectionEnd), 0, Text.Length);
        _clip.Set(Text[start..end], _ranges.Where(r => r.Start >= start && r.End <= end).Select(r => r with { Start = r.Start - start }));
    }

    /// <summary>
    /// The key or click that was expected has been handled: what it did not change is no longer expected. A paste
    /// reads the clipboard after its key, so <paramref name="keepPaste"/> leaves that one waiting.
    /// </summary>
    public void Settle(bool keepPaste)
    {
        if (keepPaste && _pasting)
        {
            return;
        }

        _expected = null;
        _restoring = false;
        _pasting = false;
    }

    /// <summary>The text is now <paramref name="text"/>.</summary>
    /// <param name="text">The text.</param>
    /// <param name="caret">Where the caret is after the change, for a box whose keys are not known: a keyboard on a screen.</param>
    public void Update(string? text, int? caret = null)
    {
        text ??= string.Empty;
        if (string.Equals(text, Text, StringComparison.Ordinal))
        {
            return;
        }

        var expected = _expected;
        var (restoring, pasting) = (_restoring, _pasting);
        Settle(keepPaste: false);

        Remember();
        var placed = Placed(Text, text, expected);
        var isByKey = placed is not null;
        placed ??= restoring ? null : Before(Text, text, caret);
        var (start, removed, inserted) = placed ?? Difference(Text, text);
        var kept = placed is null ? Certain(Text, text) : Moved(start, removed, inserted);
        if (pasting)
        {
            kept.AddRange(_clip.In(text.Substring(start, inserted)).Select(r => r with { Start = r.Start + start }));
            kept.Sort((a, b) => a.Start.CompareTo(b.Start));
        }

        if (_seen.TryGetValue(Key(text), out var before))
        {
            if (restoring)
            {
                kept = before is [var only] ? [.. only] : [];
            }
            else if (!isByKey && before.Exists(b => !b.SequenceEqual(kept) && !(placed is not null && IsBeforeChoice(text, b, kept))))
            {
                // A change with no key to go by may be an undo (a context menu): the two readings differ.
                kept = [];
            }
        }

        _ranges = kept;
        Text = text;
        Edited?.Invoke(start, removed, inserted);
    }

    private static string Key(string text) =>
        Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(text.AsSpan())));

    private void Remember()
    {
        var key = _left = Key(Text);
        if (!_seen.TryGetValue(key, out var before))
        {
            _seen[key] = before = [];
        }

        if (!before.Exists(b => b.SequenceEqual(_ranges)))
        {
            before.Add([.. _ranges]);
        }
    }

    // A name typed out and then chosen: the same text was there a moment before, and differs by that choice alone.
    private bool IsBeforeChoice(string text, MentionRange[] before, List<MentionRange> kept)
    {
        var key = Key(text);
        return _chosen.Exists(c => c.From == key && kept.Contains(c.Chosen) && before.SequenceEqual(kept.Where(r => r != c.Chosen)));
    }

    private List<MentionRange> Moved(int start, int removed, int inserted)
    {
        var kept = new List<MentionRange>(_ranges.Count);
        foreach (var range in _ranges)
        {
            if (range.End <= start)
            {
                kept.Add(range);
            }
            else if (range.Start >= start + removed)
            {
                kept.Add(range with { Start = range.Start + inserted - removed });
            }
        }

        return kept;
    }

    /// <summary>
    /// The <c>@Name</c> now at <paramref name="start"/> was chosen from the list. Ignored when the text there is not it.
    /// </summary>
    public void Mark(int start, Guid id, string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var shown = "@" + name;
        if (start < 0 || start + shown.Length > Text.Length || !string.Equals(Text.Substring(start, shown.Length), shown, StringComparison.Ordinal))
        {
            return;
        }

        var range = new MentionRange(start, shown.Length, id, name);
        _ranges.RemoveAll(r => r.Start < range.End && r.End > range.Start);
        _ranges.Add(range);
        _ranges.Sort((a, b) => a.Start.CompareTo(b.Start));
        if (_left is { } from)
        {
            _chosen.Add((from, range));
        }

        Marked?.Invoke();
    }

    /// <summary>The mention that ends at <paramref name="caret"/>, for Backspace to remove whole.</summary>
    public MentionRange? EndingAt(int caret)
    {
        foreach (var range in _ranges)
        {
            if (range.End == caret)
            {
                return range;
            }
        }

        return null;
    }

    // The change placed where the key said it would happen, when the two texts agree with that.
    private static (int Start, int Removed, int Inserted)? Placed(string old, string next, (int Start, int End, TextEditKind Kind)? expected)
    {
        if (expected is not { } at || at.Start < 0 || at.End > old.Length)
        {
            return null;
        }

        var delta = next.Length - old.Length;
        var start = at.Start;
        var removed = at.End - at.Start;
        if (removed == 0 && delta < 0)
        {
            removed = -delta;
            start = at.Kind == TextEditKind.Backspace ? at.Start - removed : at.Start;
        }

        var inserted = delta + removed;
        return start >= 0 && inserted >= 0 && start + removed <= old.Length && start + inserted <= next.Length
            && old.AsSpan(0, start).SequenceEqual(next.AsSpan(0, start))
            && old.AsSpan(start + removed).SequenceEqual(next.AsSpan(start + inserted))
                ? (start, removed, inserted)
                : null;
    }

    // The change ends where the caret is now, when what follows is as it was. Not for two people of one name: which of them
    // is left must not hang on where a caret was a moment later.
    private (int Start, int Removed, int Inserted)? Before(string old, string next, int? caret)
    {
        if (caret is not { } end || end < 0 || end > next.Length || next.Length - end is var after && after > old.Length
            || !old.AsSpan(old.Length - after).SequenceEqual(next.AsSpan(end))
            || _ranges.Exists(r => _ranges.Exists(o => o.Id != r.Id && string.Equals(o.Name, r.Name, StringComparison.OrdinalIgnoreCase))))
        {
            return null;
        }

        var start = old.AsSpan(0, old.Length - after).CommonPrefixLength(next.AsSpan(0, end));
        return (start, old.Length - after - start, end - start);
    }

    // Without a key to go by the same two texts can be read as several edits (equal characters on both sides): a
    // mention is kept only when every one of them leaves it whole and in the same place.
    private List<MentionRange> Certain(string old, string next)
    {
        var shortest = Math.Min(old.Length, next.Length);
        var (prefix, suffix) = Common(old, next);
        var kept = new List<MentionRange>(_ranges);
        for (var start = prefix; start >= Math.Min(prefix, shortest - suffix) && kept.Count > 0; start--)
        {
            var end = Math.Min(suffix, shortest - start);
            var removed = old.Length - start - end;
            var shift = next.Length - old.Length;
            kept.RemoveAll(r => !((r.End <= start && Holds(next, r, r.Start)) || (r.Start >= start + removed && Holds(next, r, r.Start + shift))));
        }

        var (first, gone, added) = Difference(old, next);
        return [.. kept.Select(r => r.End <= first ? r : r with { Start = r.Start + added - gone })];
    }

    // Whether the mention's name stands at that place of the new text, in one place only.
    private bool Holds(string next, MentionRange range, int at)
    {
        var (prefix, _) = Common(Text, next);
        var expected = range.End <= prefix ? range.Start : range.Start + next.Length - Text.Length;
        return at == expected && at >= 0 && at + range.Length <= next.Length
            && next.AsSpan(at, range.Length).SequenceEqual(Text.AsSpan(range.Start, range.Length));
    }

    private static (int Prefix, int Suffix) Common(string old, string next)
    {
        var shortest = Math.Min(old.Length, next.Length);
        var suffix = 0;
        while (suffix < shortest && old[^(suffix + 1)] == next[^(suffix + 1)])
        {
            suffix++;
        }

        return (old.AsSpan().CommonPrefixLength(next), suffix);
    }

    private static (int Start, int Removed, int Inserted) Difference(string old, string next)
    {
        var shortest = Math.Min(old.Length, next.Length);
        var (prefix, suffix) = Common(old, next);
        var tail = Math.Min(suffix, shortest - prefix);
        return (prefix, old.Length - prefix - tail, next.Length - prefix - tail);
    }
}
