using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>
/// A profile object of parameter names and text values (a target's <c>when</c>, a mode's <c>parameters</c>,
/// <c>parameterDefaults</c>) as rows of name and value. A change writes the whole object again in the rows' order, each
/// value as the file had it (a number, <c>true</c>, an object) unless its own row was edited, which writes text; a row
/// without a name is kept in the form only (it is not written until it has one), and a repeated name (exactly the same) is
/// written once (the first) with a line under the row. Names are case-sensitive, as they are written: two that differ only in
/// case are both kept, with a line under the second. An empty object is left out of the file. No Avalonia types.
/// </summary>
public sealed partial class ParameterList : ObservableObject
{
    private readonly Action<Action<JsonObject>> _change;
    private readonly string _name;
    private bool _loading;

    /// <param name="change">Changes the object that holds the property (the target, the mode, the section).</param>
    /// <param name="name">The property (<c>when</c>).</param>
    internal ParameterList(Action<Action<JsonObject>> change, string name)
    {
        _change = change;
        _name = name;
    }

    public ObservableCollection<ParameterRow> Rows { get; } = [];

    public bool IsEmpty => Rows.Count == 0;

    /// <summary>The draft's problem with the object, or null.</summary>
    [ObservableProperty]
    public partial string? Error { get; internal set; }

    /// <summary>Adds an empty row (written once it has a name).</summary>
    [RelayCommand]
    public void Add()
    {
        Rows.Add(new ParameterRow(this, string.Empty, string.Empty));
        OnPropertyChanged(nameof(IsEmpty));
    }

    /// <summary>Fills the rows from the object holding the property.</summary>
    internal void Load(JsonObject? holder)
    {
        _loading = true;
        try
        {
            Rows.Clear();
            if (holder is not null && ProfileNodes.Object(holder, _name) is { } values)
            {
                foreach (var (key, value) in values)
                {
                    Rows.Add(new ParameterRow(this, key, value is JsonValue v && v.GetValueKind() == System.Text.Json.JsonValueKind.String ? v.GetValue<string>() : value?.ToJsonString() ?? string.Empty)
                    {
                        Original = value?.DeepClone(),
                    });
                }
            }
        }
        finally
        {
            _loading = false;
        }

        Check();
        OnPropertyChanged(nameof(IsEmpty));
    }

    internal void Remove(ParameterRow row)
    {
        Rows.Remove(row);
        OnPropertyChanged(nameof(IsEmpty));
        Write();
    }

    internal void Write()
    {
        Check();
        if (_loading)
        {
            return;
        }

        _change(holder =>
        {
            var values = new JsonObject();
            foreach (var row in Rows)
            {
                var key = row.Name.Trim();
                if (key.Length > 0 && !values.Select(p => p.Key).Contains(key, StringComparer.Ordinal))
                {
                    values.Add(key, row.IsEdited || row.Original is null ? JsonValue.Create(row.Value) : row.Original.DeepClone());
                }
            }

            if (values.Count == 0)
            {
                ProfileNodes.Remove(holder, _name);
            }
            else
            {
                ProfileNodes.Set(holder, _name, values);
            }
        });
    }

    private void Check()
    {
        var seen = new List<string>();
        foreach (var row in Rows)
        {
            var key = row.Name.Trim();
            var other = seen.FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
            row.Problem = key.Length == 0
                ? row.Value.Length > 0 ? "Name the parameter: a row without a name is not saved." : null
                : seen.Contains(key, StringComparer.Ordinal) ? $"Repeats {key}: only the first is saved."
                : other is not null ? $"Differs from {other} only in case: both are saved, but a run's parameter is matched exactly first, then ignoring case, so one may stand for the other."
                : null;
            if (key.Length > 0)
            {
                seen.Add(key);
            }
        }
    }
}

/// <summary>One parameter of a <see cref="ParameterList"/>.</summary>
public sealed partial class ParameterRow : ObservableObject
{
    private readonly ParameterList _list;
    private readonly bool _ready;

    internal ParameterRow(ParameterList list, string name, string value)
    {
        _list = list;
        Name = name;
        Value = value;
        _ready = true;
    }

    [ObservableProperty]
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Value { get; set; } = string.Empty;

    /// <summary>The value as the file had it (any JSON kind), written back as it was until <see cref="Value"/> is edited.</summary>
    internal JsonNode? Original { get; init; }

    /// <summary>Whether this row's value was edited (it is then written as text).</summary>
    internal bool IsEdited { get; private set; }

    /// <summary>A row's own problem (no name, a repeated name), or null.</summary>
    [ObservableProperty]
    public partial string? Problem { get; internal set; }

    [RelayCommand]
    public void Remove() => _list.Remove(this);

    partial void OnNameChanged(string value)
    {
        if (_ready)
        {
            _list.Write();
        }
    }

    partial void OnValueChanged(string value)
    {
        if (_ready)
        {
            IsEdited = true;
            _list.Write();
        }
    }
}
