using System.Collections.Concurrent;

namespace DevOpsDeck.App.Shared.Secrets;

/// <summary>Secrets kept in memory only: for tests and fixture mode.</summary>
public sealed class InMemorySecretStore : ISecretStore
{
    private readonly ConcurrentDictionary<string, string> _secrets = new(StringComparer.Ordinal);

    public string Description => "memory for this run only";

    public string? Read(string key) => _secrets.TryGetValue(key, out var secret) ? secret : null;

    public void Write(string key, string secret)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentException.ThrowIfNullOrEmpty(secret);
        _secrets[key] = secret;
    }

    public bool Delete(string key) => _secrets.TryRemove(key, out _);
}
