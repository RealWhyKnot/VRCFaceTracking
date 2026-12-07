using VRCFaceTracking.Core.Contracts;
using VRCFaceTracking.Core.Osc.DataTypes;
using VRCFaceTracking.Core.Params.Data;
using VRCFaceTracking.Core.Types;

namespace VRCFaceTracking.Core.Params.DataTypes;

public sealed class EParam : Parameter
{
    private readonly List<Parameter> _parameter = [];
    private readonly Func<UnifiedTrackingData, float>? _floatFunc;
    private readonly Func<UnifiedTrackingData, Vector2>? _vectorFunc;
    private readonly float _minBoolThreshold;
    private readonly BaseParam<bool> _boolX;
    private readonly BaseParam<float> _floatX;
    private readonly BinaryBaseParameter? _binaryX;
    private readonly BaseParam<bool>? _boolY;
    private readonly BaseParam<float>? _floatY;
    private readonly BinaryBaseParameter? _binaryY;
    private bool _subscribed;

    public EParam(string paramName, Func<UnifiedTrackingData, float> getValueFunc, float minBoolThreshold = 0.5f,
        bool skipBinaryParamCreation = false)
    {
        _floatFunc = getValueFunc;
        _minBoolThreshold = minBoolThreshold;
        _boolX = new BaseParam<bool>(paramName, sendOnLoad: false);
        _floatX = new BaseParam<float>(paramName, sendOnLoad: false);
        _parameter.Add(_boolX);
        _parameter.Add(_floatX);
        if (!skipBinaryParamCreation)
        {
            _binaryX = new BinaryBaseParameter(paramName);
            _parameter.Add(_binaryX);
        }
    }

    public EParam(string paramName, Func<UnifiedTrackingData, Vector2> getValueFunc, float minBoolThreshold = 0.5f)
    {
        _vectorFunc = getValueFunc;
        _minBoolThreshold = minBoolThreshold;
        _boolX = new BaseParam<bool>(paramName + "X", sendOnLoad: false);
        _floatX = new BaseParam<float>(paramName + "X", sendOnLoad: false);
        _binaryX = new BinaryBaseParameter(paramName + "X");
        _parameter.Add(_boolX);
        _parameter.Add(_floatX);
        _parameter.Add(_binaryX);

        _boolY = new BaseParam<bool>(paramName + "Y", sendOnLoad: false);
        _floatY = new BaseParam<float>(paramName + "Y", sendOnLoad: false);
        _binaryY = new BinaryBaseParameter(paramName + "Y");
        _parameter.Add(_boolY);
        _parameter.Add(_floatY);
        _parameter.Add(_binaryY);
    }

    public override Parameter[] ResetParam(IReadOnlyList<IParameterDefinition> newParams)
    {
        Parameter[] result = [.. _parameter.SelectMany(param => param.ResetParam(newParams))];
        bool shouldSubscribe = _boolX.Relevant
            || _floatX.Relevant
            || (_binaryX?.HasRelevantParams ?? false)
            || (_boolY?.Relevant ?? false)
            || (_floatY?.Relevant ?? false)
            || (_binaryY?.HasRelevantParams ?? false);
        UpdateSubscription(shouldSubscribe);
        return result;
    }

    public override (string, Parameter)[] GetParamNames() => [.. _parameter.SelectMany(param => param.GetParamNames())];

    private void Process(object? sender, TrackingDataEventArgs e)
    {
        if (_vectorFunc is not null)
        {
            Vector2 value = _vectorFunc.Invoke(e.Data);
            if (_boolX.Relevant)
            {
                _boolX.ParamValue = value.x < _minBoolThreshold;
            }

            if (_floatX.Relevant)
            {
                _floatX.ParamValue = value.x;
            }

            if (_binaryX is { HasRelevantParams: true })
            {
                _binaryX.ProcessValue(value.x);
            }

            if (_boolY is { Relevant: true })
            {
                _boolY.ParamValue = value.y < _minBoolThreshold;
            }

            if (_floatY is { Relevant: true })
            {
                _floatY.ParamValue = value.y;
            }

            if (_binaryY is { HasRelevantParams: true })
            {
                _binaryY.ProcessValue(value.y);
            }

            return;
        }

        if (_floatFunc is not null)
        {
            float value = _floatFunc.Invoke(e.Data);
            if (_boolX.Relevant)
            {
                _boolX.ParamValue = value < _minBoolThreshold;
            }

            if (_floatX.Relevant)
            {
                _floatX.ParamValue = value;
            }

            if (_binaryX is { HasRelevantParams: true })
            {
                _binaryX.ProcessValue(value);
            }
        }
    }

    private void UpdateSubscription(bool shouldSubscribe)
    {
        if (_subscribed == shouldSubscribe)
        {
            return;
        }

        _subscribed = shouldSubscribe;
        if (shouldSubscribe)
        {
            TrackingOutput.DataUpdated += Process;
        }
        else
        {
            TrackingOutput.DataUpdated -= Process;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            UpdateSubscription(shouldSubscribe: false);
            _boolX.Dispose();
            _floatX.Dispose();
            _binaryX?.Dispose();
            _boolY?.Dispose();
            _floatY?.Dispose();
            _binaryY?.Dispose();
        }

        base.Dispose(disposing);
    }
}
