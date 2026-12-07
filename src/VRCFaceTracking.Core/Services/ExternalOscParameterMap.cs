using VRCFaceTracking.Core.Params.Expressions;

namespace VRCFaceTracking.Core.Services;

public static class ExternalOscParameterMap
{
    private const string AvatarPrefix = "/avatar/parameters/";

    private static readonly string[] VersionPrefixes = ["ft/", "v2/"];

    private static readonly UnifiedExpressions[] NoShapes = [];

    private static readonly Dictionary<string, ExternalOscTarget> Targets = BuildTargets();

    private static readonly Dictionary<string, ExternalOscTarget>.AlternateLookup<ReadOnlySpan<char>> TargetsLookup =
        Targets.GetAlternateLookup<ReadOnlySpan<char>>();

    public static ExternalOscTarget? Resolve(string address) =>
        string.IsNullOrEmpty(address) ? null : Resolve(address.AsSpan());

    public static ExternalOscTarget? Resolve(ReadOnlySpan<char> address)
    {
        if (address.IsEmpty || address[0] != '/')
        {
            return null;
        }

        ReadOnlySpan<char> rest = address.StartsWith(AvatarPrefix, StringComparison.OrdinalIgnoreCase)
            ? address[AvatarPrefix.Length..]
            : address[1..];
        foreach (string prefix in VersionPrefixes)
        {
            if (rest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                rest = rest[prefix.Length..];
            }
        }

        return TargetsLookup.TryGetValue(rest, out ExternalOscTarget? target) ? target : null;
    }

    private static Dictionary<string, ExternalOscTarget> BuildTargets()
    {
        Dictionary<string, ExternalOscTarget> map = new(StringComparer.OrdinalIgnoreCase);
        AddShapes(map);
        AddLids(map);
        AddEyeChannels(map);
        return map;
    }

    private static void AddShapes(Dictionary<string, ExternalOscTarget> map)
    {
        foreach (UnifiedExpressions expression in Enum.GetValues<UnifiedExpressions>())
        {
            if (expression != UnifiedExpressions.Max)
            {
                map[expression.ToString()] = new ExternalOscTarget([expression], EyeChannel: null);
            }
        }

        map["mouthClose"] = new ExternalOscTarget([UnifiedExpressions.MouthClosed], EyeChannel: null);
        map["mouthFunnel"] = new ExternalOscTarget([UnifiedExpressions.LipFunnelUpperRight, UnifiedExpressions.LipFunnelUpperLeft, UnifiedExpressions.LipFunnelLowerRight, UnifiedExpressions.LipFunnelLowerLeft], EyeChannel: null);
        map["mouthPucker"] = new ExternalOscTarget([UnifiedExpressions.LipPuckerUpperRight, UnifiedExpressions.LipPuckerUpperLeft, UnifiedExpressions.LipPuckerLowerRight, UnifiedExpressions.LipPuckerLowerLeft], EyeChannel: null);
        map["mouthRollUpper"] = new ExternalOscTarget([UnifiedExpressions.LipSuckUpperRight, UnifiedExpressions.LipSuckUpperLeft], EyeChannel: null);
        map["mouthRollLower"] = new ExternalOscTarget([UnifiedExpressions.LipSuckLowerRight, UnifiedExpressions.LipSuckLowerLeft], EyeChannel: null);
        map["mouthShrugUpper"] = new ExternalOscTarget([UnifiedExpressions.MouthRaiserUpper], EyeChannel: null);
        map["mouthShrugLower"] = new ExternalOscTarget([UnifiedExpressions.MouthRaiserLower], EyeChannel: null);
        map["mouthLeft"] = new ExternalOscTarget([UnifiedExpressions.MouthUpperLeft, UnifiedExpressions.MouthLowerLeft], EyeChannel: null);
        map["mouthRight"] = new ExternalOscTarget([UnifiedExpressions.MouthUpperRight, UnifiedExpressions.MouthLowerRight], EyeChannel: null);
        map["mouthSmileLeft"] = new ExternalOscTarget([UnifiedExpressions.MouthCornerPullLeft, UnifiedExpressions.MouthCornerSlantLeft], EyeChannel: null);
        map["mouthSmileRight"] = new ExternalOscTarget([UnifiedExpressions.MouthCornerPullRight, UnifiedExpressions.MouthCornerSlantRight], EyeChannel: null);
        map["browDownLeft"] = new ExternalOscTarget([UnifiedExpressions.BrowLowererLeft], EyeChannel: null);
        map["browDownRight"] = new ExternalOscTarget([UnifiedExpressions.BrowLowererRight], EyeChannel: null);
        map["browInnerUp"] = new ExternalOscTarget([UnifiedExpressions.BrowInnerUpLeft, UnifiedExpressions.BrowInnerUpRight], EyeChannel: null);
        map["cheekPuff"] = new ExternalOscTarget([UnifiedExpressions.CheekPuffLeft, UnifiedExpressions.CheekPuffRight], EyeChannel: null);
        map["cheekSuck"] = new ExternalOscTarget([UnifiedExpressions.CheekSuckLeft, UnifiedExpressions.CheekSuckRight], EyeChannel: null);
    }

