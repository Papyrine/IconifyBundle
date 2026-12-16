namespace IconifyBundle.Generator;

/// <summary>
/// The names a C# access to a pack can be written with, each mapped to the pack's class name: the class name
/// itself (<c>Feather</c>), and the name of every using alias whose target ends in one
/// (<c>using F = IconifyBundle.Feather;</c>). Compared by value, so an edit that changes no pack and no alias
/// leaves every step that reads it cached.
/// </summary>
sealed class PackNames :
    IEquatable<PackNames>
{
    readonly Dictionary<string, string> names = new(StringComparer.Ordinal);

    PackNames()
    {
    }

    public static PackNames Create(ImmutableArray<string> classNames, ImmutableArray<(string Alias, string Target)> aliases)
    {
        var packNames = new PackNames();
        foreach (var className in classNames)
        {
            packNames.names[className] = className;
        }

        foreach (var (alias, target) in aliases)
        {
            // A pack's own class name wins over an alias of the same name
            if (classNames.Contains(target) &&
                !packNames.names.ContainsKey(alias))
            {
                packNames.names[alias] = target;
            }
        }

        return packNames;
    }

    /// <summary>
    /// The access as (pack class name, member) when the name it was written with is a pack's, otherwise null.
    /// </summary>
    public (string ClassName, string Member)? Resolve((string Name, string Member) access)
    {
        if (names.TryGetValue(access.Name, out var className))
        {
            return (className, access.Member);
        }

        return null;
    }

    public bool Equals(PackNames? other)
    {
        if (other is null)
        {
            return false;
        }

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (names.Count != other.names.Count)
        {
            return false;
        }

        foreach (var pair in names)
        {
            if (!other.names.TryGetValue(pair.Key, out var className) ||
                className != pair.Value)
            {
                return false;
            }
        }

        return true;
    }

    public override bool Equals(object? obj) =>
        Equals(obj as PackNames);

    public override int GetHashCode()
    {
        var hash = 0;
        foreach (var pair in names)
        {
            // Order-independent, since a dictionary has no defined order
            hash ^= (pair.Key.GetHashCode() * 397) ^ pair.Value.GetHashCode();
        }

        return hash;
    }
}
