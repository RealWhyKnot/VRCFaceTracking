using Newtonsoft.Json;
using VRCFaceTracking.Core.Params.Expressions;

namespace VRCFaceTracking.Core.Params.Data.Mutation;

[MutationCard(TrackingCard.FillIns)]
public sealed class SignalFillIn : TrackingMutation
{
    private const float SquintStart = 0.2f;
    private const float SquintFull = 0.45f;
    private const float ClosedBelow = 0.1f;
    private const float ClosedFullyBelow = 0.25f;
    private const float WideMargin = 0.05f;

    private AvatarPlan? _plan;

    public static IReadOnlyList<SignalRoute> Routes { get; } = BuildRoutes();

    public override string Name => "Cheek & Dimple Fill-In";
    public override string Description => "Shows signals your headset measures through matching avatar shapes.";
    public override MutationPriority Priority => MutationPriority.Postprocessor;
    public override int Order => 5;
    public override int PageOrder => 2;
    public override bool IsActive { get; set; }

    [MutationProperty("Cheek Squint to Eye Squint", true, Group = "Cheeks", Order = 10)]
    public bool CheekToEyeSquint { get; set; } = true;
    [MutationProperty("Cheek Squint Strength", true, Group = "Cheeks", Indented = true, Order = 11, DependsOn = nameof(CheekToEyeSquint), Step = 0.05f)]
    public float CheekStrength { get; set; } = 0.5f;

    [MutationProperty("Dimple to Smile", true, Group = "Mouth", Order = 20)]
    public bool DimpleToSmile { get; set; } = true;
    [MutationProperty("Dimple Strength", true, Group = "Mouth", Indented = true, Order = 21, DependsOn = nameof(DimpleToSmile), Step = 0.05f)]
    public float DimpleStrength { get; set; } = 1f;

    [MutationProperty("Nose Sneer and Upper Lip", true, Group = "Nose", Order = 30)]
    public bool NoseMouthFill { get; set; }
    [MutationProperty("Nose Sneer and Upper Lip Strength", true, Group = "Nose", Indented = true, Order = 31, DependsOn = nameof(NoseMouthFill), Step = 0.05f)]
    public float NoseMouthStrength { get; set; } = 0.5f;

    [MutationProperty("Brow Lowerer and Pinch", true, Group = "Brows", Order = 40)]
    public bool BrowFill { get; set; }
    [MutationProperty("Brow Lowerer and Pinch Strength", true, Group = "Brows", Indented = true, Order = 41, DependsOn = nameof(BrowFill), Step = 0.05f)]
    public float BrowStrength { get; set; } = 0.5f;

    [MutationProperty("Squint and Wide from Eyelids", true, Group = "Eyes", Order = 50)]
    public bool EyeLidFill { get; set; }
    [MutationProperty("Squint and Wide from Eyelids Strength", true, Group = "Eyes", Indented = true, Order = 51, DependsOn = nameof(EyeLidFill), Step = 0.05f)]
    public float EyeLidStrength { get; set; } = 0.5f;

    internal Func<AvatarParameterSnapshot?> CurrentAvatar { get; set; } = () => AvatarParameters.Current;

    internal Func<SignalCapabilitySnapshot> Capabilities { get; set; } = () => SignalCapabilityTracker.Shared.Snapshot;

    [JsonIgnore]
    public IReadOnlyList<SignalRoute> ActiveRoutes
    {
        get
        {
            if (!IsActive)
            {
                return [];
            }

            List<SignalRoute> active = [];
            foreach (SignalRoute route in Routes)
            {
                if (StrengthOf(route.Feature) > 0f)
                {
                    active.Add(route);
                }
            }

            return active;
        }
    }

