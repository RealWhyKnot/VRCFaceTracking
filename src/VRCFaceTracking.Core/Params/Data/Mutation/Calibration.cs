using System.Diagnostics;
using Newtonsoft.Json;
using VRCFaceTracking.Core.Params.Expressions;

namespace VRCFaceTracking.Core.Params.Data.Mutation;

[MutationCard(TrackingCard.Calibration, Order = 0)]
public sealed class Calibration : TrackingMutation
{
    private const float FullRange = 0.98f;

    private MutationFrameClock _clock;
    private int _dirty;
    private int _saveGeneration;

    internal Func<double> NowSeconds { get; set; } = () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    internal bool IsDirty => Volatile.Read(ref _dirty) != 0;

    [MutationProperty("Calibration Blend", true, Order = 10, Step = 0.05f)]
    public float CalibrationBlend
    {
        get;
        set => field = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0f;
    } = 0.5f;

    [JsonProperty("LearnedRanges")]
    public CalibrationData CalData
    {
        get;
        set => field = value ?? new();
    } = new();

    [JsonIgnore]
    public CalibrationStatus Status
    {
        get
        {
            CalibrationData learnedData = CalData;
            IReadOnlyList<CalibrationParameter> shapes = learnedData.Shapes;
            Span<float> started = stackalloc float[(int)UnifiedExpressions.Max];
            int startedCount = 0;
            int learned = 0;
            int adjusted = 0;
            for (int i = 0; i < shapes.Count; i++)
            {
                CalibrationParameter shape = shapes[i];
                float progress = shape.Progress;
                if (progress <= 0f || shape.Max < CalibrationParameter.MinRange || !ExpressionCalibration.Includes(i))
                {
                    continue;
                }

                started[startedCount++] = progress;
                if (progress >= 1f)
                {
                    learned++;
                    if (shape.Max < FullRange)
                    {
                        adjusted++;
                    }
                }
            }

            float overall = OverallProgress(started[..startedCount]);
            CalibrationState state = !IsActive
                ? CalibrationState.Off
                : overall >= 1f ? CalibrationState.Ready : CalibrationState.Learning;
            float eyeLeftMax = learnedData.EyeOpennessLeft.Progress > 0f ? learnedData.EyeOpennessLeft.Max : 0f;
            float eyeRightMax = learnedData.EyeOpennessRight.Progress > 0f ? learnedData.EyeOpennessRight.Max : 0f;
            return new CalibrationStatus(state, overall, learned, startedCount, adjusted, eyeLeftMax, eyeRightMax);
        }
    }

    [JsonIgnore]
    public float Progress => Status.Progress;

    public override string Name => "Calibration";
    public override string Description => "Fits tracking to how far your face moves.";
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
        var step = CalibrationStep.For(_clock.Measure(NowSeconds(), out bool reset));
        CalibrationData learned = CalData;
        IReadOnlyList<CalibrationParameter> shapes = learned.GetTrackingShapes();
        if (reset)
        {
            foreach (CalibrationParameter shape in shapes)
            {
                shape.ForgetRest();
            }

            learned.EyeOpennessLeft.ForgetRest();
            learned.EyeOpennessRight.ForgetRest();
        }

        int saveGeneration = Volatile.Read(ref _saveGeneration);
        int count = Math.Min(shapes.Count, data.Shapes.Length);
        bool dirty = false;
        for (int i = 0; i < count; i++)
        {
            if (ExpressionCalibration.Includes(i))
            {
                dirty |= shapes[i].Learn(data.Shapes[i].Weight, step, saveGeneration);
            }
        }

        float strength = CalibrationBlend;
        ExpressionCalibration.Apply(data.Shapes.AsSpan(0, count), shapes, strength);
        dirty |= CalibrateEye(learned.EyeOpennessLeft, ref data.Eye.Left.Openness, step, strength, saveGeneration);
        dirty |= CalibrateEye(learned.EyeOpennessRight, ref data.Eye.Right.Openness, step, strength, saveGeneration);

        if (dirty)
        {
            MarkDirty();
        }
    }

    [MutationButton("Reset Calibration", Confirm = true, Order = 25)]
    public void ClearData()
    {
        CalData = new();
        MarkDirty();
    }

    private static bool CalibrateEye(CalibrationParameter eye, ref float openness, CalibrationStep step, float strength, int saveGeneration)
    {
        bool dirty = eye.Learn(openness, step, saveGeneration);
        openness = eye.BalanceEye(openness, strength);
        return dirty;
    }

    private static float OverallProgress(Span<float> started)
    {
        if (started.IsEmpty)
        {
            return 0f;
        }

        started.Sort();
        ReadOnlySpan<float> leading = started[(started.Length / 2)..];
        if (leading[0] >= 1f)
        {
            return 1f;
        }

        float sum = 0f;
        foreach (float progress in leading)
        {
            sum += progress;
        }

        return Math.Min(sum / leading.Length, MathF.BitDecrement(1f));
    }
}
