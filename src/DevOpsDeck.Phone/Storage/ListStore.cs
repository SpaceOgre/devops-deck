using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using DevOpsDeck.App.Shared.Sync;

namespace DevOpsDeck.Phone.Storage;

/// <summary>
/// What the phone keeps of Azure DevOps between two starts: the lists as rows (ids, titles, states, names, dates) and the
/// states a work item type has, one small file each in the app's private folder that no backup takes. Never a
/// description, a comment, a change or a file. Off, it keeps nothing and what it had is deleted.
/// </summary>
public sealed class ListStore : ISnapshotStore
{
    private const int Tries = 10;

    private readonly string _folder;

    // Goes up with every deletion: a write that began before it takes its file back.
    private int _deleted;

    public ListStore(string folder, bool isOn)
    {
        _folder = folder ?? throw new ArgumentNullException(nameof(folder));
        IsOn = isOn;
        if (!isOn)
        {
            DeleteAll();
        }
    }

    public bool IsOn { get; private set; }

    public void Turn(bool on)
    {
        IsOn = on;
        if (!on)
        {
            DeleteAll();
        }
    }

    public void DeleteAll()
    {
        Interlocked.Increment(ref _deleted);
        for (var i = 1; Directory.Exists(_folder); i++)
        {
            try
            {
                Directory.Delete(_folder, recursive: true);
            }
            catch (IOException) when (i < Tries)
            {
                // A list that was being written made a file meanwhile; there are few of them.
            }
        }
    }

    public async Task<Snapshot<T>?> GetAsync<T>(string connection, string sourceKey, JsonTypeInfo<T> type, CancellationToken cancellationToken = default)
    {
        var file = FileOf(connection, sourceKey);
        if (!IsOn || !File.Exists(file))
        {
            return null;
        }

        try
        {
            var bytes = await File.ReadAllBytesAsync(file, cancellationToken);
            var at = new DateTimeOffset(BinaryPrimitives.ReadInt64LittleEndian(bytes), TimeSpan.Zero);
            return JsonSerializer.Deserialize(bytes.AsSpan(sizeof(long)), type) is { } value ? new Snapshot<T>(value, at) : null;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException or IOException)
        {
            // Of another version, or cut off: read again from Azure DevOps.
            return null;
        }
    }

    public async Task SetAsync<T>(string connection, string sourceKey, T value, DateTimeOffset fetchedAt, JsonTypeInfo<T> type, CancellationToken cancellationToken = default)
    {
        if (!IsOn)
        {
            return;
        }

        var json = JsonSerializer.SerializeToUtf8Bytes(value, type);
        var bytes = new byte[sizeof(long) + json.Length];
        BinaryPrimitives.WriteInt64LittleEndian(bytes, fetchedAt.UtcTicks);
        json.CopyTo(bytes, sizeof(long));
        var file = FileOf(connection, sourceKey);
        var deleted = _deleted;
        try
        {
            Directory.CreateDirectory(_folder);
            var half = $"{file}.{Guid.NewGuid():N}";
            await File.WriteAllBytesAsync(half, bytes, cancellationToken);
            File.Move(half, file, overwrite: true);
            if (deleted != _deleted)
            {
                File.Delete(file);
            }
        }
        catch (IOException)
        {
            // A full disk, or the store deleted meanwhile: the lists are still on screen, only not kept.
        }
    }

    public Task DeleteConnectionAsync(string connection, CancellationToken cancellationToken = default)
    {
        DeleteAll();
        return Task.CompletedTask;
    }

    // The key names projects and types: only its hash is a file name.
    private string FileOf(string connection, string key) =>
        Path.Combine(_folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(connection + "\n" + key)))[..32]);
}