    private static void AddEyeChannels(Dictionary<string, ExternalOscTarget> map)
    {
        map["LeftEyeX"] = new ExternalOscTarget(NoShapes, ExternalOscEyeChannel.LeftX);
        map["EyeLeftX"] = new ExternalOscTarget(NoShapes, ExternalOscEyeChannel.LeftX);
        map["LeftEyeY"] = new ExternalOscTarget(NoShapes, ExternalOscEyeChannel.LeftY);
        map["EyeLeftY"] = new ExternalOscTarget(NoShapes, ExternalOscEyeChannel.LeftY);
        map["RightEyeX"] = new ExternalOscTarget(NoShapes, ExternalOscEyeChannel.RightX);
        map["EyeRightX"] = new ExternalOscTarget(NoShapes, ExternalOscEyeChannel.RightX);
        map["RightEyeY"] = new ExternalOscTarget(NoShapes, ExternalOscEyeChannel.RightY);
        map["EyeRightY"] = new ExternalOscTarget(NoShapes, ExternalOscEyeChannel.RightY);
        map["LeftEyeLid"] = new ExternalOscTarget(NoShapes, ExternalOscEyeChannel.LeftOpenness);
        map["RightEyeLid"] = new ExternalOscTarget(NoShapes, ExternalOscEyeChannel.RightOpenness);
        map["EyeX"] = new ExternalOscTarget(NoShapes, ExternalOscEyeChannel.CombinedX);
        map["EyeY"] = new ExternalOscTarget(NoShapes, ExternalOscEyeChannel.CombinedY);
        map["EyesY"] = new ExternalOscTarget(NoShapes, ExternalOscEyeChannel.CombinedY);
        map["EyesX"] = new ExternalOscTarget(NoShapes, ExternalOscEyeChannel.CombinedX);
        map["EyeOpenLeft"] = new ExternalOscTarget(NoShapes, ExternalOscEyeChannel.LeftOpenness);
        map["EyeOpenRight"] = new ExternalOscTarget(NoShapes, ExternalOscEyeChannel.RightOpenness);
        map["EyeOpen"] = new ExternalOscTarget(NoShapes, ExternalOscEyeChannel.CombinedOpenness);
        map["CombinedEyeLid"] = new ExternalOscTarget(NoShapes, ExternalOscEyeChannel.CombinedOpenness);
    }

    private static void AddLids(Dictionary<string, ExternalOscTarget> map)
    {
        map["EyeClosedLeft"] = new ExternalOscTarget(NoShapes, EyeChannel: null, new ExternalOscLid(ExternalOscLidSide.Left, ExternalOscLidFormat.Closed));
        map["EyeClosedRight"] = new ExternalOscTarget(NoShapes, EyeChannel: null, new ExternalOscLid(ExternalOscLidSide.Right, ExternalOscLidFormat.Closed));
        map["EyeClosed"] = new ExternalOscTarget(NoShapes, EyeChannel: null, new ExternalOscLid(ExternalOscLidSide.Both, ExternalOscLidFormat.Closed));
        map["EyeLidLeft"] = new ExternalOscTarget(NoShapes, EyeChannel: null, new ExternalOscLid(ExternalOscLidSide.Left, ExternalOscLidFormat.Unified));
        map["EyeLidRight"] = new ExternalOscTarget(NoShapes, EyeChannel: null, new ExternalOscLid(ExternalOscLidSide.Right, ExternalOscLidFormat.Unified));
        map["EyeLid"] = new ExternalOscTarget(NoShapes, EyeChannel: null, new ExternalOscLid(ExternalOscLidSide.Both, ExternalOscLidFormat.Unified));
        map["LeftEyeLidExpanded"] = new ExternalOscTarget(NoShapes, EyeChannel: null, new ExternalOscLid(ExternalOscLidSide.Left, ExternalOscLidFormat.Expanded));
        map["RightEyeLidExpanded"] = new ExternalOscTarget(NoShapes, EyeChannel: null, new ExternalOscLid(ExternalOscLidSide.Right, ExternalOscLidFormat.Expanded));
        map["CombinedEyeLidExpanded"] = new ExternalOscTarget(NoShapes, EyeChannel: null, new ExternalOscLid(ExternalOscLidSide.Both, ExternalOscLidFormat.Expanded));
        map["EyeLidExpanded"] = new ExternalOscTarget(NoShapes, EyeChannel: null, new ExternalOscLid(ExternalOscLidSide.Both, ExternalOscLidFormat.Expanded));
        map["LeftEyeLidExpandedSqueeze"] = new ExternalOscTarget(NoShapes, EyeChannel: null, new ExternalOscLid(ExternalOscLidSide.Left, ExternalOscLidFormat.ExpandedSqueeze));
        map["RightEyeLidExpandedSqueeze"] = new ExternalOscTarget(NoShapes, EyeChannel: null, new ExternalOscLid(ExternalOscLidSide.Right, ExternalOscLidFormat.ExpandedSqueeze));
        map["CombinedEyeLidExpandedSqueeze"] = new ExternalOscTarget(NoShapes, EyeChannel: null, new ExternalOscLid(ExternalOscLidSide.Both, ExternalOscLidFormat.ExpandedSqueeze));
        map["EyeLidExpandedSqueeze"] = new ExternalOscTarget(NoShapes, EyeChannel: null, new ExternalOscLid(ExternalOscLidSide.Both, ExternalOscLidFormat.ExpandedSqueeze));
    }
}
