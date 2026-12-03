namespace VRCFaceTracking.Core.Params.Data.Mutation;

internal sealed class EuroFilter
{
    private readonly Filter _owner;
    private float _rawPrev;
    private float _xPrev;
    private float _dxPrev;
    private bool _initialized;

    public EuroFilter(Filter owner)
    {
        _owner = owner;
    }

    public float Apply(float x, float dt, bool reset = false)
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
        float edx = LowPass(ref _dxPrev, dx, Alpha(_owner.DerivativeCutoff, dt));
        float cutoff = _owner.MinCutoff + (_owner.Beta * MathF.Abs(edx));

        return LowPass(ref _xPrev, x, Alpha(cutoff, dt));
    }

    private static float Alpha(float cutoff, float dt)
    {
        float tau = 1.0f / (2f * MathF.PI * cutoff);
        return 1.0f / (1.0f + (tau / dt));
    }

    private static float LowPass(ref float hatXPrev, float x, float alpha)
    {
        float hatX = (alpha * x) + ((1f - alpha) * hatXPrev);
        hatXPrev = hatX;
        return hatX;
    }
}
