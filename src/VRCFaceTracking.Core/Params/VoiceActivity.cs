namespace VRCFaceTracking.Core.Params;

internal static class VoiceActivity
{
    private static VoiceReading? Current;

    internal static VoiceReading? Latest => Volatile.Read(ref Current);

    internal static bool SetLevel(float level)
    {
        if (!float.IsFinite(level) || level < 0f)
        {
            ClearLevel();
            return false;
        }

        VoiceReading? previous = Latest;
        Volatile.Write(ref Current, new VoiceReading(HasLevel: true, level, previous?.Muted ?? false));
        return previous is not { HasLevel: true };
    }

    internal static void SetMuted(bool muted)
    {
        VoiceReading? previous = Latest;
        Volatile.Write(ref Current, new VoiceReading(previous?.HasLevel ?? false, previous?.Level ?? 0f, muted));
    }

    internal static void ClearLevel()
    {
        if (Latest is { HasLevel: true } previous)
        {
            Interlocked.CompareExchange(ref Current, previous with { HasLevel = false, Level = 0f }, previous);
        }
    }

    internal static void Clear() => Volatile.Write(ref Current, null);
}
