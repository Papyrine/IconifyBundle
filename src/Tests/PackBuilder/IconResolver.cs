using System.Globalization;

/// <summary>
/// Resolves an iconify JSON pack into the icons a pack ships: every entry of <c>icons</c>, then every entry of
/// <c>aliases</c> (upstream renames keep the old name as an alias, e.g. lucide's <c>bold</c> → <c>letter-b</c>,
/// and variants are aliases with a transform, e.g. a flipped arrow). Follows @iconify/utils: an alias chain
/// is merged onto its parent (sizes and offsets override, flips toggle, rotations add), and the result is
/// rendered as iconToSVG renders it, so a flip or rotation becomes a <c>&lt;g transform&gt;</c> around the body.
/// The pack format carries a <c>0 0 width height</c> viewBox, so a non-zero left/top is moved into the body.
/// </summary>
public static class IconResolver
{
    /// <param name="RenamedTo">
    /// For an alias that only renames (its chain sets nothing but <c>parent</c>), the icon it names: upstream
    /// renamed the icon and kept this name as an alias. Null for icons, and for aliases that flip, rotate or
    /// resize, which are variants rather than renames.
    /// </param>
    public readonly record struct ResolvedIcon(string Name, double Width, double Height, string Body, string? RenamedTo = null);

    // An icon's or alias's own properties; null where it does not set one.
    record struct Props(
        string? Body,
        double? Left,
        double? Top,
        double? Width,
        double? Height,
        int Rotate,
        bool HFlip,
        bool VFlip);

    // Aliases nest; iconify caps the depth to stop a cycle.
    const int maxDepth = 24;

    public static List<ResolvedIcon> Resolve(JsonElement root)
    {
        var defaultLeft = Number(root, "left") ?? 0;
        var defaultTop = Number(root, "top") ?? 0;
        var defaultWidth = Number(root, "width") ?? 16;
        var defaultHeight = Number(root, "height") ?? 16;

        var icons = new Dictionary<string, Props>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var entry in root.GetProperty("icons").EnumerateObject())
        {
            icons[entry.Name] = Read(entry.Value, entry.Value.GetProperty("body").GetString()!);
            order.Add(entry.Name);
        }

        var aliases = new Dictionary<string, (string Parent, Props Props)>(StringComparer.Ordinal);
        if (root.TryGetProperty("aliases", out var aliasesElement))
        {
            foreach (var entry in aliasesElement.EnumerateObject())
            {
                // An alias never replaces a real icon of the same name.
                if (icons.ContainsKey(entry.Name))
                {
                    continue;
                }

                aliases[entry.Name] = (entry.Value.GetProperty("parent").GetString()!, Read(entry.Value, null));
                order.Add(entry.Name);
            }
        }

        var result = new List<ResolvedIcon>(order.Count);
        foreach (var name in order)
        {
            if (Merge(name, icons, aliases) is not { } resolved)
            {
                // A dangling or cyclic alias: iconify drops it too.
                continue;
            }

            var (merged, target, plain) = resolved;
            string? renamedTo = null;
            if (target != name && plain)
            {
                renamedTo = target;
            }

            result.Add(Render(
                name,
                merged.Body!,
                merged.Left ?? defaultLeft,
                merged.Top ?? defaultTop,
                merged.Width ?? defaultWidth,
                merged.Height ?? defaultHeight,
                merged.Rotate,
                merged.HFlip,
                merged.VFlip) with
            {
                RenamedTo = renamedTo
            });
        }

        return result;
    }

    static Props Read(JsonElement element, string? body) =>
        new(
            body,
            Number(element, "left"),
            Number(element, "top"),
            Number(element, "width"),
            Number(element, "height"),
            (int) (Number(element, "rotate") ?? 0),
            Flag(element, "hFlip"),
            Flag(element, "vFlip"));

    // The icon at the end of the chain, with each alias from the parent end down applied over it; that
    // icon's name; and whether every alias on the way only renamed.
    static (Props Props, string Target, bool Plain)? Merge(
        string name,
        Dictionary<string, Props> icons,
        Dictionary<string, (string Parent, Props Props)> aliases)
    {
        var chain = new List<Props>();
        var current = name;
        for (var depth = 0; depth <= maxDepth; depth++)
        {
            if (icons.TryGetValue(current, out var icon))
            {
                var merged = icon;
                var plain = true;
                for (var i = chain.Count - 1; i >= 0; i--)
                {
                    merged = Apply(merged, chain[i]);
                    plain &= IsRename(chain[i]);
                }

                return (merged, current, plain);
            }

            if (!aliases.TryGetValue(current, out var alias))
            {
                return null;
            }

            chain.Add(alias.Props);
            current = alias.Parent;
        }

        return null;
    }

    // An alias that sets nothing but its parent.
    static bool IsRename(Props alias) =>
        alias is
        {
            Left: null,
            Top: null,
            Width: null,
            Height: null,
            Rotate: 0,
            HFlip: false,
            VFlip: false
        };

    // mergeIconData: the child's sizes and offsets win, flips toggle, rotations add (mod 4).
    static Props Apply(Props parent, Props child) =>
        new(
            parent.Body,
            child.Left ?? parent.Left,
            child.Top ?? parent.Top,
            child.Width ?? parent.Width,
            child.Height ?? parent.Height,
            (parent.Rotate + child.Rotate) % 4,
            parent.HFlip != child.HFlip,
            parent.VFlip != child.VFlip);

    // iconToSVG's transform handling, then the box's offset moved into the body.
    static ResolvedIcon Render(
        string name,
        string body,
        double left,
        double top,
        double width,
        double height,
        int rotate,
        bool hFlip,
        bool vFlip)
    {
        var transforms = new List<string>();
        if (hFlip)
        {
            if (vFlip)
            {
                rotate += 2;
            }
            else
            {
                transforms.Add($"translate({Num(width + left)} {Num(0 - top)})");
                transforms.Add("scale(-1 1)");
                top = 0;
                left = 0;
            }
        }
        else if (vFlip)
        {
            transforms.Add($"translate({Num(0 - left)} {Num(height + top)})");
            transforms.Add("scale(1 -1)");
            top = 0;
            left = 0;
        }

        var rotation = rotate % 4;
        if (rotation < 0)
        {
            rotation += 4;
        }

        switch (rotation)
        {
            case 1:
            {
                var center = height / 2 + top;
                transforms.Insert(0, $"rotate(90 {Num(center)} {Num(center)})");
                break;
            }
            case 2:
                transforms.Insert(0, $"rotate(180 {Num(width / 2 + left)} {Num(height / 2 + top)})");
                break;
            case 3:
            {
                var center = width / 2 + left;
                transforms.Insert(0, $"rotate(-90 {Num(center)} {Num(center)})");
                break;
            }
        }

        if (rotation % 2 == 1)
        {
            (left, top) = (top, left);
            (width, height) = (height, width);
        }

        if (transforms.Count > 0)
        {
            body = $"<g transform=\"{string.Join(" ", transforms)}\">{body}</g>";
        }

        if (left != 0 || top != 0)
        {
            body = $"<g transform=\"translate({Num(0 - left)} {Num(0 - top)})\">{body}</g>";
        }

        return new(name, width, height, body);
    }

    static double? Number(JsonElement element, string name)
    {
        if (element.TryGetProperty(name, out var value) &&
            value.ValueKind == JsonValueKind.Number)
        {
            return value.GetDouble();
        }

        return null;
    }

    static bool Flag(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) &&
        value.ValueKind == JsonValueKind.True;

    static string Num(double value) => value.ToString(CultureInfo.InvariantCulture);
}
