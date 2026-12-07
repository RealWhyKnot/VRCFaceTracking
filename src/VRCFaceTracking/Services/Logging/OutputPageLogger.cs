using Avalonia.Threading;
using Microsoft.Extensions.Logging;
using VRCFaceTracking.Core.Logging;
using VRCFaceTracking.Helpers;
using VRCFaceTracking.Models;

namespace VRCFaceTracking.Services.Logging;

internal sealed class OutputPageLogger : ILogger
{
    private const int MaxEntries = 10000;

    public static readonly BoundedObservableCollection<LogLine> AllLogs = new(MaxEntries);

    private static readonly Lock RingLock = new();
    private static readonly LogLine?[] Ring = new LogLine?[MaxEntries];
    private static readonly List<LogLine> SyncBatch = [];
    private static int RingHead;
    private static int RingCount;
    private static long TotalWritten;
    private static long SyncedSequence;
    private static int ViewerCount;
    private static DispatcherTimer? FlushTimer;
    private static int TimerStarted;

    private readonly string _categoryName;
    private readonly LogLevelGate _gate;

    public OutputPageLogger(string categoryName, LogLevelGate gate)
    {
        _categoryName = categoryName;
        _gate = gate;
    }

    internal static IReadOnlyList<LogLine> Pending
    {
        get
        {
            lock (RingLock)
            {
                var result = new List<LogLine>(RingCount);
                int start = (RingHead - RingCount + MaxEntries) % MaxEntries;
                for (int i = 0; i < RingCount; i++)
                {
                    if (Ring[(start + i) % MaxEntries] is { } line)
                    {
                        result.Add(line);
                    }
                }

                return result;
            }
        }
    }

    public static void AttachViewer()
    {
        Interlocked.Increment(ref ViewerCount);
        SyncToUi();
        if (HasPending())
        {
            EnsureFlushTimer();
        }
    }

    public static void DetachViewer()
    {
        if (Interlocked.Decrement(ref ViewerCount) <= 0)
        {
            Interlocked.CompareExchange(ref ViewerCount, 0, -1);
            FlushTimer?.Stop();
            Interlocked.Exchange(ref TimerStarted, 0);
        }
    }

    public static void Clear()
    {
        lock (RingLock)
        {
            Array.Clear(Ring);
            RingHead = 0;
            RingCount = 0;
            SyncedSequence = TotalWritten;
        }

        AllLogs.Clear();
    }

    public IDisposable BeginScope<TState>(TState state) where TState : notnull => default!;

    public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information || _gate.Verbose;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel))
        {
            return;
        }

        LogLine line = string.Equals(_categoryName, "\0VRCFT\0", StringComparison.Ordinal)
            ? new LogLine($"{formatter(state, exception)}", logLevel)
            : new LogLine($"[{_categoryName}] {logLevel}: {formatter(state, exception)}", logLevel);

        lock (RingLock)
        {
            Ring[RingHead] = line;
            RingHead = (RingHead + 1) % MaxEntries;
            if (RingCount < MaxEntries)
            {
                RingCount++;
            }

            TotalWritten++;
        }

        if (Volatile.Read(ref ViewerCount) > 0)
        {
            EnsureFlushTimer();
        }
    }

    private static bool HasPending()
    {
        lock (RingLock)
        {
            return TotalWritten > SyncedSequence;
        }
    }

    private static void EnsureFlushTimer()
    {
        if (Interlocked.CompareExchange(ref TimerStarted, 1, 0) != 0)
        {
            return;
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            StartFlushTimerOnUiThread();
        }
        else
        {
            Dispatcher.UIThread.Post(StartFlushTimerOnUiThread);
        }
    }

    private static void StartFlushTimerOnUiThread()
    {
        if (Volatile.Read(ref ViewerCount) <= 0)
        {
            Interlocked.Exchange(ref TimerStarted, 0);
            return;
        }

        FlushTimer ??= new DispatcherTimer(
            TimeSpan.FromMilliseconds(50),
            DispatcherPriority.Background,
            Flush);
        FlushTimer.Start();
    }

    private static void SyncToUi()
    {
        SyncBatch.Clear();
        bool resetNeeded;
        lock (RingLock)
        {
            long missed = TotalWritten - SyncedSequence;
            if (missed <= 0)
            {
                return;
            }

            int toCopy = missed >= RingCount ? RingCount : (int)missed;
            resetNeeded = missed >= RingCount && AllLogs.Count > 0;
            int start = (RingHead - toCopy + MaxEntries) % MaxEntries;
            for (int i = 0; i < toCopy; i++)
            {
                if (Ring[(start + i) % MaxEntries] is { } line)
                {
                    SyncBatch.Add(line);
                }
            }

            SyncedSequence = TotalWritten;
        }

        if (resetNeeded)
        {
            AllLogs.ResetWith(SyncBatch);
        }
        else
        {
            AllLogs.AddRange(SyncBatch);
        }

        SyncBatch.Clear();
    }

    private static void Flush(object? sender, EventArgs e)
    {
        if (Volatile.Read(ref ViewerCount) <= 0)
        {
            FlushTimer?.Stop();
            Interlocked.Exchange(ref TimerStarted, 0);
            return;
        }

        SyncToUi();

        if (!HasPending())
        {
            FlushTimer?.Stop();
            Interlocked.Exchange(ref TimerStarted, 0);
            if (HasPending() && Volatile.Read(ref ViewerCount) > 0)
            {
                EnsureFlushTimer();
            }
        }
    }
}
