using Shape = VRCFaceTracking.Core.Params.Expressions.UnifiedExpressions;

namespace VRCFaceTracking.Core.Params.Data.Mutation;

internal static class MouthCalibration
{
    private const float MaxBoost = 0.5f;
    private const float FullConfidenceSpan = 0.35f;

    private static readonly Shape[][] Groups =
    [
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

    internal static bool Includes(Shape shape) => shape is >= Shape.CheekSquintRight and <= Shape.TongueTwistLeft;

    internal static void Apply(Span<UnifiedExpressionShape> frame, IReadOnlyList<CalibrationParameter> learned, float blend, bool trim, bool continuous)
    {
        foreach (Shape[] group in Groups)
        {
            float boost = 0f;
            float boostLimit = MaxBoost;
            float input = 0f;
            float aboveRest = 0f;
            foreach (Shape shape in group)
            {
                int i = (int)shape;
                if (i >= frame.Length || !float.IsFinite(frame[i].Weight))
                {
                    continue;
                }

                float raw = Math.Clamp(frame[i].Weight, 0f, 1f);
                frame[i].Weight = raw;
                CalibrationParameter parameter = learned[i];
                float floor = trim ? parameter.RestingFloor : 0f;
                if (continuous)
                {
                    floor = Math.Min(floor, CalibrationParameter.MinShapeMax);
                }

                input = Math.Max(input, raw);
                aboveRest = Math.Max(aboveRest, raw - (floor * parameter.Progress));
                float span = parameter.Max - floor;
                if (span > CalibrationParameter.MinSpanAboveFloor && parameter.Progress > 0f)
                {
                    float coverage = (span - CalibrationParameter.MinSpanAboveFloor) / (FullConfidenceSpan - CalibrationParameter.MinSpanAboveFloor);
                    float confidence = parameter.Progress * Math.Min(coverage, 1f);
                    float available = Math.Min(MaxBoost, (1f / parameter.Max) - 1f);
                    boost = Math.Max(boost, confidence * available);
                    boostLimit = Math.Min(boostLimit, float.Lerp(MaxBoost, available, confidence));
                }
            }

            if (input == 0f || (boost == 0f && input == aboveRest))
            {
                continue;
            }

            float movement = Math.Clamp((aboveRest - CalibrationParameter.MinShapeMax) / CalibrationParameter.MinShapeMax, 0f, 1f);
            float target = aboveRest + (Math.Min(boost, boostLimit) * movement * Math.Min(aboveRest, 1f - aboveRest));
            float gain = 1f + (blend * ((target / input) - 1f));
            foreach (Shape shape in group)
            {
                int i = (int)shape;
                if (i < frame.Length && float.IsFinite(frame[i].Weight))
                {
                    frame[i].Weight *= gain;
                }
            }
        }
    }
}
