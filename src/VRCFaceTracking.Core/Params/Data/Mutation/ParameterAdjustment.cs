using System.Reflection;
using VRCFaceTracking.Core.Params.Expressions;

namespace VRCFaceTracking.Core.Params.Data.Mutation;

[MutationCard(TrackingCard.Advanced)]
public sealed class ParameterAdjustment : TrackingMutation
{
    private static readonly (Func<ParameterAdjustment, (float Floor, float Ceiling)> Range, UnifiedExpressions[] Shapes)[] ShapeRanges =
    [
        (a => a.EyeBrowRaiser, [UnifiedExpressions.BrowInnerUpLeft, UnifiedExpressions.BrowInnerUpRight, UnifiedExpressions.BrowOuterUpLeft, UnifiedExpressions.BrowOuterUpRight]),
        (a => a.EyeBrowLower, [UnifiedExpressions.BrowLowererLeft, UnifiedExpressions.BrowLowererRight, UnifiedExpressions.BrowPinchLeft, UnifiedExpressions.BrowPinchRight]),
        (a => a.CheekPuffSuck, [UnifiedExpressions.CheekPuffLeft, UnifiedExpressions.CheekPuffRight, UnifiedExpressions.CheekSuckLeft, UnifiedExpressions.CheekSuckRight]),
        (a => a.CheekSquint, [UnifiedExpressions.CheekSquintLeft, UnifiedExpressions.CheekSquintRight]),
        (a => a.EyeSquint, [UnifiedExpressions.EyeSquintLeft, UnifiedExpressions.EyeSquintRight]),
        (a => a.EyeWide, [UnifiedExpressions.EyeWideLeft, UnifiedExpressions.EyeWideRight]),
        (a => a.JawZ, [UnifiedExpressions.JawBackward, UnifiedExpressions.JawForward]),
        (a => a.JawOpen, [UnifiedExpressions.JawClench, UnifiedExpressions.JawMandibleRaise, UnifiedExpressions.JawOpen]),
        (a => a.MouthClosed, [UnifiedExpressions.MouthClosed]),
        (a => a.JawX, [UnifiedExpressions.JawLeft, UnifiedExpressions.JawRight]),
        (a => a.LipFunnel, [UnifiedExpressions.LipFunnelLowerLeft, UnifiedExpressions.LipFunnelLowerRight, UnifiedExpressions.LipFunnelUpperLeft, UnifiedExpressions.LipFunnelUpperRight]),
        (a => a.LipPucker, [UnifiedExpressions.LipPuckerLowerLeft, UnifiedExpressions.LipPuckerLowerRight, UnifiedExpressions.LipPuckerUpperLeft, UnifiedExpressions.LipPuckerUpperRight]),
        (a => a.LipSuck, [UnifiedExpressions.LipSuckCornerLeft, UnifiedExpressions.LipSuckCornerRight, UnifiedExpressions.LipSuckUpperLeft, UnifiedExpressions.LipSuckUpperRight, UnifiedExpressions.LipSuckLowerLeft, UnifiedExpressions.LipSuckLowerRight]),
        (a => a.MouthOpener, [UnifiedExpressions.MouthUpperDeepenLeft, UnifiedExpressions.MouthUpperDeepenRight, UnifiedExpressions.MouthUpperUpLeft, UnifiedExpressions.MouthUpperUpRight, UnifiedExpressions.MouthLowerDownLeft, UnifiedExpressions.MouthLowerDownRight]),
        (a => a.MouthSmile, [UnifiedExpressions.MouthCornerPullLeft, UnifiedExpressions.MouthCornerPullRight, UnifiedExpressions.MouthCornerSlantLeft, UnifiedExpressions.MouthCornerSlantRight]),
        (a => a.MouthFrown, [UnifiedExpressions.MouthFrownLeft, UnifiedExpressions.MouthFrownRight]),
        (a => a.MouthStretch, [UnifiedExpressions.MouthStretchLeft, UnifiedExpressions.MouthStretchRight]),
        (a => a.MouthTightener, [UnifiedExpressions.MouthTightenerLeft, UnifiedExpressions.MouthTightenerRight]),
        (a => a.MouthPress, [UnifiedExpressions.MouthPressRight, UnifiedExpressions.MouthPressLeft]),
        (a => a.MouthX, [UnifiedExpressions.MouthUpperLeft, UnifiedExpressions.MouthUpperRight, UnifiedExpressions.MouthLowerLeft, UnifiedExpressions.MouthLowerRight]),
        (a => a.MouthRaiser, [UnifiedExpressions.MouthRaiserLower, UnifiedExpressions.MouthRaiserUpper]),
        (a => a.Nose, [UnifiedExpressions.NasalConstrictLeft, UnifiedExpressions.NasalConstrictRight, UnifiedExpressions.NasalDilationLeft, UnifiedExpressions.NasalDilationRight]),
        (a => a.NoseSneer, [UnifiedExpressions.NoseSneerLeft, UnifiedExpressions.NoseSneerRight]),
        (a => a.Neck, [UnifiedExpressions.NeckFlexLeft, UnifiedExpressions.NeckFlexRight, UnifiedExpressions.SoftPalateClose, UnifiedExpressions.ThroatSwallow]),
        (a => a.TongueMove, [UnifiedExpressions.TongueBendDown, UnifiedExpressions.TongueCurlUp, UnifiedExpressions.TongueDown, UnifiedExpressions.TongueUp, UnifiedExpressions.TongueLeft, UnifiedExpressions.TongueRight]),
        (a => a.TongueOther, [UnifiedExpressions.TongueTwistLeft, UnifiedExpressions.TongueTwistRight, UnifiedExpressions.TongueFlat, UnifiedExpressions.TongueSquish, UnifiedExpressions.TongueRoll]),
        (a => a.TongueOut, [UnifiedExpressions.TongueOut]),
    ];

