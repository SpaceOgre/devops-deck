using System.Globalization;
using System.Text;
using System.Threading.Channels;

namespace DevOpsDeck.App.Shared.Logging;

/// <summary>
/// The app's <see cref="IAppLog"/>: lines appended to <c>devopsdeck.log</c> in its folder (<c>logs</c> in the data
/// folder), written by one background task so a caller never waits on the disk. At about <see cref="MaxFileBytes"/> the
/// file rolls (<c>devopsdeck.log</c> becomes <c>devopsdeck.1.log</c>, that one <c>devopsdeck.2.log</c>), so at most
/// <see cref="KeptFiles"/> files are kept. <see cref="Dispose"/> writes what is queued and closes the file. Nothing here
/// throws into the app: a folder that cannot be written loses its lines, and a full queue drops new ones.
/// </summary>
public sealed class FileAppLog : IAppLog, IDisposable
{
    /// <summary>The log file's name.</summary>
    public const string FileName = "devopsdeck.log";

    /// <summary>The size at which the file rolls.</summary>
    public const long MaxFileBytes = 1024 * 1024;

    /// <summary>How many files are kept: the current one and two before it.</summary>
    public const int KeptFiles = 3;

    /// <summary>How many lines may wait to be written before new ones are dropped.</summary>
    private const int QueueCapacity = 10_000;

    /// <summary>How long <see cref="Dispose"/> waits for the queue to be written.</summary>
    private static readonly TimeSpan _flushTimeout = TimeSpan.FromSeconds(2);

    private readonly string _folder;
    private readonly TimeProvider _time;
    private readonly Channel<string> _queue = Channel.CreateBounded<string>(new BoundedChannelOptions(QueueCapacity)
    {
        SingleReader = true,
        FullMode = BoundedChannelFullMode.DropWrite,
    });

    private readonly Task _writer;
    private int _disposed;

    // The current file's size: what it had when opened and what was written since (the writer buffers, so the
    // stream's length lags). Only the writer task touches it.
    private long _size;

    /// <param name="folder">The folder the files go in (created when needed).</param>
    /// <param name="time">The clock the lines are stamped with (UTC).</param>
    public FileAppLog(string folder, TimeProvider? time = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        _folder = folder;
        _time = time ?? TimeProvider.System;
        _writer = Task.Run(WriteLoopAsync);
    }

    /// <summary>The current log file.</summary>
    public string FilePath => Path.Combine(_folder, FileName);

    public void Write(LogLevel level, string area, string message)
    {
        try
        {
            var line = string.Create(
                CultureInfo.InvariantCulture,
                $"{_time.GetUtcNow().UtcDateTime:yyyy-MM-ddTHH:mm:ss.fffZ} {Level(level)} {LogText.Clean(area)}: {LogText.Clean(message)}");
            _queue.Writer.TryWrite(line);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A log line is never worth an error.
        }
    }

    /// <summary>Writes what is queued, then closes the file; later lines are dropped.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        _queue.Writer.TryComplete();
        try
        {
            _writer.Wait(_flushTimeout);
        }
        catch (AggregateException)
        {
            // The writer swallows its own failures; nothing to add.
        }
    }

    private static string Level(LogLevel level) => level switch
    {
        LogLevel.Warning => "WARN ",
        LogLevel.Error => "ERROR",
        LogLevel.Info => "INFO ",
    };

    private async Task WriteLoopAsync()
    {
        StreamWriter? file = null;
        try
        {
            while (await _queue.Reader.WaitToReadAsync())
            {
                while (_queue.Reader.TryRead(out var line))
                {
                    file = WriteLine(file, line);
                }

                Flush(file);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The loop ends; lines written after this are lost, as the class promises.
        }
        finally
        {
            Close(file);
        }
    }

    private StreamWriter? WriteLine(StreamWriter? file, string line)
    {
        try
        {
            file ??= Open();
            var bytes = Encoding.UTF8.GetByteCount(line) + 1;
            if (_size + bytes > MaxFileBytes && _size > 0)
            {
                Close(file);
                Roll();
                file = Open();
            }

            file.WriteLine(line);
            _size += bytes;
            return file;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ObjectDisposedException)
        {
            // The folder cannot be written (read-only, full, gone): this line is lost; try again with the next.
            Close(file);
            return null;
        }
    }

    private StreamWriter Open()
    {
        Directory.CreateDirectory(_folder);
        var stream = new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        _size = stream.Length;
        return new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)) { NewLine = "\n" };
    }

    // devopsdeck.log → devopsdeck.1.log → devopsdeck.2.log; the oldest goes.
    private void Roll()
    {
        for (var i = KeptFiles - 1; i >= 1; i--)
        {
            var target = Numbered(i);
            var source = i == 1 ? FilePath : Numbered(i - 1);
            if (File.Exists(source))
            {
                File.Move(source, target, overwrite: true);
            }
        }
    }

    private string Numbered(int index) =>
        Path.Combine(_folder, $"{Path.GetFileNameWithoutExtension(FileName)}.{index}{Path.GetExtension(FileName)}");

    private static void Flush(StreamWriter? file)
    {
        try
        {
            file?.Flush();
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // Lost; the next write tries again.
        }
    }

    private static void Close(StreamWriter? file)
    {
        try
        {
            file?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // Nothing more can be done.
        }
    }
}
