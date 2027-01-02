using System.Text;
using VRCFaceTracking.Core.Contracts;
using VRCFaceTracking.Core.Models.ParameterDefinition.FileBased;
using VRCFaceTracking.Core.Osc.Query;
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

    private static readonly TrackingParameterNames Expressions = new(TrackingOutput.ExpressionParameters.Except(SentAlongsideNativeFaceTracking));
    private static readonly TrackingParameterNames Legacy = new(TrackingOutput.LegacyParameters);
    private static readonly TrackingParameterNames Additional = new(SentAlongsideNativeFaceTracking);

    internal static AvatarParameterCounts Count(IReadOnlyList<IParameterDefinition> definitions)
    {
        var reported = new HashSet<string>(StringComparer.Ordinal);
        var tracking = new HashSet<string>(StringComparer.Ordinal);
        var legacy = new HashSet<string>(StringComparer.Ordinal);
        foreach (IParameterDefinition definition in definitions)
        {
            string key = definition is AvatarConfigFileParameter ? definition.Name : definition.Address;
            if (string.IsNullOrWhiteSpace(key))
            {
                continue;
            }

            reported.Add(key);
            if (!IsSendable(definition))
            {
                continue;
            }

            if (Expressions.Matches(definition) || Additional.Matches(definition))
            {
                tracking.Add(key);
            }
            else if (Legacy.Matches(definition))
            {
                legacy.Add(key);
                tracking.Add(key);
            }
        }

        return new AvatarParameterCounts(reported.Count, tracking.Count, legacy.Count);
    }

    internal static AvatarParameterSnapshot? Current { get; private set; }

    internal static Lock.Scope EnterRoutingLock() => RoutingLock.EnterScope();

    internal static void Clear()
    {
        lock (RoutingLock)
        {
            CurrentDefinitions = [];
            Current = null;
            Apply(CurrentDefinitions, fullFaceTracking: false, leftToVrchat: null);
            ParameterSenderService.Clear();
        }
    }

    public static List<Parameter> Reset(IReadOnlyList<IParameterDefinition> offeredDefinitions, bool fullFaceTracking, List<string> leftToVrchat)
    {
        lock (RoutingLock)
        {
            ParameterSenderService.Clear();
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
            leftToVrchat.AddRange(definitions.Where(IsFaceInput).Select(definition => definition.Name).Distinct(StringComparer.Ordinal));
        }

        return relevant;
    }

    private static bool IsSendable(IParameterDefinition definition) =>
        definition is not AvatarConfigFileParameter { Input: null } and not OscQueryParameterDefinition { CanReceive: false }
        && definition.Address is ['/', ..] address && Encoding.UTF8.GetByteCount(address) <= MaxAddressBytes;

    internal static bool IsFaceInput(IParameterDefinition definition) =>
        Expressions.Matches(definition) || Legacy.Matches(definition);
}
