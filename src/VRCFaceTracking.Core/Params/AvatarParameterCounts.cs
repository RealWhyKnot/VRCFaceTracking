using System.Runtime.InteropServices;

namespace VRCFaceTracking.Core.Params;

[StructLayout(LayoutKind.Auto)]
public readonly record struct AvatarParameterCounts(int Total, int Tracking, int Legacy)
{
    public bool HasLegacy => Legacy > 0;
}
