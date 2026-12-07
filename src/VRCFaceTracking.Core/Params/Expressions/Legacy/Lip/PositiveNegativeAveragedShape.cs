using VRCFaceTracking.Core.Params.Data;

namespace VRCFaceTracking.Core.Params.Expressions.Legacy.Lip;

internal sealed class PositiveNegativeAveragedShape : ICombinedShape
{
    private readonly SRanipal_LipShape_v2[] _positiveShapes, _negativeShapes;
    private readonly int _positiveCount, _negativeCount;
    private readonly bool _useMax;

    internal PositiveNegativeAveragedShape(SRanipal_LipShape_v2[] positiveShapes, SRanipal_LipShape_v2[] negativeShapes)
        : this(positiveShapes, negativeShapes, useMax: false)
    {
    }

    internal PositiveNegativeAveragedShape(SRanipal_LipShape_v2[] positiveShapes, SRanipal_LipShape_v2[] negativeShapes, bool useMax)
    {
        _positiveShapes = positiveShapes;
        _negativeShapes = negativeShapes;
        _positiveCount = positiveShapes.Length;
        _negativeCount = negativeShapes.Length;
        _useMax = useMax;
    }

    public float GetBlendedLipShape(UnifiedTrackingData inputMap)
    {
        if (!_useMax)
        {
            float positive = 0;
            float negative = 0;

            for (int i = 0; i < _positiveCount; i++)
            {
                positive += UnifiedSRanMapper.GetTransformedShape(_positiveShapes[i], inputMap);
            }

            for (int i = 0; i < _negativeCount; i++)
            {
                negative += UnifiedSRanMapper.GetTransformedShape(_negativeShapes[i], inputMap) * -1.0f;
            }

            return (positive / _positiveCount) + (negative / _negativeCount);
        }

        float positiveMax = float.NegativeInfinity;
        for (int i = 0; i < _positiveCount; i++)
        {
            float value = UnifiedSRanMapper.GetTransformedShape(_positiveShapes[i], inputMap);
            if (value > positiveMax)
            {
                positiveMax = value;
            }
        }

        float negativeMax = float.NegativeInfinity;
        for (int i = 0; i < _negativeCount; i++)
        {
            float value = UnifiedSRanMapper.GetTransformedShape(_negativeShapes[i], inputMap);
            if (value > negativeMax)
            {
                negativeMax = value;
            }
        }

        return positiveMax - negativeMax;
    }
}