    [MutationProperty("Eyebrow Raiser", true, Group = "Brows and eyes")] public (float, float) EyeBrowRaiser { get; set; } = new(0, 1);
    [MutationProperty("Eyebrow Lowerer", true, Group = "Brows and eyes")] public (float, float) EyeBrowLower { get; set; } = new(0, 1);
    [MutationProperty("Eye Squint", true, Group = "Brows and eyes")] public (float, float) EyeSquint { get; set; } = new(0, 1);
    [MutationProperty("Eye Wide", true, Group = "Brows and eyes")] public (float, float) EyeWide { get; set; } = new(0, 1);
    [MutationProperty("Cheek", true, Group = "Cheeks")] public (float, float) CheekPuffSuck { get; set; } = new(0, 1);
    [MutationProperty("Cheek Squint", true, Group = "Cheeks")] public (float, float) CheekSquint { get; set; } = new(0, 1);
    [MutationProperty("Jaw", true, Group = "Jaw")] public (float, float) JawOpen { get; set; } = new(0, 1);
    [MutationProperty("MouthClosed", true, Group = "Jaw")] public (float, float) MouthClosed { get; set; } = new(0, 1);
    [MutationProperty("Jaw Sideways", true, Group = "Jaw")] public (float, float) JawX { get; set; } = new(0, 1);
    [MutationProperty("Jaw Forward / Backward", true, Group = "Jaw")] public (float, float) JawZ { get; set; } = new(0, 1);
    [MutationProperty("Lip Funnel", true, Group = "Lips")] public (float, float) LipFunnel { get; set; } = new(0, 1);
    [MutationProperty("Lip Suck", true, Group = "Lips")] public (float, float) LipSuck { get; set; } = new(0, 1);
    [MutationProperty("Lip Pucker", true, Group = "Lips")] public (float, float) LipPucker { get; set; } = new(0, 1);
    [MutationProperty("Mouth Open", true, Group = "Mouth")] public (float, float) MouthOpener { get; set; } = new(0, 1);
    [MutationProperty("Mouth Smile", true, Group = "Mouth")] public (float, float) MouthSmile { get; set; } = new(0, 1);
    [MutationProperty("Mouth Frown", true, Group = "Mouth")] public (float, float) MouthFrown { get; set; } = new(0, 1);
    [MutationProperty("Mouth Stretch", true, Group = "Mouth")] public (float, float) MouthStretch { get; set; } = new(0, 1);
    [MutationProperty("Mouth Tightener", true, Group = "Mouth")] public (float, float) MouthTightener { get; set; } = new(0, 1);
    [MutationProperty("Mouth Press", true, Group = "Mouth")] public (float, float) MouthPress { get; set; } = new(0, 1);
    [MutationProperty("Mouth Sideways", true, Group = "Mouth")] public (float, float) MouthX { get; set; } = new(0, 1);
    [MutationProperty("Mouth Raiser", true, Group = "Mouth")] public (float, float) MouthRaiser { get; set; } = new(0, 1);
    [MutationProperty("Nose", true, Group = "Nose")] public (float, float) Nose { get; set; } = new(0, 1);
    [MutationProperty("Nose Sneer", true, Group = "Nose")] public (float, float) NoseSneer { get; set; } = new(0, 1);
    [MutationProperty("Tongue Out", true, Group = "Tongue")] public (float, float) TongueOut { get; set; } = new(0, 1);
    [MutationProperty("Tongue Directions", true, Group = "Tongue")] public (float, float) TongueMove { get; set; } = new(0, 1);
    [MutationProperty("Tongue Miscellaneous", true, Group = "Tongue")] public (float, float) TongueOther { get; set; } = new(0, 1);

