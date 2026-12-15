using System.Runtime.InteropServices;

namespace VRCFaceTracking.Core.Params.Data.Mutation;

[StructLayout(LayoutKind.Auto)]
internal readonly record struct CalibrationStep(float Progress, float Rise, float Decay, float Rest)
{
    internal const float LearnSeconds = 60f;

    private const float RiseSeconds = 0.25f;
    private const float DecaySeconds = 8f * 60f * 60f;
    private const float RestSeconds = 10f;

    internal static CalibrationStep For(float elapsed) => new(
        elapsed / LearnSeconds,
        Share(elapsed, RiseSeconds),
        Share(elapsed, DecaySeconds),
        Share(elapsed, RestSeconds));

    private static float Share(float elapsed, float seconds) => (float)-double.ExpM1(-elapsed / (double)seconds);
}
