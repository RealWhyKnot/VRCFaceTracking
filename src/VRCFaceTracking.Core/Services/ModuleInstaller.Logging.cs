using Microsoft.Extensions.Logging;

namespace VRCFaceTracking.Core.Services;

public sealed partial class ModuleInstaller
{
    [LoggerMessage(Level = LogLevel.Error, Message = "Module {Module} has no .dll file name specified and no .dll files were found in the extracted zip")]
    private static partial void LogModuleNoDllFileName(ILogger logger, Guid module);

    [LoggerMessage(Level = LogLevel.Error, Message = "Module {Module} specifies an invalid or missing DLL file name '{DllFileName}'")]
    private static partial void LogModuleInvalidDllFileName(ILogger logger, Guid module, string dllFileName);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Module {Module} didn't specify a target dll, and contained multiple. Using {Dll} as its distance of {Distance} was closest to the module name")]
    private static partial void LogModuleDidnSpecifyTargetDll(ILogger logger, Guid module, string dll, int distance);

    [LoggerMessage(Level = LogLevel.Error, Message = "Module {Module} does not contain a module.json file")]
    private static partial void LogModuleDoesNotContainModule(ILogger logger, string module);

    [LoggerMessage(Level = LogLevel.Error, Message = "Module {Module} contains an invalid module.json file")]
    private static partial void LogModuleContainsInvalidModuleJson(ILogger logger, string module);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to provision staging dir for {Module}")]
    private static partial void LogFailedProvisionStagingDir(ILogger logger, Exception exception, string module);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Provisioning temp download dir for {ModuleName}")]
    private static partial void LogProvisioningTempDownloadDir(ILogger logger, string moduleName);

    [LoggerMessage(Level = LogLevel.Information, Message = "Downloading {ModuleName} to temp dir {TempDirectory}")]
    private static partial void LogDownloadingTempDir(ILogger logger, string moduleName, string tempDirectory);

    [LoggerMessage(Level = LogLevel.Information, Message = "Extracting zip to {TempDirectory}")]
    private static partial void LogExtractingZip(ILogger logger, string tempDirectory);

    [LoggerMessage(Level = LogLevel.Information, Message = "Moving extracted files for {ModuleName} from {TempDirectory} to {StagedModuleDirectory}")]
    private static partial void LogMovingExtractedFiles(ILogger logger, string moduleName, string tempDirectory, string stagedModuleDirectory);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Downloaded module {Module} to {DllPath}")]
    private static partial void LogDownloadedModule(ILogger logger, Guid module, string dllPath);

    [LoggerMessage(Level = LogLevel.Information, Message = "Installed module {Module} to {ModuleDirectory}")]
    private static partial void LogInstalledModule(ILogger logger, Guid module, string moduleDirectory);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not move the installed copy of {Module} aside, so it was left in place")]
    private static partial void LogCouldNotMoveInstalledCopy(ILogger logger, Exception exception, Guid module);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not move the new copy of {Module} into {ModuleDirectory}; restoring the installed copy")]
    private static partial void LogCouldNotMoveNewCopy(ILogger logger, Exception exception, Guid module, string moduleDirectory);

    [LoggerMessage(Level = LogLevel.Error, Message = "Could not restore {Module}; the installed copy is in {PreviousDirectory}")]
    private static partial void LogCouldNotRestoreInstalledCopy(ILogger logger, Exception exception, Guid module, string previousDirectory);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not delete {Directory}")]
    private static partial void LogCouldNotDelete(ILogger logger, Exception exception, string directory);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Uninstalling module {Module}")]
    private static partial void LogUninstallingModule(ILogger logger, Guid module);

    [LoggerMessage(Level = LogLevel.Information, Message = "Uninstalled module {Module} from {ModuleDirectory}")]
    private static partial void LogUninstalledModule(ILogger logger, Guid module, string moduleDirectory);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to uninstall module {Module} from {ModuleDirectory}")]
    private static partial void LogFailedUninstallModule(ILogger logger, Exception exception, Guid module, string moduleDirectory);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Module {Module} could not be found where it was expected in {ModuleDirectory}")]
    private static partial void LogModuleCouldNotFoundWhere(ILogger logger, Guid module, string moduleDirectory);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Removing the downloaded file identifier from {Path}")]
    private static partial void LogRemovingDownloadedFileIdentifier(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Error, Message = "Couldn't remove the 'file downloaded' mark from the {Path} module! Please unblock the file manually")]
    private static partial void LogCouldNotRemoveDownloadedMark(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to provision download dir for {Module}. {ErrorMessage}")]
    private static partial void LogFailedProvisionDownloadDir(ILogger logger, Exception exception, string module, string errorMessage);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to download module data for {Module}. {ErrorMessage}")]
    private static partial void LogFailedDownloadModuleData(ILogger logger, Exception exception, string module, string errorMessage);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to extract {Module}. {ErrorMessage}")]
    private static partial void LogFailedExtractModule(ILogger logger, Exception exception, string module, string errorMessage);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to move files for {Module}. {ErrorMessage}")]
    private static partial void LogFailedMoveModuleFiles(ILogger logger, Exception exception, string module, string errorMessage);
}
