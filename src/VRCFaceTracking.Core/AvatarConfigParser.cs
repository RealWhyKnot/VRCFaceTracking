using System.Buffers;
using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using VRCFaceTracking.Core.Contracts;
using VRCFaceTracking.Core.Models.ParameterDefinition.FileBased;
using VRCFaceTracking.Core.Params;
using VRCFaceTracking.Core.Services;

namespace VRCFaceTracking.Core;

public sealed partial class AvatarConfigParser
{
    private const int HeaderBufferSize = 4096;

    private readonly ILogger<AvatarConfigParser> _logger;
    private readonly ConcurrentDictionary<string, string> _avatarPathCache = new(StringComparer.Ordinal);

    public AvatarConfigParser(ILogger<AvatarConfigParser> parserLogger)
    {
        _logger = parserLogger;
    }

    public async Task<(IAvatarInfo avatarInfo, List<Parameter> relevantParameters)?> ParseAvatarAsync(string? newId, bool skipParams, bool fullFaceTracking, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(newId))
        {
            return null;
        }

        var paramList = new List<Parameter>();

        if (string.IsNullOrEmpty(VRChat.VRCOSCDirectory) || !Directory.Exists(VRChat.VRCOSCDirectory))
        {
            LogVRChatOscDirectoryNotFound(_logger, VRChat.VRCOSCDirectory);
            return null;
        }

        AvatarConfigFile? avatarConfig = await FindAvatarConfigAsync(newId, cancellationToken).ConfigureAwait(false);
        if (avatarConfig == null)
        {
            LogAvatarConfigFileNotFound(_logger, newId);
            return null;
        }

        avatarConfig.FullFaceTracking = fullFaceTracking;

        if (!skipParams)
        {
            LogParsingConfigFileAvatar(_logger, avatarConfig.Name);
            ParameterSenderService.Clear();
            IReadOnlyList<IParameterDefinition> parameters = [.. avatarConfig.ConfigParameters.Where(param => param.Input != null)];
            var leftToVrchat = new List<string>();
            paramList.AddRange(AvatarParameters.Reset(parameters, fullFaceTracking, leftToVrchat));
            if (leftToVrchat.Count > 0 && _logger.IsEnabled(LogLevel.Information))
            {
                string driven = string.Join(", ", leftToVrchat);
                LogAvatarUsesVRChatFaceTracking(_logger, avatarConfig.Id, leftToVrchat.Count, driven);
            }
        }

