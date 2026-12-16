namespace IconifyBundle.Generator;

/// <summary>
/// Runs in the consuming compilation. It reads the pack data files shipped by the referenced
/// <c>IconifyBundle.&lt;Pack&gt;</c> packages, detects which icons the consumer actually uses (member
/// accesses written with a pack's class name - read from the C# syntax, and textually from <c>.razor</c>/<c>.cshtml</c>
/// files whose generated code this generator cannot see), and materialises only those:
/// <list type="bullet">
/// <item>Resource mode (default): a <c>[ModuleInitializer]</c> registering the used icons' bodies inline.</item>
/// <item>Disk mode: a <c>[ModuleInitializer]</c> registering on-disk paths, the per-icon <c>...Path</c>
/// members, and a (compile-inert) used-icon list that the pack's build target reads to copy the matching
/// SVGs to output.</item>
/// </list>
/// </summary>
[Generator(LanguageNames.CSharp)]
public class IconifyBundleGenerator :
    IIncrementalGenerator
{
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var disk = context.AnalyzerConfigOptionsProvider.Select(static (provider, _) =>
            provider.GlobalOptions.TryGetValue("build_property.IconifyBundleMode", out var mode) &&
            string.Equals(mode, "Disk", StringComparison.OrdinalIgnoreCase));

        var manifests = context.AdditionalTextsProvider
            .Combine(context.AnalyzerConfigOptionsProvider)
            .Select(static (pair, token) =>
            {
                var (text, provider) = pair;
                var options = provider.GetOptions(text);
                if (!options.TryGetValue("build_metadata.AdditionalFiles.IconifyBundlePack", out var prefix) ||
                    string.IsNullOrWhiteSpace(prefix))
                {
                    return null;
                }

                var content = text.GetText(token)?.ToString();
                if (content is null)
                {
                    return null;
                }

                return Manifest.Parse(prefix, content);
            })
            .Where(static manifest => manifest is not null)
            .Select(static (manifest, _) => manifest!);

        // Embedded mode: the consuming compilation does not reference the IconifyBundle runtime assembly
        // (the packs were referenced build-time only, e.g. PrivateAssets="all" IncludeAssets="build;buildtransitive").
        // The generator then emits the core types and the pack classes (used icons only) as internal source,
        // so the consuming assembly has no runtime dependency on IconifyBundle.
        var embedded = context.CompilationProvider.Select(static (compilation, _) => !ReferencesRuntime(compilation));
        var components = context.CompilationProvider.Select(static (compilation, _) =>
            compilation.GetTypeByMetadataName("Microsoft.AspNetCore.Components.MarkupString") is not null);

        // Using aliases, so an access written through one (using F = IconifyBundle.Feather; F.Activity) still
        // counts. Read off the syntax and pooled across files, ignoring which file an alias is in scope in: the
        // worst that does is materialise an icon nothing uses.
        var aliases = context.SyntaxProvider
            .CreateSyntaxProvider(
                static (node, _) => node is UsingDirectiveSyntax {Alias: not null},
                static (syntaxContext, _) => Alias((UsingDirectiveSyntax) syntaxContext.Node))
            .Where(static alias => alias is not null)
            .Select(static (alias, _) => alias!.Value)
            .Collect();

        var packNames = manifests
            .Select(static (manifest, _) => manifest.ClassName)
            .Collect()
            .Combine(aliases)
            .Select(static (pair, _) => PackNames.Create(pair.Left, pair.Right));

        // Pack accesses in C#, matched by the name they are written with, as razor markup is. Nothing is bound:
        // a syntax provider re-runs its transform for every matching node of every file on each new compilation,
        // so binding there cost every edit about three times what binding the whole project once does
        // (EditBenchmarks). In embedded mode the pack class is generated, so it could not be bound in the
        // generator's input compilation anyway.
        //
        // Accesses that name no pack are dropped before Collect, so typing elsewhere leaves the registration
        // cached. A name match is all it takes: Feather.Activity counts even where Feather is some other type,
        // which at worst materialises an icon nothing uses.
        var usages = context.SyntaxProvider
            .CreateSyntaxProvider(
                static (node, _) => node is MemberAccessExpressionSyntax,
                static (syntaxContext, _) => Access((MemberAccessExpressionSyntax) syntaxContext.Node))
            .Where(static access => access is not null)
            .Select(static (access, _) => access!.Value)
            .Combine(packNames)
            .Select(static (pair, _) => pair.Right.Resolve(pair.Left))
            .Where(static usage => usage is not null)
            .Select(static (usage, _) => usage!.Value);

        // Razor (.razor) and Razor Pages/MVC (.cshtml) markup compiles via the Razor source generator, whose
        // output this generator never sees (generators do not observe each other's generated syntax). The
        // Razor SDK does pass the source markup files to the compiler as AdditionalFiles, so detect
        // strongly-typed pack accesses there (e.g. Feather.Activity) by scanning the markup text.
        var razorUsages = context.AdditionalTextsProvider
            .Where(static text => IsRazor(text.Path))
            .SelectMany(static (text, token) => ScanRazor(text, token));

        // Disk mode: strongly-typed per-icon path members (e.g. Feather.ActivityPath), emitted for every
        // icon so any can be referenced. (Only referenced icons are copied to output.)
        context.RegisterSourceOutput(
            manifests.Combine(disk).Combine(embedded),
            static (productionContext, data) =>
            {
                var ((manifest, disk), embedded) = data;
                if (disk && !embedded)
                {
                    productionContext.AddSource($"{manifest.ClassName}.Paths.g.cs", Emitter.EmitPathExtensions(manifest));
                }
            });

        // Both modes: the module initializer that materialises the used icons.
        var registration = manifests.Collect()
            .Combine(usages.Collect())
            .Combine(razorUsages.Collect())
            .Combine(disk)
            .Combine(embedded.Combine(components));
        context.RegisterSourceOutput(
            registration,
            static (productionContext, data) =>
            {
                var ((((manifests, usages), razorUsages), disk), (embedded, components)) = data;

                // Embedded mode always carries the core types once a pack is referenced, so code that names
                // Icon compiles even before any icon is used. Disk mode needs the runtime, so embedded
                // mode always bakes the icon data in.
                if (embedded && manifests.Length > 0)
                {
                    productionContext.AddSource("IconifyBundle.Embedded.g.cs", Emitter.EmitEmbeddedCore(components));
                }

                foreach (var manifest in manifests)
                {
                    var used = ResolveUsed(manifest, usages.AddRange(razorUsages));
                    if (used.Count == 0)
                    {
                        continue;
                    }

                    if (embedded)
                    {
                        productionContext.AddSource($"{manifest.ClassName}.g.cs", Emitter.EmitEmbeddedPack(manifest, used));
                    }
                    else if (disk)
                    {
                        productionContext.AddSource($"{manifest.ClassName}.Registration.g.cs", Emitter.EmitDiskRegistration(manifest, used));
                        // The pack's build target reads this list to copy the matching .svg files to output.
                        productionContext.AddSource($"{manifest.ClassName}.Used.g.cs", Emitter.EmitUsedList(manifest, used));
                    }
                    else
                    {
                        productionContext.AddSource($"{manifest.ClassName}.Registration.g.cs", Emitter.EmitResourceRegistration(manifest, used));
                    }
                }
            });
    }

    // The name the left side of an access is written with, and the member: Feather.Activity,
    // IconifyBundle.Feather.Activity and global::IconifyBundle.Feather.Activity all give (Feather, Activity).
    static (string Name, string Member)? Access(MemberAccessExpressionSyntax access)
    {
        if (RightmostName(access.Expression) is { } name)
        {
            return (name, access.Name.Identifier.ValueText);
        }

        return null;
    }

    // using F = IconifyBundle.Feather; gives (F, Feather)
    static (string Alias, string Target)? Alias(UsingDirectiveSyntax directive)
    {
        var target = directive.NamespaceOrType switch
        {
            QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText,
            AliasQualifiedNameSyntax qualified => qualified.Name.Identifier.ValueText,
            SimpleNameSyntax simple => simple.Identifier.ValueText,
            _ => null
        };

        if (target is null)
        {
            return null;
        }

        return (directive.Alias!.Name.Identifier.ValueText, target);
    }

    static string? RightmostName(ExpressionSyntax expression) =>
        expression switch
        {
            IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
            MemberAccessExpressionSyntax memberAccess => memberAccess.Name.Identifier.ValueText,
            AliasQualifiedNameSyntax alias => alias.Name.Identifier.ValueText,
            _ => null
        };

    // The runtime is referenced when the IconifyBundle assembly supplies Icon. Checked by assembly (not just
    // by type name) so an internal Icon embedded into another referenced assembly is never mistaken for it.
    static bool ReferencesRuntime(Compilation compilation)
    {
        foreach (var type in compilation.GetTypesByMetadataName("IconifyBundle.Icon"))
        {
            if (type.ContainingAssembly?.Name == "IconifyBundle")
            {
                return true;
            }
        }

        return false;
    }

    static List<string> ResolveUsed(
        Manifest manifest,
        IEnumerable<(string ClassName, string Member)> usages)
    {
        var memberToIcon = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (icon, member) in Emitter.Members(manifest))
        {
            memberToIcon[member] = icon;
        }

        // Path members (Disk mode) count as a use of their icon too.
        foreach (var (icon, member) in Emitter.PathMembers(manifest))
        {
            memberToIcon[member] = icon;
        }

        var used = new SortedSet<string>(StringComparer.Ordinal);

        // Both C# and razor usages carry the class name they were written with
        foreach (var (className, member) in usages)
        {
            if (className == manifest.ClassName &&
                memberToIcon.TryGetValue(member, out var icon))
            {
                used.Add(icon);
            }
        }

        return used.ToList();
    }

    static bool IsRazor(string path) =>
        path.EndsWith(".razor", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".cshtml", StringComparison.OrdinalIgnoreCase);

    // Matches a 'Left.Member' access. The member is captured via look-ahead (not consumed) so that in a
    // qualified chain like 'IconifyBundle.Feather.Activity' both 'IconifyBundle.Feather' and 'Feather.Activity'
    // are found - the latter being the pack access we care about. Resolution discards anything whose left
    // token is not a referenced pack's class name, so non-icon matches are harmless.
    static readonly Regex memberAccess =
        new(@"([A-Za-z_][A-Za-z0-9_]*)\s*\.\s*(?=([A-Za-z_][A-Za-z0-9_]*))");

    static ImmutableArray<(string ClassName, string Member)> ScanRazor(AdditionalText text, Cancel token)
    {
        var content = text.GetText(token)?.ToString();
        if (string.IsNullOrEmpty(content))
        {
            return [];
        }

        var seen = new HashSet<(string, string)>();
        foreach (Match match in memberAccess.Matches(content))
        {
            seen.Add((match.Groups[1].Value, match.Groups[2].Value));
        }

        return seen.ToImmutableArray();
    }
}
