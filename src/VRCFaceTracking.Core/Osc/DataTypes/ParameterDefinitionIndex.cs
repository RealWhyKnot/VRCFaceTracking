using System.Globalization;
using System.Runtime.CompilerServices;
using VRCFaceTracking.Core.Contracts;

namespace VRCFaceTracking.Core.Osc.DataTypes;

internal sealed class ParameterDefinitionIndex
{
    private static readonly ConditionalWeakTable<IReadOnlyList<IParameterDefinition>, ParameterDefinitionIndex> Cache = [];
    private static readonly ParameterDefinitionIndex Empty = new([]);

    private readonly Dictionary<string, IParameterDefinition> _boolExact;
    private readonly Dictionary<string, IParameterDefinition> _floatExact;
    private readonly Dictionary<string, IParameterDefinition> _intExact;
    private readonly Dictionary<(Type Type, string Key), IParameterDefinition>? _otherExact;
    private readonly Dictionary<string, List<IParameterDefinition>> _indexedBool;

    private ParameterDefinitionIndex(IReadOnlyList<IParameterDefinition> definitions)
    {
        int capacity = definitions.Count;
        _boolExact = new Dictionary<string, IParameterDefinition>(StringComparer.Ordinal);
        _floatExact = new Dictionary<string, IParameterDefinition>(StringComparer.Ordinal);
        _intExact = new Dictionary<string, IParameterDefinition>(StringComparer.Ordinal);
        _indexedBool = new Dictionary<string, List<IParameterDefinition>>(StringComparer.Ordinal);

        for (int i = 0; i < capacity; i++)
        {
            IParameterDefinition def = definitions[i];
            string address = def.Address;
            Type? type = def.Type;
            if (string.IsNullOrEmpty(address) || type is null)
            {
                continue;
            }

            if (type == typeof(bool))
            {
                IndexExact(address, def, _boolExact);
                IndexBoolWithTrailingDigits(address, def, _indexedBool);
            }
            else if (type == typeof(float))
            {
                IndexExact(address, def, _floatExact);
            }
            else if (type == typeof(int))
            {
                IndexExact(address, def, _intExact);
            }
            else
            {
                _otherExact ??= [];
                IndexExactOther(address, type, def, _otherExact);
            }
        }
    }

    public static ParameterDefinitionIndex For(IReadOnlyList<IParameterDefinition> definitions) =>
        definitions.Count == 0
            ? Empty
            : Cache.GetValue(definitions, static defs => new ParameterDefinitionIndex(defs));

    public IParameterDefinition? FindExact(Type type, string paramName)
    {
        if (string.IsNullOrEmpty(paramName))
        {
            return null;
        }

        Dictionary<string, IParameterDefinition>? map =
            type == typeof(bool) ? _boolExact :
            type == typeof(float) ? _floatExact :
            type == typeof(int) ? _intExact :
            null;

        if (map is not null)
        {
            _ = map.TryGetValue(paramName, out IParameterDefinition? match);
            return match;
        }

        return _otherExact is not null && _otherExact.TryGetValue((type, paramName), out IParameterDefinition? other)
            ? other
            : null;
    }

    public IReadOnlyList<IParameterDefinition> FindIndexedBool(string paramName) =>
        !string.IsNullOrEmpty(paramName) && _indexedBool.TryGetValue(paramName, out List<IParameterDefinition>? matches)
            ? matches
            : [];

    internal static bool MatchesExactName(string address, HashSet<string> names) =>
        MatchesSuffixSpan(address, address.Length, names.GetAlternateLookup<ReadOnlySpan<char>>());

    internal static bool MatchesBinaryName(string address, HashSet<string> names)
    {
        int end = StripTrailingDigits(address);
        return end > 0 && end < address.Length && address[end] != '0'
            && int.TryParse(address.AsSpan(end), NumberStyles.None, CultureInfo.InvariantCulture, out int value)
            && BinaryBaseParameter.GetBinarySteps(value).HasValue
            && MatchesSuffixSpan(address, end, names.GetAlternateLookup<ReadOnlySpan<char>>());
    }

    private static bool MatchesSuffixSpan(string address, int end, HashSet<string>.AlternateLookup<ReadOnlySpan<char>> lookup)
    {
        ReadOnlySpan<char> full = address.AsSpan(0, end);
        if (lookup.Contains(full))
        {
            return true;
        }

        int searchFrom = 0;
        while (searchFrom < end)
        {
            int slash = address.IndexOf('/', searchFrom, end - searchFrom);
            if (slash < 0)
            {
                break;
            }

            int start = slash + 1;
            if (start < end && IsValidBoundary(address, start) && lookup.Contains(address.AsSpan(start, end - start)))
            {
                return true;
            }

            searchFrom = start;
        }

        return false;
    }

    private static void IndexExact(string address, IParameterDefinition def, Dictionary<string, IParameterDefinition> map)
    {
        int end = address.Length;
        map.TryAdd(address, def);

        int searchFrom = 0;
        while (searchFrom < end)
        {
            int slash = address.IndexOf('/', searchFrom, end - searchFrom);
            if (slash < 0)
            {
                break;
            }

            int start = slash + 1;
            if (start < end && IsValidBoundary(address, start))
            {
                map.TryAdd(address[start..], def);
            }

            searchFrom = start;
        }
    }

    private static void IndexExactOther(string address, Type type, IParameterDefinition def, Dictionary<(Type Type, string Key), IParameterDefinition> map)
    {
        int end = address.Length;
        map.TryAdd((type, address), def);

        int searchFrom = 0;
        while (searchFrom < end)
        {
            int slash = address.IndexOf('/', searchFrom, end - searchFrom);
            if (slash < 0)
            {
                break;
            }

            int start = slash + 1;
            if (start < end && IsValidBoundary(address, start))
            {
                map.TryAdd((type, address[start..]), def);
            }

            searchFrom = start;
        }
    }

    private static void IndexBoolWithTrailingDigits(string address, IParameterDefinition def, Dictionary<string, List<IParameterDefinition>> map)
    {
        int end = StripTrailingDigits(address);
        if (end == address.Length || end == 0)
        {
            return;
        }

        AddIndexed(map, address[..end], def);

        int searchFrom = 0;
        while (searchFrom < end)
        {
            int slash = address.IndexOf('/', searchFrom, end - searchFrom);
            if (slash < 0)
            {
                break;
            }

            int start = slash + 1;
            if (start < end && IsValidBoundary(address, start))
            {
                AddIndexed(map, address[start..end], def);
            }

            searchFrom = start;
        }
    }

    private static void AddIndexed(Dictionary<string, List<IParameterDefinition>> map, string key, IParameterDefinition def)
    {
        if (!map.TryGetValue(key, out List<IParameterDefinition>? list))
        {
            list = [];
            map.Add(key, list);
        }

        list.Add(def);
    }

    private static int StripTrailingDigits(string address)
    {
        int end = address.Length;
        while (end > 0 && char.IsAsciiDigit(address[end - 1]))
        {
            end--;
        }

        return end;
    }

    private static bool IsValidBoundary(string address, int start)
    {
        if (start == 0)
        {
            return true;
        }

        if (address[start - 1] != '/')
        {
            return false;
        }

        int cursor = start - 1;
        int versionDigits = 0;
        while (cursor > 0 && char.IsAsciiDigit(address[cursor - 1]))
        {
            cursor--;
            versionDigits++;
        }

        return versionDigits == 0 || cursor == 0 || address[cursor - 1] != 'v';
    }
}
