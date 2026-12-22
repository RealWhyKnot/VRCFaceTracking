using VRCFaceTracking.Core.Params.Data;
using VRCFaceTracking.Core.Params.Expressions;

namespace VRCFaceTracking.Core.Library;

public static class TrackingCapabilities
{
    public const TrackingCapability EyeHalf = TrackingCapability.Eyes | TrackingCapability.Brows;
    public const TrackingCapability ExpressionHalf = TrackingCapability.Mouth | TrackingCapability.Tongue;

    public static readonly (TrackingCapability Capability, int Start, int EndInclusive)[] ShapeRanges =
    [
        (TrackingCapability.Eyes, (int)UnifiedExpressions.EyeSquintRight, (int)UnifiedExpressions.EyeWideLeft),
        (TrackingCapability.Brows, (int)UnifiedExpressions.BrowPinchRight, (int)UnifiedExpressions.BrowOuterUpLeft),
        (TrackingCapability.Mouth, (int)UnifiedExpressions.NasalDilationRight, (int)UnifiedExpressions.MouthTightenerLeft),
        (TrackingCapability.Tongue, (int)UnifiedExpressions.TongueOut, (int)UnifiedExpressions.TongueTwistLeft),
        (TrackingCapability.Mouth, (int)UnifiedExpressions.SoftPalateClose, (int)UnifiedExpressions.NeckFlexLeft),
    ];

    public static bool Allows(this TrackingCapability allowed, TrackingCapability capability) =>
        (allowed & capability) == capability;

    public static void ResetData(UnifiedTrackingData data, TrackingCapability groups)
    {
        if (groups == TrackingCapability.None)
        {
            return;
        }

        if (groups.Allows(TrackingCapability.Eyes))
        {
            data.Eye.Left = new UnifiedSingleEyeData();
            data.Eye.Right = new UnifiedSingleEyeData();
            data.Eye._maxDilation = 0f;
            data.Eye._minDilation = 999f;
            data.Eye._leftDiameter = 0f;
            data.Eye._rightDiameter = 0f;
        }

        if (groups.Allows(TrackingCapability.Head))
        {
            data.Head = new UnifiedHeadData();
        }

        foreach ((TrackingCapability capability, int start, int endInclusive) in ShapeRanges)
        {
            if (!groups.Allows(capability))
            {
                continue;
            }

            for (int i = start; i <= endInclusive; i++)
            {
                data.Shapes[i].Weight = 0f;
            }
        }
    }
}
