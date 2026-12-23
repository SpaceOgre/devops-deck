using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using DevOpsDeck.AzureDevOps.Json;

namespace DevOpsDeck.AzureDevOps.Dtos;

/// <summary>
/// One operation of a JSON Patch document (<c>application/json-patch+json</c>), as work item updates take.
/// Build them with the factory methods, which keep the value typed:
/// <c>JsonPatchOperation.Add("/fields/System.State", "Active")</c>.
/// </summary>
/// <param name="Op">The operation.</param>
/// <param name="Path">The JSON pointer it applies to, for example <c>/fields/System.Title</c>.</param>
/// <param name="Value">The value, already serialized; absent for <see cref="JsonPatchOperationType.Remove"/>.</param>
/// <param name="From">The source pointer for <see cref="JsonPatchOperationType.Move"/> and <see cref="JsonPatchOperationType.Copy"/>.</param>
public sealed record JsonPatchOperation(
    JsonPatchOperationType Op,
    string Path,
    JsonElement? Value = null,
    string? From = null)
{
    /// <summary>Adds (or, for a work item field, sets) a text value.</summary>
    public static JsonPatchOperation Add(string path, string? value) =>
        new(JsonPatchOperationType.Add, path, Element(value, AdoJsonContext.Default.String));

    /// <summary>Adds (or sets) a number.</summary>
    public static JsonPatchOperation Add(string path, long value) =>
        new(JsonPatchOperationType.Add, path, Element(value, AdoJsonContext.Default.Int64));

    /// <summary>Adds (or sets) a number.</summary>
    public static JsonPatchOperation Add(string path, double value) =>
        new(JsonPatchOperationType.Add, path, Element(value, AdoJsonContext.Default.Double));

    /// <summary>Adds (or sets) a typed value, such as a relation object.</summary>
    public static JsonPatchOperation Add<T>(string path, T value, JsonTypeInfo<T> typeInfo) =>
        new(JsonPatchOperationType.Add, path, Element(value, typeInfo));

    /// <summary>Replaces a text value.</summary>
    public static JsonPatchOperation Replace(string path, string? value) =>
        new(JsonPatchOperationType.Replace, path, Element(value, AdoJsonContext.Default.String));

    /// <summary>Removes the value at <paramref name="path"/>.</summary>
    public static JsonPatchOperation Remove(string path) => new(JsonPatchOperationType.Remove, path);

    /// <summary>Checks that <paramref name="path"/> holds <paramref name="value"/>; the whole patch fails if not.</summary>
    public static JsonPatchOperation Test(string path, long value) =>
        new(JsonPatchOperationType.Test, path, Element(value, AdoJsonContext.Default.Int64));

    private static JsonElement Element<T>(T value, JsonTypeInfo<T> typeInfo) => JsonSerializer.SerializeToElement(value, typeInfo);
}

/// <summary>The JSON Patch operations (RFC 6902).</summary>
[JsonConverter(typeof(TolerantEnumConverter<JsonPatchOperationType>))]
public enum JsonPatchOperationType
{
    /// <summary>Not a valid operation; never sent.</summary>
    Unknown = -1,

    /// <summary><c>add</c>.</summary>
    Add = 0,

    /// <summary><c>remove</c>.</summary>
    Remove = 1,

    /// <summary><c>replace</c>.</summary>
    Replace = 2,

    /// <summary><c>move</c>.</summary>
    Move = 3,

    /// <summary><c>copy</c>.</summary>
    Copy = 4,

    /// <summary><c>test</c>.</summary>
    Test = 5,
}