    [JsonIgnore]
    public FillInState FillState
    {
        get
        {
            if (!IsActive || !AnyEnabled())
            {
                return FillInState.Off;
            }

            AvatarParameterSnapshot? avatar = CurrentAvatar();
            if (avatar == null)
            {
                return FillInState.WaitingForAvatar;
            }

            if (avatar.UsesNativeFaceTracking)
            {
                return FillInState.NativeFaceTracking;
            }

            AvatarPlan plan = PlanFor(avatar);
            SignalCapabilitySnapshot capabilities = Capabilities();
            for (int i = 0; i < Routes.Count; i++)
            {
                if (StrengthOf(Routes[i].Feature) > 0f && Routes[i].Targets(capabilities, plan.Targets[i]) != default)
                {
                    return FillInState.Filling;
                }
            }

            return FillInState.NotNeeded;
        }
    }

    [JsonIgnore]
    public override string StatusSummary => FillState switch
    {
        FillInState.WaitingForAvatar => "Waiting for avatar",
        FillInState.NativeFaceTracking => "Skipped: VRChat native face tracking active",
        FillInState.NotNeeded => "No matching gaps",
        FillInState.Filling => "Active",
        FillInState.Off => "Off",
        _ => "Off",
    };

    protected override int FeatureOf(string propertyName) => propertyName switch
    {
        nameof(CheekToEyeSquint) => SignalRoute.CheekFeature,
        nameof(DimpleToSmile) => SignalRoute.DimpleFeature,
        nameof(NoseMouthFill) => SignalRoute.NoseMouthFeature,
        nameof(BrowFill) => SignalRoute.BrowFeature,
        nameof(EyeLidFill) => SignalRoute.EyeLidFeature,
        _ => -1,
    };

    public override void MutateData(ref UnifiedTrackingData data)
    {
        AvatarParameterSnapshot? avatar = CurrentAvatar();
        if (avatar == null || avatar.UsesNativeFaceTracking)
        {
            return;
        }

        AvatarPlan plan = PlanFor(avatar);
        SignalCapabilitySnapshot capabilities = Capabilities();
        IReadOnlyList<SignalRoute> routes = Routes;
        for (int i = 0; i < routes.Count; i++)
        {
            SignalRoute route = routes[i];
            float strength = StrengthOf(route.Feature);
            if (strength <= 0f)
            {
                continue;
            }

            (bool left, bool right) = route.Targets(capabilities, plan.Targets[i]);
            if (!left && !right)
            {
                continue;
            }

            switch (route.Kind)
            {
                case SignalRouteKind.Copy:
                    if (left)
                    {
                        Copy(data, route, route.SourceLeft!.Value, route.TargetLeft, strength);
                    }

                    if (right)
                    {
                        Copy(data, route, route.SourceRight!.Value, route.TargetRight, strength);
                    }
                    break;
                case SignalRouteKind.EyeSquintFromLid:
                    FromLid(data, route.TargetLeft, data.Eye.Left.Openness, capabilities.EyeRestLeft, left, wide: false, strength, route.Feature);
                    FromLid(data, route.TargetRight, data.Eye.Right.Openness, capabilities.EyeRestRight, right, wide: false, strength, route.Feature);
                    break;
                case SignalRouteKind.EyeWideFromLid:
                    FromLid(data, route.TargetLeft, data.Eye.Left.Openness, capabilities.EyeRestLeft, left, wide: true, strength, route.Feature);
                    FromLid(data, route.TargetRight, data.Eye.Right.Openness, capabilities.EyeRestRight, right, wide: true, strength, route.Feature);
                    break;
                default:
                    break;
            }
        }
    }

    internal static float SquintShape(float openness, float rest)
    {
        float closing = Ramp(rest - openness, SquintStart, SquintFull);
        float notClosed = Ramp(openness, ClosedBelow, ClosedFullyBelow);
        return Math.Min(closing, notClosed);
    }

    internal static float WideShape(float openness, float rest)
    {
        float start = rest + WideMargin;
        return start >= 1f ? 0f : Math.Clamp((openness - start) / (1f - start), 0f, 1f);
    }

    private static float Ramp(float value, float from, float to) => Math.Clamp((value - from) / (to - from), 0f, 1f);

