using VRCFaceTracking.Core.Params.Data.Mutation;
using VRCFaceTracking.Helpers;
using VRCFaceTracking.Strings;

namespace VRCFaceTracking.Tests;

public sealed class CalibrationHealthDisplayTests
{
    private static CalibrationStatus Ready(int learned, int adjusted = 0, int pinned = 0, float left = 0f, float right = 0f) =>
        new(CalibrationState.Ready, Progress: 1f, learned, TotalShapeCount: 100, ActiveShapeCount: learned, adjusted, pinned, left, right);

    [Fact]
    public void OffOrUntouchedMeansNoLine()
    {
        Assert.Null(CalibrationHealthText.Describe(new CalibrationStatus(CalibrationState.Off, 1f, 40, 100, 40, 5, 0, 0.9f, 0.9f), showEyes: true));
        Assert.Null(CalibrationHealthText.Describe(new CalibrationStatus(CalibrationState.Learning, 0f, 0, 100), showEyes: true));
        Assert.Null(CalibrationHealthText.Describe(default, showEyes: false));
    }

    [Fact]
    public void LearningCountsLearnedOutOfStartedShapes() =>
        Assert.Equal(
            "Learned 42 of 65 shapes",
            CalibrationHealthText.Describe(new CalibrationStatus(CalibrationState.Learning, 0.6f, 42, 100, 65, 10, 40), showEyes: false));

    [Fact]
    public void LearningNeverShowsThePinnedHint() =>
        Assert.DoesNotContain(
            Resources.CalibrationHealth_Pinned,
            CalibrationHealthText.Describe(new CalibrationStatus(CalibrationState.Learning, 0.9f, 30, 100, 31, 0, 30), showEyes: false),
            StringComparison.Ordinal);

    [Fact]
    public void ReadyNamesLearnedAndFittedShapes()
    {
        Assert.Equal("65 shapes learned, 12 fitted to your face", CalibrationHealthText.Describe(Ready(65, adjusted: 12, pinned: 20), showEyes: false));
        Assert.Equal("1 shape learned, 1 fitted to your face", CalibrationHealthText.Describe(Ready(1, adjusted: 1), showEyes: false));
        Assert.Equal("1 shape learned, 0 fitted to your face", CalibrationHealthText.Describe(Ready(1, pinned: 1), showEyes: false));
    }

    [Fact]
    public void MostlyPinnedRangesAddAHint() =>
        Assert.Equal(
            "40 shapes learned, 2 fitted to your face · Most ranges are still near full. Keep playing, or start over.",
            CalibrationHealthText.Describe(Ready(40, adjusted: 2, pinned: 35), showEyes: false));

    [Theory]
    [InlineData(9, 9, 0, false)]
    [InlineData(10, 13, 3, true)]
    [InlineData(10, 14, 3, false)]
    [InlineData(30, 30, 4, false)]
    [InlineData(30, 30, 0, true)]
    public void PinnedHintNeedsMostShapesPinnedAndFewFitted(int pinned, int learned, int adjusted, bool expected)
    {
        string text = CalibrationHealthText.Describe(Ready(learned, adjusted, pinned), showEyes: false)!;

        Assert.Equal(expected, text.Contains(Resources.CalibrationHealth_Pinned, StringComparison.Ordinal));
    }

    [Fact]
    public void EyePeaksShowOnlyWhileBalancingEyes()
    {
        CalibrationStatus status = Ready(65, adjusted: 12, left: 0.89f, right: 0.64f);

        Assert.Equal("65 shapes learned, 12 fitted to your face · Eyes open 89% left, 64% right", CalibrationHealthText.Describe(status, showEyes: true));
        Assert.Equal("65 shapes learned, 12 fitted to your face", CalibrationHealthText.Describe(status, showEyes: false));
    }

    [Fact]
    public void OneLearnedEyeShowsOnlyThatSide()
    {
        Assert.Equal("65 shapes learned, 12 fitted to your face · Left eye opens 89%", CalibrationHealthText.Describe(Ready(65, 12, left: 0.89f), showEyes: true));
        Assert.Equal("65 shapes learned, 12 fitted to your face · Right eye opens 100%", CalibrationHealthText.Describe(Ready(65, 12, right: 1.4f), showEyes: true));
        Assert.Equal("65 shapes learned, 12 fitted to your face", CalibrationHealthText.Describe(Ready(65, 12, left: float.NaN), showEyes: true));
    }
}
