using System.Globalization;
using System.Numerics;
using VRCFaceTracking.Core.Contracts;
using VRCFaceTracking.Core.Params;
using VRCFaceTracking.Core.Params.Data;

namespace VRCFaceTracking.Core.Osc.DataTypes;

public sealed class BinaryBaseParameter : Parameter
{
    private readonly List<(BaseParam<bool> Param, int BinaryIndex)> _params = [];

    private readonly BaseParam<bool> _negativeParam;
    private int _maxPossibleBinaryInt;
    private readonly string _paramName;
    private readonly Func<UnifiedTrackingData, float>? _getValueFunc;
    private bool _subscribed;

    internal bool HasRelevantParams => _negativeParam.Relevant || _params.Count > 0;

    internal void ProcessValue(float value)
    {
        bool negativeRelevant = _negativeParam.Relevant;
        if (negativeRelevant)
        {
            _negativeParam.ParamValue = value < 0f;
        }

        int count = _params.Count;
        if (count == 0)
        {
            return;
        }

        if (!negativeRelevant && value < 0f)
        {
            for (int i = 0; i < count; i++)
            {
                _params[i].Param.ParamValue = false;
            }

            return;
        }

        float absValue = Math.Abs(value);
        if (absValue > 0.99999f)
        {
            for (int i = 0; i < count; i++)
            {
                _params[i].Param.ParamValue = true;
            }

            return;
        }

        int bigValue = (int)(absValue * _maxPossibleBinaryInt);
        for (int i = 0; i < count; i++)
        {
            (BaseParam<bool> param, int binaryIndex) = _params[i];
            param.ParamValue = ((bigValue >> binaryIndex) & 1) == 1;
        }
    }

    private void Process(object? sender, TrackingDataEventArgs e)
    {
        if (_getValueFunc is not null)
        {
            ProcessValue(_getValueFunc.Invoke(e.Data));
        }
    }

    private void UpdateSubscription(bool shouldSubscribe)
    {
        if (_getValueFunc is null || _subscribed == shouldSubscribe)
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

    private void DisposeBinaryParams()
    {
        for (int i = 0; i < _params.Count; i++)
        {
            _params[i].Param.Dispose();
        }

        _params.Clear();
    }

    public override Parameter[] ResetParam(IReadOnlyList<IParameterDefinition> newParams)
    {
        DisposeBinaryParams();
        Parameter[] negativeRelevancy = _negativeParam.ResetParam(newParams);

        IReadOnlyList<IParameterDefinition> boolParams = ParameterDefinitionIndex.For(newParams).FindIndexedBool(_paramName);
        var paramsToCreate = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < boolParams.Count; i++)
        {
            ReadOnlySpan<char> nameSpan = boolParams[i].Name.AsSpan();
            int digitStart = nameSpan.Length;
            while (digitStart > 0 && char.IsNumber(nameSpan[digitStart - 1]))
            {
                digitStart--;
            }

            if (digitStart == nameSpan.Length
                || !int.TryParse(nameSpan[digitStart..], NumberStyles.None, CultureInfo.InvariantCulture, out int index))
            {
                continue;
            }

            int? binaryIndex = GetBinarySteps(index);
            if (binaryIndex.HasValue)
            {
                _ = paramsToCreate.TryAdd(_paramName + index, binaryIndex.Value);
            }
        }

        if (paramsToCreate.Count == 0)
        {
            UpdateSubscription(_negativeParam.Relevant);
            return negativeRelevancy;
        }

        _maxPossibleBinaryInt = 1 << paramsToCreate.Count;
        var parameters = new List<Parameter>(negativeRelevancy);
        foreach (KeyValuePair<string, int> entry in paramsToCreate)
        {
            var newBool = new BaseParam<bool>(entry.Key, sendOnLoad: true);
            parameters.AddRange(newBool.ResetParam(newParams));
            if (newBool.Relevant)
            {
                _params.Add((newBool, entry.Value));
            }
            else
            {
                newBool.Dispose();
            }
        }

        UpdateSubscription(_negativeParam.Relevant || _params.Count > 0);
        return [.. parameters];
    }

    public override (string, Parameter)[] GetParamNames() =>
        [.. _params.SelectMany(p => p.Param.GetParamNames()), .. _negativeParam.GetParamNames()];

    internal static int? GetBinarySteps(int index) =>
        index > 0 && BitOperations.IsPow2(index) ? BitOperations.Log2((uint)index) : null;

    public BinaryBaseParameter(string paramName, Func<UnifiedTrackingData, float> getValueFunc)
    {
        _paramName = paramName;
        _getValueFunc = getValueFunc;
        _negativeParam = new BaseParam<bool>(paramName + "Negative", sendOnLoad: true);
    }

    internal BinaryBaseParameter(string paramName)
    {
        _paramName = paramName;
        _negativeParam = new BaseParam<bool>(paramName + "Negative", sendOnLoad: true);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            UpdateSubscription(shouldSubscribe: false);
            DisposeBinaryParams();
            _negativeParam.Dispose();
        }

        base.Dispose(disposing);
    }
}
