using System.Diagnostics;
using VRCFaceTracking.Core.Params.Expressions;

namespace VRCFaceTracking.Core.Params.Data.Mutation;

[MutationCard(TrackingCard.Mouth, Order = 0)]
public sealed class MouthBrowAssists : TrackingMutation
{
    public override string Name => "Mouth & Brow Assists";
    public override string Description => "Closes a lightly hanging mouth after you stop moving it.";
    public override MutationPriority Priority => MutationPriority.Postprocessor;
    public override int Order => 20;
    public override int PageOrder => 1;
    public override bool IsActive { get; set; }

    private const int IdleCloseFeature = 0;

    protected override int FeatureOf(string propertyName) =>
        string.Equals(propertyName, nameof(IdleMouthAutoClose), StringComparison.Ordinal) ? IdleCloseFeature : -1;

    [MutationProperty("Idle Mouth Auto-Close", true, Group = "Mouth", Order = 10)]
    public bool IdleMouthAutoClose { get; set; }
    [MutationProperty("Idle Close Strength", true, Group = "Mouth", Indented = true, Order = 11, DependsOn = nameof(IdleMouthAutoClose), Step = 0.05f)]
    public float IdleCloseStrength { get; set; } = 0.5f;

    internal Func<double> NowSeconds { get; set; } = () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    private double _lastTime = -1;
    private double _idleSince = -1;

    private const double DwellSeconds = 1.2;
    private const double FadeSeconds = 0.2;
    private const float MovementThreshold = 0.035f;
    private readonly float[] _rest = new float[(int)UnifiedExpressions.TongueTwistLeft + 1];

    public override void Initialize(UnifiedTrackingData data) => _idleSince = -1;

    public override void MutateData(ref UnifiedTrackingData data)
    {
        double now = NowSeconds();
        double elapsed = now - _lastTime;
        _lastTime = now;

        float jaw = data.Shapes[(int)UnifiedExpressions.JawOpen].Weight;
        if (!IdleMouthAutoClose || !(IdleCloseStrength > 0f) || jaw is not (>= 0.08f and <= 0.28f))
        {
            _idleSince = -1;
            return;
        }

        bool moved = _idleSince < 0 || elapsed is < 0 or >= 0.25;
        for (int i = (int)UnifiedExpressions.JawOpen; i <= (int)UnifiedExpressions.TongueTwistLeft; i++)
        {
            float value = data.Shapes[i].Weight;
            if (i != (int)UnifiedExpressions.JawOpen && value is not (>= 0f and <= 0.20f))
            {
                _idleSince = -1;
                return;
            }

            moved |= Math.Abs(value - _rest[i]) > MovementThreshold;
        }

        if (moved)
        {
            for (int i = (int)UnifiedExpressions.JawOpen; i <= (int)UnifiedExpressions.TongueTwistLeft; i++)
            {
                _rest[i] = data.Shapes[i].Weight;
            }

            _idleSince = now;
            return;
        }

        double idle = now - _idleSince;
        if (idle > DwellSeconds)
        {
            float fade = (float)Math.Min((idle - DwellSeconds) / FadeSeconds, 1d);
            float keep = 1f - (fade * Math.Min(IdleCloseStrength, 1f));
            data.Shapes[(int)UnifiedExpressions.JawOpen].Weight *= keep;
            data.Shapes[(int)UnifiedExpressions.MouthClosed].Weight *= keep;
            MarkTriggered(IdleCloseFeature);
        }
    }
}
