using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using DevOpsDeck.App.Shared.Design.Controls;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>
/// A field of a profile form with a pick list behind it (a <see cref="ComboField"/> in the view): the text is the value
/// (typed, or put there by a pick), the list filters by what is typed, and a value the list does not hold is a warning
/// beside the field, never a block (the list may be stale, or the value right anyway). Without a list (no connection, a
/// test) it is a plain text field. A field that stores an id (a pipeline's) writes only a picked option or a typed whole
/// number; what else is typed only filters, and when the list closes a name that is exactly one option's becomes its id,
/// while anything else leaves the stored value and says so. No Avalonia types.
/// </summary>
public sealed partial class PickField : ObservableObject
{
    private readonly PickList? _list;
    private readonly Action<string> _write;
    private readonly string _among;
    private readonly string? _idOf;
    private Func<PickOption, bool>? _scope;
    private bool _loading;

    /// <param name="list">The pick list, or null for a plain text field.</param>
    /// <param name="write">Writes a typed or picked value to the draft.</param>
    /// <param name="among">Where the list comes from, for the warning (<c>the project's pipelines</c>).</param>
    /// <param name="idOf">
    /// For a field that stores an id, what it is the id of (<c>pipeline</c>): only a whole number is written; null for a
    /// field whose typed text is its value.
    /// </param>
    public PickField(PickList? list, Action<string> write, string among, string? idOf = null)
    {
        _list = list;
        _write = write ?? throw new ArgumentNullException(nameof(write));
        _among = among;
        _idOf = idOf;
        list?.Attach(this);
        Refilter();
    }

    /// <summary>Whether a list is behind the field.</summary>
    public bool HasList => _list is not null;

    /// <summary>What the field shows: the value, or (for an id) a name being typed that is not one yet.</summary>
    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    /// <summary>The value the draft holds: <see cref="Text"/>, except while an id field shows text that is no id.</summary>
    public string Value { get; private set; } = string.Empty;

    /// <summary>Whether the field stores an id (only a whole number, or a picked option, is written).</summary>
    public bool StoresId => _idOf is not null;

    /// <summary>What is typed while the list is open (empty: every option); the control sets it.</summary>
    [ObservableProperty]
    public partial string Query { get; set; } = string.Empty;

    /// <summary>Whether the list is open (two-way with the control; <c>--action profile:pick:…</c> opens it).</summary>
    [ObservableProperty]
    public partial bool IsDropDownOpen { get; set; }

    /// <summary>A list that is read and holds nothing says nothing about a typed value: there was nothing to compare it with.</summary>
    public bool IsQuietWhenEmpty { get; init; }

    /// <summary>The options that match <see cref="Query"/> (and the field's scope).</summary>
    public ObservableCollection<PickOption> Matches { get; } = [];

    /// <summary>What the value is in words when the list knows it and it differs (a pipeline's name for its id).</summary>
    [ObservableProperty]
    public partial string? Hint { get; private set; }

    /// <summary>The value is not in the list: said beside the field, never blocking.</summary>
    [ObservableProperty]
    public partial string? Warning { get; private set; }

    /// <summary>The list's quiet line (reading, or why it could not be read), or a scope's (nothing seen for these pipelines).</summary>
    [ObservableProperty]
    public partial string? Note { get; private set; }

    /// <summary>
    /// Limits the options to those <paramref name="scope"/> accepts (a target's stages to its pipelines'); null: all.
    /// </summary>
    public void SetScope(Func<PickOption, bool>? scope)
    {
        _scope = scope;
        Refilter();
    }

    /// <summary>Sets the value from the draft (writing nothing back).</summary>
    public void Load(string text)
    {
        _loading = true;
        try
        {
            Text = text ?? string.Empty;
            Value = Text;
        }
        finally
        {
            _loading = false;
        }

        Check();
    }

    /// <summary>Opens the list showing every option (for <c>--action profile:pick:…</c>), and starts the read if needed.</summary>
    public void Open()
    {
        _list?.EnsureLoaded();
        Query = string.Empty;
        IsDropDownOpen = true;
    }

    internal void ListChanged()
    {
        Refilter();
    }

    /// <summary>
    /// The list closed (or the field was left): for an id field, a typed name that is exactly one option's label (ignoring
    /// case) becomes that option's id; anything else that is no id leaves the stored value, and the field says so.
    /// </summary>
    public void Commit()
    {
        var typed = Text.Trim();
        if (!StoresId || typed.Length == 0 || IsId(typed))
        {
            return;
        }

        var named = Scoped().Where(o => string.Equals(o.Label.Trim(), typed, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
        if (named.Count == 1)
        {
            Text = named[0].Value;
        }
    }

    partial void OnTextChanged(string value)
    {
        if (!_loading && (!StoresId || value.Trim().Length == 0 || IsId(value.Trim())))
        {
            Value = value;
            _write(value);
        }

        Check();
    }

    private static bool IsId(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0;

    partial void OnQueryChanged(string value) => Refilter();

    partial void OnIsDropDownOpenChanged(bool value)
    {
        if (value)
        {
            _list?.EnsureLoaded();
        }
        else
        {
            Commit();
        }
    }

    private IEnumerable<PickOption> Scoped() =>
        _list is null ? [] : _scope is null ? _list.Options : _list.Options.Where(_scope);

    private void Refilter()
    {
        var matching = Scoped()
            .Where(o => SearchPickerMatch.IsMatch(o.Label, Query) || SearchPickerMatch.IsMatch(o.Value, Query) || SearchPickerMatch.IsMatch(o.Detail, Query))
            .ToList();
        if (!matching.SequenceEqual(Matches))
        {
            Matches.Clear();
            foreach (var option in matching)
            {
                Matches.Add(option);
            }
        }

        Check();
    }

    private void Check()
    {
        var value = Text.Trim();
        var known = Scoped().FirstOrDefault(o => string.Equals(o.Value, value, StringComparison.OrdinalIgnoreCase));
        Hint = known is not null && !string.Equals(known.Label, known.Value, StringComparison.Ordinal) ? known.Label : null;
        Note = _list?.Note;
        if (StoresId && value.Length > 0 && !IsId(value))
        {
            // Typed text that is no id is never stored: the field says what the profile keeps.
            var kept = Value.Trim().Length > 0 ? $"keeps {_idOf} {Value.Trim()}" : $"has no {_idOf} here";
            Warning = $"\u201C{value}\u201D is not a {_idOf} id: pick it from the list, or type its id. The profile {kept} until then.";
            return;
        }

        if (_list is null || !_list.CanWarn)
        {
            Warning = null;
            return;
        }

        var any = Scoped().Any();
        if (!any && _scope is not null)
        {
            // Nothing seen for this scope (a pipeline whose runs were never read): nothing to compare with.
            Warning = null;
            Note ??= $"No {_list.Noun} for this yet: type it.";
            return;
        }

        if (!any && IsQuietWhenEmpty)
        {
            Warning = null;
            return;
        }

        var at = _list.ReadAt is { } read ? read.ToLocalTime().ToString("HH:mm", CultureInfo.InvariantCulture) : null;
        Warning = value.Length > 0 && known is null
            ? $"Not among {_among}{(at is null ? string.Empty : $" read at {at}")}: kept as typed. Check it, or the list is out of date."
            : null;
    }
}
