using VRCFaceTracking.Core.Contracts;
using VRCFaceTracking.Core.Osc.DataTypes;
using VRCFaceTracking.Core.Params.DataTypes;

namespace VRCFaceTracking.Core.Params;

internal sealed class TrackingParameterNames
{
    private readonly HashSet<string> _floats = new(StringComparer.Ordinal);
    private readonly HashSet<string> _bools = new(StringComparer.Ordinal);
    private readonly HashSet<string> _binary = new(StringComparer.Ordinal);

    internal TrackingParameterNames(IEnumerable<Parameter> parameters)
    {
        foreach ((string name, Parameter value) in parameters.SelectMany(parameter => parameter.GetParamNames()))
        {
            if (value is BaseParam<bool>)
            {
                _bools.Add(name);
                if (name.EndsWith("Negative", StringComparison.Ordinal))
                {
                    _binary.Add(name[..^"Negative".Length]);
                }
            }
            else if (value is BaseParam<float> and not AlwaysRelevantParameter<float>)
            {
                _floats.Add(name);
            }
        }
    }

    internal bool Matches(IParameterDefinition parameter) =>
        parameter.Type == typeof(float)
            ? ParameterDefinitionIndex.MatchesExactName(parameter.Address, _floats)
            : parameter.Type == typeof(bool) && (ParameterDefinitionIndex.MatchesExactName(parameter.Address, _bools)
                || ParameterDefinitionIndex.MatchesBinaryName(parameter.Address, _binary));
}
