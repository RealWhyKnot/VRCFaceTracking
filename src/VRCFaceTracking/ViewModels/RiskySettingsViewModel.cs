using System.Net.Sockets;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;
using VRCFaceTracking.Core;
using VRCFaceTracking.Core.Contracts.Services;
using VRCFaceTracking.Core.Library;
using VRCFaceTracking.Core.Services;
using VRCFaceTracking.Services;
using VRCFaceTracking.Strings;

namespace VRCFaceTracking.ViewModels;

internal sealed partial class RiskySettingsViewModel : ObservableObject
{
    private readonly ILibManager _modules;
    private readonly ILogger<RiskySettingsViewModel> _logger;
    private readonly string _dataDirectory = Core.Utils.PersistentDataDirectory;
    private bool _ownsOverride;

    [ObservableProperty] private bool _enabled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    private string? _status;

    public RiskySettingsViewModel(ILibManager modules, ILogger<RiskySettingsViewModel> logger)
    {
        _modules = modules;
        _logger = logger;
    }

    public bool HasStatus => !string.IsNullOrEmpty(Status);

    public bool ResetPending => AppDataReset.IsPending(_dataDirectory);

    public ModuleInitProgress InitProgress => _modules.InitProgress;

    public bool AllRelevantDebug
    {
        get => ParameterSenderService.AllParametersRelevant;
        set
        {
            if (value == AllRelevantDebug || (value && !Enabled))
            {
                return;
            }

            ParameterSenderService.AllParametersRelevant = value;
            _ownsOverride = value;
            OnPropertyChanged();
        }
    }

    partial void OnEnabledChanged(bool value)
    {
        if (!value && _ownsOverride)
        {
            AllRelevantDebug = false;
            _ownsOverride = false;
        }

        OnPropertyChanged(nameof(AllRelevantDebug));
    }

    [RelayCommand]
    private void RestartModules()
    {
        if (!Enabled || InitProgress.HasPending)
        {
            return;
        }

        Status = null;
        try
        {
            _modules.Initialize();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SocketException or InvalidOperationException)
        {
            LogRestartFailed(_logger, e);
            Status = Resources.Settings_RestartFailed;
        }
    }

    [RelayCommand]
    private void ResetApp() => SetResetPending(pending: true);

    [RelayCommand]
    private void CancelReset() => SetResetPending(pending: false);

    private void SetResetPending(bool pending)
    {
        if ((pending && !Enabled) || pending == ResetPending)
        {
            return;
        }

        try
        {
            AppDataReset.SetPending(_dataDirectory, pending);
            Status = null;
            LogResetPending(_logger, pending);
            OnPropertyChanged(nameof(ResetPending));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LogResetFailed(_logger, e);
            Status = Resources.Settings_ResetFailed;
        }
    }

    [RelayCommand]
    private async Task ResetAvatarConfigsAsync(CancellationToken cancellationToken)
    {
        if (!Enabled)
        {
            return;
        }

        Status = null;
        try
        {
            int count = await Task.Run(() => DeleteAvatarFolders(VRChat.VRCOSCDirectory, cancellationToken), cancellationToken);
            Status = count == 0 ? Resources.Settings_NoAvatarConfigs : Resources.Settings_AvatarConfigsReset;
            LogAvatarConfigsReset(_logger, count);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Status = null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LogResetFailed(_logger, e);
            Status = Resources.Settings_ResetFailed;
        }
    }

    internal static int DeleteAvatarFolders(string oscDirectory, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(oscDirectory) || !Directory.Exists(oscDirectory) || File.GetAttributes(oscDirectory).HasFlag(FileAttributes.ReparsePoint))
        {
            return 0;
        }

        int count = 0;
        foreach (string userFolder in Directory.EnumerateDirectories(oscDirectory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Path.GetFileName(userFolder).StartsWith("usr_", StringComparison.OrdinalIgnoreCase)
                || File.GetAttributes(userFolder).HasFlag(FileAttributes.ReparsePoint))
            {
                continue;
            }

            string avatars = Path.Combine(userFolder, "Avatars");
            if (Directory.Exists(avatars) && !File.GetAttributes(avatars).HasFlag(FileAttributes.ReparsePoint))
            {
                Directory.Delete(avatars, recursive: true);
                count++;
            }
        }

        return count;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to restart tracking modules")]
    private static partial void LogRestartFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Reset on next start set to {Pending}")]
    private static partial void LogResetPending(ILogger logger, bool pending);

    [LoggerMessage(Level = LogLevel.Information, Message = "Reset {Count} avatar configuration folders")]
    private static partial void LogAvatarConfigsReset(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Unable to complete reset")]
    private static partial void LogResetFailed(ILogger logger, Exception exception);
}
