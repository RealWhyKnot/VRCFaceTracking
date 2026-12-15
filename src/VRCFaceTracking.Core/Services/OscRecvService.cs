using System.ComponentModel;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using VRCFaceTracking.Core.Contracts;
using VRCFaceTracking.Core.Contracts.Services;
using VRCFaceTracking.Core.Models;
using VRCFaceTracking.Core.Osc;
using VRCFaceTracking.Core.Validation;

namespace VRCFaceTracking.Core.Services;

public sealed partial class OscRecvService : BackgroundService
{
    private readonly ILogger<OscRecvService> _logger;
    private readonly IOscTarget _oscTarget;
    private readonly ILocalSettingsService _settingsService;

    private const int SioUdpConnReset = -1744830452;
    private const int ReceiveTimeoutMs = 250;
    private const int MaxDatagramSize = 65536;
    private const int MaxBundleDepth = 8;

    private static readonly ValidIpAddressAttribute AddressValidator = new();

    private readonly Lock _targetLock = new();
    private volatile Socket? _recvSocket;
    private bool _disposed;

    public int? ListeningPort
    {
        get
        {
            lock (_targetLock)
            {
                return (_recvSocket?.LocalEndPoint as IPEndPoint)?.Port;
            }
        }
    }

    private readonly byte[] _recvBuffer = new byte[MaxDatagramSize];

    private CancellationToken _stoppingToken;

    public Action<OscMessage>? OnMessageReceived { get; set; }
    public Action<int>? OnMessagesReceived { get; set; }

    private readonly HashSet<string> _handledAddresses = new(StringComparer.Ordinal);
    private byte[][] _handledAddressBytes = [];

    public void HandleAddress(string address)
    {
        if (_handledAddresses.Add(address))
        {
            _handledAddressBytes = [.. _handledAddresses.Select(Encoding.UTF8.GetBytes)];
        }
    }

    private bool IsHandled(ReadOnlySpan<byte> datagram)
    {
        foreach (byte[] address in _handledAddressBytes)
        {
            if (OscCodec.AddressMatches(datagram, address))
            {
                return true;
            }
        }

        return false;
    }

    public OscRecvService(
        ILogger<OscRecvService> logger,
        IOscTarget oscTarget,
        ILocalSettingsService settingsService
    )
    {
        _logger = logger;
        _oscTarget = oscTarget;
        _settingsService = settingsService;

        _oscTarget.PropertyChanged += TargetChanged;
    }

