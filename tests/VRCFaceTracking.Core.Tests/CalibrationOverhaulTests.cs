using System.Collections.ObjectModel;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json;
using VRCFaceTracking.Core.Contracts.Services;
using VRCFaceTracking.Core.Helpers;
using VRCFaceTracking.Core.Library;
using VRCFaceTracking.Core.Params.Data;
using VRCFaceTracking.Core.Params.Data.Mutation;
using VRCFaceTracking.Core.Params.Expressions;
using VRCFaceTracking.Core.Types;

namespace VRCFaceTracking.Core.Tests;

[Collection("UnifiedTrackingState")]
public sealed class CalibrationOverhaulTests
{
    private static void SetShape(UnifiedTrackingData data, UnifiedExpressions shape, float weight) =>
        data.Shapes[(int)shape].Weight = weight;

    private static float Shape(UnifiedTrackingData data, UnifiedExpressions shape) =>
        data.Shapes[(int)shape].Weight;

    [Fact]
    public void SingleAndTwoFrameOutlierSpikesDoNotLockMaxToOne()
    {
        double earlyNow = 0;
        var early = new Calibration { IsActive = true, WindowSize = 64, NowSeconds = () => earlyNow };
        var data = new UnifiedTrackingData();
        for (int i = 0; i < 6; i++)
        {
            earlyNow += 0.06;
            SetShape(data, UnifiedExpressions.JawOpen, i % 2 == 0 ? 0.55f : 0f);
            early.MutateData(ref data);
        }

        earlyNow += 0.06;
        SetShape(data, UnifiedExpressions.JawOpen, 1f);
        early.MutateData(ref data);
        Assert.Equal(0.55f, early.CalData.Shapes[(int)UnifiedExpressions.JawOpen].Max, 3);

        double fullNow = 0;
        var full = new Calibration { IsActive = true, WindowSize = 64, NowSeconds = () => fullNow };
        for (int i = 0; i < 61; i++)
        {
            fullNow += 0.06;
            SetShape(data, UnifiedExpressions.JawOpen, i % 2 == 0 ? 0.55f : 0f);
            full.MutateData(ref data);
        }

        float[] tail = [1f, 0f, 1f];
        foreach (float sample in tail)
        {
            fullNow += 0.06;
            SetShape(data, UnifiedExpressions.JawOpen, sample);
            full.MutateData(ref data);
        }

        CalibrationParameter jaw = full.CalData.Shapes[(int)UnifiedExpressions.JawOpen];
        Assert.Equal(1f, jaw.Progress, 4);
        Assert.Equal(0.55f, jaw.Max, 3);
    }

    [Fact]
    public void PoisonedMaxDecaysUnderContinuousCalibrationWhileIdleShapeDoesNot()
    {
        double now = 0;
        var calibration = new Calibration
        {
            IsActive = true,
            ContinuousCalibration = true,
            WindowSize = 64,
            NowSeconds = () => now,
        };
        CalibrationParameter jaw = calibration.CalData.Shapes[(int)UnifiedExpressions.JawOpen];
        CalibrationParameter idle = calibration.CalData.Shapes[(int)UnifiedExpressions.CheekPuffLeft];
        jaw.Progress = 1f;
        jaw.Max = 0.99f;
        idle.Progress = 1f;
        idle.Max = 0.99f;

        var data = new UnifiedTrackingData();
        for (int i = 0; i < 2000; i++)
        {
            now += 0.1;
            SetShape(data, UnifiedExpressions.JawOpen, i % 2 == 0 ? 0.50f : 0f);
            SetShape(data, UnifiedExpressions.CheekPuffLeft, 0f);
            calibration.MutateData(ref data);
        }

        Assert.InRange(jaw.Max, 0.50f, 0.70f);
        Assert.Equal(0.99f, idle.Max, 4);
    }

