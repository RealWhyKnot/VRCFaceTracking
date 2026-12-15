using VRCFaceTracking.Core.Params.Data.Mutation;
using VRCFaceTracking.Core.Params.Expressions;

namespace VRCFaceTracking.Core.Params.Data;

public sealed record AvatarSupport(bool UsesNativeFaceTracking, IReadOnlySet<UnifiedExpressions> DrivenShapes)
{
    private IReadOnlySet<UnifiedExpressions> FillTargets { get; init; } = DrivenShapes;

    public bool Drives(UnifiedExpressions shape) => DrivenShapes.Contains(shape);

    public bool Drives(UnifiedExpressions left, UnifiedExpressions right) => Drives(left) || Drives(right);

    internal (bool Left, bool Right) AvailableFor(SignalRoute route) =>
        (FillTargets.Contains(route.TargetLeft) && (route.SourceLeft is not { } left || !Drives(left)),
         FillTargets.Contains(route.TargetRight) && (route.SourceRight is not { } right || !Drives(right)));

    internal static AvatarSupport From(AvatarParameterSnapshot avatar)
    {
        HashSet<UnifiedExpressions> driven = [];
        HashSet<UnifiedExpressions> targets = [];
        int count = (int)UnifiedExpressions.Max;
        for (int i = 0; i < count; i++)
        {
            var shape = (UnifiedExpressions)i;
            string[] names = SignalShapes.NamesOf(shape);
            if (avatar.DrivesAny(names))
            {
                driven.Add(shape);
                string[] fillNames = SignalShapes.FillNamesOf(shape);
                if (ReferenceEquals(names, fillNames) || avatar.DrivesAny(fillNames))
                {
                    targets.Add(shape);
                }
            }
        }

        return new AvatarSupport(avatar.UsesNativeFaceTracking, driven) { FillTargets = targets };
    }
}
