using System.Diagnostics;
using VRCFaceTracking.Core.Params.Expressions;

namespace VRCFaceTracking.Core.Params.Data.Mutation;

[MutationCard(TrackingCard.Smoothing)]
public sealed class Filter : TrackingMutation
{
    internal const float DefaultSmoothing = 0.5f;
    internal const float DefaultMinCutoff = 2f;
    internal const float DefaultBeta = 4f;
    internal const float DefaultDerivativeCutoff = 2f;
    internal const int CurrentTimingVersion = 1;
    private const float MinimumCutoff = 0.001f;
    private const float LegacyDerivativeCutoffThreshold = 0.15f;

    private readonly EuroFilter[] _shapes;
    private readonly EuroFilter _gazeLeftX;
    private readonly EuroFilter _gazeLeftY;
    private readonly EuroFilter _gazeRightX;
    private readonly EuroFilter _gazeRightY;
    private readonly EuroFilter _pupilLeft;
    private readonly EuroFilter _pupilRight;
    private readonly EuroFilter _opennessLeft;
    private readonly EuroFilter _opennessRight;
    private readonly EuroFilter _headYaw;
    private readonly EuroFilter _headPitch;
    private readonly EuroFilter _headRoll;
    private readonly EuroFilter _headPosX;
    private readonly EuroFilter _headPosY;
    private readonly EuroFilter _headPosZ;

    private float _minCutoff = DefaultMinCutoff;
    private float _beta = DefaultBeta;
    private MutationFrameClock _clock;

    internal Func<double> NowSeconds { get; set; } = () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    public Filter()
    {
        _shapes = new EuroFilter[(int)UnifiedExpressions.Max];
        for (int i = 0; i < _shapes.Length; i++)
        {
            _shapes[i] = new EuroFilter(this);
        }

        _gazeLeftX = new EuroFilter(this);
        _gazeLeftY = new EuroFilter(this);
        _gazeRightX = new EuroFilter(this);
        _gazeRightY = new EuroFilter(this);
        _pupilLeft = new EuroFilter(this);
        _pupilRight = new EuroFilter(this);
        _opennessLeft = new EuroFilter(this);
        _opennessRight = new EuroFilter(this);
        _headYaw = new EuroFilter(this);
        _headPitch = new EuroFilter(this);
        _headRoll = new EuroFilter(this);
        _headPosX = new EuroFilter(this);
        _headPosY = new EuroFilter(this);
        _headPosZ = new EuroFilter(this);
    }

    [MutationProperty("Smoothing", true, Step = 0.05f)]
    public float Smoothing
    {
        get;
        set
        {
            field = SanitizeSmoothing(value);
            _minCutoff = MinCutoffFor(field);
            _beta = BetaFor(field);
        }
    } = DefaultSmoothing;

    [MutationProperty("Minimum Cutoff", true, 0f, 10f, Developer = true, Advanced = true, Step = 0.01f)]
    public float MinCutoff
    {
        get => _minCutoff;
        set => _minCutoff = float.IsFinite(value) ? Math.Max(value, MinimumCutoff) : DefaultMinCutoff;
    }

    [MutationProperty("Beta", true, 0f, 10f, Developer = true, Advanced = true, Step = 0.01f)]
    public float Beta
    {
        get => _beta;
        set => _beta = float.IsFinite(value) ? Math.Max(value, 0f) : DefaultBeta;
    }

    [MutationProperty("Derivative Cutoff", true, 0f, 5f, Developer = true, Advanced = true, Step = 0.01f)]
    public float DerivativeCutoff
    {
        get;
        set => field = float.IsFinite(value) ? Math.Max(value, MinimumCutoff) : DefaultDerivativeCutoff;
    } = DefaultDerivativeCutoff;

    public int TimingVersion { get; set; }

    internal async Task MigrateTimingDefaultsAsync(CancellationToken cancellationToken)
    {
        if (TimingVersion >= CurrentTimingVersion)
        {
            return;
        }

        if (DerivativeCutoff <= LegacyDerivativeCutoffThreshold)
        {
            DerivativeCutoff = DefaultDerivativeCutoff;
            _minCutoff = MinCutoffFor(Smoothing);
            _beta = BetaFor(Smoothing);
        }

        TimingVersion = CurrentTimingVersion;
        await SaveAsync(cancellationToken).ConfigureAwait(false);
    }

    internal static float MinCutoffFor(float smoothing) => DefaultMinCutoff * MathF.Pow(2f, 1f - (2f * SanitizeSmoothing(smoothing)));

    internal static float BetaFor(float smoothing) => DefaultBeta * MathF.Pow(2f, 1f - (2f * SanitizeSmoothing(smoothing)));

    private static float SanitizeSmoothing(float value) => float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : DefaultSmoothing;

    public override string Name => "Data Filter";
    public override string Description => "Default data filtering for VRCFaceTracking expressions.";
    public override MutationPriority Priority => MutationPriority.Postprocessor;
    public override int Order => 100;
    public override int PageOrder => 7;

    public override void MutateData(ref UnifiedTrackingData data)
    {
        float dt = _clock.Measure(NowSeconds(), out bool reset);

        for (int i = 0; i < _shapes.Length; i++)
        {
            data.Shapes[i].Weight = _shapes[i].Apply(data.Shapes[i].Weight, dt, reset);
        }

        data.Eye.Left.Openness = _opennessLeft.Apply(data.Eye.Left.Openness, dt, reset);
        data.Eye.Left.PupilDiameter_MM = _pupilLeft.Apply(data.Eye.Left.PupilDiameter_MM, dt, reset);
        data.Eye.Left.Gaze.x = _gazeLeftX.Apply(data.Eye.Left.Gaze.x, dt, reset);
        data.Eye.Left.Gaze.y = _gazeLeftY.Apply(data.Eye.Left.Gaze.y, dt, reset);

        data.Eye.Right.Openness = _opennessRight.Apply(data.Eye.Right.Openness, dt, reset);
        data.Eye.Right.PupilDiameter_MM = _pupilRight.Apply(data.Eye.Right.PupilDiameter_MM, dt, reset);
        data.Eye.Right.Gaze.x = _gazeRightX.Apply(data.Eye.Right.Gaze.x, dt, reset);
        data.Eye.Right.Gaze.y = _gazeRightY.Apply(data.Eye.Right.Gaze.y, dt, reset);

        data.Head.HeadYaw = _headYaw.Apply(data.Head.HeadYaw, dt, reset);
        data.Head.HeadPitch = _headPitch.Apply(data.Head.HeadPitch, dt, reset);
        data.Head.HeadRoll = _headRoll.Apply(data.Head.HeadRoll, dt, reset);
        data.Head.HeadPosX = _headPosX.Apply(data.Head.HeadPosX, dt, reset);
        data.Head.HeadPosY = _headPosY.Apply(data.Head.HeadPosY, dt, reset);
        data.Head.HeadPosZ = _headPosZ.Apply(data.Head.HeadPosZ, dt, reset);
    }
}