    private static SignalRoute[] BuildRoutes()
    {
        string[] cheek = SignalShapes.NamesOf(UnifiedExpressions.CheekSquintLeft, UnifiedExpressions.CheekSquintRight);
        string[] eyeSquint = SignalShapes.NamesOf(UnifiedExpressions.EyeSquintLeft, UnifiedExpressions.EyeSquintRight);
        string[] eyeWide = SignalShapes.NamesOf(UnifiedExpressions.EyeWideLeft, UnifiedExpressions.EyeWideRight);
        string[] dimple = SignalShapes.NamesOf(UnifiedExpressions.MouthDimpleLeft, UnifiedExpressions.MouthDimpleRight);
        string[] cornerPull = SignalShapes.NamesOf(UnifiedExpressions.MouthCornerPullLeft, UnifiedExpressions.MouthCornerPullRight);
        string[] nose = SignalShapes.NamesOf(UnifiedExpressions.NoseSneerLeft, UnifiedExpressions.NoseSneerRight);
        string[] upperLip = [.. SignalShapes.FillNamesOf(UnifiedExpressions.MouthUpperUpLeft).Union(SignalShapes.FillNamesOf(UnifiedExpressions.MouthUpperUpRight), StringComparer.Ordinal)];
        string[] lowerer = SignalShapes.NamesOf(UnifiedExpressions.BrowLowererLeft, UnifiedExpressions.BrowLowererRight);
        string[] pinch = SignalShapes.NamesOf(UnifiedExpressions.BrowPinchLeft, UnifiedExpressions.BrowPinchRight);

        return
        [
            Pair("CheekToEyeSquint", UnifiedExpressions.CheekSquintLeft, UnifiedExpressions.CheekSquintRight, UnifiedExpressions.EyeSquintLeft, UnifiedExpressions.EyeSquintRight, cheek, eyeSquint, SignalRoute.CheekFeature),
            Pair("EyeToCheekSquint", UnifiedExpressions.EyeSquintLeft, UnifiedExpressions.EyeSquintRight, UnifiedExpressions.CheekSquintLeft, UnifiedExpressions.CheekSquintRight, eyeSquint, cheek, SignalRoute.CheekFeature),
            Pair("DimpleToCornerPull", UnifiedExpressions.MouthDimpleLeft, UnifiedExpressions.MouthDimpleRight, UnifiedExpressions.MouthCornerPullLeft, UnifiedExpressions.MouthCornerPullRight, dimple, cornerPull, SignalRoute.DimpleFeature),
            Pair("NoseSneerToUpperLip", UnifiedExpressions.NoseSneerLeft, UnifiedExpressions.NoseSneerRight, UnifiedExpressions.MouthUpperUpLeft, UnifiedExpressions.MouthUpperUpRight, nose, upperLip, SignalRoute.NoseMouthFeature),
            Pair("UpperLipToNoseSneer", UnifiedExpressions.MouthUpperUpLeft, UnifiedExpressions.MouthUpperUpRight, UnifiedExpressions.NoseSneerLeft, UnifiedExpressions.NoseSneerRight, upperLip, nose, SignalRoute.NoseMouthFeature),
            Pair("BrowLowererToPinch", UnifiedExpressions.BrowLowererLeft, UnifiedExpressions.BrowLowererRight, UnifiedExpressions.BrowPinchLeft, UnifiedExpressions.BrowPinchRight, lowerer, pinch, SignalRoute.BrowFeature),
            Pair("BrowPinchToLowerer", UnifiedExpressions.BrowPinchLeft, UnifiedExpressions.BrowPinchRight, UnifiedExpressions.BrowLowererLeft, UnifiedExpressions.BrowLowererRight, pinch, lowerer, SignalRoute.BrowFeature),
            new SignalRoute("EyeSquintFromLid", SignalRouteKind.EyeSquintFromLid, SourceLeft: null, SourceRight: null, UnifiedExpressions.EyeSquintLeft, UnifiedExpressions.EyeSquintRight, [], eyeSquint, SignalRoute.EyeLidFeature, Strict: true),
            new SignalRoute("EyeWideFromLid", SignalRouteKind.EyeWideFromLid, SourceLeft: null, SourceRight: null, UnifiedExpressions.EyeWideLeft, UnifiedExpressions.EyeWideRight, [], eyeWide, SignalRoute.EyeLidFeature, Strict: true),
        ];
    }

