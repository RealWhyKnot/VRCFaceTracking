using Microsoft.Extensions.Logging;

namespace VRCFaceTracking.Services;

internal static partial class AppDataReset
{
    private static string Marker(string directory) => Path.Combine(directory, "reset");

    private static bool IsDataFolder(DirectoryInfo folder) =>
        folder.Exists && folder.Parent != null && !folder.Attributes.HasFlag(FileAttributes.ReparsePoint);

    public static bool IsPending(string directory)
    {
        if (!IsDataFolder(new DirectoryInfo(directory)))
        {
            return false;
        }

        var marker = new FileInfo(Marker(directory));
        return marker.Exists && !marker.Attributes.HasFlag(FileAttributes.ReparsePoint) && marker.Length == 0;
    }

    public static void SetPending(string directory, bool pending)
    {
        if (pending == IsPending(directory))
        {
            return;
        }

        if (!pending)
        {
            File.Delete(Marker(directory));
            return;
        }

        if (!IsDataFolder(Directory.CreateDirectory(directory)))
        {
            throw new IOException("App data cannot be reset through a link or a drive root.");
        }

        using FileStream marker = File.Open(Marker(directory), FileMode.CreateNew, FileAccess.Write, FileShare.None);
    }

    public static void Apply(string directory, ILogger bootLogger)
    {
        if (!IsPending(directory))
        {
            return;
        }

        try
        {
            File.Delete(Marker(directory));

            var options = new EnumerationOptions
            {
                AttributesToSkip = FileAttributes.ReparsePoint,
                RecurseSubdirectories = true,
            };
            foreach (string file in Directory.EnumerateFiles(directory, "*", options))
            {
                try
                {
                    File.Delete(file);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    LogResetCouldNotDelete(bootLogger, file, e.Message);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LogResetCleanupFailed(bootLogger, e);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reset could not delete {File}: {Message}")]
    private static partial void LogResetCouldNotDelete(ILogger logger, string file, string message);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reset cleanup failed")]
    private static partial void LogResetCleanupFailed(ILogger logger, Exception exception);
}
