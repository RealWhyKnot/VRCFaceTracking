using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.DependencyInjection;
using Microsoft.Extensions.Logging;
using VRCFaceTracking.Contracts;
using VRCFaceTracking.Core.Contracts.Services;
using VRCFaceTracking.Core.Models;
using VRCFaceTracking.Core.Services;
using VRCFaceTracking.ViewModels;

namespace VRCFaceTracking.Views;

internal sealed partial class ModuleRegistryPage : UserControl, INotifyNavigated
{
    private ModuleRegistryViewModel ViewModel => (ModuleRegistryViewModel)DataContext!;
    private readonly ModuleInstaller _moduleInstaller;
    private readonly ILibManager _libManager;
    private readonly ILogger<ModuleRegistryPage> _logger;

    public ModuleRegistryPage()
    {
        InitializeComponent();
        DataContext = Ioc.Default.GetRequiredService<ModuleRegistryViewModel>();
        _moduleInstaller = Ioc.Default.GetRequiredService<ModuleInstaller>();
        _libManager = Ioc.Default.GetRequiredService<ILibManager>();
        _logger = Ioc.Default.GetRequiredService<ILoggerFactory>().CreateLogger<ModuleRegistryPage>();
    }

    public void OnNavigatedTo()
    {
        if (ViewModel.CanInteract)
        {
            ViewModel.ActionMessage = string.Empty;
            _ = ViewModel.LoadModulesAsync(CancellationToken.None);
        }
    }

    private void ClearSearch_Click(object? sender, RoutedEventArgs e) => ViewModel.SearchQuery = string.Empty;

    private void Retry_Click(object? sender, RoutedEventArgs e) => OnNavigatedTo();

    private async void InstallButton_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.CanInteract && ViewModel.CanInstall && ViewModel.Selected is { } module)
        {
            await ChangeModuleAsync(module, install: true, CancellationToken.None);
        }
    }

    private async void UninstallButton_Click(object? sender, RoutedEventArgs e)
    {
        if (ViewModel.CanInteract && ViewModel.CanUninstall && ViewModel.Selected is { } module)
        {
            await ChangeModuleAsync(module, install: false, CancellationToken.None);
        }
    }

    private async Task ChangeModuleAsync(InstallableTrackingModule module, bool install, CancellationToken cancellationToken)
    {
        ViewModel.Operation = install ? ModuleOperation.Install : ModuleOperation.Uninstall;
        ViewModel.ActionMessage = string.Empty;

        try
        {
            try
            {
                await Task.Run(_libManager.TeardownAllAndReset, cancellationToken);
                if (install)
                {
                    if (await _moduleInstaller.InstallRemoteModuleAsync(module, cancellationToken) == null)
                    {
                        ViewModel.ActionMessage = Strings.Resources.ModuleActionFailed;
                    }
                }
                else
                {
                    await Task.Run(() => _moduleInstaller.UninstallModule(module), cancellationToken);
                }
            }
            finally
            {
                _libManager.Initialize();
            }

            await ViewModel.LoadModulesAsync(cancellationToken);
            if (!install && ViewModel.ModuleInfos.Any(item => item.ModuleId == module.ModuleId && item.InstallationState != InstallState.NotInstalled))
            {
                ViewModel.ActionMessage = Strings.Resources.ModuleActionUninstallFailed;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or HttpRequestException or Newtonsoft.Json.JsonException)
        {
            ReportFailure(module, install, ex);
        }
        finally
        {
            ViewModel.Operation = ModuleOperation.None;
        }
    }

    private void ReportFailure(InstallableTrackingModule module, bool install, Exception exception)
    {
        if (install)
        {
            ViewModel.ActionMessage = Strings.Resources.ModuleActionFailed;
            LogInstallingModuleFailed(_logger, exception, module.ModuleId);
        }
        else
        {
            ViewModel.ActionMessage = Strings.Resources.ModuleActionUninstallFailed;
            LogUninstallingModuleFailed(_logger, exception, module.ModuleId);
        }
    }

    private async void OpenModulePage_Click(object? sender, RoutedEventArgs e)
    {
        if (!ViewModel.ShowModulePage || ViewModel.Selected?.ModulePageUrl is not { } uri)
        {
            return;
        }

        await OpenAsync(launcher => launcher.LaunchUriAsync(uri), CancellationToken.None);
    }

    private async void OpenModuleFolder_Click(object? sender, RoutedEventArgs e)
    {
        if (!ViewModel.IsLegacyModule || Path.GetDirectoryName(ViewModel.Selected?.AssemblyLoadPath) is not { } folder)
        {
            return;
        }

        await OpenAsync(launcher => launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder)), CancellationToken.None);
    }

    private async Task OpenAsync(Func<ILauncher, Task<bool>> open, CancellationToken cancellationToken)
    {
        ViewModel.ActionMessage = string.Empty;
        try
        {
            if (TopLevel.GetTopLevel(this)?.Launcher is { } launcher
                && await open(launcher).WaitAsync(TimeSpan.FromSeconds(10), cancellationToken))
            {
                return;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException or System.Runtime.InteropServices.COMException)
        {
            LogOpenModuleLinkFailed(_logger, ex);
        }

        ViewModel.ActionMessage = Strings.Resources.OutputActionFailed;
    }

    private async void InstallZip_Click(object? sender, RoutedEventArgs e)
    {
        if (!ViewModel.CanInteract || TopLevel.GetTopLevel(this) is not { } topLevel)
        {
            return;
        }

        ViewModel.Operation = ModuleOperation.InstallZip;
        ViewModel.ActionMessage = string.Empty;
        try
        {
            string? path = await PickModuleAsync(topLevel, CancellationToken.None);
            if (path == null)
            {
                return;
            }

            if (await _moduleInstaller.InstallLocalModuleAsync(path, CancellationToken.None) == null)
            {
                ViewModel.ActionMessage = Strings.Resources.ModuleActionFailed;
                return;
            }

            _libManager.Initialize();
            await ViewModel.LoadModulesAsync(CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Newtonsoft.Json.JsonException or System.Runtime.InteropServices.COMException)
        {
            ViewModel.ActionMessage = Strings.Resources.ModuleActionFailed;
            LogInstallingModuleZipFailed(_logger, ex);
        }
        finally
        {
            ViewModel.Operation = ModuleOperation.None;
        }
    }

    private static async Task<string?> PickModuleAsync(TopLevel topLevel, CancellationToken cancellationToken)
    {
        IReadOnlyList<IStorageFile> files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Strings.Resources.InstallFromZipTooltip,
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Zip Files")
                {
                    Patterns = ["*.zip"],
                    AppleUniformTypeIdentifiers = ["public.zip"],
                    MimeTypes =
                    [
                        "application/zip",
                        "application/x-zip",
                        "application/x-zip-compressed",
                        "application/zip-compressed",
                        "multipart/x-zip",
                    ],
                },
            ],
        });

        cancellationToken.ThrowIfCancellationRequested();
        return files.Count > 0 ? files[0].Path.LocalPath : null;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not open the module page or folder")]
    private static partial void LogOpenModuleLinkFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Installing module {ModuleId} failed")]
    private static partial void LogInstallingModuleFailed(ILogger logger, Exception exception, Guid moduleId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Uninstalling module {ModuleId} failed")]
    private static partial void LogUninstallingModuleFailed(ILogger logger, Exception exception, Guid moduleId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Installing a module from a zip failed")]
    private static partial void LogInstallingModuleZipFailed(ILogger logger, Exception exception);
}
