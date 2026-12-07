using System.Buffers;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using VRCFaceTracking.Core.Sandboxing.Ipc;

namespace VRCFaceTracking.Core.Sandboxing;

public sealed partial class VrcftSandboxServer : UdpFullDuplex
{
    private readonly ILogger<VrcftSandboxServer> _logger;
    private readonly ReplyUpdatePacket _reusableReplyUpdate = new();
    public OnPacketReceived? OnPacketReceived { get; set; }
    public VrcftSandboxServer(ILoggerFactory factory, int[] reservedPorts) : base(0, reservedPorts)
    {
        _logger = factory.CreateLogger<VrcftSandboxServer>();

        LogStartingSandboxHostPort(_logger, Port);
        IsConnected = true;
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
        if (!VrcftPacketDecoder.TryReadPacketType(data, out IpcPacket.PacketType packetType))
        {
            return;
        }

        if (packetType == IpcPacket.PacketType.ReplyUpdate)
        {
            OnPacketReceived? callback = OnPacketReceived;
            if (callback != null && _reusableReplyUpdate.TryDecode(data))
            {
                IpcPacket reply = _reusableReplyUpdate;
                callback(in reply, in remotePort);
            }

            return;
        }

        if (packetType == IpcPacket.PacketType.SplitPacketChunk)
        {
            if (OnPacketReceived == null)
            {
                return;
            }

            PartialPacket.DecodePacketToRented(data, out byte[]? rented, out int length, remotePort);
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

        if (packet.GetPacketType() == IpcPacket.PacketType.Handshake)
        {
            var handshakePacket = (HandshakePacket)packet;
            if (handshakePacket.IsValid)
            {
                LogReceivedHandshakePortSendingAck(_logger, remotePort);
                SendData(in packet, in remotePort);
            }
        }

        OnPacketReceived? callback = OnPacketReceived;
        if (callback != null && packet.GetPacketType() != IpcPacket.PacketType.SplitPacketChunk)
        {
            callback(in packet, in remotePort);
        }
    }

    public override void OnBytesReceived(in byte[] data, in IPEndPoint endpoint) =>
        OnBytesReceived(data.AsSpan(), endpoint.Port);

    [LoggerMessage(Level = LogLevel.Information, Message = "Starting sandbox host on port {Port}...")]
    private static partial void LogStartingSandboxHostPort(ILogger logger, int port);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Sandbox socket receive interrupted during shutdown")]
    private static partial void LogSandboxReceiveInterrupted(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sandbox socket receive failed ({Error})")]
    private static partial void LogSandboxReceiveFailed(ILogger logger, SocketError error);

    [LoggerMessage(Level = LogLevel.Information, Message = "Received handshake from port {EndpointPort}. Sending ACK...")]
    private static partial void LogReceivedHandshakePortSendingAck(ILogger logger, int endpointPort);
}
