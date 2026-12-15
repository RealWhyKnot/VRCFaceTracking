using Microsoft.Extensions.Logging;

namespace VRCFaceTracking.Core.Params.Data.Mutation;

public sealed partial class CalibrationParameter
{
    internal const float MinSampleIntervalSeconds = 0.05f;
    internal const float MinShapeMax = 0.05f;
    internal const float MinSpanAboveFloor = 0.10f;
    internal const float MaxRestingFloor = 0.30f;

    private const float DecayTauSeconds = 120f;
    private const float MaxSampleElapsedSeconds = 1f;
    private const float StepScale = 0.1f;
    private const float PeakRiseTauSeconds = 0.1f;
    private const float RestingSnapZero = 0.005f;
    private const float RestingCalmVelocityPerSecond = 0.5f;
    internal const float RestingDropTauSeconds = 0.5f;
    internal const float RestingRiseTauSeconds = 30f;
    private const float DirtyEpsilon = 0.002f;

    private float[] _dataPoints = new float[Calibration.DefaultWindowSize];
    private float[] _sorted = new float[Calibration.DefaultWindowSize];
    private int _rollingIndex;
    private int _validSamples;
    private float _lastSampleValue;
    private float _prevValue = float.NaN;
    private float _sinceLastSample = float.PositiveInfinity;
    private float _savedMax;
    private float _savedMin;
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

    public float Min
    {
        get;
        set => field = float.IsFinite(value) ? Math.Clamp(value, 0f, MaxRestingFloor) : 0f;
    }

    internal float RestingFloor => Max - Min >= MinSpanAboveFloor ? Min : 0f;

    internal void ResetSamples()
    {
        _rollingIndex = 0;
        _validSamples = 0;
        _prevValue = float.NaN;
        _sinceLastSample = float.PositiveInfinity;
    }

    public void Resize(int windowSize)
    {
        windowSize = Math.Clamp(windowSize, Calibration.MinWindowSize, Calibration.MaxWindowSize);
        if (windowSize == _dataPoints.Length)
        {
            return;
        }

        int old = _dataPoints.Length;
        int keptValid = Math.Min(_validSamples, windowSize);
        float[] resized = new float[windowSize];
        for (int i = 0; i < keptValid; i++)
        {
            resized[keptValid - 1 - i] = _dataPoints[(_rollingIndex + old - 1 - i) % old];
        }

        _dataPoints = resized;
        _sorted = (float[])resized.Clone();
        Array.Sort(_sorted, 0, keptValid);
        if (_validSamples > 0 && Progress < 1f)
        {
            Progress = MathF.Round(Progress * old) / windowSize;
        }

        _validSamples = keptValid;
        _rollingIndex = keptValid % windowSize;
    }

    public void UpdateCalibration(float currentValue, bool continuous, ILogger logger, float deltaTime, float stepDelta, int windowSize)
    {
        float dt = float.IsFinite(deltaTime) && deltaTime > 0f ? deltaTime : MutationFrameClock.NominalFrameSeconds;
        float dropAlpha = 1f - MathF.Exp(-dt / RestingDropTauSeconds);
        float riseAlpha = 1f - MathF.Exp(-dt / RestingRiseTauSeconds);
        UpdateCalibration(currentValue, continuous, logger, dt, stepDelta, windowSize, trackRestingFloor: true, minAllowedMax: MinShapeMax, dropAlpha, riseAlpha);
    }

    internal bool UpdateCalibration(
        float currentValue,
        bool continuous,
        ILogger logger,
        float deltaTime,
        float stepDelta,
        int windowSize,
        bool trackRestingFloor,
        float minAllowedMax,
        float dropAlpha,
        float riseAlpha,
        int saveGeneration = 0)
    {
        if (windowSize != _dataPoints.Length)
        {
            Resize(windowSize);
        }

        EnsureSavedSnapshot(saveGeneration);
        if (currentValue is not (>= 0f and <= 1f))
        {
            return HasSignificantChange();
        }

        float dt = float.IsFinite(deltaTime) && deltaTime > 0f ? deltaTime : MutationFrameClock.NominalFrameSeconds;
        if (trackRestingFloor)
        {
            UpdateRestingFloor(currentValue, dt, dropAlpha, continuous ? 0f : riseAlpha);
        }

        if (!continuous && Progress >= 1f && Max > 0f)
        {
            return HasSignificantChange();
        }

        if (float.IsFinite(_sinceLastSample))
        {
            _sinceLastSample += dt;
        }

        float minDelta = stepDelta * StepScale;
        if (_sinceLastSample >= MinSampleIntervalSeconds
            && Math.Abs(currentValue - _lastSampleValue) >= minDelta)
        {
            float sampleElapsed = float.IsFinite(_sinceLastSample)
                ? Math.Clamp(_sinceLastSample, MinSampleIntervalSeconds, MaxSampleElapsedSeconds)
                : MinSampleIntervalSeconds;
            _sinceLastSample = 0f;
            _lastSampleValue = currentValue;

            AddSample(currentValue);
            bool learning = LearnFromWindow(continuous, sampleElapsed, minAllowedMax, trackRestingFloor && currentValue > RestingSnapZero);
            if (learning && Progress < 1f)
            {
                Progress = (MathF.Round(Progress * _dataPoints.Length) + 1f) / _dataPoints.Length;
                if (Progress >= 1f)
                {
                    LogWindowSaturated(logger, Name);
                }
            }
        }

        return HasSignificantChange();
    }

