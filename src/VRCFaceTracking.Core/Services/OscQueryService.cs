using System.Net;
using System.Net.Sockets;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VRCFaceTracking.Core.Contracts;
using VRCFaceTracking.Core.Contracts.Services;
using VRCFaceTracking.Core.Mdns;
using VRCFaceTracking.Core.Osc;
using VRCFaceTracking.Core.Osc.Query;
using VRCFaceTracking.Core.Params;
using VRCFaceTracking.Core.Params.Data;
using VRCFaceTracking.Core.Params.Data.Mutation;

namespace VRCFaceTracking.Core.Services;

public sealed partial class OscQueryService : ObservableObject, IHostedService, IDisposable
{
    internal TimeSpan AvatarPollInterval { get; init; } = TimeSpan.FromSeconds(1);
    internal const int MaxPollBackoffTicks = 8;
    internal const string FullFaceTrackingAddress = "/avatar/avatarfullfacetracking";
    internal const string VoiceAddress = "/avatar/parameters/Voice";
    internal const string MuteSelfAddress = "/avatar/parameters/MuteSelf";

    private readonly ILogger<OscQueryService> _logger;
    private readonly OscQueryConfigParser _oscQueryConfigParser;
    private readonly AvatarConfigParser _avatarConfigParser;
    private readonly IOscTarget _oscTarget;
    private readonly MulticastDnsService _multicastDnsService;
    private readonly OscRecvService _recvService;
    private readonly ILocalSettingsService _settingsService;
    private readonly HttpHandler _httpHandler;
    private readonly IDispatcherService _dispatcherService;
    private readonly BinaryFaceDataSender _binaryFaceDataSender;
    private readonly CancellationTokenSource _stopping = new();
    private readonly CancellationToken _lifetime;
    private readonly AvatarPoll _avatarPoll;
    private readonly SignalCapabilityTracker _capabilities;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AvatarInfo), nameof(AvatarParameters))]
    private AvatarStatus _avatar = AvatarStatus.Waiting;

    public IAvatarInfo AvatarInfo => Avatar.Info;

    public IReadOnlyList<Parameter> AvatarParameters => Avatar.Outputs;

    [ObservableProperty] private AvatarGapReport? _gapReport;

    private int _clientDiscovered;
    private int _disposed;
    private AvatarSupport? _support;
    private AvatarGapReport? _previousGapReport;
    private bool _gapLogged;

    public OscQueryService(
        ILogger<OscQueryService> logger,
        OscQueryConfigParser oscQueryConfigParser,
        AvatarConfigParser avatarConfigParser,
        IOscTarget oscTarget,
        MulticastDnsService multicastDnsService,
        OscRecvService recvService,
        ILocalSettingsService settingsService,
        HttpHandler httpHandler,
        IDispatcherService dispatcherService,
        BinaryFaceDataSender binaryFaceDataSender,
        SignalCapabilityTracker capabilities)
    {
        _lifetime = _stopping.Token;
        _logger = logger;
        _oscQueryConfigParser = oscQueryConfigParser;
        _avatarConfigParser = avatarConfigParser;
        _oscTarget = oscTarget;
        _multicastDnsService = multicastDnsService;
        _recvService = recvService;
        _settingsService = settingsService;
        _httpHandler = httpHandler;
        _dispatcherService = dispatcherService;
        _binaryFaceDataSender = binaryFaceDataSender;
        _capabilities = capabilities;
        _capabilities.Published += OnCapabilitiesPublished;
        _avatarPoll = new AvatarPoll(this);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _stopping.Cancel();
        Detach();
        _avatarPoll.Dispose();
        _stopping.Dispose();
    }

    private void Detach()
    {
        _capabilities.Published -= OnCapabilitiesPublished;
        _recvService.OnMessageReceived -= HandleNewMessage;
        _multicastDnsService.VrcClientDiscovered -= FirstClientDiscovered;
        _httpHandler.HostInfoQueried -= HandleNewAvatarWrapper;
        LoseAvatar(revision: null);
    }

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        LogOscServiceInitializing(_logger);

        _recvService.OnMessageReceived += HandleNewMessage;
        _recvService.HandleAddress("/avatar/change");
        _recvService.HandleAddress(FullFaceTrackingAddress);
        _recvService.HandleAddress("/vrcft/settings/forceRelevant");
        _recvService.HandleAddress(VoiceAddress);
        _recvService.HandleAddress(MuteSelfAddress);

        await _settingsService.LoadAsync(_oscTarget, cancellationToken).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(_oscTarget.DestinationAddress))
        {
            return;
        }

        _multicastDnsService.VrcClientDiscovered += FirstClientDiscovered;

        await _multicastDnsService.SendQueryAsync("_oscjson._tcp.local", cancellationToken).ConfigureAwait(false);

        LogOscServiceInitialized(_logger);
    }

    private async void FirstClientDiscovered(object? sender, EventArgs e)
    {
        if (_lifetime.IsCancellationRequested || Interlocked.Exchange(ref _clientDiscovered, 1) == 1)
        {
            return;
        }

        _multicastDnsService.VrcClientDiscovered -= FirstClientDiscovered;

        try
        {
            LogOSCQueryDetectedSettingPortNegotiation(_logger, _multicastDnsService.VrchatClientEndpoint);

            if (!IPAddress.TryParse(_oscTarget.DestinationAddress, out IPAddress? destination))
            {
                LogOscAddressNotAnIp(_logger, _oscTarget.DestinationAddress);
                destination = IPAddress.Loopback;
            }

            IPEndPoint? recvEndpoint = _recvService.UpdateTarget(new IPEndPoint(destination, 0))
                ?? _recvService.UpdateTarget(new IPEndPoint(destination, _oscTarget.InPort));
            if (recvEndpoint == null)
            {
                LogOscListenerUnavailable(_logger);
                ResetDiscoverySubscription();
                return;
            }

            string randomServiceSuffix = Utils.GetRandomChars(6);
            _httpHandler.SetAppName("VRCFT-" + randomServiceSuffix);
            if (!TryBindHttpHandler(recvEndpoint.Port, out int httpPort))
            {
                LogOscListenerUnavailable(_logger);
                ResetDiscoverySubscription();
                return;
            }

            _httpHandler.HostInfoQueried += HandleNewAvatarWrapper;
            _multicastDnsService.Advertise("_oscjson._tcp", new AdvertisedService("VRCFT-" + randomServiceSuffix, httpPort, IPAddress.Loopback));
            _multicastDnsService.Advertise("_osc._udp", new AdvertisedService("VRCFT-" + randomServiceSuffix, recvEndpoint.Port, recvEndpoint.Address));

            await HandleNewAvatarAsync(newId: null, _lifetime).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            return;
        }
        catch (Exception ex) when (ex is HttpListenerException or SocketException or InvalidOperationException or HttpRequestException)
        {
            LogFailedLoadAvatarConfiguration(_logger, ex);
            ResetDiscoverySubscription();
        }
    }

    private bool TryBindHttpHandler(int recvPort, out int httpPort)
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            httpPort = Utils.GetRandomFreePort();
            try
            {
                _httpHandler.BindTo(new Uri($"http://127.0.0.1:{httpPort}/"), recvPort);
                return true;
            }
            catch (Exception ex) when (ex is HttpListenerException or SocketException)
            {
                if (attempt == 4)
                {
                    LogFailedLoadAvatarConfiguration(_logger, ex);
                }
            }
        }

        httpPort = 0;
        return false;
    }

    private void ResetDiscoverySubscription()
    {
        Interlocked.Exchange(ref _clientDiscovered, 0);
        if (!_lifetime.IsCancellationRequested && Volatile.Read(ref _disposed) == 0)
        {
            _multicastDnsService.VrcClientDiscovered += FirstClientDiscovered;
        }
    }

    private void OnCapabilitiesPublished(object? sender, SignalCapabilityEventArgs e)
    {
        if (Volatile.Read(ref _support) != null)
        {
            _dispatcherService.Run(RefreshGapReport);
        }
    }

    private void BeginGapReport(AvatarParameterSnapshot avatar)
    {
        Volatile.Write(ref _support, AvatarSupport.From(avatar));
        _previousGapReport = null;
        _gapLogged = false;
        RefreshGapReport();
    }

    private void RefreshGapReport()
    {
        AvatarSupport? support = _support;
        if (support == null)
        {
            return;
        }

        var report = AvatarGapReport.Build(_capabilities.Snapshot, support, CurrentFillRoutes());
        if (!report.SameAs(GapReport))
        {
            GapReport = report;
        }

        bool settled = report.SameAs(_previousGapReport);
        _previousGapReport = report;
        if (settled && !_gapLogged && report.AbsentCount > 0)
        {
            _gapLogged = true;
            string missing = report.Describe(AvatarGapStatus.Missing);
            string filled = report.Describe(AvatarGapStatus.Filled);
            LogAvatarMissingShapes(_logger, report.AbsentCount, missing.Length == 0 ? "none" : missing, filled.Length == 0 ? "none" : filled);
        }
    }

    private static IReadOnlyList<SignalRoute> CurrentFillRoutes()
    {
        UnifiedTrackingMutator mutator = TrackingOutput.Mutator;
        return mutator is { Enabled: true }
            ? mutator.Mutations.OfType<SignalFillIn>().FirstOrDefault()?.ActiveRoutes ?? []
            : [];
    }

    private async void HandleNewAvatarWrapper(object? sender, EventArgs e)
    {
        try
        {
            await HandleNewAvatarAsync(newId: null, _lifetime).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException)
        {
            return;
        }
        catch (Exception ex) when (ex is HttpRequestException or SocketException or InvalidOperationException)
        {
            LogFailedLoadAvatarConfiguration(_logger, ex);
        }
    }

    public Task StartAsync(CancellationToken cancellationToken) => _avatarPoll.StartAsync(cancellationToken);

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _stopping.CancelAsync().ConfigureAwait(false);
        Detach();
        await _avatarPoll.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    private void HandleNewMessage(OscMessage msg)
    {
        switch (msg.Address)
        {
            case "/avatar/change":
                if (msg.Value is string id && !string.IsNullOrWhiteSpace(id))
                {
                    _ = HandleNewAvatarAsync(id, _lifetime, reload: true);
                }

                break;
            case FullFaceTrackingAddress:
                if (msg.Value is bool fullFaceTracking)
                {
                    _ = HandleNewAvatarAsync(newId: null, _lifetime, fullFaceTracking);
                }

                break;
            case "/vrcft/settings/forceRelevant":
                if (msg.Value is bool relevancy)
                {
                    ParameterSenderService.AllParametersRelevant = relevancy;
                }

                break;
            case VoiceAddress:
                if (msg.Value is float level && VoiceActivity.SetLevel(level))
                {
                    LogVoiceLevelReceived(_logger);
                }

                break;
            case MuteSelfAddress:
                if (msg.Value is bool muted)
                {
                    VoiceActivity.SetMuted(muted);
                }

                break;
            default:
                break;
        }
    }

    partial void OnAvatarChanged(AvatarStatus value)
    {
        if (value.IsLoaded)
        {
            LogParametersLoaded(_logger, value.Counts.Total, value.Counts.Tracking, value.Counts.Legacy, value.Info.FullFaceTracking);
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "OSC Service Initializing")]
    private static partial void LogOscServiceInitializing(ILogger logger);

    [LoggerMessage(Level = LogLevel.Debug, Message = "OSC Service Initialized")]
    private static partial void LogOscServiceInitialized(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "OSCQuery detected at {VrchatClientEndpoint}. Setting port negotiation to autopilot.")]
    private static partial void LogOSCQueryDetectedSettingPortNegotiation(ILogger logger, IPEndPoint? vrchatClientEndpoint);

    [LoggerMessage(Level = LogLevel.Error, Message = "Cannot advertise OSC input because no port could be opened.")]
    private static partial void LogOscListenerUnavailable(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "OSC address {Address} isn't an IP address; using 127.0.0.1 for OSCQuery")]
    private static partial void LogOscAddressNotAnIp(ILogger logger, string? address);

    [LoggerMessage(Level = LogLevel.Information, Message = "Avatar lacks {Count} tracked shapes. Missing: {Missing}. Filled in: {Filled}.")]
    private static partial void LogAvatarMissingShapes(ILogger logger, int count, string missing, string filled);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to load the avatar configuration")]
    private static partial void LogFailedLoadAvatarConfiguration(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug, Message = "diag.avatar poll of {Endpoint} recovered")]
    private static partial void LogDiagAvatarPollRecovered(ILogger logger, IPEndPoint endpoint);

    [LoggerMessage(Level = LogLevel.Debug, Message = "diag.avatar poll of {Endpoint} failed: {Message}")]
    private static partial void LogDiagAvatarPollFailed(ILogger logger, IPEndPoint endpoint, string message);

    [LoggerMessage(Level = LogLevel.Information, Message = "Avatar has {Total} parameters, including {Tracking} tracking inputs ({Legacy} legacy). VRChat face tracking: {Native}.")]
    private static partial void LogParametersLoaded(ILogger logger, int total, int tracking, int legacy, bool native);

    [LoggerMessage(Level = LogLevel.Information, Message = "Receiving the voice level from VRChat")]
    private static partial void LogVoiceLevelReceived(ILogger logger);
}