    private void TargetChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is not (nameof(IOscTarget.InPort) or nameof(IOscTarget.DestinationAddress)))
        {
            return;
        }

        if (!AddressValidator.IsValid(_oscTarget.DestinationAddress))
        {
            _oscTarget.DestinationAddress = OscTarget.DefaultDestinationAddress;
            return;
        }

        if (OscTarget.TryEndpoint(_oscTarget.DestinationAddress, _oscTarget.InPort, out IPEndPoint? endpoint))
        {
            UpdateTarget(endpoint);
        }
    }

    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await _settingsService.LoadAsync(_oscTarget, cancellationToken).ConfigureAwait(false);

        if (_recvSocket == null && OscTarget.TryEndpoint(_oscTarget.DestinationAddress, _oscTarget.InPort, out IPEndPoint? endpoint))
        {
            UpdateTarget(endpoint);
        }

        await base.StartAsync(cancellationToken).ConfigureAwait(false);
    }

    public IPEndPoint? UpdateTarget(IPEndPoint endpoint)
    {
        if (!IPAddress.IsLoopback(endpoint.Address))
        {
            IPAddress? local = LocalAddressFor(endpoint.Address);
            if (local == null)
            {
                LogNoLocalAddressCanReach(_logger, endpoint.Address);
                return null;
            }

            endpoint = new IPEndPoint(local, endpoint.Port);
        }

        lock (_targetLock)
        {
            if (_disposed)
            {
                return null;
            }

            LogUpdatingOscRecvTarget(_logger, endpoint);
            _recvSocket?.Dispose();
            _recvSocket = null;
            _oscTarget.IsConnected = false;
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp)
            {
                ReceiveTimeout = ReceiveTimeoutMs,
            };
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    socket.IOControl((IOControlCode)SioUdpConnReset, [0, 0, 0, 0], optionOutValue: null);
                }

                socket.Bind(endpoint);
                var bound = (IPEndPoint)socket.LocalEndPoint!;
                _recvSocket = socket;
                _oscTarget.IsConnected = true;
                LogSuccessfullyConnectedRemoteEndpoint(_logger, bound);
                return bound;
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
            {
                socket.Dispose();
                LogCouldNotBindRecvEndpoint(_logger, endpoint, ex.Message);
                return null;
            }
        }
    }

    public override void Dispose()
    {
        lock (_targetLock)
        {
            _disposed = true;
            _oscTarget.PropertyChanged -= TargetChanged;
            _recvSocket?.Dispose();
            _recvSocket = null;
        }

        base.Dispose();
    }

    private static IPAddress? LocalAddressFor(IPAddress destination)
    {
        try
        {
            using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            probe.Connect(destination, 9);
            return (probe.LocalEndPoint as IPEndPoint)?.Address;
        }
        catch (SocketException)
        {
            return null;
        }
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _stoppingToken = stoppingToken;

        var completion = new TaskCompletionSource();
        var thread = new Thread(() =>
        {
            try
            {
                ReceiveLoop();
            }
            finally
            {
                completion.TrySetResult();
            }
        })
        {
            IsBackground = true,
            Name = "OSC Receive",
        };
        thread.Start();
        return completion.Task;
    }

    private void ReceiveLoop()
    {
        while (!_stoppingToken.IsCancellationRequested)
        {
            try
            {
                Socket? socket = _recvSocket;
                if (socket is not { IsBound: true })
                {
                    Thread.Sleep(50);
                    continue;
                }

                int bytesReceived;
                try
                {
                    bytesReceived = socket.Receive(_recvBuffer, SocketFlags.None);
                }
                catch (SocketException ex) when (ex.SocketErrorCode is SocketError.TimedOut or SocketError.ConnectionReset)
                {
                    continue;
                }

                int messages = Dispatch(0, bytesReceived, depth: 0);
                if (messages > 0)
                {
                    OnMessagesReceived?.Invoke(messages);
                }
            }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException
                or SocketException { SocketErrorCode: SocketError.OperationAborted or SocketError.Interrupted })
            {
                Thread.Sleep(50);
            }
            catch (SocketException e)
            {
                LogErrorEncounteredOscReceiveThread(_logger, e);
                Thread.Sleep(500);
            }
        }
    }

    private int Dispatch(int start, int end, int depth)
    {
        ReadOnlySpan<byte> datagram = _recvBuffer.AsSpan(start, end - start);
        if (OscCodec.IsBundle(datagram))
        {
            if (depth >= MaxBundleDepth)
            {
                return 0;
            }

            int count = 0;
            int pos = start + OscCodec.BundleHeaderSize;
            while (OscCodec.TryReadBundleElement(_recvBuffer.AsSpan(0, end), ref pos, out int elementStart, out int elementEnd))
            {
                count += Dispatch(elementStart, elementEnd, depth + 1);
            }

            return count;
        }

        if (!IsHandled(datagram))
        {
            return OscCodec.IsMessage(datagram) ? 1 : 0;
        }

        int offset = start;
        if (!OscCodec.TryParse(_recvBuffer, end, ref offset, out OscMessage? message))
        {
            return 0;
        }

        OnMessageReceived?.Invoke(message);
        return 1;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "No local address can reach {Address}; keeping the current recv target")]
    private static partial void LogNoLocalAddressCanReach(ILogger logger, IPAddress address);

    [LoggerMessage(Level = LogLevel.Information, Message = "Updating osc recv target to {Endpoint}")]
    private static partial void LogUpdatingOscRecvTarget(ILogger logger, IPEndPoint endpoint);

    [LoggerMessage(Level = LogLevel.Information, Message = "Successfully connected to remote endpoint at {LocalEndPoint}")]
    private static partial void LogSuccessfullyConnectedRemoteEndpoint(ILogger logger, EndPoint? localEndPoint);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not bind to recv endpoint: {Endpoint}. {ErrorMessage}")]
    private static partial void LogCouldNotBindRecvEndpoint(ILogger logger, IPEndPoint endpoint, string errorMessage);

    [LoggerMessage(Level = LogLevel.Error, Message = "Error encountered in OSC Receive thread")]
    private static partial void LogErrorEncounteredOscReceiveThread(ILogger logger, Exception exception);
}
