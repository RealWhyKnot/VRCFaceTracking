using System.Runtime.InteropServices;

namespace VRCFaceTracking.Core.Params.Data.Mutation;

[StructLayout(LayoutKind.Auto)]
public readonly record struct CalibrationStatus(
    CalibrationState State,
    float Progress = 0f,
    int LearnedShapeCount = 0,
    int ActiveShapeCount = 0,
    int AdjustedShapeCount = 0,
    float EyeLeftMax = 0f,
    float EyeRightMax = 0f);
