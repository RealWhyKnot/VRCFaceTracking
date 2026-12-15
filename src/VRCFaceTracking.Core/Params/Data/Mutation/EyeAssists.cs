using System.Diagnostics;
using Microsoft.Extensions.Logging;
using VRCFaceTracking.Core.Contracts.Services;
using VRCFaceTracking.Core.Params.Expressions;

namespace VRCFaceTracking.Core.Params.Data.Mutation;

[MutationCard(TrackingCard.Eyes)]
public sealed partial class EyeAssists : TrackingMutation
{
    public override string Name => "Eye Assists";
    public override string Description => "Gaze convergence fix, eye range limit, eye close assist, eyelid blend, eyelid sync with wink preservation, and force eyes closed.";
    public override MutationPriority Priority => MutationPriority.Postprocessor;
    public override int Order => 10;
    public override int PageOrder => 0;
    public override bool IsActive { get; set; }

    [MutationProperty("Gaze Convergence Fix", true, Group = "Gaze", Order = 60)]
    public bool ConvergenceFix { get; set; }
    [MutationProperty("Convergence Strength", true, Group = "Gaze", Indented = true, Order = 61, DependsOn = nameof(ConvergenceFix), Step = 0.05f)]
    public float ConvergenceStrength { get; set; } = 0.6f;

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

    [MutationProperty("Eyelid Blend", true, Group = "Eyelids", Order = 30, Advanced = true, Step = 0.05f)]
    public float EyeLidBlend { get; set; }

    [MutationProperty("Eyelid Sync", true, Group = "Eyelids", Order = 10)]
    public bool EyelidSync { get; set; }
    [MutationProperty("Eyelid Sync Strength", true, Group = "Eyelids", Indented = true, Order = 11, DependsOn = nameof(EyelidSync), Step = 0.05f)]
    public float SyncStrength { get; set; } = 0.7f;
    [MutationProperty("Sync to Most Open Eye", true, Group = "Eyelids", Indented = true, Order = 12, DependsOn = nameof(EyelidSync))]
    public bool SyncToMostOpen { get; set; }
    [MutationProperty("Preserve Winks", true, Group = "Eyelids", Indented = true, Order = 13, DependsOn = nameof(EyelidSync))]
    public bool PreserveWinks { get; set; } = true;

    [MutationProperty("Force Eyes Closed", true, Group = "Eyelids", Order = 40, Advanced = true, Developer = true)]
    public bool ForceEyesClosed { get; set; }

    internal const string CorrectorsSettingName = "Unified Correctors";

    internal sealed class SavedEyelidBlend
    {
        public float? EyeLidBlend { get; set; }
    }

    internal async Task MoveEyelidBlendFromCorrectorsAsync(ILocalSettingsService settings, CancellationToken cancellationToken)
    {
        SavedEyelidBlend? saved = await settings.ReadSettingAsync<SavedEyelidBlend>(Name, defaultValue: null, forceLocal: true, cancellationToken).ConfigureAwait(false);
        if (saved?.EyeLidBlend != null)
        {
            return;
        }

        SavedEyelidBlend? old = await settings.ReadSettingAsync<SavedEyelidBlend>(CorrectorsSettingName, defaultValue: null, forceLocal: true, cancellationToken).ConfigureAwait(false);
        if (old?.EyeLidBlend is not { } blend)
        {
            return;
        }

        EyeLidBlend = blend;
        await SaveAsync(cancellationToken).ConfigureAwait(false);
        LogEyelidBlendMoved(Logger, blend, CorrectorsSettingName, Name);
    }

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
        if (EyeLidBlend > 0f)
        {
            ApplyEyelidBlend(ref data, match, wink);
        }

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

        if (ForceEyesClosed)
        {
            data.Eye.Left.Openness = 0f;
            data.Eye.Right.Openness = 0f;
            data.Eye.Left.Gaze.x = 0f;
            data.Eye.Left.Gaze.y = 0f;
            data.Eye.Right.Gaze.x = 0f;
            data.Eye.Right.Gaze.y = 0f;
            data.Shapes[(int)UnifiedExpressions.EyeWideLeft].Weight = 0f;
            data.Shapes[(int)UnifiedExpressions.EyeWideRight].Weight = 0f;
        }
    }

    private void ApplyEyelidBlend(ref UnifiedTrackingData data, bool match, bool wink)
    {
        if (!match)
        {
            BlendPair(ref data.Eye.Left.Openness, ref data.Eye.Right.Openness);
            BlendShapes(ref data, UnifiedExpressions.EyeWideLeft, UnifiedExpressions.EyeWideRight);
        }

        if (!wink)
        {
            BlendShapes(ref data, UnifiedExpressions.EyeSquintLeft, UnifiedExpressions.EyeSquintRight);
        }

        BlendPair(ref data.Eye.Left.PupilDiameter_MM, ref data.Eye.Right.PupilDiameter_MM, float.MaxValue);
        BlendShapes(ref data, UnifiedExpressions.BrowPinchLeft, UnifiedExpressions.BrowPinchRight);
        BlendShapes(ref data, UnifiedExpressions.BrowLowererLeft, UnifiedExpressions.BrowLowererRight);
        BlendShapes(ref data, UnifiedExpressions.BrowInnerUpLeft, UnifiedExpressions.BrowInnerUpRight);
        BlendShapes(ref data, UnifiedExpressions.BrowOuterUpLeft, UnifiedExpressions.BrowOuterUpRight);
    }

    private void BlendShapes(ref UnifiedTrackingData data, UnifiedExpressions left, UnifiedExpressions right) =>
        BlendPair(ref data.Shapes[(int)left].Weight, ref data.Shapes[(int)right].Weight);

    private void BlendPair(ref float left, ref float right, float max = 1f)
    {
        float share = Math.Clamp(EyeLidBlend, 0f, 1f) * 0.5f;
        float originalLeft = left;
        left = Math.Clamp((left * (1f - share)) + (right * share), 0f, max);
        right = Math.Clamp((right * (1f - share)) + (originalLeft * share), 0f, max);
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Moved Eyelid Blend {Blend} from {From} to {To}")]
    private static partial void LogEyelidBlendMoved(ILogger logger, float blend, string from, string to);
}
