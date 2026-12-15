namespace VRCFaceTracking.Core.Params.Data.Mutation;

internal struct EuroFilter
{
    private float _rawPrev;
    private float _xPrev;
    private float _dxPrev;
    private bool _initialized;

    public float Apply(float x, float dt, float twoPiDt, float minCutoff, float beta, float alphaDeriv, float mix, bool reset)
    {
        if (!float.IsFinite(x))
        {
            return 0f;
        }

        if (!_initialized || reset)
        {
            _rawPrev = x;
            _xPrev = x;
            _dxPrev = 0f;
            _initialized = true;
            return x;
        }

        float dx = (x - _rawPrev) / dt;
        _rawPrev = x;
        float edx = LowPass(ref _dxPrev, dx, alphaDeriv);
        float cutoff = minCutoff + (beta * MathF.Abs(edx));

        float smoothed = LowPass(ref _xPrev, x, Alpha(cutoff, twoPiDt));
        return mix == 1f ? smoothed : float.Lerp(x, smoothed, mix);
    }

    internal static float Alpha(float cutoff, float twoPiDt)
    {
        if (twoPiDt <= 0f || cutoff <= 0f)
        {
            return 0f;
        }

        float r = twoPiDt * cutoff;
        return !float.IsFinite(r) ? 1f : r / (1f + r);
    }

    private static float LowPass(ref float hatXPrev, float x, float alpha)
    {
        float hatX = (alpha * x) + ((1f - alpha) * hatXPrev);
        hatXPrev = hatX;
        return hatX;
    }
}
