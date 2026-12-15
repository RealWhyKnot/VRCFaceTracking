using System.Globalization;
using VRCFaceTracking.Core.Params.Data;
using VRCFaceTracking.Strings;
using VRCFaceTracking.ViewModels;

namespace VRCFaceTracking.Helpers;

internal static class TrackingText
{
    public static string Get(string key, string fallback) =>
        Resources.ResourceManager.GetString(key, Resources.Culture) is { Length: > 0 } text ? text : fallback;

    public static string? Find(string key) =>
        Resources.ResourceManager.GetString(key, Resources.Culture) is { Length: > 0 } text ? text : null;

    public static string Format(string template, params object[] args) =>
        string.Format(CultureInfo.CurrentCulture, template, args);

    public static string Ago(DateTimeOffset when, DateTimeOffset now)
    {
        TimeSpan age = now - when;
        return age < TimeSpan.FromSeconds(10) ? Resources.TrackingTime_JustNow
            : age < TimeSpan.FromMinutes(1) ? Format(Resources.TrackingTime_Seconds, (int)age.TotalSeconds)
            : age < TimeSpan.FromHours(1) ? Format(Resources.TrackingTime_Minutes, (int)age.TotalMinutes)
            : age < TimeSpan.FromDays(1) ? Format(Resources.TrackingTime_Hours, (int)age.TotalHours)
            : when.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
    }

    public static (string Text, ChipKind Kind) Describe(TrackingActivity activity)
    {
        if (activity.VrChatNativeFaceTrackingActive)
        {
            return (Resources.HomeActivity_PausedForVrChat, ChipKind.Neutral);
        }

        return activity.State switch
        {
            TrackingActivityState.Active => (Resources.HomeActivity_Tracking, ChipKind.Success),
            TrackingActivityState.Idle => (Resources.HomeActivity_NoNewData, ChipKind.Neutral),
            TrackingActivityState.NoData => (Resources.HomeActivity_NoData, ChipKind.Neutral),
            _ => (Resources.HomeActivity_NoData, ChipKind.Neutral),
        };
    }
}