    private static SignalRoute Pair(string id, UnifiedExpressions sourceLeft, UnifiedExpressions sourceRight, UnifiedExpressions targetLeft, UnifiedExpressions targetRight, string[] sourceNames, string[] targetNames, int feature) =>
        new(id, SignalRouteKind.Copy, sourceLeft, sourceRight, targetLeft, targetRight, sourceNames, targetNames, feature, Strict: true);

    private bool AnyEnabled()
    {
        foreach (SignalRoute route in Routes)
        {
            if (StrengthOf(route.Feature) > 0f)
            {
                return true;
            }
        }

        return false;
    }

    private float StrengthOf(int feature)
    {
        float strength = feature switch
        {
            SignalRoute.CheekFeature when CheekToEyeSquint => CheekStrength,
            SignalRoute.DimpleFeature when DimpleToSmile => DimpleStrength,
            SignalRoute.NoseMouthFeature when NoseMouthFill => NoseMouthStrength,
            SignalRoute.BrowFeature when BrowFill => BrowStrength,
            SignalRoute.EyeLidFeature when EyeLidFill => EyeLidStrength,
            _ => 0f,
        };
        return float.IsFinite(strength) ? Math.Clamp(strength, 0f, 1f) : 0f;
    }

    private AvatarPlan PlanFor(AvatarParameterSnapshot avatar)
    {
        AvatarPlan? plan = Volatile.Read(ref _plan);
        if (plan != null && ReferenceEquals(plan.Avatar, avatar))
        {
            return plan;
        }

        plan = new AvatarPlan(avatar);
        Volatile.Write(ref _plan, plan);
        return plan;
    }

    private void Copy(UnifiedTrackingData data, SignalRoute route, UnifiedExpressions source, UnifiedExpressions target, float strength)
    {
        if (route.Feature == SignalRoute.DimpleFeature && HasMouthMovement(data, source == UnifiedExpressions.MouthDimpleLeft))
        {
            return;
        }

        Raise(data, target, data.Shapes[(int)source].Weight * strength, route.Feature);
    }

    private static bool HasMouthMovement(UnifiedTrackingData data, bool left) =>
        data.Shapes[(int)(left ? UnifiedExpressions.MouthCornerSlantLeft : UnifiedExpressions.MouthCornerSlantRight)].Weight > 0f
        || data.Shapes[(int)(left ? UnifiedExpressions.MouthFrownLeft : UnifiedExpressions.MouthFrownRight)].Weight > 0f
        || data.Shapes[(int)(left ? UnifiedExpressions.MouthStretchLeft : UnifiedExpressions.MouthStretchRight)].Weight > 0f;

    private void FromLid(UnifiedTrackingData data, UnifiedExpressions target, float openness, float rest, bool live, bool wide, float strength, int feature)
    {
        if (!live)
        {
            return;
        }

        float shape = wide ? WideShape(openness, rest) : SquintShape(openness, rest);
        Raise(data, target, shape * strength, feature);
    }

    private void Raise(UnifiedTrackingData data, UnifiedExpressions target, float value, int feature)
    {
        float routed = Math.Clamp(value, 0f, 1f);
        if (routed > 0f && data.Shapes[(int)target].Weight == 0f)
        {
            data.Shapes[(int)target].Weight = routed;
            MarkTriggered(feature);
        }
    }

    private sealed class AvatarPlan
    {
        public AvatarPlan(AvatarParameterSnapshot avatar)
        {
            Avatar = avatar;
            var support = AvatarSupport.From(avatar);
            Targets = new (bool Left, bool Right)[Routes.Count];
            for (int i = 0; i < Routes.Count; i++)
            {
                Targets[i] = support.AvailableFor(Routes[i]);
            }
        }

        public AvatarParameterSnapshot Avatar { get; }

        public (bool Left, bool Right)[] Targets { get; }
    }
}
