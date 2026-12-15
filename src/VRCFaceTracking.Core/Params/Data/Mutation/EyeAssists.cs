using System.Diagnostics;
using VRCFaceTracking.Core.Params.Expressions;

namespace VRCFaceTracking.Core.Params.Data.Mutation;

[MutationCard(TrackingCard.Eyes)]
public sealed class EyeAssists : TrackingMutation
{
    public override string Name => "Eye Assists";
    public override string Description => "Gaze convergence fix, eye range limit, eye close assist, and eyelid sync with wink preservation.";
    public override MutationPriority Priority => MutationPriority.Postprocessor;
    public override int Order => 10;
    public override int PageOrder => 0;
    public override bool IsActive { get; set; }

    [MutationProperty("Gaze Convergence Fix", true, Group = "Gaze", Order = 60)]
    public bool ConvergenceFix { get; set; }
    [MutationProperty("Convergence Strength", true, Group = "Gaze", Indented = true, Order = 61, DependsOn = nameof(ConvergenceFix), Step = 0.05f)]
    public float ConvergenceStrength { get; set; } = 1f;

    [MutationProperty("Limit Eye Range", true, Group = "Gaze", Order = 50)]
    public bool LimitEyeRange { get; set; }
    [MutationProperty("Max Horizontal", true, Group = "Gaze", Indented = true, Order = 51, DependsOn = nameof(LimitEyeRange), Step = 0.05f)]
    public float MaxHorizontal { get; set; } = 0.35f;
    [MutationProperty("Max Vertical", true, Group = "Gaze", Indented = true, Order = 52, DependsOn = nameof(LimitEyeRange), Step = 0.05f)]
    public float MaxVertical { get; set; } = 0.35f;

    [MutationProperty("Eye Close Assist", true, Group = "Eyelids", Order = 20)]
    public bool CloseAssist { get; set; }
    [MutationProperty("Close Assist Strength", true, Group = "Eyelids", Indented = true, Order = 21, DependsOn = nameof(CloseAssist), Step = 0.05f)]
    public float CloseAssistStrength { get; set; } = 0.6f;

    [MutationProperty("Eyelid Sync", true, Group = "Eyelids", Order = 10)]
    public bool EyelidSync { get; set; }
    [MutationProperty("Eyelid Sync Strength", true, Group = "Eyelids", Indented = true, Order = 11, DependsOn = nameof(EyelidSync), Step = 0.05f)]
    public float SyncStrength { get; set; } = 1f;
    [MutationProperty("Sync to Most Open Eye", true, Group = "Eyelids", Indented = true, Order = 12, DependsOn = nameof(EyelidSync))]
    public bool SyncToMostOpen { get; set; }
    [MutationProperty("Preserve Winks", true, Group = "Eyelids", Indented = true, Order = 13, DependsOn = nameof(EyelidSync))]
    public bool PreserveWinks { get; set; }

    private const double FullRangeRadians = Math.PI / 4;
    private const double RangeKneeShare = 0.75;

    internal Func<double> NowSeconds { get; set; } = () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
    private double _lastTime = -1;
    private double _winkStart = -1;
    private bool _winkLeft;
    private float _smoothLeft;
    private float _smoothRight;
    private bool _smoothInit;

    public override void Initialize(UnifiedTrackingData data) => ResetSync();

    private void ResetSync()
    {
        _winkStart = -1;
        _smoothInit = false;
    }

    public override void MutateData(ref UnifiedTrackingData data)
    {
        double now = NowSeconds();
        double dt = _lastTime < 0 ? double.MaxValue : now - _lastTime;
        _lastTime = now;

        bool match = EyelidSync && SyncStrength > 0f;
        bool wink = match && HeldWink(data.Eye.Left.Openness, data.Eye.Right.Openness, now, dt);
        if (ConvergenceFix && ConvergenceStrength > 0f)
        {
            ApplyConvergence(ref data);
        }

        if (LimitEyeRange)
        {
            data.Eye.Left.Gaze.x = LimitAxis(data.Eye.Left.Gaze.x, MaxHorizontal);
            data.Eye.Left.Gaze.y = LimitAxis(data.Eye.Left.Gaze.y, MaxVertical);
            data.Eye.Right.Gaze.x = LimitAxis(data.Eye.Right.Gaze.x, MaxHorizontal);
            data.Eye.Right.Gaze.y = LimitAxis(data.Eye.Right.Gaze.y, MaxVertical);
        }

        if (CloseAssist)
        {
            data.Eye.Left.Openness = CloseKnee(data.Eye.Left.Openness);
            data.Eye.Right.Openness = CloseKnee(data.Eye.Right.Openness);
        }

        if (match)
        {
            ApplyEyelidSync(ref data, wink, dt);
        }
        else
        {
            ResetSync();
        }
    }

