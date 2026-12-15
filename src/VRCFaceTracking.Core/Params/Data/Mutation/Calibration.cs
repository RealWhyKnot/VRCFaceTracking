using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using VRCFaceTracking.Core.Params.Expressions;

namespace VRCFaceTracking.Core.Params.Data.Mutation;

[MutationCard(TrackingCard.Calibration, Order = 0)]
public sealed partial class Calibration : TrackingMutation
{
    internal const int DefaultWindowSize = 64;
    internal const int MinWindowSize = 8;
    internal const int MaxWindowSize = 1024;
    internal const float DefaultStepDelta = 0.15f;

    private const float MinStepDelta = 0.01f;
    private const float MaxStepDelta = 1f;
    private const float MinEyeOpennessMax = 0.25f;

    private MutationFrameClock _clock;
    private int _dirty;
    private int _saveGeneration;

    internal Func<double> NowSeconds { get; set; } = () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    internal bool IsDirty => Volatile.Read(ref _dirty) != 0;

    [MutationProperty("Window Size", true, MinWindowSize, MaxWindowSize, Developer = true, Advanced = true, Order = 30)]
    public int WindowSize
    {
        get;
        set => field = Math.Clamp(value, MinWindowSize, MaxWindowSize);
    } = DefaultWindowSize;

    [MutationProperty("Step Delta", true, MinStepDelta, MaxStepDelta, Developer = true, Advanced = true, Order = 31, Step = MinStepDelta)]
    public float StepDelta
    {
        get;
        set => field = float.IsFinite(value) && value > 0f ? Math.Clamp(value, MinStepDelta, MaxStepDelta) : DefaultStepDelta;
    } = DefaultStepDelta;

    [MutationProperty("Calibration Blend", true, Order = 10, Step = 0.05f)]
    public float CalibrationBlend
    {
        get;
        set => field = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0f;
    } = 1f;

    [MutationProperty("Balance Eye Openness", true, Order = 15)]
    public bool CalibrateEyes { get; set; } = true;

    [MutationProperty("Resting Floor Removal", true, Order = 18, Advanced = true)]
    public bool SubtractRestingFloor { get; set; } = true;

    [MutationProperty("Continuous Calibration", true, Order = 20)]
    public bool ContinuousCalibration { get; set; }

    public CalibrationData CalData
    {
        get;
        set
        {
            CalibrationData next = value ?? new();
            ApplyWindowSize(next);
            field = next;
        }
    } = new();

    [JsonIgnore]
    public CalibrationStatus Status
    {
        get
        {
            CalibrationData learnedData = CalData;
            IReadOnlyList<CalibrationParameter> shapes = learnedData.Shapes;
            int total = shapes.Count;
            bool continuous = ContinuousCalibration;
            int learned = 0;
            int started = 0;
            int adjusted = 0;
            int pinnedHigh = 0;
            float sum = 0f;
            for (int i = 0; i < total; i++)
            {
                CalibrationParameter shape = shapes[i];
                if (continuous && shape.Max < CalibrationParameter.MinSpanAboveFloor)
                {
                    continue;
                }

                float progress = shape.Progress;
                sum += progress;
                if (progress > 0f)
                {
                    started++;
                }

                if (progress >= 1f)
                {
                    learned++;
                    if (shape.Max >= 0.99f)
                    {
                        pinnedHigh++;
                    }

                    if (shape.Max < 0.98f || shape.Min > 0.01f)
                    {
                        adjusted++;
                    }
                }
            }

            float aggregate = started == 0 ? 0f : Math.Clamp(sum / started, 0f, 1f);
            CalibrationState state = !IsActive
                ? CalibrationState.Off
                : learned > 0 && learned == started ? CalibrationState.Ready : CalibrationState.Learning;
            float eyeLeftMax = learnedData.EyeOpennessLeft.Progress > 0f ? learnedData.EyeOpennessLeft.Max : 0f;
            float eyeRightMax = learnedData.EyeOpennessRight.Progress > 0f ? learnedData.EyeOpennessRight.Max : 0f;
            return new CalibrationStatus(state, aggregate, learned, total, started, adjusted, pinnedHigh, eyeLeftMax, eyeRightMax);
        }
    }

    [JsonIgnore]
    public float Progress => Status.Progress;

    [JsonIgnore]
    public int LearnedShapeCount => Status.LearnedShapeCount;

    [JsonIgnore]
    public int TotalShapeCount => CalData.Shapes.Count;

    [JsonIgnore]
    public string StatusText => Status.Text;

    public override string Name => "Calibration";
    public override string Description => "Normalizes tracking data.";
    public override MutationPriority Priority => MutationPriority.Preprocessor;
    public override int PageOrder => 5;

    public override void Initialize(UnifiedTrackingData data) => _clock = default;

    internal bool ConsumeDirty()
    {
        if (Interlocked.Exchange(ref _dirty, 0) == 0)
        {
            return false;
        }

        Interlocked.Increment(ref _saveGeneration);
        return true;
    }

    internal void MarkDirty() => Volatile.Write(ref _dirty, 1);

    internal void MarkClean()
    {
        Volatile.Write(ref _dirty, 0);
        Interlocked.Increment(ref _saveGeneration);
    }

