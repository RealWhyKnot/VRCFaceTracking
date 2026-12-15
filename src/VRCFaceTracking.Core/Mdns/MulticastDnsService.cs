using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using VRCFaceTracking.Core.Mdns.Parsing;
using VRCFaceTracking.Core.Mdns.Types;

namespace VRCFaceTracking.Core.Mdns;

public sealed partial class MulticastDnsService : ObservableObject, IDisposable
{
    private static readonly IPAddress MulticastIp = IPAddress.Parse("224.0.0.251");
    private const int MulticastPort = 5353;
    private static readonly IPEndPoint MdnsEndpointIp4 = new(MulticastIp, MulticastPort);
    private readonly List<IPAddress> _localIpAddresses;
    private readonly ILogger<MulticastDnsService> _logger;

    private readonly Lock _lifetime = new();
    private readonly CancellationTokenSource _shutdown = new();
    private readonly Dictionary<IPAddress, UdpClient> _senders = [];
    private readonly ConcurrentDictionary<string, AdvertisedService> _services = new(StringComparer.Ordinal);
    private UdpClient? _receiver;
    private bool _disposed;

    public event EventHandler? VrcClientDiscovered;

    [ObservableProperty] private IPEndPoint? _vrchatClientEndpoint;

    private static List<NetworkInterface> GetIpv4NetInterfaces() => [.. NetworkInterface.GetAllNetworkInterfaces()
        .Where(net =>
            net.OperationalStatus == OperationalStatus.Up &&
            net.NetworkInterfaceType != NetworkInterfaceType.Loopback && (!OperatingSystem.IsWindows() || (
            net.SupportsMulticast &&
            net.GetIPProperties().MulticastAddresses.Count != 0)))];

    private static IPAddress? GetIpv4Address(NetworkInterface net) => net.GetIPProperties()
        .UnicastAddresses
        .Select(addr => addr.Address)
        .FirstOrDefault(addr => addr.AddressFamily == AddressFamily.InterNetwork);

    public MulticastDnsService(ILogger<MulticastDnsService> logger)
    {
        _logger = logger;

        _localIpAddresses = [.. GetIpv4NetInterfaces().Select(GetIpv4Address).OfType<IPAddress>().Distinct()];
    }

