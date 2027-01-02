using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using VRCFaceTracking.Core.Sandboxing.Ipc;

namespace VRCFaceTracking.Core.Sandboxing;

public sealed partial class VrcftSandboxClient : UdpFullDuplex
{
    private readonly IPEndPoint _serverEndpoint;
    private readonly SocketAddress _serverAddress;
    private readonly ILogger<VrcftSandboxClient> _logger;
    private readonly EventUpdatePacket _reusableEventUpdate = new();
    private byte[] _authToken = new byte[HandshakePacket.TokenLength];
    private string _modulePath = string.Empty;

    public bool IsHandshakeComplete => IsConnected;
    public OnPacketReceivedCallback? OnPacketReceivedCallback { get; set; }
    public VrcftSandboxClient(int portNumber,
        ILoggerFactory factory
        ) : base(0)
    {
        _logger = factory.CreateLogger<VrcftSandboxClient>();

        _serverEndpoint = new IPEndPoint(IPAddress.Loopback, portNumber);
        _serverAddress = _serverEndpoint.Serialize();

        LogStartingSandboxProcessPort(_logger, Port);
    }

    public void Connect(in string modulePath) => Connect(modulePath, new byte[HandshakePacket.TokenLength]);

    public void Connect(in string modulePath, byte[] authToken)
    {
        _modulePath = modulePath;
        _authToken = authToken is { Length: HandshakePacket.TokenLength }
            ? [.. authToken]
            : new byte[HandshakePacket.TokenLength];
        var handshakePkt = new HandshakePacket
        {
            ModulePath = _modulePath,
            AuthToken = _authToken,
        };
        LogAttemptingConnectServer(_logger);
        SendData(handshakePkt, _serverEndpoint);
    }

    public void RetryHandshakeIfPending()
    {
        if (IsConnected || string.IsNullOrEmpty(_modulePath))
        {
            return;
        }

        var handshakePkt = new HandshakePacket
        {
            ModulePath = _modulePath,
            AuthToken = _authToken,
        };
        SendData(handshakePkt, _serverEndpoint);
    }

    protected override void OnReceiveError(SocketException ex)
    {
        if (IsExpectedShutdownError(ex.SocketErrorCode, IsClosing))
        {
            LogSandboxReceiveInterrupted(_logger);
            return;
        }

        LogSandboxReceiveFailed(_logger, ex.SocketErrorCode);
    }

    protected override void OnBytesReceived(ReadOnlySpan<byte> data, int remotePort)
    {
        if (remotePort != _serverEndpoint.Port)
        {
            return;
        }

        if (!VrcftPacketDecoder.TryReadPacketType(data, out IpcPacket.PacketType packetType))
        {
            return;
        }

        if (packetType == IpcPacket.PacketType.EventUpdate)
        {
            OnPacketReceivedCallback? callback = OnPacketReceivedCallback;
            if (callback != null)
            {
                _reusableEventUpdate.SentTicks = data.Length >= 16 ? BinaryPrimitives.ReadInt64LittleEndian(data[8..]) : 0;
                IpcPacket update = _reusableEventUpdate;
                callback(in update);
            }

            return;
        }

        if (packetType == IpcPacket.PacketType.SplitPacketChunk)
        {
            if (OnPacketReceivedCallback == null)
            {
                return;
            }

            PartialPacket.DecodePacketToRented(data, out byte[]? rented, out int length);
            if (rented != null)
            {
                try
                {
                    HandleDecodedSpan(rented.AsSpan(0, length), remotePort);
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(rented);
                }
            }

            return;
        }

        HandleDecodedSpan(data, remotePort);
    }

    private void HandleDecodedSpan(ReadOnlySpan<byte> data, int remotePort)
    {
        if (!VrcftPacketDecoder.TryDecodeSpan(data, out IpcPacket? packet))
        {
            return;
        }

        OnPacketReceivedCallback? callback = OnPacketReceivedCallback;
        if (callback != null && packet.GetPacketType() is not (IpcPacket.PacketType.Unknown or IpcPacket.PacketType.SplitPacketChunk))
        {
            callback(in packet);
        }

        if (packet.GetPacketType() == IpcPacket.PacketType.Handshake)
        {
            var handshakePacket = (HandshakePacket)packet;
            if (handshakePacket.IsValid
                && handshakePacket.AuthToken.Length == HandshakePacket.TokenLength
                && CryptographicOperations.FixedTimeEquals(handshakePacket.AuthToken.Span, _authToken))
            {
                LogReceivedAckHostPortHandshake(_logger, remotePort);
                IsConnected = true;
                SendAllPendingPackets();
            }
        }
    }

