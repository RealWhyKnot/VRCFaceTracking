using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using VRCFaceTracking.Core.Contracts.Services;
using VRCFaceTracking.Core.Params;
using VRCFaceTracking.Core.Params.Data;
using VRCFaceTracking.Core.Params.Data.Mutation;
using VRCFaceTracking.Core.Params.Expressions;

namespace VRCFaceTracking.Core.Tests;

[Collection("UnifiedTrackingState")]
public sealed class MutatorPipelineOrderTests
{
    private const float ExternalOpenness = 0.4f;
    private const float EyeRest = 0.9f;

    private sealed class NullSettings : ILocalSettingsService
    {
        public Task<T?> ReadSettingAsync<T>(string key, T? defaultValue, bool forceLocal, CancellationToken cancellationToken) => Task.FromResult(defaultValue);
        public Task SaveSettingAsync<T>(string key, T value, bool forceLocal, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task SaveAsync(object target, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task LoadAsync(object target, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class InlineDispatcher : IDispatcherService
    {
        public void Run(Action action) => action();
    }

    private sealed class ExternalEyes : IExternalTrackingSource, IDisposable
    {
        private readonly ManualResetEvent _arrived = new(initialState: false);

        public int Version => 0;

        public WaitHandle DataArrived => _arrived;

        public TimeSpan? SinceLastData => TimeSpan.Zero;

        public bool DrivesEyes => true;

        public bool DrivesFace => false;

        public List<float> SeenOpenness { get; } = [];

        public void Merge(UnifiedTrackingData data)
        {
            SeenOpenness.Add(data.Eye.Left.Openness);
            data.Eye.Left.Openness = ExternalOpenness;
            data.Eye.Right.Openness = ExternalOpenness;
        }

        public void Dispose() => _arrived.Dispose();
    }

    private sealed class DeferredDispatcher : IDispatcherService
    {
        private readonly Queue<Action> _queue = new();

        public int PendingCount => _queue.Count;

        public void Run(Action action) => _queue.Enqueue(action);

        public void Drain()
        {
            while (_queue.Count > 0)
            {
                _queue.Dequeue()();
            }
        }
    }

    private static int IndexOf<T>(TrackingMutation[] mutations) => Array.FindIndex(mutations, mutation => mutation is T);

    [Fact]
    public void DiscoveredOrderRunsGlitchFixesThenFillInThenAssistsThenCorrectorsThenSmoothing()
    {
        TrackingMutation[] mutations = TrackingMutation.GetImplementingMutations(ordered: true);

        int calibration = IndexOf<Calibration>(mutations);
        int glitch = IndexOf<TrackingGlitchFixes>(mutations);
        int fill = IndexOf<SignalFillIn>(mutations);
        int eyeAssists = IndexOf<EyeAssists>(mutations);
        int mouthAssists = IndexOf<MouthBrowAssists>(mutations);
        int correctors = IndexOf<Correctors>(mutations);
        int filter = IndexOf<Filter>(mutations);

        Assert.True(calibration >= 0 && glitch >= 0 && fill >= 0 && eyeAssists >= 0 && mouthAssists >= 0 && correctors >= 0 && filter >= 0);
        Assert.True(calibration < eyeAssists);
        Assert.True(glitch < fill);
        Assert.True(fill < eyeAssists);
        Assert.True(eyeAssists < mouthAssists);
        Assert.True(mouthAssists < correctors);
        Assert.True(correctors < filter);
    }

    [Fact]
    public async Task LoadAsyncInitializesAllDiscoveredMutationsEvenWithDeferredDispatcher()
    {
        var logger = new RecordingLogger<UnifiedTrackingMutator>();
        var dispatcher = new DeferredDispatcher();
        var mutator = new UnifiedTrackingMutator(logger, new NullSettings(), dispatcher);
        int expectedCount = TrackingMutation.GetImplementingMutations(ordered: true).Length;

        await mutator.LoadAsync(CancellationToken.None);

        Assert.True(dispatcher.PendingCount > 0);
        Assert.Empty(mutator.Mutations);
        int initLogs = logger.Entries.Count(entry =>
            entry.Level == LogLevel.Information
            && entry.Message.StartsWith("Initializing ", StringComparison.Ordinal));
        Assert.Equal(expectedCount, initLogs);

        dispatcher.Drain();

        Assert.Equal(expectedCount, mutator.Mutations.Count);
        Calibration calibration = Assert.Single(mutator.Mutations.OfType<Calibration>());
        Assert.NotNull(calibration.CalData);
    }

    [Fact]
    public void ExternalMergeFeedsGlitchFixesWhichFeedFillIn()
    {
        using var external = new ExternalEyes();
        var mutator = new UnifiedTrackingMutator(NullLogger<UnifiedTrackingMutator>.Instance, new NullSettings(), new InlineDispatcher(), external) { Enabled = true };
        var frozen = new UnifiedTrackingData();
        frozen.Eye.Left.Openness = 1f;
        frozen.Eye.Right.Openness = 1f;
        double now = 0;
        bool[] none = new bool[(int)UnifiedExpressions.Max];
        var capabilities = new SignalCapabilitySnapshot(none, eyeLeftLive: false, eyeRightLive: false, EyeRest, EyeRest, sampleCount: 100, version: 1, none, externalEyeLeft: true, externalEyeRight: true);
        var avatar = new AvatarParameterSnapshot(usesNativeFaceTracking: false, ["v2/EyeSquintLeft", "v2/EyeSquintRight"]);

        foreach (TrackingMutation mutation in TrackingMutation.GetImplementingMutations(ordered: true))
        {
            switch (mutation)
            {
                case TrackingGlitchFixes fixes:
                    fixes.IsActive = true;
                    fixes.QuietMouth = false;
                    fixes.StuckEyelidFallback = false;
                    fixes.RelaxOnFreeze = true;
                    fixes.NowSeconds = () => now;
                    fixes.RawInput = () => frozen;
                    mutator.Mutations.Add(fixes);
                    break;
                case SignalFillIn fill:
                    fill.IsActive = true;
                    fill.CheekToEyeSquint = false;
                    fill.EyeLidFill = true;
                    fill.EyeLidStrength = 1f;
                    fill.CurrentAvatar = () => avatar;
                    fill.Capabilities = () => capabilities;
                    mutator.Mutations.Add(fill);
                    break;
                default:
                    break;
            }
        }

        Assert.Equal(2, mutator.Mutations.Count);
        UnifiedTrackingData first = mutator.MutateData(frozen);
        Assert.Equal(ExternalOpenness, first.Eye.Left.Openness, 4);
        Assert.Equal(1f, first.Shapes[(int)UnifiedExpressions.EyeSquintLeft].Weight, 3);

        now = 2.5;
        UnifiedTrackingData output = mutator.MutateData(frozen);

        Assert.Equal([1f, 1f], external.SeenOpenness);
        Assert.Equal(0.7f, output.Eye.Left.Openness, 3);
        Assert.Equal(0f, output.Shapes[(int)UnifiedExpressions.EyeSquintLeft].Weight, 3);
        Assert.Equal(0f, output.Shapes[(int)UnifiedExpressions.EyeSquintRight].Weight, 3);
    }
}
