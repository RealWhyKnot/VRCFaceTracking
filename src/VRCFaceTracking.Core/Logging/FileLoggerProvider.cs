using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace VRCFaceTracking.Core.Logging;

[ProviderAlias("File")]
public sealed class FileLoggerProvider : ILoggerProvider
{
    public const long DefaultMaxFileBytes = 5L * 1024 * 1024;
    public const int DefaultMaxBackups = 4;

    private readonly ConcurrentDictionary<string, FileLogger> _loggers = new(StringComparer.OrdinalIgnoreCase);
    private readonly LogLevelGate _gate;
    private readonly string _header;
    private readonly long _headerBytes;
    private readonly long _maxFileBytes;
    private readonly int _maxBackups;
    private StreamWriter? _writer;
    private long _writtenBytes;
    private readonly Timer? _flushTimer;
    private readonly Lock _lock = new();

    public string? FilePath
    {
        get;
    }

    public bool IsOpen => _writer != null;

    internal TimeProvider TimeProvider
    {
        get;
    }

    public FileLoggerProvider(
        string directory,
        string fileName,
        string header,
        LogLevelGate gate,
        TimeProvider timeProvider,
        long maxFileBytes = DefaultMaxFileBytes,
        int maxBackups = DefaultMaxBackups)
    {
        _gate = gate;
        _header = header;
        _headerBytes = Encoding.UTF8.GetByteCount(_header);
        _maxFileBytes = maxFileBytes;
        _maxBackups = Math.Max(0, maxBackups);
        TimeProvider = timeProvider;
        try
        {
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, fileName);
            FileStream stream;
            try
            {
                stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite);
            }
            catch (IOException)
            {
                path = Path.Combine(directory, $"{Path.GetFileNameWithoutExtension(fileName)}_{Environment.ProcessId}.log");
                stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
            }

            _writer = new StreamWriter(stream) { AutoFlush = false };
            _writer.Write(_header);
            _writer.Flush();
            _writtenBytes = _headerBytes;
            FilePath = path;
            _flushTimer = new Timer(_ => Flush(), state: null, 1000, 1000);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Trace.TraceWarning($"Log file could not be opened: {e.Message}");
        }
    }

    public ILogger CreateLogger(string categoryName) =>
        _writer == null ? NullLogger.Instance : _loggers.GetOrAdd(categoryName, name => new FileLogger(name, this, _gate));

    public void WriteRaw(string line)
    {
        lock (_lock)
        {
            try
            {
                if (_writer == null)
                {
                    return;
                }

                long incoming = Encoding.UTF8.GetByteCount(line) + Encoding.UTF8.GetByteCount(Environment.NewLine);
                RotateIfNeededLocked(incoming);
                if (_writer == null)
                {
                    return;
                }

                _writer.WriteLine(line);
                _writer.Flush();
                _writtenBytes += incoming;
            }
            catch (IOException e)
            {
                Trace.TraceWarning($"Log file write failed: {e.Message}");
            }
        }
    }

    internal void Write(LogLevel level, string line)
    {
        lock (_lock)
        {
            try
            {
                if (_writer == null)
                {
                    return;
                }

                long incoming = Encoding.UTF8.GetByteCount(line);
                RotateIfNeededLocked(incoming);
                if (_writer == null)
                {
                    return;
                }

                _writer.Write(line);
                _writtenBytes += incoming;
                if (level >= LogLevel.Warning)
                {
                    _writer.Flush();
                }
            }
            catch (IOException e)
            {
                Trace.TraceWarning($"Log file write failed: {e.Message}");
            }
        }
    }

    private void RotateIfNeededLocked(long incomingBytes)
    {
        if (_maxFileBytes <= 0 || _writer == null || FilePath == null || _writtenBytes <= _headerBytes || _writtenBytes + incomingBytes <= _maxFileBytes)
        {
            return;
        }

        _writer.Flush();
        _writer.Dispose();
        _writer = null;

        try
        {
            if (_maxBackups > 0)
            {
                string oldest = BackupPath(FilePath, _maxBackups);
                if (File.Exists(oldest))
                {
                    File.Delete(oldest);
                }

                for (int index = _maxBackups - 1; index >= 1; index--)
                {
                    string source = BackupPath(FilePath, index);
                    if (File.Exists(source))
                    {
                        File.Move(source, BackupPath(FilePath, index + 1), overwrite: true);
                    }
                }

                if (File.Exists(FilePath))
                {
                    File.Move(FilePath, BackupPath(FilePath, 1), overwrite: true);
                }
            }
            else if (File.Exists(FilePath))
            {
                File.Delete(FilePath);
            }

            var stream = new FileStream(FilePath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite);
            _writer = new StreamWriter(stream) { AutoFlush = false };
            _writer.Write(_header);
            _writer.Flush();
            _writtenBytes = _headerBytes;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"Log file rotation failed: {e.Message}");
        }
    }

    private static string BackupPath(string filePath, int index)
    {
        string directory = Path.GetDirectoryName(filePath) ?? string.Empty;
        string stem = Path.GetFileNameWithoutExtension(filePath);
        string extension = Path.GetExtension(filePath);
        return Path.Combine(directory, $"{stem}.{index}{extension}");
    }

    public void Flush()
    {
        lock (_lock)
        {
            try
            {
                _writer?.Flush();
            }
            catch (IOException e)
            {
                Trace.TraceWarning($"Log file write failed: {e.Message}");
            }
        }
    }

    public void Dispose()
    {
        _flushTimer?.Dispose();
        Flush();
        lock (_lock)
        {
            _writer?.Dispose();
            _writer = null;
        }

        _loggers.Clear();
    }
}