    public override void MutateData(ref UnifiedTrackingData data)
    {
        float dt = _clock.Measure(NowSeconds(), out bool reset);
        CalibrationData learned = CalData;
        bool continuous = ContinuousCalibration;
        float dropAlpha = 1f - MathF.Exp(-dt / CalibrationParameter.RestingDropTauSeconds);
        float riseAlpha = continuous ? 0f : 1f - MathF.Exp(-dt / CalibrationParameter.RestingRiseTauSeconds);
        int saveGeneration = Volatile.Read(ref _saveGeneration);
        bool dirty = false;

        IReadOnlyList<CalibrationParameter> shapes = learned.GetTrackingShapes();
        if (reset)
        {
            for (int i = 0; i < shapes.Count; i++)
            {
                shapes[i].ResetSamples();
            }

            learned.EyeOpennessLeft.ResetSamples();
            learned.EyeOpennessRight.ResetSamples();
        }

        int count = Math.Min(shapes.Count, data.Shapes.Length);
        for (int i = 0; i < count; i++)
        {
            CalibrationParameter shape = shapes[i];
            if (shape.UpdateCalibration(
                data.Shapes[i].Weight,
                continuous,
                Logger,
                dt,
                StepDelta,
                WindowSize,
                trackRestingFloor: true,
                minAllowedMax: CalibrationParameter.MinShapeMax,
                dropAlpha,
                riseAlpha,
                saveGeneration))
            {
                dirty = true;
            }
        }

        ApplyShapes(data.Shapes.AsSpan(0, count), shapes, continuous);
        if (CalibrateEyes)
        {
            dirty |= CalibrateEyeOpenness(learned.EyeOpennessLeft, ref data.Eye.Left.Openness, dt, dropAlpha, riseAlpha, saveGeneration);
            dirty |= CalibrateEyeOpenness(learned.EyeOpennessRight, ref data.Eye.Right.Openness, dt, dropAlpha, riseAlpha, saveGeneration);
        }

        if (dirty)
        {
            Volatile.Write(ref _dirty, 1);
        }
    }

    private void ApplyShapes(Span<UnifiedExpressionShape> frame, IReadOnlyList<CalibrationParameter> shapes, bool continuous)
    {
        float blend = CalibrationBlend;
        bool trim = SubtractRestingFloor;
        float minPeak = continuous ? CalibrationParameter.MinSpanAboveFloor : 0f;
        for (int i = 0; i < frame.Length; i++)
        {
            if (!MouthCalibration.Includes((UnifiedExpressions)i))
            {
                frame[i].Weight = shapes[i].CalculateParameter(frame[i].Weight, blend, trim, minPeak);
            }
        }

        MouthCalibration.Apply(frame, shapes, blend, trim, continuous);
    }

    private bool CalibrateEyeOpenness(CalibrationParameter eye, ref float openness, float dt, float dropAlpha, float riseAlpha, int saveGeneration)
    {
        bool dirty = eye.UpdateCalibration(
            openness,
            ContinuousCalibration,
            Logger,
            dt,
            StepDelta,
            WindowSize,
            trackRestingFloor: false,
            minAllowedMax: MinEyeOpennessMax,
            dropAlpha,
            riseAlpha,
            saveGeneration);

        openness = eye.CalculateParameter(
            openness,
            CalibrationBlend,
            subtractFloor: false,
            minEffectiveMax: MinEyeOpennessMax);
        return dirty;
    }

    [MutationButton("Log Data", Developer = true, Advanced = true, Order = 40)]
    public void LogData()
    {
        if (!Logger.IsEnabled(LogLevel.Information))
        {
            return;
        }

        LogWindow(Logger, StepDelta, WindowSize);
        IReadOnlyList<CalibrationParameter> shapes = CalData.Shapes;
        Span<UnifiedExpressionShape> raw = stackalloc UnifiedExpressionShape[shapes.Count];
        int count;
        using (UnifiedTracking.LockData())
        {
            UnifiedExpressionShape[] live = UnifiedTracking.Data.Shapes;
            count = Math.Min(shapes.Count, live.Length);
            live.AsSpan(0, count).CopyTo(raw);
        }

        Span<UnifiedExpressionShape> weighted = stackalloc UnifiedExpressionShape[count];
        raw[..count].CopyTo(weighted);
        ApplyShapes(weighted, shapes, ContinuousCalibration);
        for (int i = 0; i < count; i++)
        {
            LogShape(Logger, (UnifiedExpressions)i, shapes[i].Max, raw[i].Weight, weighted[i].Weight);
        }
    }

    [MutationButton("Reset Calibration", Confirm = true, Advanced = true, Order = 25)]
    public void ClearData()
    {
        CalData = new();
        Volatile.Write(ref _dirty, 1);
    }

    private void ApplyWindowSize(CalibrationData learned)
    {
        IReadOnlyList<CalibrationParameter> shapes = learned.Shapes;
        for (int i = 0; i < shapes.Count; i++)
        {
            shapes[i].Resize(WindowSize);
        }

        learned.EyeOpennessLeft.Resize(WindowSize);
        learned.EyeOpennessRight.Resize(WindowSize);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Logging Calibration data: delta: {Delta} points: {Points}")]
    private static partial void LogWindow(ILogger logger, float delta, int points);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Shape}\n  max value: {Max}\n  raw value: {Raw}\n  weighted value: {Weighted}")]
    private static partial void LogShape(ILogger logger, UnifiedExpressions shape, float max, float raw, float weighted);
}