    public void Dispose()
    {
        lock (_lifetime)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _shutdown.Cancel();
            _receiver?.Dispose();
            foreach (UdpClient sender in _senders.Values)
            {
                sender.Dispose();
            }

            _shutdown.Dispose();
        }
    }

    private void StartListening()
    {
        lock (_lifetime)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_receiver != null)
            {
                return;
            }

            try
            {
                _receiver = Bind(IPAddress.Any);
            }
            catch (SocketException e)
            {
                LogMDNSCouldNotStartOSCQuery(_logger, e);
                return;
            }

            foreach (IPAddress address in _localIpAddresses)
            {
                try
                {
                    _receiver.JoinMulticastGroup(MulticastIp, address);
                    _senders.Add(address, Bind(address));
                }
                catch (SocketException e)
                {
                    LogSkippingMDNS(_logger, address, e.Message);
                }
            }

            _ = ListenAsync(_receiver, _shutdown.Token);
            foreach (UdpClient sender in _senders.Values)
            {
                _ = ListenAsync(sender, _shutdown.Token);
            }
        }
    }

    private static UdpClient Bind(IPAddress address)
    {
        var client = new UdpClient(AddressFamily.InterNetwork);
        try
        {
            client.Client.ExclusiveAddressUse = false;
            client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, optionValue: true);
            client.Client.Bind(new IPEndPoint(address, MulticastPort));
            if (!address.Equals(IPAddress.Any))
            {
                client.JoinMulticastGroup(MulticastIp, address);
                client.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastLoopback, optionValue: true);
            }

            return client;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private async Task ResolveDnsQueriesAsync(DnsPacket packet, IPEndPoint remoteEndpoint, CancellationToken cancellationToken)
    {
        if (packet.Opcode != 0 || VrchatClientEndpoint == null || remoteEndpoint.Port != MulticastPort)
        {
            return;
        }

        foreach (DnsQuestion question in packet.Questions)
        {
            if (question.Labels.Count != 3
                || !string.Equals(question.Labels[2], "local", StringComparison.Ordinal)
                || !_services.TryGetValue($"{question.Labels[0]}.{question.Labels[1]}", out AdvertisedService? service))
            {
                continue;
            }

            byte[] bytes = BuildServiceResponse(question, service).Serialize();
            foreach (KeyValuePair<IPAddress, UdpClient> sender in _senders)
            {
                await sender.Value.SendAsync(bytes, MdnsEndpointIp4, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static DnsPacket BuildServiceResponse(DnsQuestion question, AdvertisedService service)
    {
        var qualifiedServiceName = new List<string>
        {
            service.ServiceName,
            question.Labels[0],
            question.Labels[1],
            question.Labels[2],
        };

        var serviceName = new List<string>
        {
            service.ServiceName,
            question.Labels[0].Trim('_'),
            question.Labels[1].Trim('_'),
        };

        var txt = new TxtRecord { Text = ["txtvers=1"] };
        var srv = new SrvRecord
        {
            Port = (ushort)service.Port,
            Target = serviceName,
        };
        var aRecord = new ARecord { Address = service.Address };
        var ptrRecord = new PtrRecord
        {
            DomainLabels = qualifiedServiceName,
        };

        return new DnsPacket
        {
            IsConflict = true,
            Id = 0,
            Opcode = 0,
            IsResponse = true,
            ResponseCode = 0,
            IsTentative = false,
            IsTruncated = false,
            Questions = [],
            Answers = [new DnsResource(ptrRecord, question.Labels)],
            Authorities = [],
            Additionals =
            [
                new DnsResource(txt, qualifiedServiceName),
                new DnsResource(srv, qualifiedServiceName),
                new DnsResource(aRecord, serviceName),
            ],
        };
    }

    public async Task SendQueryAsync(string labels, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        StartListening();
        var dnsPacket = new DnsPacket();
        var dnsQuestion = new DnsQuestion([.. labels.Split('.')], 255, 1);
        dnsPacket.Questions = [dnsQuestion];
        dnsPacket.IsResponse = false;
        dnsPacket.Opcode = 0;
        dnsPacket.IsTruncated = false;

        byte[] bytes = dnsPacket.Serialize();
        foreach (KeyValuePair<IPAddress, UdpClient> sender in _senders)
        {
            try
            {
                await sender.Value.SendAsync(bytes, MdnsEndpointIp4, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException)
            {
                LogMDNSQuerySendFailed(_logger, sender.Key, e.Message);
            }
        }
    }

    internal void ResolveVrChatClient(DnsPacket packet, IPEndPoint remoteEndpoint)
    {
        if (!packet.IsResponse || packet.Answers.Length <= 0 || packet.Answers[0].Type != 12)
        {
            return;
        }

        if (packet.Answers[0].Data is not PtrRecord ptrRecord
            || ptrRecord.DomainLabels.Count != 4
            || (!ptrRecord.DomainLabels[0].StartsWith("VRChat-Client", StringComparison.Ordinal) && !ptrRecord.DomainLabels[0].StartsWith("ChilloutVR-GameClient", StringComparison.Ordinal)))
        {
            return;
        }

        if (packet.Answers[0].Labels.Count != 3
            || !string.Equals(packet.Answers[0].Labels[0], "_oscjson", StringComparison.Ordinal)
            || !string.Equals(packet.Answers[0].Labels[1], "_tcp", StringComparison.Ordinal)
            || !string.Equals(packet.Answers[0].Labels[2], "local", StringComparison.Ordinal))
        {
            return;
        }

        DnsResource? aRecord = packet.Additionals.FirstOrDefault(r => r.Type == 1);
        DnsResource? srvRecord = packet.Additionals.FirstOrDefault(r => r.Type == 33);
        if (aRecord == null || srvRecord == null)
        {
            return;
        }

        if (aRecord.Data is not ARecord vrChatClientIp || srvRecord.Data is not SrvRecord vrChatClientPort || vrChatClientPort.Port == 0)
        {
            return;
        }

        IPAddress hostAddress = vrChatClientIp.Address.Equals(IPAddress.Any) ? remoteEndpoint.Address : vrChatClientIp.Address;

        if (IPAddress.IsLoopback(hostAddress) && !_localIpAddresses.Contains(remoteEndpoint.Address))
        {
            hostAddress = remoteEndpoint.Address;
        }

        VrchatClientEndpoint = new IPEndPoint(hostAddress, vrChatClientPort.Port);
        VrcClientDiscovered?.Invoke(this, EventArgs.Empty);
    }

    private async Task ListenAsync(UdpClient client, CancellationToken cancellationToken)
    {
        int consecutiveFailures = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            UdpReceiveResult result;
            try
            {
                result = await client.ReceiveAsync(cancellationToken).ConfigureAwait(false);
                consecutiveFailures = 0;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            catch (SocketException e)
            {
                if (++consecutiveFailures >= 10)
                {
                    LogMDNSListenerStoppedAfterRepeated(_logger, e.Message);
                    return;
                }
                await Task.Delay(1000, cancellationToken).ConfigureAwait(false);
                continue;
            }

            if (!_localIpAddresses.Contains(result.RemoteEndPoint.Address))
            {
                continue;
            }

            try
            {
                using var reader = new BigReader(result.Buffer);
                var packet = new DnsPacket(reader);

                ResolveVrChatClient(packet, result.RemoteEndPoint);
                await ResolveDnsQueriesAsync(packet, result.RemoteEndPoint, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e) when (e is EndOfStreamException or InvalidDataException or SocketException)
            {
                LogFailedHandleMDNSPacket(_logger, e, result.RemoteEndPoint);
            }
            catch (ObjectDisposedException)
            {
                return;
            }
        }
    }

    public void Advertise(string serviceName, AdvertisedService advertisement)
    {
        LogAdvertisingServiceAdvertisement(_logger, serviceName, advertisement);

        _services[serviceName] = advertisement;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipping mDNS on {Address}: {Message}")]
    private static partial void LogSkippingMDNS(ILogger logger, IPAddress address, string message);

    [LoggerMessage(Level = LogLevel.Error, Message = "mDNS could not start; OSCQuery discovery will be unavailable")]
    private static partial void LogMDNSCouldNotStartOSCQuery(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "mDNS query send failed on {Address}: {Message}")]
    private static partial void LogMDNSQuerySendFailed(ILogger logger, IPAddress address, string message);

    [LoggerMessage(Level = LogLevel.Warning, Message = "mDNS listener stopped after repeated socket errors: {Message}")]
    private static partial void LogMDNSListenerStoppedAfterRepeated(ILogger logger, string message);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to handle mDNS packet from {Endpoint}")]
    private static partial void LogFailedHandleMDNSPacket(ILogger logger, Exception exception, IPEndPoint endpoint);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Advertising service {ServiceName} with advertisement {Advertisement}")]
    private static partial void LogAdvertisingServiceAdvertisement(ILogger logger, string serviceName, AdvertisedService advertisement);
}
