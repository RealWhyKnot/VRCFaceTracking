using VRCFaceTracking.Core.Params.Data;
using VRCFaceTracking.Core.Params.Data.Mutation;
using VRCFaceTracking.Core.Params.Expressions;

namespace VRCFaceTracking.Core.Tests;

public sealed class EuroFilterTimingTests
{
    private static float SimulateStepAtRate(double hz, double durationSeconds, float? betaOverride = null)
    {
        double now = 0;
        var filter = new Filter { Smoothing = 0.5f, NowSeconds = () => now };
        if (betaOverride is { } beta)
        {
            filter.Beta = beta;
        }

        var data = new UnifiedTrackingData();
        data.Shapes[(int)UnifiedExpressions.JawOpen].Weight = 0f;
        filter.MutateData(ref data);

        double step = 1.0 / hz;
        int steps = (int)Math.Round(durationSeconds * hz);
        for (int i = 0; i < steps; i++)
        {
            now += step;
            data.Shapes[(int)UnifiedExpressions.JawOpen].Weight = 1f;
            filter.MutateData(ref data);
        }

        return data.Shapes[(int)UnifiedExpressions.JawOpen].Weight;
    }

    private static float SimulateCosineBlinkLowestOutput(double hz)
    {
        double now = 0;
        var filter = new Filter { Smoothing = Filter.DefaultSmoothing, NowSeconds = () => now };
        var data = new UnifiedTrackingData();
        data.Eye.Left.Openness = 1f;
        filter.MutateData(ref data);

        double step = 1.0 / hz;
        int steps = (int)Math.Ceiling(0.30 * hz);
        float lowest = 1f;
        for (int i = 0; i < steps; i++)
        {
            now += step;
            float input = now is >= 0.05 and <= 0.20
                ? 0.5f * (1f + MathF.Cos(2f * MathF.PI * (float)((now - 0.05) / 0.15)))
                : 1f;
            data.Eye.Left.Openness = input;
            filter.MutateData(ref data);
            if (data.Eye.Left.Openness < lowest)
            {
                lowest = data.Eye.Left.Openness;
            }
        }

        return lowest;
    }

    [Fact]
    public void StepResponseIsConsistentAcrossFrameRates()
    {
        float at10Hz = SimulateStepAtRate(hz: 10, durationSeconds: 0.1, betaOverride: 0f);
        float at72Hz = SimulateStepAtRate(hz: 72, durationSeconds: 0.1, betaOverride: 0f);
        float at120Hz = SimulateStepAtRate(hz: 120, durationSeconds: 0.1, betaOverride: 0f);

        Assert.InRange(at10Hz, 0.30f, 0.90f);
        Assert.InRange(at72Hz, 0.30f, 0.90f);
        Assert.InRange(at120Hz, 0.30f, 0.90f);
        Assert.InRange(MathF.Abs(at72Hz - at120Hz), 0f, 0.05f);
        Assert.InRange(MathF.Abs(at10Hz - at120Hz), 0f, 0.25f);
    }

    [Theory]
    [InlineData(40)]
    [InlineData(72)]
    [InlineData(90)]
    [InlineData(120)]
    public void DefaultSmoothingPreservesFastBlinksAcrossFrameRates(double hz)
    {
        float lowest = SimulateCosineBlinkLowestOutput(hz);

        Assert.InRange(lowest, 0f, 0.08f);
    }

    [Fact]
    public void DefaultSmoothingReducesHighRateRestingJitter()
    {
        double now = 0;
        var filter = new Filter { Smoothing = Filter.DefaultSmoothing, NowSeconds = () => now };
        var data = new UnifiedTrackingData();
        double step = 1.0 / 72.0;
        int totalFrames = 144;
        float steadyStatePeakDeviation = 0f;

        for (int i = 0; i < totalFrames; i++)
        {
            if (i > 0)
            {
                now += step;
            }

            data.Shapes[(int)UnifiedExpressions.JawOpen].Weight = i % 2 == 0 ? 0.52f : 0.48f;
            filter.MutateData(ref data);
            if (now >= 1.5)
            {
                float deviation = MathF.Abs(data.Shapes[(int)UnifiedExpressions.JawOpen].Weight - 0.5f);
                if (deviation > steadyStatePeakDeviation)
                {
                    steadyStatePeakDeviation = deviation;
                }
            }
        }

        Assert.InRange(steadyStatePeakDeviation, 0f, 0.005f);
    }

    [Fact]
    public void PauseAndResumeSnapsCleanlyToLiveInput()
    {
        double now = 0;
        var filter = new Filter { Smoothing = 0.8f, NowSeconds = () => now };
        var data = new UnifiedTrackingData();

        for (int i = 0; i < 10; i++)
        {
            now += 1.0 / 60.0;
            data.Shapes[(int)UnifiedExpressions.JawOpen].Weight = 0.1f;
            filter.MutateData(ref data);
        }

        now += 1.0;
        data.Shapes[(int)UnifiedExpressions.JawOpen].Weight = 0.85f;
        filter.MutateData(ref data);

        Assert.Equal(0.85f, data.Shapes[(int)UnifiedExpressions.JawOpen].Weight, 4);

        now += 1.0 / 60.0;
        data.Shapes[(int)UnifiedExpressions.JawOpen].Weight = 0.85f;
        filter.MutateData(ref data);

        Assert.Equal(0.85f, data.Shapes[(int)UnifiedExpressions.JawOpen].Weight, 4);
    }

    [Fact]
    public void NonFiniteInputsReturnZeroWithoutCorruptingSubsequentFrames()
    {
        double now = 0;
        var filter = new Filter { Smoothing = 0.5f, NowSeconds = () => now };
        var data = new UnifiedTrackingData();

        data.Shapes[(int)UnifiedExpressions.JawOpen].Weight = 0.5f;
        filter.MutateData(ref data);
        Assert.Equal(0.5f, data.Shapes[(int)UnifiedExpressions.JawOpen].Weight, 4);

        now += 1.0 / 60.0;
        data.Shapes[(int)UnifiedExpressions.JawOpen].Weight = float.NaN;
        filter.MutateData(ref data);
        Assert.Equal(0f, data.Shapes[(int)UnifiedExpressions.JawOpen].Weight);

        now += 1.0 / 60.0;
        data.Shapes[(int)UnifiedExpressions.JawOpen].Weight = float.PositiveInfinity;
        filter.MutateData(ref data);
        Assert.Equal(0f, data.Shapes[(int)UnifiedExpressions.JawOpen].Weight);

        now += 1.0 / 60.0;
        data.Shapes[(int)UnifiedExpressions.JawOpen].Weight = 0.5f;
        filter.MutateData(ref data);
        Assert.Equal(0.5f, data.Shapes[(int)UnifiedExpressions.JawOpen].Weight, 4);
    }

    [Fact]
    public void FirstSampleInitializesToInputWithoutPullingTowardZero()
    {
        double now = 0;
        var filter = new Filter { Smoothing = 1f, NowSeconds = () => now };
        var data = new UnifiedTrackingData();
        data.Eye.Left.Openness = 0.8f;

        filter.MutateData(ref data);

        Assert.Equal(0.8f, data.Eye.Left.Openness, 4);
    }
}
