using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using VRCFaceTracking.Core.Helpers;
using VRCFaceTracking.Core.Models;

namespace VRCFaceTracking.Core.Services;

public sealed partial class ModuleInstaller
{
    private readonly ILogger<ModuleInstaller> _logger;
    private readonly string _customLibsDirectory;
    private readonly bool _allowInsecureLoopback;
    private readonly long _maxDownloadBytes;
    private readonly int _maxArchiveEntries;
    private readonly long _maxTotalUncompressedBytes;
    private readonly long _maxSingleFileBytes;

    public ModuleInstaller(ILogger<ModuleInstaller> logger)
        : this(logger, Utils.CustomLibsDirectory, allowInsecureLoopback: false)
    {
    }

    internal ModuleInstaller(
        ILogger<ModuleInstaller> logger,
        string customLibsDirectory,
        bool allowInsecureLoopback = false,
        long maxDownloadBytes = ModulePackageTransfer.DefaultMaxDownloadBytes,
        int maxArchiveEntries = ModulePackageTransfer.DefaultMaxArchiveEntries,
        long maxTotalUncompressedBytes = ModulePackageTransfer.DefaultMaxTotalUncompressedBytes,
        long maxSingleFileBytes = ModulePackageTransfer.DefaultMaxSingleFileBytes)
    {
        _logger = logger;
        _customLibsDirectory = customLibsDirectory;
        _allowInsecureLoopback = allowInsecureLoopback;
        _maxDownloadBytes = maxDownloadBytes;
        _maxArchiveEntries = maxArchiveEntries;
        _maxTotalUncompressedBytes = maxTotalUncompressedBytes;
        _maxSingleFileBytes = maxSingleFileBytes;

        if (!Directory.Exists(_customLibsDirectory))
        {
            Directory.CreateDirectory(_customLibsDirectory);
        }
    }

    private static void MoveDirectory(string source, string dest)
    {
        if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(dest))
        {
            return;
        }

        if (!Directory.Exists(dest))
        {
            Directory.CreateDirectory(dest);
        }

        foreach (string file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            string? path = Path.GetDirectoryName(file);
            string? newPath = path?.Replace(source, dest, StringComparison.Ordinal);
            if (newPath == null)
            {
                continue;
            }

            Directory.CreateDirectory(newPath);
            File.Copy(file, Path.Combine(newPath, Path.GetFileName(file)), overwrite: true);
        }