    [Fact]
    public void RestingFloorRemovesPersistentLeakSnapsToZeroAndRespectsGuards()
    {
        double now = 0;
        var calibration = new Calibration
        {
            IsActive = true,
            SubtractRestingFloor = true,
            NowSeconds = () => now,
        };
        CalibrationParameter jaw = calibration.CalData.Shapes[(int)UnifiedExpressions.JawOpen];
        jaw.Progress = 1f;
        jaw.Max = 0.80f;

        var data = new UnifiedTrackingData();
        for (int i = 0; i < 1800; i++)
        {
            now += 0.1;
            SetShape(data, UnifiedExpressions.JawOpen, 0.12f);
            calibration.MutateData(ref data);
        }

        Assert.InRange(jaw.Min, 0.11f, 0.12f);
        Assert.InRange(Shape(data, UnifiedExpressions.JawOpen), 0f, 0.02f);

        calibration.SubtractRestingFloor = false;
        now += 0.1;
        SetShape(data, UnifiedExpressions.JawOpen, 0.12f);
        calibration.MutateData(ref data);
        Assert.Equal(0.12f / 0.80f, Shape(data, UnifiedExpressions.JawOpen), 2);

        calibration.SubtractRestingFloor = true;
        now += 0.1;
        SetShape(data, UnifiedExpressions.JawOpen, 0f);
        calibration.MutateData(ref data);
        Assert.Equal(0f, jaw.Min);

        CalibrationParameter lowMax = calibration.CalData.Shapes[(int)UnifiedExpressions.BrowInnerUpLeft];
        lowMax.Progress = 1f;
        lowMax.Max = 0.22f;
        for (int i = 0; i < 1800; i++)
        {
            now += 0.1;
            SetShape(data, UnifiedExpressions.BrowInnerUpLeft, 0.50f);
            calibration.MutateData(ref data);
        }

        Assert.True(lowMax.Min <= 0.1201f);
        Assert.True(lowMax.Max - lowMax.Min >= CalibrationParameter.MinSpanAboveFloor - 1e-4f);
    }

    [Fact]
    public void CalculateParameterAlwaysClampsToZeroOneRange()
    {
        var parameter = new CalibrationParameter
        {
            Name = "JawOpen",
            Progress = 1f,
            Max = 0.60f,
            Min = 0.12f,
        };

        Assert.Equal(1f, parameter.CalculateParameter(0.95f, 1f));
        Assert.Equal(0f, parameter.CalculateParameter(0.05f, 1f));
        Assert.Equal(0.5f, parameter.CalculateParameter(0.36f, 1f), 4);
        Assert.True(float.IsNaN(parameter.CalculateParameter(float.NaN, 1f)));
    }

    [Fact]
    public async Task RestoredSaturatedProgressDoesNotSpamLogsOrCorruptMaxWithZeros()
    {
        const string Saved = "{\"windowSize\":128,\"continuousCalibration\":true,\"calData\":{\"Shapes\":[{\"name\":\"EyeSquintRight\",\"progress\":1.0,\"max\":0.8}]},\"IsActive\":true}";
        Calibration loaded = (await JsonText.ToObjectAsync<Calibration>(Saved, CancellationToken.None))!;
        var logger = new RecordingLogger();
        double now = 0;
        loaded.Logger = logger;
        loaded.NowSeconds = () => now;

        var data = new UnifiedTrackingData();
        for (int i = 0; i < 20; i++)
        {
            now += 0.06;
            data.Shapes[0].Weight = i % 2 == 0 ? 0.40f : 0f;
            loaded.MutateData(ref data);
        }

        Assert.DoesNotContain(logger.Entries, entry => entry.Message.Contains("Data saturated window", StringComparison.Ordinal));
        Assert.Equal(0.8f, loaded.CalData.Shapes[0].Max, 4);

        for (int i = 0; i < 16; i++)
        {
            now += 0.06;
            data.Shapes[0].Weight = i % 2 == 0 ? 0.90f : 0f;
            loaded.MutateData(ref data);
        }

        Assert.Equal(0.90f, loaded.CalData.Shapes[0].Max, 3);
    }

