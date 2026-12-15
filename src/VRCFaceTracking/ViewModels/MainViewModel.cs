using System.Diagnostics;
using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using VRCFaceTracking.Core.Contracts.Services;
using VRCFaceTracking.Core.Params.Data;
using VRCFaceTracking.Core.Services;
using VRCFaceTracking.Helpers;
using VRCFaceTracking.Strings;

namespace VRCFaceTracking.ViewModels;

internal sealed partial class MainViewModel : ObservableRecipient
{
    public ILibManager LibManager
    {
        get;
    }
    public OscQueryService ParameterOutputService
    {
        get;
    }
    public OscRecvService OscRecvService
    {
        get;
    }
    public OscSendService OscSendService
    {
        get;
    }
    private readonly ExternalOscInputService _externalInput;
    private const int LiveIntervalMs = 50;
    private const int StatusEvery = 10;

    private readonly IModuleDataService _moduleDataService;
    private readonly UnifiedTrackingMutator _mutator;
    private readonly ExternalTrackerDetector _externalTrackers;
    private readonly DispatcherTimer _liveTimer;
    private int _liveTick;
    private int _checkingModules;

    private static readonly System.Text.CompositeFormat ConnectedFormat = System.Text.CompositeFormat.Parse(Resources.HomeOsc_Connected);

    private static readonly System.Text.CompositeFormat ReceivingFormat = System.Text.CompositeFormat.Parse(Resources.HomeOsc_InputOnly);
    private static readonly System.Text.CompositeFormat SendingFormat = System.Text.CompositeFormat.Parse(Resources.HomeOsc_OutputOnly);
    private long _rateStart;
    private int _messagesRecvd;
    [ObservableProperty] private int _messagesInPerSec;

    private int _messagesSent;
    [ObservableProperty] private int _messagesOutPerSec;

    [ObservableProperty] private bool _noModulesInstalled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InputNoticeTitle), nameof(InputNoticeMessage))]
    private string _externalStatus = string.Empty;

    public string InputNoticeTitle => ExternalStatus.Length > 0 ? Resources.ExternalOsc_Label : Resources.no_modules_installed_warning_Title;
    public string InputNoticeMessage => ExternalStatus.Length > 0 ? ExternalStatus : Resources.no_modules_installed_warning_Description;

    [ObservableProperty] private string _connectionText = Resources.HomeOsc_NotConnected;

    private readonly DispatcherTimer _msgCounterTimer;

    public MainViewModel(
        ILibManager libManager,
        OscQueryService parameterOutputService,
        IModuleDataService moduleDataService,
        ExternalOscInputService externalInput,
        OscRecvService oscRecvService,
        OscSendService oscSendService,
        UnifiedTrackingMutator mutator,
        ExternalTrackerDetector externalTrackers
        )
    {
        LibManager = libManager;
        ParameterOutputService = parameterOutputService;
        _externalInput = externalInput;
        OscRecvService = oscRecvService;
        OscSendService = oscSendService;
        _moduleDataService = moduleDataService;
        _mutator = mutator;
        _externalTrackers = externalTrackers;
        Tracking = new HomeTrackingViewModel();
        Cameras = new CameraStreamsViewModel(libManager.SendCameraControl, pauseWhenBlurred: true, asyncRaw: true);
        _liveTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(LiveIntervalMs) };
        _liveTimer.Tick += (_, _) => OnLiveTick();
        RefreshConnection();
        _msgCounterTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _msgCounterTimer.Tick += (_, _) => RefreshRates();
    }

    public HomeTrackingViewModel Tracking
    {
        get;
    }

    public CameraStreamsViewModel Cameras
    {
        get;
    }

    public bool IsLive => _liveTimer.IsEnabled;

    public void Start()
    {
        if (_liveTimer.IsEnabled)
        {
            return;
        }

        ResetRates();
        OscRecvService.OnMessagesReceived += MessageReceived;
        OscSendService.OnMessagesDispatched += MessageDispatched;
        LibManager.SetImageStreamEnabled(enabled: true);
        _liveTick = 0;
        RefreshStatus();
        RefreshCameras();
        _msgCounterTimer.Start();
        _liveTimer.Start();
    }

    public void Stop()
    {
        _msgCounterTimer.Stop();
        if (!_liveTimer.IsEnabled)
        {
            return;
        }

        _liveTimer.Stop();
        OscRecvService.OnMessagesReceived -= MessageReceived;
        OscSendService.OnMessagesDispatched -= MessageDispatched;
        ResetRates();
        LibManager.SetImageStreamEnabled(enabled: false);
        Cameras.Reset();
    }

    public void RefreshStatus()
    {
        RefreshConnection();
        ExternalStatus = _externalInput.Settings.Enabled ? TrackingText.Describe(_externalInput) : string.Empty;
        _externalTrackers.Poll();
        Tracking.Refresh(LibManager.GetOwnershipSnapshot(), _mutator.Activity, ParameterOutputService.GapReport, _externalTrackers.Current);
    }

    public void RefreshCameras() => Cameras.Refresh(LibManager.CameraStreams);

    private void OnLiveTick()
    {
        if (++_liveTick >= StatusEvery)
        {
            _liveTick = 0;
            RefreshStatus();
        }

        RefreshCameras();
    }

    private void RefreshConnection()
    {
        ConnectionText = (OscRecvService.ListeningPort, OscSendService.Destination) switch
        {
            ({ } input, { } output) => string.Format(CultureInfo.CurrentCulture, ConnectedFormat, input, output.Address, output.Port),
            ({ } input, null) => string.Format(CultureInfo.CurrentCulture, ReceivingFormat, input),
            (null, { } output) => string.Format(CultureInfo.CurrentCulture, SendingFormat, output.Address, output.Port),
            _ => Resources.HomeOsc_NotConnected,
        };
    }

    private void ResetRates()
    {
        _rateStart = Stopwatch.GetTimestamp();
        Interlocked.Exchange(ref _messagesRecvd, 0);
        Interlocked.Exchange(ref _messagesSent, 0);
        MessagesInPerSec = 0;
        MessagesOutPerSec = 0;
    }

    private void RefreshRates()
    {
        long now = Stopwatch.GetTimestamp();
        double seconds = Stopwatch.GetElapsedTime(_rateStart, now).TotalSeconds;
        if (seconds <= 0)
        {
            return;
        }

        _rateStart = now;
        MessagesInPerSec = (int)Math.Round(Interlocked.Exchange(ref _messagesRecvd, 0) / seconds);
        MessagesOutPerSec = (int)Math.Round(Interlocked.Exchange(ref _messagesSent, 0) / seconds);
    }

    public void OnNavigatedTo()
    {
        if (Interlocked.CompareExchange(ref _checkingModules, 1, 0) != 0)
        {
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                bool noModules = !_moduleDataService.GetInstalledModules().Any()
                    && !_moduleDataService.GetLegacyModules().Any();
                Dispatcher.UIThread.Post(() => NoModulesInstalled = noModules);
            }
            finally
            {
                Volatile.Write(ref _checkingModules, 0);
            }
        });
    }

    private void MessageReceived(int msgCount) => Interlocked.Add(ref _messagesRecvd, msgCount);
    private void MessageDispatched(int msgCount) => Interlocked.Add(ref _messagesSent, msgCount);
}