        Directory.Delete(source, recursive: true);
    }

    private Task DownloadModuleToFileAsync(TrackingModuleMetadata moduleMetadata, string filePath, CancellationToken cancellationToken) =>
        ModulePackageTransfer.DownloadToFileAsync(
            moduleMetadata.DownloadUrl,
            moduleMetadata.FileHash,
            filePath,
            _allowInsecureLoopback,
            _maxDownloadBytes,
            cancellationToken);

    private Task ExtractArchiveSafelyAsync(string zipPath, string destinationDir, CancellationToken cancellationToken) =>
        ModulePackageTransfer.ExtractArchiveSafelyAsync(
            zipPath,
            destinationDir,
            _maxArchiveEntries,
            _maxTotalUncompressedBytes,
            _maxSingleFileBytes,
            cancellationToken);

    [SupportedOSPlatform("windows")]
    private bool RemoveZoneIdentifier(string path)
    {
        string zoneFile = path + ":Zone.Identifier";

        if (Utils.GetFileAttributes(zoneFile) == 0xffffffff)
        {
            return false;
        }

        if (Utils.DeleteFile(zoneFile))
        {
            LogRemovingDownloadedFileIdentifier(_logger, path);
        }
        else
        {
            LogCouldNotRemoveDownloadedMark(_logger, path);
            return true;
        }

        return false;
    }

    internal static bool TryValidateDllFileName(string? rawName, out string safeName)
    {
        safeName = string.Empty;
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return false;
        }

        if (!string.Equals(rawName.Trim(), rawName, StringComparison.Ordinal)
            || Path.IsPathRooted(rawName)
            || rawName.Contains('/', StringComparison.Ordinal)
            || rawName.Contains('\\', StringComparison.Ordinal)
            || rawName.Contains(':', StringComparison.Ordinal)
            || rawName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || string.Equals(rawName, ".", StringComparison.Ordinal)
            || string.Equals(rawName, "..", StringComparison.Ordinal)
            || !string.Equals(Path.GetFileName(rawName), rawName, StringComparison.Ordinal)
            || !rawName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            || rawName.Length <= 4)
        {
            return false;
        }

        safeName = rawName;
        return true;
    }

    internal static bool TryResolveContainedDllPath(string moduleDirectory, string? rawDllFileName, out string safeFileName, out string fullDllPath)
    {
        fullDllPath = string.Empty;
        if (!TryValidateDllFileName(rawDllFileName, out safeFileName))
        {
            return false;
        }

        string root = Path.GetFullPath(moduleDirectory);
        string prefix = root.EndsWith(Path.DirectorySeparatorChar)
            ? root
            : root + Path.DirectorySeparatorChar;
        string candidate = Path.GetFullPath(Path.Combine(root, safeFileName));
        if (!candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            safeFileName = string.Empty;
            return false;
        }

        fullDllPath = candidate;
        return true;
    }

    private static bool IsDirectDllDownload(Uri? downloadUrl) =>
        downloadUrl is { IsAbsoluteUri: true }
        && string.Equals(Path.GetExtension(downloadUrl.AbsolutePath), ".dll", StringComparison.OrdinalIgnoreCase);

    private string? TryFindModuleDll(string moduleDirectory, TrackingModuleMetadata moduleMetadata)
    {
        string[] dllFiles = Directory.GetFiles(moduleDirectory, "*.dll");

        if (dllFiles.Length == 0)
        {
            return null;
        }

        if (dllFiles.Length == 1)
        {
            string singleName = Path.GetFileName(dllFiles[0]);
            return TryValidateDllFileName(singleName, out string validSingle) ? validSingle : null;
        }

        string targetFileName = moduleMetadata.DownloadUrl is { IsAbsoluteUri: true } downloadUri
            ? Path.GetFileNameWithoutExtension(downloadUri.AbsolutePath)
            : string.Empty;
        var dllFile = dllFiles
            .Select(path =>
            {
                string fileName = Path.GetFileName(path);
                string stem = Path.GetFileNameWithoutExtension(fileName);
                return new { FileName = fileName, Distance = LevenshteinDistance.Calculate(targetFileName, stem) };
            })
            .MinBy(item => item.Distance);

        if (dllFile == null || !TryValidateDllFileName(dllFile.FileName, out string safeName))
        {
            LogModuleNoDllFileName(_logger, moduleMetadata.ModuleId);
            return null;
        }

        LogModuleDidnSpecifyTargetDll(_logger, moduleMetadata.ModuleId, safeName, dllFile.Distance);
        return safeName;
    }

    public async Task<string?> InstallLocalModuleAsync(string zipPath, CancellationToken cancellationToken)
    {
        string fileName = Path.GetFileName(zipPath);
        string stagingDirectory = Path.Combine(_customLibsDirectory, ".staging-" + Path.GetRandomFileName());
        string stagedModuleDirectory = Path.Combine(stagingDirectory, "module");
        string previousDirectory = Path.Combine(stagingDirectory, "previous");
        string? moduleDirectory = null;
        string? safeDllName;

        try
        {
            (TrackingModuleMetadata? moduleMetadata, string? validDll) = await StageLocalModuleAsync(zipPath, fileName, stagedModuleDirectory, cancellationToken).ConfigureAwait(false);
            if (moduleMetadata == null || validDll == null)
            {
                return null;
            }

            safeDllName = validDll;
            moduleDirectory = Path.Combine(_customLibsDirectory, moduleMetadata.ModuleId.ToString());
            if (!ReplaceModuleDirectory(moduleMetadata, stagedModuleDirectory, moduleDirectory, previousDirectory))
            {
                return null;
            }
        }
        finally
        {
            if (!Directory.Exists(previousDirectory) || (moduleDirectory != null && Directory.Exists(moduleDirectory)))
            {
                DeleteDirectory(stagingDirectory);
            }
        }

        return Path.Combine(moduleDirectory, safeDllName);
    }

    private async Task<(TrackingModuleMetadata? Metadata, string? DllFileName)> StageLocalModuleAsync(
        string zipPath,
        string fileName,
        string stagedModuleDirectory,
        CancellationToken cancellationToken)
    {
        try
        {
            Directory.CreateDirectory(stagedModuleDirectory);
            await ExtractArchiveSafelyAsync(zipPath, stagedModuleDirectory, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            LogFailedExtractModule(_logger, e, fileName, e.Message);
            return (null, null);
        }

        string moduleJsonPath = Path.Combine(stagedModuleDirectory, "module.json");
        TrackingModuleMetadata? moduleMetadata = await ReadLocalModuleMetadataAsync(moduleJsonPath, fileName, cancellationToken).ConfigureAwait(false);
        if (moduleMetadata == null)
        {
            return (null, null);
        }

        moduleMetadata.IsLocal = true;
        UnblockStagedDlls(stagedModuleDirectory);

        string? candidateDll = string.IsNullOrEmpty(moduleMetadata.DllFileName)
            ? TryFindModuleDll(stagedModuleDirectory, moduleMetadata)
            : moduleMetadata.DllFileName;
        if (!TryResolveContainedDllPath(stagedModuleDirectory, candidateDll, out string validDll, out string stagedDllPath)
            || !File.Exists(stagedDllPath))
        {
            LogModuleInvalidDllFileName(_logger, moduleMetadata.ModuleId, candidateDll ?? string.Empty);
            return (null, null);
        }

        moduleMetadata.DllFileName = validDll;
        await File.WriteAllTextAsync(moduleJsonPath, JsonConvert.SerializeObject(moduleMetadata, Formatting.Indented), cancellationToken).ConfigureAwait(false);
        return (moduleMetadata, validDll);
    }

    private async Task<TrackingModuleMetadata?> ReadLocalModuleMetadataAsync(string moduleJsonPath, string fileName, CancellationToken cancellationToken)
    {
        if (!File.Exists(moduleJsonPath))
        {
            LogModuleDoesNotContainModule(_logger, fileName);
            return null;
        }

        try
        {
            string moduleJson = await File.ReadAllTextAsync(moduleJsonPath, cancellationToken).ConfigureAwait(false);
            TrackingModuleMetadata? metadata = await JsonText.ToObjectAsync<TrackingModuleMetadata>(moduleJson, cancellationToken).ConfigureAwait(false);
            if (metadata == null)
            {
                LogModuleContainsInvalidModuleJson(_logger, fileName);
            }

            return metadata;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            LogModuleContainsInvalidModuleJson(_logger, fileName);
            return null;
        }
    }

    private void UnblockStagedDlls(string stagedModuleDirectory)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        foreach (string dll in Directory.GetFiles(stagedModuleDirectory, "*.dll", SearchOption.AllDirectories))
        {
            RemoveZoneIdentifier(dll);
        }
    }

    public async Task<string?> InstallRemoteModuleAsync(TrackingModuleMetadata moduleMetadata, CancellationToken cancellationToken)
    {
        string moduleDirectory = Path.Combine(_customLibsDirectory, moduleMetadata.ModuleId.ToString());
        string stagingDirectory = Path.Combine(_customLibsDirectory, ".staging-" + Path.GetRandomFileName());
        string stagedModuleDirectory = Path.Combine(stagingDirectory, "module");
        string previousDirectory = Path.Combine(stagingDirectory, "previous");
        string? dllFileName;

        try
        {
            try
            {
                Directory.CreateDirectory(stagedModuleDirectory);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                LogFailedProvisionStagingDir(_logger, e, moduleMetadata.ModuleName);
                return null;
            }

            dllFileName = IsDirectDllDownload(moduleMetadata.DownloadUrl)
                ? await StageDllAsync(moduleMetadata, stagedModuleDirectory, cancellationToken).ConfigureAwait(false)
                : await StageArchiveAsync(moduleMetadata, stagedModuleDirectory, cancellationToken).ConfigureAwait(false);
            if (dllFileName == null)
            {
                return null;
            }

            string moduleJsonPath = Path.Combine(stagedModuleDirectory, "module.json");
            await File.WriteAllTextAsync(moduleJsonPath, JsonConvert.SerializeObject(moduleMetadata, Formatting.Indented), cancellationToken).ConfigureAwait(false);

            if (!ReplaceModuleDirectory(moduleMetadata, stagedModuleDirectory, moduleDirectory, previousDirectory))
            {
                return null;
            }
        }
        finally
        {
            if (!Directory.Exists(previousDirectory) || Directory.Exists(moduleDirectory))
            {
                DeleteDirectory(stagingDirectory);
            }
        }

        LogInstalledModule(_logger, moduleMetadata.ModuleId, moduleDirectory);

        return Path.Combine(moduleDirectory, dllFileName);
    }

    private async Task<string?> StageDllAsync(TrackingModuleMetadata moduleMetadata, string stagedModuleDirectory, CancellationToken cancellationToken)
    {
        string? rawDllName = string.IsNullOrEmpty(moduleMetadata.DllFileName)
            ? moduleMetadata.DownloadUrl is { IsAbsoluteUri: true } downloadUri
                ? Path.GetFileName(Uri.UnescapeDataString(downloadUri.AbsolutePath))
                : null
            : moduleMetadata.DllFileName;

        if (!TryResolveContainedDllPath(stagedModuleDirectory, rawDllName, out string dllFileName, out string dllPath))
        {
            LogModuleInvalidDllFileName(_logger, moduleMetadata.ModuleId, rawDllName ?? string.Empty);
            return null;
        }

        moduleMetadata.DllFileName = dllFileName;

        try
        {
            await DownloadModuleToFileAsync(moduleMetadata, dllPath, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (IsDownloadFailure(e, cancellationToken))
        {
            LogFailedDownloadModuleData(_logger, e, moduleMetadata.ModuleName, e.Message);
            return null;
        }

        LogDownloadedModule(_logger, moduleMetadata.ModuleId, dllPath);
        return dllFileName;
    }

    private async Task<string?> StageArchiveAsync(TrackingModuleMetadata moduleMetadata, string stagedModuleDirectory, CancellationToken cancellationToken)
    {
        LogProvisioningTempDownloadDir(_logger, moduleMetadata.ModuleName);
        string tempDirectory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            if (!await TryDownloadArchiveAsync(moduleMetadata, tempDirectory, cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            LogMovingExtractedFiles(_logger, moduleMetadata.ModuleName, tempDirectory, stagedModuleDirectory);
            try
            {
                MoveDirectory(tempDirectory, stagedModuleDirectory);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                LogFailedMoveModuleFiles(_logger, e, moduleMetadata.ModuleName, e.Message);
                return null;
            }
        }
        finally
        {
            DeleteDirectory(tempDirectory);
        }

        if (OperatingSystem.IsWindows())
        {
            foreach (string dll in Directory.GetFiles(stagedModuleDirectory, "*.dll", SearchOption.AllDirectories))
            {
                RemoveZoneIdentifier(dll);
            }
        }

        string? candidateDll = string.IsNullOrEmpty(moduleMetadata.DllFileName)
            ? TryFindModuleDll(stagedModuleDirectory, moduleMetadata)
            : moduleMetadata.DllFileName;
        if (!TryResolveContainedDllPath(stagedModuleDirectory, candidateDll, out string validDll, out string stagedDllPath)
            || !File.Exists(stagedDllPath))
        {
            LogModuleInvalidDllFileName(_logger, moduleMetadata.ModuleId, candidateDll ?? string.Empty);
            return null;
        }

        moduleMetadata.DllFileName = validDll;
        return validDll;
    }

    private async Task<bool> TryDownloadArchiveAsync(TrackingModuleMetadata moduleMetadata, string tempDirectory, CancellationToken cancellationToken)
    {
        try
        {
            if (Directory.Exists(tempDirectory))
            {
                Directory.Delete(tempDirectory, recursive: true);
            }

            Directory.CreateDirectory(tempDirectory);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LogFailedProvisionDownloadDir(_logger, e, moduleMetadata.ModuleName, e.Message);
            return false;
        }

        LogDownloadingTempDir(_logger, moduleMetadata.ModuleName, tempDirectory);
        string tempZipPath = Path.Combine(tempDirectory, "module.zip");
        try
        {
            await DownloadModuleToFileAsync(moduleMetadata, tempZipPath, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (IsDownloadFailure(e, cancellationToken))
        {
            LogFailedDownloadModuleData(_logger, e, moduleMetadata.ModuleName, e.Message);
            return false;
        }

        LogExtractingZip(_logger, tempDirectory);
        try
        {
            await ExtractArchiveSafelyAsync(tempZipPath, tempDirectory, cancellationToken).ConfigureAwait(false);
            File.Delete(tempZipPath);
        }
        catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            LogFailedExtractModule(_logger, e, moduleMetadata.ModuleName, e.Message);
            return false;
        }

        return true;
    }

    private static bool IsDownloadFailure(Exception e, CancellationToken cancellationToken) =>
        e is HttpRequestException or InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException or UriFormatException
        || (e is TaskCanceledException && !cancellationToken.IsCancellationRequested);

    private bool ReplaceModuleDirectory(TrackingModuleMetadata moduleMetadata, string stagedModuleDirectory, string moduleDirectory, string previousDirectory)
    {
        try
        {
            if (Directory.Exists(moduleDirectory))
            {
                Directory.Move(moduleDirectory, previousDirectory);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LogCouldNotMoveInstalledCopy(_logger, e, moduleMetadata.ModuleId);
            return false;
        }

        try
        {
            Directory.Move(stagedModuleDirectory, moduleDirectory);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LogCouldNotMoveNewCopy(_logger, e, moduleMetadata.ModuleId, moduleDirectory);
        }

        try
        {
            if (Directory.Exists(previousDirectory))
            {
                Directory.Move(previousDirectory, moduleDirectory);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LogCouldNotRestoreInstalledCopy(_logger, e, moduleMetadata.ModuleId, previousDirectory);
        }

        return false;
    }

    private void DeleteDirectory(string? directory)
    {
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
        {
            return;
        }

        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            LogCouldNotDelete(_logger, e, directory);
        }
    }

    public void UninstallModule(TrackingModuleMetadata moduleMetadata)
    {
        LogUninstallingModule(_logger, moduleMetadata.ModuleId);
        string moduleDirectory = Path.Combine(_customLibsDirectory, moduleMetadata.ModuleId.ToString());
        if (Directory.Exists(moduleDirectory))
        {
            try
            {
                Directory.Delete(moduleDirectory, recursive: true);
                LogUninstalledModule(_logger, moduleMetadata.ModuleId, moduleDirectory);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                LogFailedUninstallModule(_logger, e, moduleMetadata.ModuleId, moduleDirectory);
            }
        }
        else
        {
            LogModuleCouldNotFoundWhere(_logger, moduleMetadata.ModuleId, moduleDirectory);
        }
    }
}
