using Microsoft.Extensions.Logging;
using VRCFaceTracking.Core.Contracts.Services;
using VRCFaceTracking.Core.Params.Expressions;

namespace VRCFaceTracking.Core.Params.Data.Mutation;

[MutationCard(TrackingCard.Mouth, Order = 1)]
public sealed partial class Correctors : TrackingMutation
{
    public override string Name => "Unified Correctors";
    public override string Description => "Processes data to conform to Unified Expressions.";
    public override MutationPriority Priority => MutationPriority.Postprocessor;
    public override int Order => 30;
    public override int PageOrder => 6;
    public override bool IsActive { get; set; } = true;

    [MutationProperty("MouthClosed/JawOpen Clamp", true, Group = "Mouth", Order = 20)]
    public bool MouthClosedFix { get; set; } = true;
    [MutationProperty("Jaw Reduces When Mouth Closed", true, Group = "Mouth", Indented = true, Order = 21)]
    public bool MouthCloseCompensation { get; set; }
    [MutationProperty("LipSuck Limiter", true, Group = "Mouth", Card = TrackingCard.AutoFixes, Order = 15)]
    public bool LipSuckFix { get; set; } = true;

    [MutationProperty("EyeLook Symmetrize", true, Group = "Eyes", Card = TrackingCard.AutoFixes, Order = 25)]
    public bool EyeLookSymmetrize { get; set; }

    public bool MouthFixesOn { get; set; } = true;

    public bool AutoFixesOn { get; set; } = true;

    public override bool IsCardOn(TrackingCard card) =>
        IsActive && (card == TrackingCard.Mouth ? MouthFixesOn : card != TrackingCard.AutoFixes || AutoFixesOn);

    public override void SetCardOn(TrackingCard card, bool enabled)
    {
        if (enabled && !IsActive)
        {
            MouthFixesOn = false;
            AutoFixesOn = false;
            IsActive = true;
        }

        if (card == TrackingCard.Mouth)
        {
            MouthFixesOn = enabled;
        }
        else if (card == TrackingCard.AutoFixes)
        {
            AutoFixesOn = enabled;
        }

        IsActive = MouthFixesOn || AutoFixesOn;
        _ = SaveAsync(CancellationToken.None);
    }

    internal const string AssistsSettingName = "Mouth & Brow Assists";

    internal sealed class SavedCompensation
    {
        public bool? MouthCloseCompensation { get; set; }
    }

    internal async Task MoveCompensationFromAssistsAsync(ILocalSettingsService settings, CancellationToken cancellationToken)
    {
        SavedCompensation? saved = await settings.ReadSettingAsync<SavedCompensation>(Name, defaultValue: null, forceLocal: true, cancellationToken).ConfigureAwait(false);
        if (saved?.MouthCloseCompensation != null)
        {
            return;
        }

        SavedCompensation? old = await settings.ReadSettingAsync<SavedCompensation>(AssistsSettingName, defaultValue: null, forceLocal: true, cancellationToken).ConfigureAwait(false);
        if (old?.MouthCloseCompensation is not { } enabled)
        {
            return;
        }

        MouthCloseCompensation = enabled;
        await SaveAsync(cancellationToken).ConfigureAwait(false);
        LogCompensationMoved(Logger, enabled, AssistsSettingName, Name);
    }

    private const int ClampFeature = 0;
    private const int JawFeature = 1;
    private const int LipFeature = 2;
    private const int LevelFeature = 3;

    protected override int FeatureOf(string propertyName) => propertyName switch
    {
        nameof(MouthClosedFix) => ClampFeature,
        nameof(MouthCloseCompensation) => JawFeature,
        nameof(LipSuckFix) => LipFeature,
        nameof(EyeLookSymmetrize) => LevelFeature,
        _ => -1,
    };

    public override void MutateData(ref UnifiedTrackingData data)
    {
        ref float jaw = ref data.Shapes[(int)UnifiedExpressions.JawOpen].Weight;
        ref float closed = ref data.Shapes[(int)UnifiedExpressions.MouthClosed].Weight;
        if (MouthFixesOn && MouthClosedFix && closed > jaw)
        {
            closed = jaw;
            MarkTriggered(ClampFeature);
        }

        if (MouthFixesOn && MouthCloseCompensation)
        {
            float reduced = Math.Max(0f, jaw - (0.6f * closed));
            if (reduced != jaw || closed > reduced)
            {
                jaw = reduced;
                closed = Math.Min(closed, reduced);
                MarkTriggered(JawFeature);
            }
        }

        if (AutoFixesOn && LipSuckFix)
        {
            bool changed = LimitLip(data, UnifiedExpressions.LipSuckLowerLeft, UnifiedExpressions.MouthLowerDownLeft);
            changed |= LimitLip(data, UnifiedExpressions.LipSuckLowerRight, UnifiedExpressions.MouthLowerDownRight);
            changed |= LimitLip(data, UnifiedExpressions.LipSuckUpperLeft, UnifiedExpressions.MouthUpperUpLeft);
            changed |= LimitLip(data, UnifiedExpressions.LipSuckUpperRight, UnifiedExpressions.MouthUpperUpRight);
            if (changed)
            {
                MarkTriggered(LipFeature);
            }
        }

        if (AutoFixesOn && EyeLookSymmetrize && data.Eye.Right.Gaze.y != data.Eye.Left.Gaze.y)
        {
            float combinedY = (data.Eye.Right.Gaze.y + data.Eye.Left.Gaze.y) / 2;
            data.Eye.Right.Gaze.y = combinedY;
            data.Eye.Left.Gaze.y = combinedY;
            MarkTriggered(LevelFeature);
        }
    }

    private static bool LimitLip(UnifiedTrackingData data, UnifiedExpressions roll, UnifiedExpressions lift)
    {
        ref float weight = ref data.Shapes[(int)roll].Weight;
        float original = weight;
        weight *= 1f - data.Shapes[(int)lift].Weight;
        return weight != original;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Moved Mouth Close Compensation {Enabled} from {From} to {To}")]
    private static partial void LogCompensationMoved(ILogger logger, bool enabled, string from, string to);
}