    public override void OnBytesReceived(in byte[] data, in IPEndPoint endpoint) =>
        OnBytesReceived(data.AsSpan(), endpoint.Port);

    private const int ChunkSpacingMicroseconds = 50;

    private static void SpaceChunk(Action? onAfterChunk)
    {
        long target = Stopwatch.GetTimestamp()
            + (Stopwatch.Frequency * ChunkSpacingMicroseconds / 1_000_000L);
        onAfterChunk?.Invoke();
        while (Stopwatch.GetTimestamp() < target)
        {
            Thread.SpinWait(50);
        }
    }

    private void SendRaw(ReadOnlySpan<byte> message) =>
        ReceivingUdpClient.Client.SendTo(message, SocketFlags.None, _serverAddress);

    public void SendData(in IpcPacket packet) => SendData(in packet, onAfterChunk: null);

    public void SendData(in IpcPacket packet, Action? onAfterChunk)
    {
        if (IsConnected || packet.GetPacketType() == IpcPacket.PacketType.Handshake)
        {
            if (packet is ReplyUpdatePacket replyUpdate && ReplyUpdatePacket.WireSize <= Mtu)
            {
                byte[] rented = ArrayPool<byte>.Shared.Rent(ReplyUpdatePacket.WireSize);
                try
                {
                    int written = replyUpdate.WriteBytes(rented);
                    SendRaw(rented.AsSpan(0, written));
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(rented);
                }

                return;
            }

            byte[] packetData = packet.GetBytes();
            if (packetData.Length > Mtu)
            {
                SendChunked(packetData, onAfterChunk);
            }
            else
            {
                SendRaw(packetData);
            }
        }
        else
        {
            EventBus.Push(packet);
        }
    }

    private void SendChunked(ReadOnlySpan<byte> packetData, Action? onAfterChunk)
    {
        int effectiveMtu = PartialPacket.EffectiveMtu(Mtu);
        int maxPayload = PartialPacket.EffectiveChunkPayloadSize(Mtu);
        int chunkCount = PartialPacket.ChunkCount(packetData.Length, maxPayload);
        uint packetId = PartialPacket.NextPacketId();
        byte[] chunkBuffer = ArrayPool<byte>.Shared.Rent(effectiveMtu);
        try
        {
            int offset = 0;
            for (uint i = 0; i < (uint)chunkCount; i++)
            {
                int written = PartialPacket.WriteChunk(packetData, offset, packetId, i, isLast: i == (uint)(chunkCount - 1), maxPayload, chunkBuffer);
                offset += written - PartialPacket.HeaderSize;
                SendRaw(chunkBuffer.AsSpan(0, written));
                SpaceChunk(onAfterChunk);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunkBuffer);
        }
    }

    public void SendAllPendingPackets()
    {
        if (IsConnected)
        {
            while (EventBus.TryPop(out IpcPacket? pkt))
            {
                SendData(pkt);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Starting sandbox process on port {Port}...")]
    private static partial void LogStartingSandboxProcessPort(ILogger logger, int port);

    [LoggerMessage(Level = LogLevel.Information, Message = "Attempting to connect to server...")]
    private static partial void LogAttemptingConnectServer(ILogger logger);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Sandbox socket receive interrupted during shutdown")]
    private static partial void LogSandboxReceiveInterrupted(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sandbox socket receive failed ({Error})")]
    private static partial void LogSandboxReceiveFailed(ILogger logger, SocketError error);

    [LoggerMessage(Level = LogLevel.Information, Message = "Received ACK from host on port {EndpointPort}. Handshake done.")]
    private static partial void LogReceivedAckHostPortHandshake(ILogger logger, int endpointPort);
}