    [Fact]
    public void PerEyeOpennessCalibrationBalancesAsymmetricEyesAndProtectsClosedEyes()
    {
        double now = 0;
        var calibration = new Calibration
        {
            IsActive = true,
            CalibrateEyes = true,
            WindowSize = 32,
            NowSeconds = () => now,
        };

        var data = new UnifiedTrackingData();
        for (int i = 0; i < 40; i++)
        {
            now += 0.06;
            bool open = i % 2 == 0;
            data.Eye.Left.Openness = open ? 0.89f : 0f;
            data.Eye.Right.Openness = open ? 0.64f : 0f;
            calibration.MutateData(ref data);
        }

        Assert.Equal(0.89f, calibration.CalData.EyeOpennessLeft.Max, 3);
        Assert.Equal(0.64f, calibration.CalData.EyeOpennessRight.Max, 3);
        Assert.Equal(0f, calibration.CalData.EyeOpennessLeft.Min);
        Assert.Equal(0f, calibration.CalData.EyeOpennessRight.Min);

        now += 0.06;
        data.Eye.Left.Openness = 0.89f;
        data.Eye.Right.Openness = 0.64f;
        calibration.MutateData(ref data);
        Assert.Equal(1f, data.Eye.Left.Openness, 3);
        Assert.Equal(1f, data.Eye.Right.Openness, 3);

        now += 0.06;
        data.Eye.Left.Openness = 0f;
        data.Eye.Right.Openness = 0f;
        calibration.MutateData(ref data);
        Assert.Equal(0f, data.Eye.Left.Openness, 4);
        Assert.Equal(0f, data.Eye.Right.Openness, 4);

        double closedNow = 0;
        var closedEyeCalibration = new Calibration
        {
            IsActive = true,
            CalibrateEyes = true,
            WindowSize = 16,
            NowSeconds = () => closedNow,
        };
        for (int i = 0; i < 20; i++)
        {
            closedNow += 0.06;
            data.Eye.Right.Openness = i % 2 == 0 ? 0.15f : 0f;
            closedEyeCalibration.MutateData(ref data);
        }

        closedNow += 0.06;
        data.Eye.Right.Openness = 0.15f;
        closedEyeCalibration.MutateData(ref data);
        Assert.Equal(0.15f, data.Eye.Right.Openness, 3);
    }

    [Fact]
    public void CalibrationStatusReportsHealthMetrics()
    {
        var calibration = new Calibration { IsActive = true };
        CalibrationParameter jaw = calibration.CalData.Shapes[(int)UnifiedExpressions.JawOpen];
        jaw.Progress = 1f;
        jaw.Max = 0.65f;

        CalibrationParameter pinned = calibration.CalData.Shapes[(int)UnifiedExpressions.MouthCornerPullLeft];
        pinned.Progress = 1f;
        pinned.Max = 0.995f;

        CalibrationParameter learning = calibration.CalData.Shapes[(int)UnifiedExpressions.MouthCornerPullRight];
        learning.Progress = 0.5f;
        learning.Max = 0.50f;

        calibration.CalData.EyeOpennessLeft.Progress = 1f;
        calibration.CalData.EyeOpennessLeft.Max = 0.89f;
        calibration.CalData.EyeOpennessRight.Progress = 0.5f;
        calibration.CalData.EyeOpennessRight.Max = 0.64f;

        CalibrationStatus status = calibration.Status;
        Assert.Equal(CalibrationState.Learning, status.State);
        Assert.Equal(3, status.ActiveShapeCount);
        Assert.Equal(2, status.LearnedShapeCount);
        Assert.Equal(1, status.AdjustedShapeCount);
        Assert.Equal(1, status.PinnedHighCount);
        Assert.Equal(0.89f, status.EyeLeftMax, 3);
        Assert.Equal(0.64f, status.EyeRightMax, 3);

        learning.Progress = 1f;
        Assert.Equal(CalibrationState.Ready, calibration.Status.State);
    }

    [Fact]
    public async Task CalibrationJsonRoundTripsIdenticallyAndLoadsLegacyFormat()
    {
        const string Legacy = "{\"calibrationBlend\":0.5,\"continuousCalibration\":true,\"calData\":{\"Shapes\":[{\"name\":\"EyeSquintRight\",\"progress\":0.5,\"max\":0.75}]},\"Name\":\"Calibration\",\"IsActive\":true}";
        Calibration legacy = (await JsonText.ToObjectAsync<Calibration>(Legacy, CancellationToken.None))!;

        Assert.Equal(0f, legacy.CalData.Shapes[0].Min);
        Assert.Equal("EyeOpennessLeft", legacy.CalData.EyeOpennessLeft.Name);
        Assert.Equal("EyeOpennessRight", legacy.CalData.EyeOpennessRight.Name);
        Assert.True(legacy.CalibrateEyes);
        Assert.True(legacy.SubtractRestingFloor);

        var calibration = new Calibration
        {
            IsActive = true,
            CalibrateEyes = false,
            SubtractRestingFloor = false,
        };
        calibration.CalData.Shapes[(int)UnifiedExpressions.JawOpen].Max = 0.72f;
        calibration.CalData.Shapes[(int)UnifiedExpressions.JawOpen].Min = 0.08f;
        calibration.CalData.Shapes[(int)UnifiedExpressions.JawOpen].Progress = 1f;
        calibration.CalData.EyeOpennessLeft.Max = 0.88f;
        calibration.CalData.EyeOpennessLeft.Progress = 1f;
        calibration.CalData.EyeOpennessRight.Max = 0.66f;
        calibration.CalData.EyeOpennessRight.Progress = 0.75f;

        string json = JsonConvert.SerializeObject(calibration);
        var fresh = new Calibration();
        JsonConvert.PopulateObject(json, fresh);

        Assert.Equal(json, JsonConvert.SerializeObject(fresh));
    }