    [MutationProperty("Neck", true, Group = "Head and neck")] public (float, float) Neck { get; set; } = new(0, 1);
    [MutationProperty("Head Rotation (Side-to-Side)", true, -1f, 1f, Group = "Head and neck")] public (float, float) HeadRotationYaw { get; set; } = new(-1, 1);
    [MutationProperty("Head Rotation (Up-Down Tilt)", true, -1f, 1f, Group = "Head and neck")] public (float, float) HeadRotationPitch { get; set; } = new(-1, 1);
    [MutationProperty("Head Rotation (Side Tilt)", true, -1f, 1f, Group = "Head and neck")] public (float, float) HeadRotationRoll { get; set; } = new(-1, 1);
    [MutationProperty("Head Position (Side-to-Side)", true, -1f, 1f, Group = "Head and neck")] public (float, float) HeadPositionX { get; set; } = new(-1, 1);
    [MutationProperty("Head Position (Up-Down)", true, -1f, 1f, Group = "Head and neck")] public (float, float) HeadPositionY { get; set; } = new(-1, 1);
    [MutationProperty("Head Position (Forward-Back)", true, -1f, 1f, Group = "Head and neck")] public (float, float) HeadPositionZ { get; set; } = new(-1, 1);

    internal const int CurrentHeadRangeVersion = 1;

    public int HeadRangeVersion { get; set; }

    internal async Task MigrateHeadRangesAsync(CancellationToken cancellationToken)
    {
        if (HeadRangeVersion >= CurrentHeadRangeVersion)
        {
            return;
        }

        HeadRotationYaw = WidenHeadRange(HeadRotationYaw);
        HeadRotationPitch = WidenHeadRange(HeadRotationPitch);
        HeadRotationRoll = WidenHeadRange(HeadRotationRoll);
        HeadPositionX = WidenHeadRange(HeadPositionX);
        HeadPositionY = WidenHeadRange(HeadPositionY);
        HeadPositionZ = WidenHeadRange(HeadPositionZ);
        HeadRangeVersion = CurrentHeadRangeVersion;
        await SaveAsync(cancellationToken).ConfigureAwait(false);
    }

    private static (float, float) WidenHeadRange((float, float) range) =>
        range is (0f, 1f) ? (-1f, 1f) : range;

    public override string Name => "Parameter Adjustment";
    public override string Description => "Adjust VRCFaceTracking Parameters.";
    public override MutationPriority Priority => MutationPriority.None;
    public override int PageOrder => 4;

    [MutationButton("Reset Values", Confirm = true)]
    public void Reset()
    {
        var defaults = new ParameterAdjustment();
        foreach (PropertyInfo property in typeof(ParameterAdjustment).GetProperties())
        {
            if (property.IsDefined(typeof(MutationPropertyAttribute)))
            {
                property.SetValue(this, property.GetValue(defaults));
            }
        }

        _ = SaveAsync(CancellationToken.None);
    }

