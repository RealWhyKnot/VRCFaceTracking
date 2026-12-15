using Shape = VRCFaceTracking.Core.Params.Expressions.UnifiedExpressions;

namespace VRCFaceTracking.Core.Params.Data.Mutation;

internal static class ExpressionCalibration
{
    private const float MaxBoost = 0.5f;
    private const float FullConfidenceRange = 0.35f;
    private const float RestingMovement = 0.05f;

    private static readonly Shape[][] Groups =
    [
        [Shape.EyeSquintRight, Shape.EyeSquintLeft],
        [Shape.EyeWideRight, Shape.EyeWideLeft],
        [Shape.BrowPinchRight, Shape.BrowPinchLeft, Shape.BrowLowererRight, Shape.BrowLowererLeft],
        [Shape.BrowInnerUpRight, Shape.BrowInnerUpLeft, Shape.BrowOuterUpRight, Shape.BrowOuterUpLeft],
        [Shape.CheekSquintRight, Shape.CheekSquintLeft],
        [Shape.CheekPuffRight, Shape.CheekPuffLeft, Shape.CheekSuckRight, Shape.CheekSuckLeft],
        [Shape.JawOpen, Shape.MouthClosed],
        [Shape.JawRight, Shape.JawLeft],
        [Shape.JawForward, Shape.JawBackward],
        [Shape.JawClench, Shape.JawMandibleRaise],
        [
            Shape.LipSuckUpperRight, Shape.LipSuckUpperLeft, Shape.LipSuckLowerRight, Shape.LipSuckLowerLeft,
            Shape.LipSuckCornerRight, Shape.LipSuckCornerLeft,
            Shape.LipFunnelUpperRight, Shape.LipFunnelUpperLeft, Shape.LipFunnelLowerRight, Shape.LipFunnelLowerLeft,
        ],
        [Shape.LipPuckerUpperRight, Shape.LipPuckerUpperLeft, Shape.LipPuckerLowerRight, Shape.LipPuckerLowerLeft],
        [
            Shape.MouthUpperUpRight, Shape.MouthUpperUpLeft, Shape.MouthUpperDeepenRight, Shape.MouthUpperDeepenLeft,
            Shape.NoseSneerRight, Shape.NoseSneerLeft, Shape.MouthLowerDownRight, Shape.MouthLowerDownLeft,
        ],
        [Shape.MouthUpperRight, Shape.MouthUpperLeft, Shape.MouthLowerRight, Shape.MouthLowerLeft],
        [
            Shape.MouthCornerPullRight, Shape.MouthCornerPullLeft, Shape.MouthCornerSlantRight, Shape.MouthCornerSlantLeft,
            Shape.MouthFrownRight, Shape.MouthFrownLeft, Shape.MouthStretchRight, Shape.MouthStretchLeft,
            Shape.MouthDimpleRight, Shape.MouthDimpleLeft, Shape.MouthTightenerRight, Shape.MouthTightenerLeft,
        ],
        [Shape.MouthRaiserUpper, Shape.MouthRaiserLower],
        [Shape.MouthPressRight, Shape.MouthPressLeft],
        [Shape.TongueOut],
        [Shape.TongueUp, Shape.TongueDown],
        [Shape.TongueRight, Shape.TongueLeft],
        [Shape.TongueRoll],
        [Shape.TongueBendDown, Shape.TongueCurlUp],
        [Shape.TongueSquish, Shape.TongueFlat],
        [Shape.TongueTwistRight, Shape.TongueTwistLeft],
    ];

    private static readonly bool[] Included = FindIncluded();

    internal static bool Includes(int shape) => Included[shape];

    internal static void Apply(Span<UnifiedExpressionShape> frame, IReadOnlyList<CalibrationParameter> learned, float strength)
    {
        foreach (Shape[] group in Groups)
        {
            float boost = 0f;
            float boostLimit = MaxBoost;
            float input = 0f;
            foreach (Shape shape in group)
            {
                int i = (int)shape;
                if (i >= frame.Length || !float.IsFinite(frame[i].Weight))
                {
                    continue;
                }

                float raw = Math.Clamp(frame[i].Weight, 0f, 1f);
                frame[i].Weight = raw;
                input = Math.Max(input, raw);

                CalibrationParameter range = learned[i];
                float coverage = (range.Max - CalibrationParameter.MinRange) / (FullConfidenceRange - CalibrationParameter.MinRange);
                float confidence = range.Progress * Math.Clamp(coverage, 0f, 1f);
                if (confidence > 0f)
                {
                    float available = Math.Min(MaxBoost, (1f / range.Max) - 1f);
                    boost = Math.Max(boost, confidence * available);
                    boostLimit = Math.Min(boostLimit, float.Lerp(MaxBoost, available, confidence));
                }
            }

            boost = Math.Min(boost, boostLimit);
            if (input == 0f || boost == 0f)
            {
                continue;
            }

            float movement = Math.Clamp((input - RestingMovement) / RestingMovement, 0f, 1f);
            float gain = 1f + (strength * boost * movement * Math.Min(1f, (1f - input) / input));
            foreach (Shape shape in group)
            {
                int i = (int)shape;
                if (i < frame.Length && float.IsFinite(frame[i].Weight))
                {
                    frame[i].Weight = Math.Min(frame[i].Weight * gain, 1f);
                }
            }
        }
    }

    private static bool[] FindIncluded()
    {
        bool[] included = new bool[(int)Shape.Max];
        foreach (Shape shape in Groups.SelectMany(group => group))
        {
            included[(int)shape] = true;
        }

        return included;
    }
}