    [Fact]
    public async Task PeriodicDirtySaveWritesOnlyWhenDirtyAndStopsCleanly()
    {
        var settings = new CountingSettings();
        var dispatcher = new InlineDispatcher();
        var mutator = new UnifiedTrackingMutator(NullLogger<UnifiedTrackingMutator>.Instance, settings, dispatcher) { Enabled = true };
        double now = 0;
        var calibration = new Calibration { IsActive = true, NowSeconds = () => now };
        mutator.Mutations.Add(calibration);

        Assert.Equal(0, await mutator.SaveDirtyMutationsAsync(CancellationToken.None));
        Assert.Equal(0, settings.SaveCount);

        var data = new UnifiedTrackingData();
        now += 0.06;
        SetShape(data, UnifiedExpressions.JawOpen, 0.60f);
        calibration.MutateData(ref data);

        Assert.True(calibration.IsDirty);
        Assert.Equal(1, await mutator.SaveDirtyMutationsAsync(CancellationToken.None));
        Assert.Equal(1, settings.SaveCount);
        Assert.False(calibration.IsDirty);

        Assert.Equal(0, await mutator.SaveDirtyMutationsAsync(CancellationToken.None));
        Assert.Equal(1, settings.SaveCount);

        calibration.ClearData();
        Assert.True(calibration.IsDirty);
        Assert.Equal(1, await mutator.SaveDirtyMutationsAsync(CancellationToken.None));
        Assert.Equal(2, settings.SaveCount);

        var timeProvider = new ManualTimeProvider();
        using var main = new MainStandalone(
            NullLogger<MainStandalone>.Instance,
            new StubLibManager(dispatcher),
            mutator,
            TimeSpan.FromSeconds(5),
            timeProvider);

        main.StartPeriodicSave();
        now += 0.06;
        SetShape(data, UnifiedExpressions.JawOpen, 0.75f);
        calibration.MutateData(ref data);

        Task saveAttempt = settings.WaitForNextAttemptAsync(CancellationToken.None);
        timeProvider.Advance(TimeSpan.FromSeconds(5));
        await saveAttempt;
        Assert.Equal(3, settings.SaveCount);

        await main.StopPeriodicSaveAsync();
        int afterStop = settings.SaveCount;
        timeProvider.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(afterStop, settings.SaveCount);
    }

    [Fact]
    public async Task TeardownStillSavesAndResetsWhenBackgroundSaveThrows()
    {
        var settings = new CountingSettings { FailNextSave = true };
        var dispatcher = new InlineDispatcher();
        var libManager = new StubLibManager(dispatcher);
        var mutator = new UnifiedTrackingMutator(NullLogger<UnifiedTrackingMutator>.Instance, settings, dispatcher) { Enabled = true };
        var calibration = new Calibration { IsActive = true };
        mutator.Mutations.Add(calibration);
        var timeProvider = new ManualTimeProvider();

        using var main = new MainStandalone(
            NullLogger<MainStandalone>.Instance,
            libManager,
            mutator,
            TimeSpan.FromSeconds(5),
            timeProvider);

        main.StartPeriodicSave();
        calibration.ClearData();

        Task failedAttempt = settings.WaitForNextAttemptAsync(CancellationToken.None);
        timeProvider.Advance(TimeSpan.FromSeconds(5));
        await failedAttempt;
        Assert.Equal(0, settings.SaveCount);

        await main.TeardownAsync(CancellationToken.None);
        Assert.Equal(1, libManager.TeardownCount);
        Assert.True(settings.SaveCount >= 1);
    }

