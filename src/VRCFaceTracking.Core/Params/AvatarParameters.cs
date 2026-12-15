using System.Text;
using VRCFaceTracking.Core.Contracts;
using VRCFaceTracking.Core.Osc.DataTypes;
using VRCFaceTracking.Core.Params.DataTypes;
using VRCFaceTracking.Core.Services;

namespace VRCFaceTracking.Core.Params;

internal static class AvatarParameters
{
    private const int MaxAddressBytes = 1024;
    private static readonly Lock RoutingLock = new();
    private static IReadOnlyList<IParameterDefinition> CurrentDefinitions = [];

    private static readonly HashSet<Parameter> SentAlongsideNativeFaceTracking =
    [
        .. TrackingOutput.AllParameters.Where(parameter => parameter is ConditionalBoolParameter),
        .. TrackingOutput.HeadParameters,
    ];

    private static readonly Lazy<HashSet<string>> LeftToVrchatNames = new(() =>
        new HashSet<string>(
            TrackingOutput.AllParameters.Where(parameter => !SentAlongsideNativeFaceTracking.Contains(parameter))
                .SelectMany(parameter => parameter.GetParamNames())
                .Select(name => name.paramName),
            StringComparer.Ordinal));

    internal static AvatarParameterSnapshot? Current { get; private set; }

    public static List<Parameter> Reset(IReadOnlyList<IParameterDefinition> offeredDefinitions, bool fullFaceTracking, List<string> leftToVrchat)
    {
        lock (RoutingLock)
        {
            CurrentDefinitions = [.. offeredDefinitions.Where(IsSendable)];
            List<Parameter> relevant = Apply(CurrentDefinitions, fullFaceTracking, leftToVrchat);
            Current = new AvatarParameterSnapshot(fullFaceTracking, relevant);
            return relevant;
        }
    }

    internal static void SetAllRelevant(bool enabled)
    {
        lock (RoutingLock)
        {
            if (ParameterSenderService.AllParametersRelevantStatic == enabled)
            {
                return;
            }

            ParameterSenderService.AllParametersRelevantStatic = enabled;
            ParameterSenderService.Clear();
            bool native = Current?.UsesNativeFaceTracking == true;
            List<Parameter> relevant = Apply(CurrentDefinitions, native, leftToVrchat: null);
            if (Current != null)
            {
                Current = new AvatarParameterSnapshot(native, relevant);
            }

            UnifiedTracking.DataArrived.Set();
        }
    }

    private static List<Parameter> Apply(IReadOnlyList<IParameterDefinition> definitions, bool fullFaceTracking, List<string>? leftToVrchat)
    {
        var relevant = new List<Parameter>();
        bool gate = fullFaceTracking && !ParameterSenderService.AllParametersRelevantStatic;
        foreach (Parameter parameter in TrackingOutput.AllParameters)
        {
            IReadOnlyList<IParameterDefinition> offered = !gate || SentAlongsideNativeFaceTracking.Contains(parameter)
                ? definitions
                : [];
            relevant.AddRange(parameter.ResetParam(offered));
        }

        if (gate && leftToVrchat != null)
        {
            leftToVrchat.AddRange(definitions.Where(IsLeftToVrchat).Select(definition => definition.Name).Distinct(StringComparer.Ordinal));
        }

        return relevant;
    }

    private static bool IsSendable(IParameterDefinition definition) =>
        definition.Address is ['/', ..] address && Encoding.UTF8.GetByteCount(address) <= MaxAddressBytes;

    private static bool IsLeftToVrchat(IParameterDefinition definition) =>
        ParameterDefinitionIndex.MatchesAnyName(definition.Address, LeftToVrchatNames.Value);
}