    private void ApplyConvergence(ref UnifiedTrackingData data)
    {
        float mean = (data.Eye.Left.Gaze.x + data.Eye.Right.Gaze.x) / 2f;
        float vergence = (data.Eye.Left.Gaze.x - data.Eye.Right.Gaze.x) / 2f;
        vergence *= 1f - Math.Clamp(ConvergenceStrength, 0f, 1f);
        data.Eye.Left.Gaze.x = mean + vergence;
        data.Eye.Right.Gaze.x = mean - vergence;
    }

    private static float LimitAxis(float gaze, float max)
    {
        float limit = Math.Clamp(max, 0f, 1f);
        if (limit >= 1f)
        {
            return gaze;
        }
        if (limit <= 0f)
        {
            return 0f;
        }

        double share = Math.Atan(gaze) / FullRangeRadians;
        double knee = RangeKneeShare * limit;
        double magnitude = Math.Abs(share);
        if (magnitude <= knee)
        {
            return gaze;
        }

        double span = limit - knee;
        double eased = knee + (span * Math.Tanh((magnitude - knee) / span));
        return (float)Math.Tan(Math.CopySign(eased, share) * FullRangeRadians);
    }

    private float CloseKnee(float openness)
    {
        float t = Math.Clamp(CloseAssistStrength, 0f, 1f) * 0.5f;
        return Math.Clamp((openness - t) / (1f - t), 0f, 1f);
    }

    private bool HeldWink(float left, float right, double now, double dt)
    {
        if (!PreserveWinks || Math.Abs(left - right) <= 0.45f)
        {
            _winkStart = -1;
            return false;
        }

        bool winkLeft = left < right;
        if (_winkStart < 0 || winkLeft != _winkLeft || dt is < 0 or > MutationFrameClock.ResetGapSeconds)
        {
            _winkLeft = winkLeft;
            _winkStart = now;
        }

        return now - _winkStart >= 0.12;
    }

    private void ApplyEyelidSync(ref UnifiedTrackingData data, bool wink, double dt)
    {
        float lidLeft = data.Eye.Left.Openness;
        float lidRight = data.Eye.Right.Openness;
        if (wink)
        {
            _smoothLeft = lidLeft;
            _smoothRight = lidRight;
            return;
        }

        float k = Math.Clamp(SyncStrength, 0f, 1f);
        float target = SyncToMostOpen ? Math.Max(lidLeft, lidRight) : Math.Min(lidLeft, lidRight);
        float blendedLeft = lidLeft + (k * (target - lidLeft));
        float blendedRight = lidRight + (k * (target - lidRight));

        if (!_smoothInit || dt is < 0 or > MutationFrameClock.ResetGapSeconds)
        {
            _smoothLeft = blendedLeft;
            _smoothRight = blendedRight;
            _smoothInit = true;
        }
        else
        {
            double step = Math.Clamp(dt, 0.001, 0.5);
            _smoothLeft = SmoothToward(_smoothLeft, blendedLeft, step);
            _smoothRight = SmoothToward(_smoothRight, blendedRight, step);
        }

        float mix = Math.Min(1f, 2f * k);
        data.Eye.Left.Openness = Math.Clamp(float.Lerp(blendedLeft, _smoothLeft, mix), 0f, 1f);
        data.Eye.Right.Openness = Math.Clamp(float.Lerp(blendedRight, _smoothRight, mix), 0f, 1f);

        float wideLeft = data.Shapes[(int)UnifiedExpressions.EyeWideLeft].Weight;
        float wideRight = data.Shapes[(int)UnifiedExpressions.EyeWideRight].Weight;
        float wideTarget = SyncToMostOpen ? Math.Max(wideLeft, wideRight) : Math.Min(wideLeft, wideRight);
        data.Shapes[(int)UnifiedExpressions.EyeWideLeft].Weight = wideLeft + (k * (wideTarget - wideLeft));
        data.Shapes[(int)UnifiedExpressions.EyeWideRight].Weight = wideRight + (k * (wideTarget - wideRight));
    }

    private static float SmoothToward(float current, float target, double dt)
    {
        double tau = target < current ? 0.018 : 0.070;
        double alpha = 1.0 - Math.Exp(-dt / tau);
        return current + ((float)alpha * (target - current));
    }
}
