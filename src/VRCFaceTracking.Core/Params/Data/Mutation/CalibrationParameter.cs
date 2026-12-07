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
    private const float StepScaleSeconds = 0.1f;
    private const float MinActiveSignal = 0.02f;
    private const float RestingSnapZero = 0.005f;
    private const float RestingCalmVelocityPerSecond = 0.5f;
    internal const float RestingDropTauSeconds = 0.5f;
    internal const float RestingRiseTauSeconds = 30f;
    private const float DirtyEpsilon = 0.002f;
    private const int StackAllocLimit = 256;

    private float[] _dataPoints = new float[Calibration.DefaultWindowSize];
    private float[]? _sortBuffer;
    private float _progress;
    private int _rollingIndex;
    private int _fixedIndex;
    private int _validSamples;
    private bool _finished;
    private bool _restored;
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
        get => _progress;
        set
        {
            _progress = float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0f;
            if ((_fixedIndex == 0 || _restored) && _progress > 0f)
            {
                _fixedIndex = Math.Clamp((int)MathF.Round(_progress * _dataPoints.Length), 0, _dataPoints.Length);
                _finished = _fixedIndex >= _dataPoints.Length;
                _restored = true;
            }
        }
    }

    public float Max { get; set; }

    public float Min { get; set; }

    public void Resize(int windowSize)
    {
        if (windowSize == _dataPoints.Length)
        {
            return;
        }

        if (_restored)
        {
            _dataPoints = new float[windowSize];
            _fixedIndex = Math.Clamp((int)MathF.Round(_progress * windowSize), 0, windowSize);
            _rollingIndex = _fixedIndex % windowSize;
            _validSamples = 0;
            _finished = _fixedIndex >= windowSize;
            return;
        }

        int old = _dataPoints.Length;
        int keptProgress = Math.Min(Math.Min(_fixedIndex, old), windowSize);
        int keptValid = Math.Min(Math.Min(_validSamples, old), windowSize);
        float[] resized = new float[windowSize];
        for (int i = 0; i < keptValid; i++)
        {
            resized[keptValid - 1 - i] = _dataPoints[(((_rollingIndex - 1 - i) % old) + old) % old];
        }

        _dataPoints = resized;
        _fixedIndex = keptProgress;
        _validSamples = keptValid;
        _rollingIndex = keptValid % windowSize;
        _finished = _fixedIndex >= windowSize;
        _progress = keptProgress / (float)windowSize;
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
        Resize(windowSize);
        EnsureSavedSnapshot(saveGeneration);

        float dt = float.IsFinite(deltaTime) && deltaTime > 0f ? deltaTime : MutationFrameClock.NominalFrameSeconds;
        if (trackRestingFloor)
        {
            UpdateRestingFloor(currentValue, dt, dropAlpha, riseAlpha);
        }

        if (float.IsFinite(_sinceLastSample))
        {
            _sinceLastSample += dt;
        }

        float minDelta = stepDelta * StepScaleSeconds;
        if (float.IsFinite(currentValue)
            && _sinceLastSample >= MinSampleIntervalSeconds
            && Math.Abs(currentValue - _lastSampleValue) >= minDelta)
        {
            float sampleElapsed = float.IsFinite(_sinceLastSample)
                ? Math.Clamp(_sinceLastSample, MinSampleIntervalSeconds, MaxSampleElapsedSeconds)
                : MinSampleIntervalSeconds;
            _sinceLastSample = 0f;
            _lastSampleValue = currentValue;
            _restored = false;

            if (_fixedIndex < _dataPoints.Length)
            {
                _fixedIndex++;
                _progress = _fixedIndex / (float)_dataPoints.Length;
            }
            else if (!_finished)
            {
                LogWindowSaturated(logger, Name);
                _finished = true;
            }

            if (!_finished || continuous)
            {
                _dataPoints[_rollingIndex] = currentValue;
                _rollingIndex = (_rollingIndex + 1) % _dataPoints.Length;
                if (_validSamples < _dataPoints.Length)
                {
                    _validSamples++;
                }

                UpdateMax(continuous, sampleElapsed, minAllowedMax);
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
        if (!float.IsFinite(Max) || Max <= 0f || Max < minEffectiveMax)
        {
            return clampedInput;
        }

        float floor = subtractFloor && float.IsFinite(Min) && Min > 0f && Max - Min >= MinSpanAboveFloor ? Min : 0f;
        float span = Max - floor;
        float normalized = span > 1e-4f
            ? Math.Clamp((currentValue - floor) / span, 0f, 1f)
            : clampedInput;

        float confidence = Math.Clamp(blend, 0f, 1f) * Progress;
        float adjustedValue = (confidence * normalized) + ((1f - confidence) * clampedInput);
        return float.IsFinite(adjustedValue) ? Math.Clamp(adjustedValue, 0f, 1f) : clampedInput;
    }

    private void UpdateMax(bool continuous, float sampleElapsed, float minAllowedMax)
    {
        int minSamples = Math.Max(4, (int)MathF.Ceiling(0.1f * _dataPoints.Length));
        if (_validSamples < minSamples)
        {
            return;
        }

        float windowHigh = ComputeHighPercentile();
        if (!float.IsFinite(Max) || Max < 0f)
        {
            Max = 0f;
        }

        if (windowHigh > Max)
        {
            Max = windowHigh;
            return;
        }

        if (continuous && _validSamples >= _dataPoints.Length && windowHigh >= MinActiveSignal && windowHigh < Max)
        {
            float floorLimit = Math.Max(Min + MinSpanAboveFloor, minAllowedMax);
            if (Max > floorLimit)
            {
                float alpha = 1f - MathF.Exp(-sampleElapsed / DecayTauSeconds);
                Max = Math.Max(Max + (alpha * (windowHigh - Max)), floorLimit);
            }
        }
    }

    private float ComputeHighPercentile()
    {
        int count = _validSamples;
        Span<float> scratch = count <= StackAllocLimit
            ? stackalloc float[count]
            : GetSortBuffer(count);

        CopyValidSamples(scratch);
        int index = (int)MathF.Floor(0.98f * (count - 1));
        return SelectKth(scratch, index);
    }

    private static float SelectKth(Span<float> values, int k)
    {
        int left = 0;
        int right = values.Length - 1;
        while (left < right)
        {
            int mid = left + ((right - left) >> 1);
            float a = values[left];
            float b = values[mid];
            float c = values[right];
            float pivot = a < b
                ? (b < c ? b : (a < c ? c : a))
                : (a < c ? a : (b < c ? c : b));

            int lt = left;
            int i = left;
            int gt = right;
            while (i <= gt)
            {
                float v = values[i];
                if (v < pivot)
                {
                    (values[lt], values[i]) = (values[i], values[lt]);
                    lt++;
                    i++;
                }
                else if (v > pivot)
                {
                    (values[i], values[gt]) = (values[gt], values[i]);
                    gt--;
                }
                else
                {
                    i++;
                }
            }

            if (k < lt)
            {
                right = lt - 1;
            }
            else if (k > gt)
            {
                left = gt + 1;
            }
            else
            {
                return pivot;
            }
        }

        return values[left];
    }

    private void CopyValidSamples(Span<float> destination)
    {
        int count = _validSamples;
        int len = _dataPoints.Length;
        if (count == len)
        {
            _dataPoints.AsSpan().CopyTo(destination);
            return;
        }

        int start = _rollingIndex - count;
        if (start >= 0)
        {
            _dataPoints.AsSpan(start, count).CopyTo(destination);
            return;
        }

        int tail = -start;
        _dataPoints.AsSpan(len + start, tail).CopyTo(destination);
        _dataPoints.AsSpan(0, _rollingIndex).CopyTo(destination[tail..]);
    }

    private Span<float> GetSortBuffer(int count)
    {
        if (_sortBuffer is null || _sortBuffer.Length < count)
        {
            _sortBuffer = new float[count];
        }

        return _sortBuffer.AsSpan(0, count);
    }

    private void UpdateRestingFloor(float currentValue, float deltaTime, float dropAlpha, float riseAlpha)
    {
        if (!float.IsFinite(currentValue))
        {
            return;
        }

        float clamped = Math.Clamp(currentValue, 0f, 1f);
        if (!float.IsFinite(Min) || Min < 0f)
        {
            Min = 0f;
        }

        if (clamped <= RestingSnapZero)
        {
            Min = 0f;
        }
        else if (clamped < Min)
        {
            Min += dropAlpha * (clamped - Min);
            if (Min <= RestingSnapZero)
            {
                Min = 0f;
            }
        }
        else if (!float.IsNaN(_prevValue) && MathF.Abs(clamped - _prevValue) / deltaTime <= RestingCalmVelocityPerSecond)
        {
            float ceiling = Max > 0f
                ? Math.Min(MaxRestingFloor, Math.Max(0f, Max - MinSpanAboveFloor))
                : MaxRestingFloor;
            float target = Math.Min(clamped, ceiling);
            if (target > Min)
            {
                Min = Math.Min(Min + (riseAlpha * (target - Min)), ceiling);
            }
        }

        _prevValue = clamped;
    }

    private void EnsureSavedSnapshot(int saveGeneration)
    {
        if (_snapshotGeneration != saveGeneration)
        {
            _savedMax = Max;
            _savedMin = Min;
            _savedProgress = _progress;
            _snapshotGeneration = saveGeneration;
        }
    }

    private bool HasSignificantChange() =>
        Math.Abs(Max - _savedMax) >= DirtyEpsilon
        || Math.Abs(Min - _savedMin) >= DirtyEpsilon
        || Math.Abs(_progress - _savedProgress) >= DirtyEpsilon;

    [LoggerMessage(Level = LogLevel.Debug, Message = "Data saturated window: {Name}.")]
    private static partial void LogWindowSaturated(ILogger logger, string name);
}