        return (avatarConfig, paramList);
    }

    internal async Task<string?> FindAvatarNameAsync(string? avatarId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(avatarId))
        {
            return null;
        }

        if (string.IsNullOrEmpty(VRChat.VRCOSCDirectory) || !Directory.Exists(VRChat.VRCOSCDirectory))
        {
            LogVRChatOscDirectoryNotFound(_logger, VRChat.VRCOSCDirectory);
            return null;
        }

        if (_avatarPathCache.TryGetValue(avatarId, out string? cachedPath))
        {
            if (File.Exists(cachedPath))
            {
                (string? cachedId, string? cachedName)? header = await TryReadAvatarHeaderAsync(cachedPath, cancellationToken).ConfigureAwait(false);
                if (header is not null && string.Equals(header.Value.cachedId, avatarId, StringComparison.Ordinal))
                {
                    return header.Value.cachedName;
                }
            }

            _avatarPathCache.TryRemove(avatarId, out _);
        }

        string[] avatarDirectories = GetAvatarDirectories();
        bool canProbeDirect = avatarId.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
        if (canProbeDirect)
        {
            (bool found, string? name) = await TryFindAvatarNameDirectAsync(avatarDirectories, avatarId, cancellationToken).ConfigureAwait(false);
            if (found)
            {
                return name;
            }
        }

        return await ScanAvatarNameAsync(avatarDirectories, avatarId, canProbeDirect, cancellationToken).ConfigureAwait(false);
    }

    private async Task<(bool Found, string? Name)> TryFindAvatarNameDirectAsync(string[] avatarDirectories, string avatarId, CancellationToken cancellationToken)
    {
        string fileName = avatarId + ".json";
        for (int i = 0; i < avatarDirectories.Length; i++)
        {
            string directPath = Path.Combine(avatarDirectories[i], fileName);
            if (!File.Exists(directPath))
            {
                continue;
            }

            (string? id, string? name)? header = await TryReadAvatarHeaderAsync(directPath, cancellationToken).ConfigureAwait(false);
            if (header is not null && string.Equals(header.Value.id, avatarId, StringComparison.Ordinal))
            {
                _avatarPathCache[avatarId] = directPath;
                return (true, header.Value.name);
            }
        }

        return (false, null);
    }

    private async Task<string?> ScanAvatarNameAsync(string[] avatarDirectories, string avatarId, bool canProbeDirect, CancellationToken cancellationToken)
    {
        for (int i = 0; i < avatarDirectories.Length; i++)
        {
            string? probedPath = canProbeDirect ? Path.Combine(avatarDirectories[i], avatarId + ".json") : null;
            foreach (string avatarFile in Directory.EnumerateFiles(avatarDirectories[i], "*.json"))
            {
                if (probedPath is not null && string.Equals(avatarFile, probedPath, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                (string? id, string? name)? header = await TryReadAvatarHeaderAsync(avatarFile, cancellationToken).ConfigureAwait(false);
                if (header is null || string.IsNullOrEmpty(header.Value.id))
                {
                    continue;
                }

                _avatarPathCache[header.Value.id] = avatarFile;
                if (string.Equals(header.Value.id, avatarId, StringComparison.Ordinal))
                {
                    return header.Value.name;
                }
            }
        }

        return null;
    }

    private async Task<AvatarConfigFile?> FindAvatarConfigAsync(string avatarId, CancellationToken cancellationToken)
    {
        if (_avatarPathCache.TryGetValue(avatarId, out string? cachedPath))
        {
            if (File.Exists(cachedPath))
            {
                AvatarConfigFile? cachedConfig = await TryDeserializeConfigFileAsync(cachedPath, cancellationToken).ConfigureAwait(false);
                if (cachedConfig is not null && string.Equals(cachedConfig.Id, avatarId, StringComparison.Ordinal))
                {
                    return cachedConfig;
                }
            }

            _avatarPathCache.TryRemove(avatarId, out _);
        }

        string[] avatarDirectories = GetAvatarDirectories();
        bool canProbeDirect = avatarId.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
        if (canProbeDirect)
        {
            AvatarConfigFile? directConfig = await TryFindAvatarConfigDirectAsync(avatarDirectories, avatarId, cancellationToken).ConfigureAwait(false);
            if (directConfig is not null)
            {
                return directConfig;
            }
        }

        return await ScanAvatarConfigAsync(avatarDirectories, avatarId, canProbeDirect, cancellationToken).ConfigureAwait(false);
    }

    private async Task<AvatarConfigFile?> TryFindAvatarConfigDirectAsync(string[] avatarDirectories, string avatarId, CancellationToken cancellationToken)
    {
        string fileName = avatarId + ".json";
        for (int i = 0; i < avatarDirectories.Length; i++)
        {
            string directPath = Path.Combine(avatarDirectories[i], fileName);
            if (!File.Exists(directPath))
            {
                continue;
            }

            AvatarConfigFile? directConfig = await TryDeserializeConfigFileAsync(directPath, cancellationToken).ConfigureAwait(false);
            if (directConfig is not null && string.Equals(directConfig.Id, avatarId, StringComparison.Ordinal))
            {
                _avatarPathCache[avatarId] = directPath;
                return directConfig;
            }
        }

        return null;
    }

    private async Task<AvatarConfigFile?> ScanAvatarConfigAsync(string[] avatarDirectories, string avatarId, bool canProbeDirect, CancellationToken cancellationToken)
    {
        for (int i = 0; i < avatarDirectories.Length; i++)
        {
            string? probedPath = canProbeDirect ? Path.Combine(avatarDirectories[i], avatarId + ".json") : null;
            foreach (string avatarFile in Directory.EnumerateFiles(avatarDirectories[i], "*.json"))
            {
                if (probedPath is not null && string.Equals(avatarFile, probedPath, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                (string? id, string? _)? header = await TryReadAvatarHeaderAsync(avatarFile, cancellationToken).ConfigureAwait(false);
                if (header is null || string.IsNullOrEmpty(header.Value.id))
                {
                    continue;
                }

                _avatarPathCache[header.Value.id] = avatarFile;
                if (string.Equals(header.Value.id, avatarId, StringComparison.Ordinal))
                {
                    AvatarConfigFile? config = await TryDeserializeConfigFileAsync(avatarFile, cancellationToken).ConfigureAwait(false);
                    if (config is not null && string.Equals(config.Id, avatarId, StringComparison.Ordinal))
                    {
                        return config;
                    }
                }
            }
        }

        return null;
    }

    private static string[] GetAvatarDirectories()
    {
        string[] userFolders = Directory.GetDirectories(VRChat.VRCOSCDirectory);
        var result = new List<string>(userFolders.Length);
        for (int i = 0; i < userFolders.Length; i++)
        {
            string avatarsDir = Path.Combine(userFolders[i], "Avatars");
            if (Directory.Exists(avatarsDir))
            {
                result.Add(avatarsDir);
            }
        }

        return [.. result];
    }

    private async Task<AvatarConfigFile?> TryDeserializeConfigFileAsync(string avatarFile, CancellationToken cancellationToken)
    {
        try
        {
            var stream = new FileStream(avatarFile, FileMode.Open, FileAccess.Read, FileShare.Read, HeaderBufferSize, useAsync: true);
            await using (stream.ConfigureAwait(false))
            {
                return await JsonSerializer.DeserializeAsync<AvatarConfigFile>(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
        }
        catch (JsonException ex)
        {
            HandleMalformedJson(avatarFile, ex.Message);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogAvatarConfigUnreadable(_logger, avatarFile, ex.Message);
            return null;
        }
    }

    private async Task<(string? Id, string? Name)?> TryReadAvatarHeaderAsync(string avatarFile, CancellationToken cancellationToken)
    {
        try
        {
            return await ReadAvatarHeaderAsync(avatarFile, cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException ex)
        {
            HandleMalformedJson(avatarFile, ex.Message);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogAvatarConfigUnreadable(_logger, avatarFile, ex.Message);
            return null;
        }
    }

    private void HandleMalformedJson(string avatarFile, string errorMessage)
    {
        string backupFileName = Path.ChangeExtension(avatarFile, ".bak");
        LogMalformedJsonFileDetectedRenaming(_logger, avatarFile, backupFileName, errorMessage);

        try
        {
            File.Move(avatarFile, backupFileName, overwrite: true);
        }
        catch (Exception moveEx) when (moveEx is IOException or UnauthorizedAccessException)
        {
            LogFailedRenameMalformedJsonFile(_logger, avatarFile, moveEx.Message);
        }
    }

    private struct HeaderScanState
    {
        public JsonReaderState ReaderState;
        public string? Id;
        public string? Name;
        public bool HasId;
        public bool HasName;
        public int PendingField;
    }

    private static async Task<(string? Id, string? Name)> ReadAvatarHeaderAsync(string filePath, CancellationToken cancellationToken)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(HeaderBufferSize);
        try
        {
            var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, HeaderBufferSize, useAsync: true);
            await using (stream.ConfigureAwait(false))
            {
                var scan = new HeaderScanState
                {
                    ReaderState = new JsonReaderState(new JsonReaderOptions
                    {
                        CommentHandling = JsonCommentHandling.Skip,
                        AllowTrailingCommas = true,
                    }),
                };
                int buffered = 0;
                bool checkBom = true;

                while (true)
                {
                    EnsureBufferCapacity(ref buffer, buffered);
                    int bytesRead = await stream.ReadAsync(buffer.AsMemory(buffered, buffer.Length - buffered), cancellationToken).ConfigureAwait(false);
                    bool isFinalBlock = bytesRead == 0;
                    buffered += bytesRead;

                    if (checkBom && buffered < 3 && !isFinalBlock)
                    {
                        continue;
                    }

                    int startOffset = checkBom ? GetBomOffset(buffer.AsSpan(0, buffered)) : 0;
                    checkBom = false;

                    if (TryScanHeaderChunk(buffer.AsSpan(startOffset, buffered - startOffset), isFinalBlock, ref scan, out int consumed) || isFinalBlock)
                    {
                        return (scan.Id, scan.Name);
                    }

                    int leftover = buffered - startOffset - consumed;
                    if (leftover > 0)
                    {
                        Buffer.BlockCopy(buffer, startOffset + consumed, buffer, 0, leftover);
                    }

                    buffered = leftover;
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static void EnsureBufferCapacity(ref byte[] buffer, int buffered)
    {
        if (buffered < buffer.Length)
        {
            return;
        }

        byte[] bigger = ArrayPool<byte>.Shared.Rent(buffer.Length * 2);
        Buffer.BlockCopy(buffer, 0, bigger, 0, buffered);
        ArrayPool<byte>.Shared.Return(buffer);
        buffer = bigger;
    }

    private static int GetBomOffset(ReadOnlySpan<byte> buffer) =>
        buffer.Length >= 3 && buffer[0] == 0xEF && buffer[1] == 0xBB && buffer[2] == 0xBF ? 3 : 0;

    private static bool TryScanHeaderChunk(
        ReadOnlySpan<byte> data,
        bool isFinalBlock,
        ref HeaderScanState scan,
        out int consumed)
    {
        var reader = new Utf8JsonReader(data, isFinalBlock, scan.ReaderState);
        while (reader.Read())
        {
            if (scan.PendingField != 0)
            {
                string? value = reader.TokenType == JsonTokenType.String
                    ? reader.GetString()
                    : reader.TokenType == JsonTokenType.Null
                        ? string.Empty
                        : null;

                if (scan.PendingField == 1)
                {
                    scan.Id = value;
                    scan.HasId = true;
                }
                else
                {
                    scan.Name = value;
                    scan.HasName = true;
                }

                scan.PendingField = 0;
                if (scan.HasId && scan.HasName)
                {
                    consumed = (int)reader.BytesConsumed;
                    scan.ReaderState = reader.CurrentState;
                    return true;
                }

                continue;
            }

            if (reader.TokenType == JsonTokenType.PropertyName && reader.CurrentDepth == 1)
            {
                if (!scan.HasId && reader.ValueTextEquals("id"u8))
                {
                    scan.PendingField = 1;
                }
                else if (!scan.HasName && reader.ValueTextEquals("name"u8))
                {
                    scan.PendingField = 2;
                }
            }
        }

        consumed = (int)reader.BytesConsumed;
        scan.ReaderState = reader.CurrentState;
        return false;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "VRChat OSC directory not found at {Path}")]
    private static partial void LogVRChatOscDirectoryNotFound(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Malformed JSON file detected: {FileName}. Renaming to {BackupFileName}. Error: {Error}")]
    private static partial void LogMalformedJsonFileDetectedRenaming(ILogger logger, string fileName, string backupFileName, string error);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Couldn't read avatar config {FileName}: {Error}")]
    private static partial void LogAvatarConfigUnreadable(ILogger logger, string fileName, string error);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to rename malformed JSON file {FileName}: {Error}")]
    private static partial void LogFailedRenameMalformedJsonFile(ILogger logger, string fileName, string error);

    [LoggerMessage(Level = LogLevel.Error, Message = "Avatar config file for {AvatarId} not found")]
    private static partial void LogAvatarConfigFileNotFound(ILogger logger, string avatarId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Parsing config file for avatar: {AvatarName}")]
    private static partial void LogParsingConfigFileAvatar(ILogger logger, string avatarName);

    [LoggerMessage(Level = LogLevel.Information, Message = "Avatar {AvatarId} uses VRChat face tracking. Not sending {Count} parameters VRChat drives: {Parameters}")]
    private static partial void LogAvatarUsesVRChatFaceTracking(ILogger logger, string avatarId, int count, string parameters);
}
