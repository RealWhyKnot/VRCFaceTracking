namespace VRCFaceTracking.Core.Params.Data.Mutation;

internal struct MutationFrameClock
{
    internal const float MinDeltaSeconds = 0.001f;
    internal const float MaxDeltaSeconds = 0.25f;
    internal const double ResetGapSeconds = 0.5;
    internal const float NominalFrameSeconds = 1f / 60f;

    private bool _hasLastTime;
    private double _lastTime;

    public float Measure(double now, out bool reset)
    {
        if (!_hasLastTime || !double.IsFinite(now))
        {
            reset = true;
            _hasLastTime = double.IsFinite(now);
            _lastTime = now;
            return NominalFrameSeconds;
        }

        double rawDt = now - _lastTime;
        _lastTime = now;
        if (rawDt is > ResetGapSeconds or < 0)
        {
            reset = true;
            return NominalFrameSeconds;
        }

        reset = false;
        return (float)Math.Clamp(rawDt, MinDeltaSeconds, MaxDeltaSeconds);
    }
}
