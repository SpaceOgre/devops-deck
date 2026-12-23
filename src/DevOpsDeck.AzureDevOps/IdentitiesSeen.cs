using System.Text.Json;

namespace DevOpsDeck.AzureDevOps;

/// <summary>
/// Reports what an answer carries about people while <see cref="AdoHttp"/> reads that answer: every person with both an
/// identity id and a subject descriptor (<see cref="AdoHttp.OnIdentity"/>), and every person (not a group) with both an
/// identity id and a sign-in name (<see cref="AdoHttp.OnSignInName"/>). The DTOs that hold a person
/// (<c>IdentityRef</c>, <c>IdentityRefWithVote</c>, <c>ConnectionIdentity</c>, a work item's identity fields) call
/// <see cref="Report(string?, string?, string?, bool)"/> once read. Only values Azure DevOps sent are reported; nothing is
/// built from an id. The answer is read synchronously on one thread, so the sinks are kept per thread for the length of
/// that read.
/// </summary>
public static class IdentitiesSeen
{
    [ThreadStatic]
    private static Action<string, string>? _descriptors;

    [ThreadStatic]
    private static Action<string, string>? _signInNames;

    /// <summary>A person read: <paramref name="id"/> and <paramref name="descriptor"/>, as sent. Ignored when either is empty.</summary>
    public static void Report(string? id, string? descriptor) => Report(id, descriptor, null, false);

    /// <summary>
    /// A person read: <paramref name="id"/> with its <paramref name="descriptor"/> and <paramref name="signInName"/>
    /// (<c>uniqueName</c>), as sent. Each pair is reported when both of it are there; a sign-in name only for a person
    /// (not <paramref name="isGroup"/>) and not an artifact address (<c>vstfs:…</c>, which some service identities send).
    /// </summary>
    public static void Report(string? id, string? descriptor, string? signInName, bool isGroup)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return;
        }

        if (_descriptors is { } descriptors && !string.IsNullOrWhiteSpace(descriptor))
        {
            Call(descriptors, id.Trim(), descriptor.Trim());
        }

        if (_signInNames is { } names && !isGroup && IsSignInName(signInName))
        {
            Call(names, id.Trim(), signInName!.Trim());
        }
    }

    /// <summary>
    /// A person in a work item's identity field (<c>{ "id", "descriptor", "uniqueName", … }</c>), if it is one.
    /// </summary>
    public static void Report(JsonElement value)
    {
        if ((_descriptors is null && _signInNames is null) || value.ValueKind != JsonValueKind.Object
            || !value.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String)
        {
            return;
        }

        Report(id.GetString(), StringOf(value, "descriptor"), StringOf(value, "uniqueName"), IsTrue(value, "isContainer"));

        static string? StringOf(JsonElement value, string name) =>
            value.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String ? property.GetString() : null;

        static bool IsTrue(JsonElement value, string name) =>
            value.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.True;
    }

    /// <summary>Whether <paramref name="value"/> reads as a sign-in name: not empty, not an artifact address.</summary>
    public static bool IsSignInName(string? value) =>
        !string.IsNullOrWhiteSpace(value) && !value.TrimStart().StartsWith("vstfs:", StringComparison.OrdinalIgnoreCase);

    /// <summary>Reports to the sinks on this thread until the returned scope is disposed.</summary>
    internal static Scope Begin(Action<string, string>? descriptors, Action<string, string>? signInNames = null)
    {
        var before = new Scope(_descriptors, _signInNames);
        _descriptors = descriptors;
        _signInNames = signInNames;
        return before;
    }

    private static void Call(Action<string, string> sink, string id, string value)
    {
        try
        {
            sink(id, value);
        }
#pragma warning disable CA1031 // A sink that fails must never fail the read.
        catch (Exception)
#pragma warning restore CA1031
        {
        }
    }

    internal readonly struct Scope(Action<string, string>? descriptors, Action<string, string>? signInNames) : IDisposable
    {
        public void Dispose()
        {
            _descriptors = descriptors;
            _signInNames = signInNames;
        }
    }
}
