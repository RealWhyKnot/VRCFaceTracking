using System.Net;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using VRCFaceTracking.Core.Contracts;
using VRCFaceTracking.Core.Mdns;
using VRCFaceTracking.Core.Osc.Query;
using VRCFaceTracking.Core.Params;

namespace VRCFaceTracking.Core;

public sealed partial class OscQueryConfigParser : IDisposable
{
    private readonly ILogger<OscQueryConfigParser> _parserLogger;
    private readonly AvatarConfigParser _configParser;
    private readonly MulticastDnsService _multicastDnsService;
    private readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(4) };
    private int _notReadyLogged;

    public OscQueryConfigParser(
        ILogger<OscQueryConfigParser> parserLogger,
        AvatarConfigParser configParser,
        MulticastDnsService multicastDnsService)
    {
        _parserLogger = parserLogger;
        _configParser = configParser;
        _multicastDnsService = multicastDnsService;
    }

    public void Dispose() => _httpClient.Dispose();

    public void NotifyAvatarChanged() => Volatile.Write(ref _notReadyLogged, 0);

    public async Task<(IAvatarInfo avatarInfo, List<Parameter> relevantParameters)?> ParseAvatarAsync(CancellationToken cancellationToken)
    {
        if (_multicastDnsService.VrchatClientEndpoint is not { } endpoint)
        {
            return null;
        }

        IAvatarInfo? info = await LoadAvatarAsync(endpoint, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return info != null && endpoint.Equals(_multicastDnsService.VrchatClientEndpoint)
            ? (info, AvatarParameters.Reset(info.Parameters, info.FullFaceTracking, []))
            : null;
    }

    internal async Task<IAvatarInfo?> LoadAvatarAsync(IPEndPoint endpoint, CancellationToken cancellationToken)
    {
        try
        {
            var httpEndpoint = new Uri("http://" + endpoint + "/avatar");
            OscQueryNode avatarConfig = await OscQueryAvatarReader.ReadAsync(_httpClient, httpEndpoint, cancellationToken).ConfigureAwait(false);
            if (avatarConfig.Contents is not { } contents
                || !contents.TryGetValue("change", out OscQueryNode? change) || change?.Value is not [string id, ..] || string.IsNullOrWhiteSpace(id)
                || !contents.TryGetValue("parameters", out OscQueryNode? parameters) || parameters?.Contents == null)
            {
                return null;
            }

            var avatarInfo = new OscQueryAvatarInfo(avatarConfig);
            if (string.Equals(avatarInfo.Name, OscQueryAvatarInfo.UnknownName, StringComparison.Ordinal))
            {
                await ResolveNameFromConfigFileAsync(avatarInfo, cancellationToken).ConfigureAwait(false);
            }

            Volatile.Write(ref _notReadyLogged, 0);
            return avatarInfo;
        }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound)
        {
            if (Interlocked.Exchange(ref _notReadyLogged, 1) == 0)
            {
                LogAvatarConfigNotReady(_parserLogger);
            }

            LogAvatarConfigNotReadyDetail(_parserLogger, endpoint, e.Message);
            return null;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or IOException or UnauthorizedAccessException
                                  || (e is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            LogFailedParseOSCQueryAvatarConfig(_parserLogger, e, endpoint);
            return null;
        }
    }

    public async Task<string?> GetAvatarIdAsync(IPEndPoint endpoint, CancellationToken cancellationToken)
    {
        string json = await _httpClient.GetStringAsync(new Uri("http://" + endpoint + "/avatar/change"), cancellationToken).ConfigureAwait(false);
        return JsonConvert.DeserializeObject<OscQueryNode>(json)?.Value is [string id, ..] && !string.IsNullOrWhiteSpace(id) ? id : null;
    }

    private async Task ResolveNameFromConfigFileAsync(OscQueryAvatarInfo avatarInfo, CancellationToken cancellationToken)
    {
        LogAttemptingResolveAvatarConfigFile(_parserLogger, avatarInfo.Id);
        string? name = await _configParser.FindAvatarNameAsync(avatarInfo.Id, cancellationToken).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(name))
        {
            avatarInfo.Name = name;
            LogSuccessfullyFoundConfigContainingAvatar(_parserLogger, avatarInfo.Name);
        }
        else
        {
            LogAvatarNameUnavailable(_parserLogger);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Attempting to resolve avatar config file for {AvatarInfoId}")]
    private static partial void LogAttemptingResolveAvatarConfigFile(ILogger logger, string avatarInfoId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Successfully found config containing avatar name {AvatarInfoName}")]
    private static partial void LogSuccessfullyFoundConfigContainingAvatar(ILogger logger, string avatarInfoName);

    [LoggerMessage(Level = LogLevel.Debug, Message = "No local avatar name available.")]
    private static partial void LogAvatarNameUnavailable(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Avatar OSCQuery config not ready yet")]
    private static partial void LogAvatarConfigNotReady(ILogger logger);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Avatar OSCQuery config at {Endpoint} not ready: {Message}")]
    private static partial void LogAvatarConfigNotReadyDetail(ILogger logger, IPEndPoint? endpoint, string message);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to parse OSCQuery avatar config from {Endpoint}")]
    private static partial void LogFailedParseOSCQueryAvatarConfig(ILogger logger, Exception exception, IPEndPoint? endpoint);
}