    private sealed class CountingSettings : ILocalSettingsService
    {
        private int _saveCount;
        private TaskCompletionSource _nextAttempt = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int SaveCount => Volatile.Read(ref _saveCount);

        public bool FailNextSave { get; set; }

        public Task WaitForNextAttemptAsync(CancellationToken cancellationToken) =>
            Volatile.Read(ref _nextAttempt).Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

        public Task<T?> ReadSettingAsync<T>(string key, T? defaultValue, bool forceLocal, CancellationToken cancellationToken) =>
            Task.FromResult(defaultValue);

        public Task SaveSettingAsync<T>(string key, T value, bool forceLocal, CancellationToken cancellationToken)
        {
            if (FailNextSave)
            {
                FailNextSave = false;
                SignalAttempt();
                return Task.FromException(new InvalidOperationException("Simulated periodic save failure"));
            }

            Interlocked.Increment(ref _saveCount);
            SignalAttempt();
            return Task.CompletedTask;
        }

        public Task SaveAsync(object target, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task LoadAsync(object target, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        private void SignalAttempt()
        {
            TaskCompletionSource previous = Interlocked.Exchange(
                ref _nextAttempt,
                new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
            previous.TrySetResult();
        }
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private readonly Lock _gate = new();
        private readonly List<ManualTimer> _timers = [];
        private DateTimeOffset _now = DateTimeOffset.UnixEpoch;

        public override DateTimeOffset GetUtcNow()
        {
            lock (_gate)
            {
                return _now;
            }
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(this, callback, state);
            timer.Change(dueTime, period);
            lock (_gate)
            {
                _timers.Add(timer);
            }

            return timer;
        }

        public void Advance(TimeSpan delta)
        {
            List<(TimerCallback Callback, object? State)> due = [];
            lock (_gate)
            {
                _now += delta;
                foreach (ManualTimer timer in _timers)
                {
                    if (timer.TryFire(_now))
                    {
                        due.Add((timer.Callback, timer.State));
                    }
                }
            }

            foreach ((TimerCallback callback, object? state) in due)
            {
                callback(state);
            }
        }

        private sealed class ManualTimer : ITimer
        {
            private readonly ManualTimeProvider _provider;
            private DateTimeOffset? _nextDue;
            private TimeSpan _period = Timeout.InfiniteTimeSpan;
            private bool _disposed;

            public ManualTimer(ManualTimeProvider provider, TimerCallback callback, object? state)
            {
                _provider = provider;
                Callback = callback;
                State = state;
            }

            public TimerCallback Callback { get; }

            public object? State { get; }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (_provider._gate)
                {
                    if (_disposed)
                    {
                        return false;
                    }

                    _period = period;
                    _nextDue = dueTime == Timeout.InfiniteTimeSpan ? null : _provider._now + dueTime;
                    return true;
                }
            }

            public bool TryFire(DateTimeOffset now)
            {
                if (_disposed || _nextDue is null || _nextDue > now)
                {
                    return false;
                }

                _nextDue = _period <= TimeSpan.Zero ? null : now + _period;
                return true;
            }

            public void Dispose()
            {
                lock (_provider._gate)
                {
                    if (_disposed)
                    {
                        return;
                    }

                    _disposed = true;
                    _nextDue = null;
                    _provider._timers.Remove(this);
                }
            }

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    private sealed class InlineDispatcher : IDispatcherService
    {
        public void Run(Action action) => action();
    }

    private sealed class StubLibManager : ILibManager
    {
        public StubLibManager(IDispatcherService dispatcher)
        {
            InitProgress = new ModuleInitProgress(dispatcher);
        }

        public int TeardownCount { get; private set; }

        public ObservableCollection<ModuleMetadataInternal> LoadedModulesMetadata { get; } = [];

        public ModuleInitProgress InitProgress { get; }

        public CameraStreamRegistry CameraStreams { get; } = new();

        public TrackingOwnershipSnapshot GetOwnershipSnapshot() => TrackingOwnershipSnapshot.Empty;

        public void Initialize()
        {
        }

        public void TeardownAllAndReset() => TeardownCount++;

        public void SetImageStreamEnabled(bool enabled)
        {
        }

        public bool SendCameraControl(Guid moduleId, CameraControlCommand command) => false;
    }
}
