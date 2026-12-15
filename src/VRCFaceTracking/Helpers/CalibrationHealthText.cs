using VRCFaceTracking.Core.Params.Data.Mutation;
using VRCFaceTracking.Strings;

namespace VRCFaceTracking.Helpers;

internal static class CalibrationHealthText
{
    public static string? Describe(CalibrationStatus status)
    {
        if (status.State == CalibrationState.Off || status.ActiveShapeCount <= 0)
        {
            return null;
        }

        string text = Shapes(status);
        return Eyes(status) is { } eyes ? Join(text, eyes) : text;
    }

    private static string Shapes(CalibrationStatus status) => status switch
    {
        { State: CalibrationState.Learning } => TrackingText.Format(Resources.CalibrationHealth_Learning, status.LearnedShapeCount, status.ActiveShapeCount),
        { LearnedShapeCount: 1 } => TrackingText.Format(Resources.CalibrationHealth_Ready_One, status.AdjustedShapeCount),
        _ => TrackingText.Format(Resources.CalibrationHealth_Ready, status.LearnedShapeCount, status.AdjustedShapeCount),
    };

    private static string? Eyes(CalibrationStatus status) => (status.EyeLeftMax > 0f, status.EyeRightMax > 0f) switch
    {
        (true, true) => TrackingText.Format(Resources.CalibrationHealth_Eyes, Percent(status.EyeLeftMax), Percent(status.EyeRightMax)),
        (true, _) => TrackingText.Format(Resources.CalibrationHealth_EyeLeft, Percent(status.EyeLeftMax)),
        (_, true) => TrackingText.Format(Resources.CalibrationHealth_EyeRight, Percent(status.EyeRightMax)),
        _ => null,
    };

    private static int Percent(float value) => (int)MathF.Round(Math.Clamp(value, 0f, 1f) * 100f);

    private static string Join(string first, string second) => TrackingText.Format(Resources.CalibrationHealth_Join, first, second);
}