    public float CalculateParameter(float currentValue, float blend) =>
        CalculateParameter(currentValue, blend, subtractFloor: true, minEffectiveMax: 0f);

    public float CalculateParameter(float currentValue, float blend, bool subtractFloor, float minEffectiveMax = 0f)
    {
        if (!float.IsFinite(currentValue))
        {
            return currentValue;
        }

        float clampedInput = Math.Clamp(currentValue, 0f, 1f);
        if (Max <= 0f || Max < minEffectiveMax)
        {
            return clampedInput;
        }

        float floor = subtractFloor ? RestingFloor : 0f;
        float span = Max - floor;
        float normalized = span > 1e-4f
            ? Math.Clamp((currentValue - floor) / span, 0f, 1f)
            : clampedInput;

        float confidence = Math.Clamp(blend, 0f, 1f) * Progress;
        float adjustedValue = (confidence * normalized) + ((1f - confidence) * clampedInput);
        return float.IsFinite(adjustedValue) ? Math.Clamp(adjustedValue, 0f, 1f) : clampedInput;
    }

    private bool LearnFromWindow(bool continuous, float elapsed, float minAllowedMax, bool trackRestingFloor)
    {
        int count = _validSamples;
        bool enoughSamples = count >= Math.Max(4, (int)MathF.Ceiling(0.1f * _dataPoints.Length));
        float high = _sorted[enoughSamples ? (int)MathF.Floor(0.98f * (count - 1)) : count - 1];
        float low = _sorted[(count - 1) / 20];
        if (continuous && (high < minAllowedMax || (count > 1 && high - low < MinSpanAboveFloor)))
        {
            return false;
        }

        if (!enoughSamples)
        {
            return true;
        }

        if (high > Max)
        {
            Max = continuous && Max > 0f
                ? Max + ((1f - MathF.Exp(-elapsed / PeakRiseTauSeconds)) * (high - Max))
                : high;
        }

        if (!continuous || count < _dataPoints.Length)
        {
            return true;
        }

        if (trackRestingFloor && low > Min && low is > RestingSnapZero and <= MinShapeMax)
        {
            Min += (1f - MathF.Exp(-elapsed / RestingRiseTauSeconds)) * (low - Min);
        }

        float limit = Math.Max(Min + MinSpanAboveFloor, minAllowedMax);
        if (Max > limit && high < Max)
        {
            float alpha = 1f - MathF.Exp(-elapsed / DecayTauSeconds);
            Max = Math.Max(Max + (alpha * (high - Max)), limit);
        }

        return true;
    }

    private void AddSample(float value)
    {
        Span<float> sorted = _sorted;
        int free = _validSamples;
        if (_validSamples == _dataPoints.Length)
        {
            free = sorted.IndexOf(_dataPoints[_rollingIndex]);
        }

        int position = sorted[.._validSamples].BinarySearch(value);
        if (position < 0)
        {
            position = ~position;
        }

        if (position < free)
        {
            sorted[position..free].CopyTo(sorted[(position + 1)..]);
        }
        else if (position > free)
        {
            sorted[(free + 1)..position].CopyTo(sorted[free..]);
            position--;
        }

        sorted[position] = value;
        _dataPoints[_rollingIndex] = value;
        _rollingIndex = (_rollingIndex + 1) % _dataPoints.Length;
        _validSamples = Math.Min(_validSamples + 1, _dataPoints.Length);
    }

    private void UpdateRestingFloor(float currentValue, float deltaTime, float dropAlpha, float riseAlpha)
    {
        if (currentValue <= RestingSnapZero)
        {
            Min = 0f;
        }
        else if (currentValue < Min)
        {
            Min += dropAlpha * (currentValue - Min);
            if (Min <= RestingSnapZero)
            {
                Min = 0f;
            }
        }
        else if (riseAlpha > 0f && MathF.Abs(currentValue - _prevValue) <= RestingCalmVelocityPerSecond * deltaTime)
        {
            float ceiling = Max > 0f
                ? Math.Min(MaxRestingFloor, Math.Max(0f, Max - MinSpanAboveFloor))
                : MaxRestingFloor;
            float target = Math.Min(currentValue, ceiling);
            if (target > Min)
            {
                Min = Math.Min(Min + (riseAlpha * (target - Min)), ceiling);
            }
        }

        _prevValue = currentValue;
    }

    private void EnsureSavedSnapshot(int saveGeneration)
    {
        if (_snapshotGeneration != saveGeneration)
        {
            _savedMax = Max;
            _savedMin = Min;
            _savedProgress = Progress;
            _snapshotGeneration = saveGeneration;
        }
    }

    private bool HasSignificantChange() =>
        Math.Abs(Max - _savedMax) >= DirtyEpsilon
        || Math.Abs(Min - _savedMin) >= DirtyEpsilon
        || Progress != _savedProgress;

    [LoggerMessage(Level = LogLevel.Debug, Message = "Data saturated window: {Name}.")]
    private static partial void LogWindowSaturated(ILogger logger, string name);
}
