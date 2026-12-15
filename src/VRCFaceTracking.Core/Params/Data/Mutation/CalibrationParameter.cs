namespace VRCFaceTracking.Core.Params.Data.Mutation;

public sealed class CalibrationParameter
{
    internal const float MinRange = 0.1f;

    private const float MinEyeOpenness = 0.25f;
    private const float SavedChange = 0.002f;

    private float _rest = float.NaN;
    private float _savedMax;
    private float _savedProgress;
    private int _snapshotGeneration = -1;

    public string Name { get; set; } = string.Empty;

    public float Progress
    {
        get;
        set => field = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0f;
    }

    public float Max
    {
        get;
        set => field = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0f;
    }

    internal void ForgetRest() => _rest = float.NaN;

    internal bool Learn(float value, CalibrationStep step, int saveGeneration)
    {
        if (_snapshotGeneration != saveGeneration)
        {
            _savedMax = Max;
            _savedProgress = Progress;
            _snapshotGeneration = saveGeneration;
        }

        if (value is >= 0f and <= 1f)
        {
            _rest = value > _rest ? _rest + (step.Rest * (value - _rest)) : value;
            if (value - _rest >= MinRange)
            {
                Progress += step.Progress;
                Max += value > Max ? step.Rise * (value - Max) : step.Decay * (MinRange - Max);
            }
        }

        return Math.Abs(Max - _savedMax) >= SavedChange || Progress != _savedProgress;
    }

    internal float BalanceEye(float openness, float strength)
    {
        if (!float.IsFinite(openness))
        {
            return openness;
        }

        float measured = Math.Clamp(openness, 0f, 1f);
        return Max < MinEyeOpenness
            ? measured
            : float.Lerp(measured, Math.Min(measured / Max, 1f), strength * Progress);
    }
}
