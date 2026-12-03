using System.Runtime.InteropServices;

namespace VRCFaceTracking.Core.Params.Data.Mutation;

[StructLayout(LayoutKind.Auto)]
public readonly record struct CalibrationStatus(
    CalibrationState State,
    float Progress,
    int LearnedShapeCount,
    int TotalShapeCount,
    int ActiveShapeCount = 0,
    int AdjustedShapeCount = 0,
    int PinnedHighCount = 0,
    float EyeLeftMax = 0f,
    float EyeRightMax = 0f)
{
    public string Text => State switch
    {
        CalibrationState.Off => "Off",
        CalibrationState.Learning => "Learning",
        CalibrationState.Ready => "Ready",
        _ => "Learning",
    };
}