    public override void MutateData(ref UnifiedTrackingData data)
    {
        if (IsAllDefault())
        {
            return;
        }

        foreach ((Func<ParameterAdjustment, (float Floor, float Ceiling)> range, UnifiedExpressions[] shapes) in ShapeRanges)
        {
            (float floor, float ceiling) = range(this);
            if (floor == 0f && ceiling == 1f)
            {
                continue;
            }

            foreach (UnifiedExpressions shape in shapes)
            {
                ref float weight = ref data.Shapes[(int)shape].Weight;
                weight = Rescale(weight, floor, ceiling);
            }
        }

        if (HeadRotationYaw is not (-1f, 1f))
        {
            data.Head.HeadYaw = Rescale(data.Head.HeadYaw, HeadRotationYaw.Item1, HeadRotationYaw.Item2, -1f, 1f);
        }

        if (HeadRotationPitch is not (-1f, 1f))
        {
            data.Head.HeadPitch = Rescale(data.Head.HeadPitch, HeadRotationPitch.Item1, HeadRotationPitch.Item2, -1f, 1f);
        }

        if (HeadRotationRoll is not (-1f, 1f))
        {
            data.Head.HeadRoll = Rescale(data.Head.HeadRoll, HeadRotationRoll.Item1, HeadRotationRoll.Item2, -1f, 1f);
        }

        if (HeadPositionX is not (-1f, 1f))
        {
            data.Head.HeadPosX = Rescale(data.Head.HeadPosX, HeadPositionX.Item1, HeadPositionX.Item2, -1f, 1f);
        }

        if (HeadPositionY is not (-1f, 1f))
        {
            data.Head.HeadPosY = Rescale(data.Head.HeadPosY, HeadPositionY.Item1, HeadPositionY.Item2, -1f, 1f);
        }

        if (HeadPositionZ is not (-1f, 1f))
        {
            data.Head.HeadPosZ = Rescale(data.Head.HeadPosZ, HeadPositionZ.Item1, HeadPositionZ.Item2, -1f, 1f);
        }
    }

    private bool IsAllDefault() =>
        EyeBrowRaiser is (0f, 1f)
        && EyeBrowLower is (0f, 1f)
        && EyeSquint is (0f, 1f)
        && EyeWide is (0f, 1f)
        && CheekPuffSuck is (0f, 1f)
        && CheekSquint is (0f, 1f)
        && JawOpen is (0f, 1f)
        && MouthClosed is (0f, 1f)
        && JawX is (0f, 1f)
        && JawZ is (0f, 1f)
        && LipFunnel is (0f, 1f)
        && LipSuck is (0f, 1f)
        && LipPucker is (0f, 1f)
        && MouthOpener is (0f, 1f)
        && MouthSmile is (0f, 1f)
        && MouthFrown is (0f, 1f)
        && MouthStretch is (0f, 1f)
        && MouthTightener is (0f, 1f)
        && MouthPress is (0f, 1f)
        && MouthX is (0f, 1f)
        && MouthRaiser is (0f, 1f)
        && Nose is (0f, 1f)
        && NoseSneer is (0f, 1f)
        && TongueOut is (0f, 1f)
        && TongueMove is (0f, 1f)
        && TongueOther is (0f, 1f)
        && Neck is (0f, 1f)
        && HeadRotationYaw is (-1f, 1f)
        && HeadRotationPitch is (-1f, 1f)
        && HeadRotationRoll is (-1f, 1f)
        && HeadPositionX is (-1f, 1f)
        && HeadPositionY is (-1f, 1f)
        && HeadPositionZ is (-1f, 1f);

    internal const float MinimumGap = 0.01f;

    internal static float Rescale(float value, float floor, float ceiling, float outMin = 0f, float outMax = 1f)
    {
        if (!float.IsFinite(value))
        {
            return Math.Clamp(0f, outMin, outMax);
        }

        if (!float.IsFinite(floor))
        {
            floor = 0f;
        }

        if (!float.IsFinite(ceiling))
        {
            ceiling = 1f;
        }

        if (ceiling - floor < MinimumGap)
        {
            ceiling = floor + MinimumGap;
        }

        float t = (value - floor) / (ceiling - floor);
        float rescaled = outMin + (t * (outMax - outMin));
        return float.IsFinite(rescaled) ? Math.Clamp(rescaled, outMin, outMax) : Math.Clamp(0f, outMin, outMax);
    }
}
