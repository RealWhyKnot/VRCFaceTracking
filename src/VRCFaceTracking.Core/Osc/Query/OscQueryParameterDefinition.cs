using System.Diagnostics.CodeAnalysis;
using VRCFaceTracking.Core.Contracts;

namespace VRCFaceTracking.Core.Osc.Query;

public sealed class OscQueryParameterDefinition : IParameterDefinition
{
    internal bool CanReceive { get; }

    public string Address
    {
        get;
    }
    public string Name
    {
        get;
    }
    public Type Type
    {
        get;
    }

    public OscQueryParameterDefinition(string address, OscQueryNode node)
    {
        Address = address;
        Name = node.Name;
        CanReceive = node.Access != AccessValues.ReadOnly;
        Type = node.OscType is { Length: > 0 } oscType && TryGetType(oscType[0], out Type? type)
            ? type
            : throw new ArgumentException("The node has no known OSC type", nameof(node));
    }

    private OscQueryParameterDefinition(OscQueryNode node, Type type)
    {
        Address = node.FullPath;
        Name = node.Name;
        CanReceive = node.Access != AccessValues.ReadOnly;
        Type = type;
    }

    internal static bool TryCreate(OscQueryNode node, [NotNullWhen(true)] out OscQueryParameterDefinition? definition)
    {
        definition = null;
        const string Prefix = "/avatar/parameters/";
        if (!node.FullPath.StartsWith(Prefix, StringComparison.Ordinal) || string.IsNullOrWhiteSpace(node.Name)
            || node.OscType is not { Length: > 0 } oscType || !TryGetType(oscType[0], out Type? type))
        {
            return false;
        }

        definition = new OscQueryParameterDefinition(node, type);
        return true;
    }

    private static bool TryGetType(char typeChar, [NotNullWhen(true)] out Type? type)
    {
        type = OscUtils.TypeConversions.Keys.FirstOrDefault(key => key.typeChar.Contains(typeChar)).Item1;
        return type != null;
    }
}
