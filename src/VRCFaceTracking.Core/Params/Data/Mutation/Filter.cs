using System.Diagnostics;
using VRCFaceTracking.Core.Params.Expressions;

namespace VRCFaceTracking.Core.Params.Data.Mutation;

[MutationCard(TrackingCard.Smoothing)]
public sealed class Filter : TrackingMutation
{
    internal const float DefaultSmoothing = 0.5f;
    internal const float DefaultMinCutoff = 2f;
    internal const float DefaultBeta = 4f;
    private const float DerivativeCutoff = 2f;

    private readonly EuroFilter[] _shapes = new EuroFilter[(int)UnifiedExpressions.Max];
    private EuroFilter _gazeLeftX;
    private EuroFilter _gazeLeftY;
    private EuroFilter _gazeRightX;
    private EuroFilter _gazeRightY;
    private EuroFilter _pupilLeft;
    private EuroFilter _pupilRight;
    private EuroFilter _opennessLeft;
    private EuroFilter _opennessRight;
    private EuroFilter _headYaw;
    private EuroFilter _headPitch;
    private EuroFilter _headRoll;
    private EuroFilter _headPosX;
    private EuroFilter _headPosY;
    private EuroFilter _headPosZ;

    private float _minCutoff = DefaultMinCutoff;
    private float _beta = DefaultBeta;
    private MutationFrameClock _clock;

    internal Func<double> NowSeconds { get; set; } = () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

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

    [MutationProperty("Smooth mouth and jaw", true, Order = 1)]
    public bool SmoothMouth { get; set; } = true;

    internal static float MinCutoffFor(float smoothing) => DefaultMinCutoff * MathF.Pow(2f, 1f - (2f * SanitizeSmoothing(smoothing)));

    internal static float BetaFor(float smoothing) => DefaultBeta * MathF.Pow(2f, 1f - (2f * SanitizeSmoothing(smoothing)));

    private static float SanitizeSmoothing(float value) => float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : DefaultSmoothing;

    public override string Name => "Data Filter";
    public override string Description => "Default data filtering for VRCFaceTracking expressions.";
    public override MutationPriority Priority => MutationPriority.Postprocessor;
    public override int Order => 100;
    public override int PageOrder => 7;

    public override void Initialize(UnifiedTrackingData data) => _clock = default;

    public override void MutateData(ref UnifiedTrackingData data)
    {
        float smoothing = Smoothing;
        if (smoothing == 0f)
        {
            _clock = default;
            return;
        }

        float mix = Math.Min(1f, smoothing / DefaultSmoothing);
        float dt = _clock.Measure(NowSeconds(), out bool reset);
        float twoPiDt = 2f * MathF.PI * dt;
        float minCutoff = _minCutoff;
        float beta = _beta;
        float alphaDeriv = EuroFilter.Alpha(DerivativeCutoff, twoPiDt);

        bool smoothMouth = SmoothMouth;
        for (int i = 0; i < _shapes.Length; i++)
        {
            bool bypass = !smoothMouth && i is
                (>= (int)UnifiedExpressions.JawOpen and <= (int)UnifiedExpressions.MouthUpperDeepenLeft)
                or (>= (int)UnifiedExpressions.MouthLowerDownRight and <= (int)UnifiedExpressions.TongueTwistLeft);
            data.Shapes[i].Weight = _shapes[i].Apply(data.Shapes[i].Weight, dt, twoPiDt, minCutoff, beta, alphaDeriv, mix, reset || bypass);
        }

        data.Eye.Left.Openness = _opennessLeft.Apply(data.Eye.Left.Openness, dt, twoPiDt, minCutoff, beta, alphaDeriv, mix, reset);
        data.Eye.Left.PupilDiameter_MM = _pupilLeft.Apply(data.Eye.Left.PupilDiameter_MM, dt, twoPiDt, minCutoff, beta, alphaDeriv, mix, reset);
        data.Eye.Left.Gaze.x = _gazeLeftX.Apply(data.Eye.Left.Gaze.x, dt, twoPiDt, minCutoff, beta, alphaDeriv, mix, reset);
        data.Eye.Left.Gaze.y = _gazeLeftY.Apply(data.Eye.Left.Gaze.y, dt, twoPiDt, minCutoff, beta, alphaDeriv, mix, reset);

        data.Eye.Right.Openness = _opennessRight.Apply(data.Eye.Right.Openness, dt, twoPiDt, minCutoff, beta, alphaDeriv, mix, reset);
        data.Eye.Right.PupilDiameter_MM = _pupilRight.Apply(data.Eye.Right.PupilDiameter_MM, dt, twoPiDt, minCutoff, beta, alphaDeriv, mix, reset);
        data.Eye.Right.Gaze.x = _gazeRightX.Apply(data.Eye.Right.Gaze.x, dt, twoPiDt, minCutoff, beta, alphaDeriv, mix, reset);
        data.Eye.Right.Gaze.y = _gazeRightY.Apply(data.Eye.Right.Gaze.y, dt, twoPiDt, minCutoff, beta, alphaDeriv, mix, reset);

        data.Head.HeadYaw = _headYaw.Apply(data.Head.HeadYaw, dt, twoPiDt, minCutoff, beta, alphaDeriv, mix, reset);
        data.Head.HeadPitch = _headPitch.Apply(data.Head.HeadPitch, dt, twoPiDt, minCutoff, beta, alphaDeriv, mix, reset);
        data.Head.HeadRoll = _headRoll.Apply(data.Head.HeadRoll, dt, twoPiDt, minCutoff, beta, alphaDeriv, mix, reset);
        data.Head.HeadPosX = _headPosX.Apply(data.Head.HeadPosX, dt, twoPiDt, minCutoff, beta, alphaDeriv, mix, reset);
        data.Head.HeadPosY = _headPosY.Apply(data.Head.HeadPosY, dt, twoPiDt, minCutoff, beta, alphaDeriv, mix, reset);
        data.Head.HeadPosZ = _headPosZ.Apply(data.Head.HeadPosZ, dt, twoPiDt, minCutoff, beta, alphaDeriv, mix, reset);
    }
}
