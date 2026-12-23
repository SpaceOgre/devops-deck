using System.Text.Json;
using System.Text.Json.Nodes;

namespace DevOpsDeck.App.Features.Settings;

/// <summary>
/// Reading and changing a profile's tree as the reader reads the file: property names ignoring case (the reader matches
/// them so), the existing spelling kept when a value is set, a new property added last.
/// </summary>
internal static class ProfileNodes
{
    /// <summary>The property's name as the object spells it, or null when it has none of that name.</summary>
    public static string? KeyOf(JsonObject node, string name) =>
        node.Select(p => p.Key).FirstOrDefault(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>The property's value, or null.</summary>
    public static JsonNode? Get(JsonObject node, string name) => KeyOf(node, name) is { } key ? node[key] : null;

    /// <summary>The property's value when it is an object, or null.</summary>
    public static JsonObject? Object(JsonObject node, string name) => Get(node, name) as JsonObject;

    /// <summary>The property's value when it is an array, or null.</summary>
    public static JsonArray? Array(JsonObject node, string name) => Get(node, name) as JsonArray;

    /// <summary>The object at <paramref name="name"/>, added (empty, last) when there is none.</summary>
    public static JsonObject EnsureObject(JsonObject node, string name)
    {
        if (Object(node, name) is { } existing)
        {
            return existing;
        }

        var created = new JsonObject();
        Set(node, name, created);
        return created;
    }

    /// <summary>The array at <paramref name="name"/>, added (empty, last) when there is none.</summary>
    public static JsonArray EnsureArray(JsonObject node, string name)
    {
        if (Array(node, name) is { } existing)
        {
            return existing;
        }

        var created = new JsonArray();
        Set(node, name, created);
        return created;
    }

    /// <summary>The property's text when it is a string, else its JSON (a number written where text was expected), else empty.</summary>
    public static string Text(JsonObject? node, string name) => node is null ? string.Empty : Get(node, name) switch
    {
        null => string.Empty,
        JsonValue value when value.GetValueKind() == JsonValueKind.String => value.GetValue<string>(),
        var other => other.ToJsonString(),
    };

    /// <summary>The property as a flag: true only for <c>true</c>.</summary>
    public static bool Flag(JsonObject? node, string name) =>
        node is not null && Get(node, name) is JsonValue value && value.GetValueKind() == JsonValueKind.True;

    /// <summary>Whether the object has the property (any value).</summary>
    public static bool Has(JsonObject? node, string name) => node is not null && KeyOf(node, name) is not null;

    /// <summary>Sets the property, keeping its place and spelling when it exists, else adding it last.</summary>
    public static void Set(JsonObject node, string name, JsonNode? value)
    {
        var key = KeyOf(node, name);
        if (key is null)
        {
            node.Add(name, value);
            return;
        }

        node[key] = value;
    }

    /// <summary>Sets a text, or removes the property when <paramref name="value"/> is empty and <paramref name="removeWhenEmpty"/>.</summary>
    public static void SetText(JsonObject node, string name, string? value, bool removeWhenEmpty)
    {
        if (string.IsNullOrEmpty(value) && removeWhenEmpty)
        {
            Remove(node, name);
            return;
        }

        Set(node, name, JsonValue.Create(value ?? string.Empty));
    }

    /// <summary>Removes the property, whatever its spelling.</summary>
    public static void Remove(JsonObject node, string name)
    {
        if (KeyOf(node, name) is { } key)
        {
            node.Remove(key);
        }
    }

    /// <summary>
    /// The node at a dotted path with array indexes (<c>deployments.targets[2].when</c>), or null when any step is missing.
    /// </summary>
    public static JsonNode? At(JsonObject root, string path)
    {
        ArgumentNullException.ThrowIfNull(root);
        JsonNode? current = root;
        foreach (var part in path.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            var (name, index) = Split(part);
            if (current is not JsonObject obj)
            {
                return null;
            }

            current = Get(obj, name);
            if (index is { } at)
            {
                current = current is JsonArray array && at < array.Count ? array[at] : null;
            }
        }

        return current;
    }

    /// <summary>The object at <paramref name="path"/>, or null.</summary>
    public static JsonObject? ObjectAt(JsonObject root, string path) => At(root, path) as JsonObject;

    /// <summary>
    /// A number typed in a form as the file should hold it: a whole number as a number, empty as null (left out), anything
    /// else as the text typed (the reader then says what is wrong, with its line).
    /// </summary>
    public static JsonNode? Number(string? text)
    {
        var trimmed = text?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            return null;
        }

        return int.TryParse(trimmed, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out var number)
            ? JsonValue.Create(number)
            : JsonValue.Create(trimmed);
    }

    /// <summary>Every string of an array property (other values as their JSON), or empty.</summary>
    public static IReadOnlyList<string> Texts(JsonObject? node, string name) =>
        node is not null && Array(node, name) is { } array
            ? [.. array.Select(v => v is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : v?.ToJsonString() ?? string.Empty)]
            : [];

    /// <summary>Moves an array's element from <paramref name="from"/> to <paramref name="to"/>.</summary>
    public static void Move(JsonArray array, int from, int to)
    {
        if (from == to || from < 0 || to < 0 || from >= array.Count || to >= array.Count)
        {
            return;
        }

        var item = array[from];
        array.RemoveAt(from);
        array.Insert(to, item);
    }

    /// <summary>
    /// Sets the value at a dotted path with array indexes (<c>environments[1].colour</c>), creating objects on the way; a
    /// value that reads as JSON is set as such, anything else as text. For <c>--action profile:set:…</c>.
    /// </summary>
    public static bool SetPath(JsonObject root, string path, string value)
    {
        JsonNode? parsed;
        try
        {
            parsed = JsonNode.Parse(value);
        }
        catch (JsonException)
        {
            parsed = JsonValue.Create(value);
        }

        return Walk(root, path, (parent, key) => Set(parent, key, parsed));
    }

    /// <summary>Removes the value at a dotted path (<c>deployments</c>, <c>environments[2]</c>). For <c>--action profile:remove:…</c>.</summary>
    public static bool RemovePath(JsonObject root, string path)
    {
        var bracket = path.LastIndexOf('[');
        if (path.EndsWith(']') && bracket > 0
            && int.TryParse(path[(bracket + 1)..^1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var index))
        {
            var removed = false;
            var arrayPath = path[..bracket];
            Walk(root, arrayPath, (parent, key) =>
            {
                if (Array(parent, key) is { } array && index < array.Count)
                {
                    array.RemoveAt(index);
                    removed = true;
                }
            });
            return removed;
        }

        return Walk(root, path, Remove);
    }

    private static bool Walk(JsonObject root, string path, Action<JsonObject, string> act)
    {
        var parts = path.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return false;
        }

        JsonObject current = root;
        for (var i = 0; i < parts.Length - 1; i++)
        {
            var (name, index) = Split(parts[i]);
            if (index is { } at)
            {
                if (Array(current, name) is not { } array || at >= array.Count || array[at] is not JsonObject element)
                {
                    return false;
                }

                current = element;
            }
            else
            {
                current = EnsureObject(current, name);
            }
        }

        var (last, lastIndex) = Split(parts[^1]);
        if (lastIndex is not null)
        {
            return false;
        }

        act(current, last);
        return true;
    }

    private static (string Name, int? Index) Split(string part)
    {
        var bracket = part.IndexOf('[', StringComparison.Ordinal);
        if (bracket < 0 || !part.EndsWith(']'))
        {
            return (part, null);
        }

        return int.TryParse(part[(bracket + 1)..^1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var index)
            ? (part[..bracket], index)
            : (part, null);
    }
}
