using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;
using CommunityToolkit.Mvvm.ComponentModel;
using VRCFaceTracking.Core.Contracts;
using VRCFaceTracking.Core.Contracts.Services;
using VRCFaceTracking.Core.Validation;

namespace VRCFaceTracking.Core.Models;

public sealed partial class OscTarget : ObservableValidator, IOscTarget
{
    public const int MinPort = 1;
    public const int MaxPort = 65535;
    public const int DefaultInPort = 9001;
    public const int DefaultOutPort = 9000;
    public const string DefaultDestinationAddress = "127.0.0.1";

    [ObservableProperty] private bool _isConnected;

    [ObservableProperty]
    [Range(MinPort, MaxPort)]
    [property: SavedSetting("OSCInPort", DefaultInPort)]
    private int _inPort = DefaultInPort;

    [ObservableProperty]
    [Range(MinPort, MaxPort)]
    [property: SavedSetting("OSCOutPort", DefaultOutPort)]
    private int _outPort = DefaultOutPort;

    [ObservableProperty]
    [ValidIpAddress]
    [property: SavedSetting("OSCAddress", DefaultDestinationAddress)]
    private string? _destinationAddress = DefaultDestinationAddress;

    public OscTarget(ILocalSettingsService localSettingsService)
    {
        PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(InPort) or nameof(OutPort) or nameof(DestinationAddress) && IsValid())
            {
                _ = localSettingsService.SaveAsync(this, CancellationToken.None);
            }
        };
    }

    public static bool TryEndpoint(string? address, int port, [NotNullWhen(true)] out IPEndPoint? endpoint)
    {
        endpoint = null;
        if (port is < MinPort or > MaxPort
            || !IPAddress.TryParse(address, out IPAddress? ip)
            || ip.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        endpoint = new IPEndPoint(ip, port);
        return true;
    }

    private bool IsValid() => Validator.TryValidateObject(this, new ValidationContext(this), validationResults: null, validateAllProperties: true);
}
