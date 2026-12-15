using System.Net;
using VRCFaceTracking.Core.Contracts;
using VRCFaceTracking.Core.Models.ParameterDefinition;
using VRCFaceTracking.Core.Osc.Query;
using VRCFaceTracking.Core.Params;

namespace VRCFaceTracking.Core.Services;

public sealed class AvatarStatus
{
    internal static AvatarStatus Waiting { get; } = new(new NullAvatarDef(string.Empty, string.Empty), []);

    public IAvatarInfo Info { get; }
    public AvatarParameterCounts Counts { get; }
    internal IPEndPoint? Source { get; }
    internal IReadOnlyList<Parameter> Outputs { get; }
    public bool IsLoaded => Info is not NullAvatarDef;
    public bool IsLocal => Info.Id.StartsWith("local:", StringComparison.Ordinal);
    public bool HasName => !string.IsNullOrWhiteSpace(Info.Name)
        && !string.Equals(Info.Name, OscQueryAvatarInfo.UnknownName, StringComparison.Ordinal);

    internal AvatarStatus(IAvatarInfo info, IReadOnlyList<Parameter> outputs, IPEndPoint? source = null)
    {
        Source = source;
        Info = info;
        Outputs = outputs;
        Counts = AvatarParameters.Count(info.Parameters);
    }
}
