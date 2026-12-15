using System.ComponentModel;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using VRCFaceTracking.Core.Contracts;
using VRCFaceTracking.Core.Models;
using VRCFaceTracking.Core.Osc;

namespace VRCFaceTracking.Core.Services;

public sealed partial class OscSendService : IDisposable
{
    private readonly ILogger<OscSendService> _logger;
    private readonly IOscTarget _oscTarget;

    private readonly Lock _targetLock = new();
    private Socket? _sendSocket;
    private bool _disposed;

    public IPEndPoint? Destination
    {
        get
        {
            lock (_targetLock)
            {
                return _sendSocket?.RemoteEndPoint as IPEndPoint;
            }
        }
    }

    private readonly byte[] _sendBuffer = new byte[4096];

    public Action<int>? OnMessagesDispatched { get; set; }

    public OscSendService(
        ILogger<OscSendService> logger,
        IOscTarget oscTarget
    )
    {
        _logger = logger;
        _oscTarget = oscTarget;

        _oscTarget.PropertyChanged += TargetChanged;
        ConnectIfValid();
    }

    public void Dispose()
    {
        lock (_targetLock)
        {
            _disposed = true;
            _oscTarget.PropertyChanged -= TargetChanged;
            Interlocked.Exchange(ref _sendSocket, value: null)?.Dispose();
        }
    }

    private void TargetChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(IOscTarget.OutPort) or nameof(IOscTarget.DestinationAddress))
        {
            ConnectIfValid();
        }
    }

    private void ConnectIfValid()
    {
        lock (_targetLock)
        {
            if (_disposed || !OscTarget.TryEndpoint(_oscTarget.DestinationAddress, _oscTarget.OutPort, out IPEndPoint? endpoint))
            {
                return;
            }

            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            try
            {
                socket.Connect(endpoint);
            }
            catch (SocketException ex)
            {
                socket.Dispose();
                LogFailedBindSenderEndpoint(_logger, endpoint, ex.Message);
                return;
            }

            Interlocked.Exchange(ref _sendSocket, socket)?.Dispose();
            _oscTarget.IsConnected = true;
        }
    }

    public void Send(IReadOnlyList<OscMessage> messages)
    {
        Socket? socket = Volatile.Read(ref _sendSocket);
        if (socket == null || messages.Count == 0)
        {
            return;
        }

        int sent = 0;
        try
        {
            int index = 0;
            while (index < messages.Count)
            {
                int lastIndex = index;
                int length = OscCodec.EncodeBundle(_sendBuffer, messages, ref index);
                if (index <= lastIndex)
                {
                    LogOscMessageTooLargeEncode(_logger, lastIndex, messages.Count);
                    index = lastIndex + 1;
                    continue;
                }

                if (length <= 0)
                {
                    LogOscBundleEncodingFailedMessage(_logger, index, messages.Count);
                    break;
                }

                socket.Send(_sendBuffer.AsSpan(0, length), SocketFlags.None);
                sent += index - lastIndex;
            }
        }
        finally
        {
            if (sent > 0)
            {
                OnMessagesDispatched?.Invoke(sent);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to bind to sender endpoint: {Endpoint}. {ErrorMessage}")]
    private static partial void LogFailedBindSenderEndpoint(ILogger logger, IPEndPoint endpoint, string errorMessage);

    [LoggerMessage(Level = LogLevel.Error, Message = "OSC message {Index} of {Count} is too large to encode; skipping it")]
    private static partial void LogOscMessageTooLargeEncode(ILogger logger, int index, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "OSC bundle encoding failed at message {Index} of {Count}")]
    private static partial void LogOscBundleEncodingFailedMessage(ILogger logger, int index, int count);
}
