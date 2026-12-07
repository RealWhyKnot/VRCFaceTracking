using System.Buffers;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using VRCFaceTracking.Core.Sandboxing.Ipc;

namespace VRCFaceTracking.Core.Sandboxing;


public class UdpFullDuplex : IDisposable
{
    private const int SioUdpConnReset = -1744830452;
    private const int EthernetFrameSize = 1500;
    internal const int ReceiveTimeoutMs = 250;

    public int Port
    {
        get;
    }

    private readonly Lock _callbackLock;

    protected UdpClient ReceivingUdpClient { get; }
    private readonly ManualResetEvent _closingEvent;
    protected bool IsConnected { get; set; }
    protected SimpleEventBus EventBus { get; } = new();
    private readonly Thread _receiveThread;
    private readonly CancellationTokenSource _cts = new();
    private readonly ConcurrentDictionary<int, SocketAddress> _loopbackAddresses = new();
    private bool _disposed;
    public int Mtu { get; } = EthernetFrameSize;

    public UdpFullDuplex(int port, int[]? reservedPorts = null)
    {
        _closingEvent = new ManualResetEvent(initialState: false);
        _callbackLock = new Lock();

        UdpClient? client = null;
        for (int i = 0; i < 10; i++)
        {
            try
            {
                client = new UdpClient(new IPEndPoint(IPAddress.Loopback, port));
                if (OperatingSystem.IsWindows())
                {
                    client.Client.IOControl((IOControlCode)SioUdpConnReset, [0, 0, 0, 0], optionOutValue: null);
                }
                client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, optionValue: true);

                bool isReservedPort = false;
                if (reservedPorts != null)
                {
                    int boundPort = LocalPortOf(client);
                    for (int j = 0; j < reservedPorts.Length; j++)
                    {
                        if (boundPort == reservedPorts[j])
                        {
                            isReservedPort = true;
                            break;
                        }
                    }
                }
                if (isReservedPort)
                {
                    client.Close();
                    client = null;
                    continue;
                }

                break;
            }
            catch (SocketException) when (i < 9)
            {
                Thread.Sleep(5);
            }
        }

        ReceivingUdpClient = client ?? throw new InvalidOperationException("Failed to bind a UDP port outside the reserved set after 10 attempts.");
        Port = LocalPortOf(client);

        ReceivingUdpClient.Client.ReceiveTimeout = ReceiveTimeoutMs;
        ReceivingUdpClient.Client.SendTimeout = 10;
        Mtu = 8192;
        ReceivingUdpClient.Client.ReceiveBufferSize = 1024 * 1024;

        _receiveThread = new Thread(Listen)
        {
            IsBackground = true,
            Name = "IPC Receive",
        };
        _receiveThread.Start();
    }

    private static int LocalPortOf(UdpClient client) => client.Client.LocalEndPoint is IPEndPoint local ? local.Port : 0;

    private void Listen()
    {
        Socket socket = ReceivingUdpClient.Client;
        byte[] receiveBuffer = new byte[65536];
        var remoteAddress = new SocketAddress(AddressFamily.InterNetwork);
        while (!_cts.IsCancellationRequested)
        {
            int received;
            try
            {
                received = socket.ReceiveFrom(receiveBuffer.AsSpan(), SocketFlags.None, remoteAddress);
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException e) when (e.SocketErrorCode == SocketError.TimedOut)
            {
                continue;
            }
            catch (SocketException e)
            {
                OnReceiveError(e);
                continue;
            }

            if (received > 0)
            {
                int remotePort = remoteAddress.Size >= 4 ? (remoteAddress[2] << 8) | remoteAddress[3] : 0;
                OnBytesReceived(receiveBuffer.AsSpan(0, received), remotePort);
            }
        }
    }

    protected bool IsClosing => _disposed || _cts.IsCancellationRequested;

    internal static bool IsExpectedShutdownError(SocketError code, bool closing) => closing && code == SocketError.Interrupted;

    public void Close()
    {
        _cts.Cancel();
        lock (_callbackLock)
        {
            ReceivingUdpClient?.Close();
        }

        _receiveThread.Join(TimeSpan.FromSeconds(1));
    }

    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (disposing)
        {
            Close();
            _cts.Dispose();
            _closingEvent.Dispose();
        }
    }

    private SocketAddress GetLoopbackAddress(int port) =>
        _loopbackAddresses.GetOrAdd(port, static p => new IPEndPoint(IPAddress.Loopback, p).Serialize());

    private void SendRaw(ReadOnlySpan<byte> message, IPEndPoint remoteEndpoint) =>
        ReceivingUdpClient.Client.SendTo(message, SocketFlags.None, remoteEndpoint);

    private void SendRaw(ReadOnlySpan<byte> message, SocketAddress remoteAddress) =>
        ReceivingUdpClient.Client.SendTo(message, SocketFlags.None, remoteAddress);

    private void SendChunked(ReadOnlySpan<byte> packetData, IPEndPoint remoteEndpoint) =>
        SendChunked(packetData, remoteEndpoint, remoteAddress: null);

    private void SendChunked(ReadOnlySpan<byte> packetData, SocketAddress remoteAddress) =>
        SendChunked(packetData, remoteEndpoint: null, remoteAddress);

    private void SendChunked(ReadOnlySpan<byte> packetData, IPEndPoint? remoteEndpoint, SocketAddress? remoteAddress)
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
                ReadOnlySpan<byte> chunk = chunkBuffer.AsSpan(0, written);
                if (remoteEndpoint != null)
                {
                    SendRaw(chunk, remoteEndpoint);
                }
                else
                {
                    SendRaw(chunk, remoteAddress!);
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunkBuffer);
        }
    }

    public void SendData(in IpcPacket packet, in IPEndPoint remoteEndpoint)
    {
        if (IsConnected || packet.GetPacketType() == IpcPacket.PacketType.Handshake)
        {
            byte[] packetData = packet.GetBytes();
            if (packetData.Length > Mtu)
            {
                SendChunked(packetData, remoteEndpoint);
            }
            else
            {
                SendRaw(packetData, remoteEndpoint);
            }
        }
        else
        {
            EventBus.Push(packet);
        }
    }

    public void SendData(in IpcPacket packet, in int remotePort)
    {
        if (IsConnected || packet.GetPacketType() == IpcPacket.PacketType.Handshake)
        {
            byte[] packetData = packet.GetBytes();
            SocketAddress remoteAddress = GetLoopbackAddress(remotePort);
            if (packetData.Length > Mtu)
            {
                SendChunked(packetData, remoteAddress);
            }
            else
            {
                SendRaw(packetData, remoteAddress);
            }
        }
        else
        {
            EventBus.Push(packet);
        }
    }

    protected virtual void OnBytesReceived(ReadOnlySpan<byte> data, int remotePort)
    {
        byte[] copy = data.ToArray();
        var endpoint = new IPEndPoint(IPAddress.Loopback, remotePort);
        OnBytesReceived(in copy, in endpoint);
    }

    public virtual void OnBytesReceived(in byte[] data, in IPEndPoint endpoint)
    {
    }

    protected virtual void OnReceiveError(SocketException ex)
    {
    }
}
