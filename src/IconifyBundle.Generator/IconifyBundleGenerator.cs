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

        // Optional PNG/BMP renderings (IconifyBundleRasterSizes etc.), handed over by IconifyBundle.targets.
        var raster = context.AnalyzerConfigOptionsProvider.Select(static (provider, _) =>
        {
            var options = provider.GlobalOptions;
            options.TryGetValue("build_property._IconifyBundleRasterFormat", out var formats);
            options.TryGetValue("build_property._IconifyBundleRasterSizes", out var sizes);
            options.TryGetValue("build_property._IconifyBundleRasterColor", out var color);
            return RasterOptions.Parse(formats, sizes, color);
        });

        context.RegisterSourceOutput(
            raster,
            static (productionContext, options) =>
            {
                if (options.Error != null)
                {
                    productionContext.ReportDiagnostic(Diagnostic.Create(Diagnostics.InvalidRasterOptions, Location.None, options.Error));
                }
            });

        // Disk mode: strongly-typed per-icon path members (e.g. Feather.ActivityPath, and with rasters
        // Feather.ActivityPngPath(size)), emitted for every icon so any can be referenced. (Only referenced
        // icons are copied to output.)
        context.RegisterSourceOutput(
            manifests.Combine(disk).Combine(embedded).Combine(raster),
            static (productionContext, data) =>
            {
                var (((manifest, disk), embedded), raster) = data;
                if (disk && !embedded)
                {
                    productionContext.AddSource($"{manifest.ClassName}.Paths.g.cs", Emitter.EmitPathExtensions(manifest, raster.Formats));
                }
            });

        var hasPacks = manifests.Collect().Select(static (manifests, _) => manifests.Length > 0);

        // Embedded mode always carries the core types once a pack is referenced, so code that names Icon
        // compiles even before any icon is used. With rasters, Icon gets the PNG/BMP members too.
        context.RegisterSourceOutput(
            hasPacks.Combine(embedded).Combine(components).Combine(raster),
            static (productionContext, data) =>
            {
                var (((hasPacks, embedded), components), raster) = data;
                if (embedded && hasPacks)
                {
                    productionContext.AddSource("IconifyBundle.Embedded.g.cs", Emitter.EmitEmbeddedCore(components, raster.Enabled));
                }
            });

        // The icons used from each pack. Compared by value, so the outputs below re-run only when the set of
        // used icons changes.
        var packUsages = manifests.Collect()
            .Combine(usages.Collect())
            .Combine(razorUsages.Collect())
            .SelectMany(static (data, _) =>
            {
                var ((manifests, usages), razorUsages) = data;
                var all = usages.AddRange(razorUsages);
                var result = ImmutableArray.CreateBuilder<PackUsage>();
                foreach (var manifest in manifests)
                {
                    var used = ResolveUsed(manifest, all);
                    if (used.Count > 0)
                    {
                        result.Add(new(manifest, used));
                    }
                }

                return result.ToImmutable();
            });

        // All modes: the used icons. Embedded mode generates the pack class itself; Disk mode needs the
        // runtime, so embedded mode always bakes the icon data in.
        context.RegisterSourceOutput(
            packUsages.Combine(disk).Combine(embedded),
            static (productionContext, data) =>
            {
                var ((usage, disk), embedded) = data;
                var manifest = usage.Manifest;
                if (embedded)
                {
                    productionContext.AddSource($"{manifest.ClassName}.g.cs", Emitter.EmitEmbeddedPack(manifest, usage.Used));
                    return;
                }

                if (disk)
                {
                    productionContext.AddSource($"{manifest.ClassName}.Registration.g.cs", Emitter.EmitDiskRegistration(manifest, usage.Used));
                    // The pack's build target reads this list to copy the matching .svg files to output.
                    productionContext.AddSource($"{manifest.ClassName}.Used.g.cs", Emitter.EmitUsedList(manifest, usage.Used));
                    return;
                }

                productionContext.AddSource($"{manifest.ClassName}.Registration.g.cs", Emitter.EmitResourceRegistration(manifest, usage.Used));
            });

        // Disk mode rasters: the pack's build target renders the files; register them, and warn here about
        // SVG features the rasteriser skips (the task cannot report against the compilation).
        context.RegisterSourceOutput(
            packUsages.Combine(raster).Combine(disk).Combine(embedded),
            static (productionContext, data) =>
            {
                var (((usage, raster), disk), embedded) = data;
                if (!disk ||
                    embedded ||
                    !raster.Enabled)
                {
                    return;
                }

                var manifest = usage.Manifest;
                productionContext.AddSource(
                    $"{manifest.ClassName}.Rasters.g.cs",
                    Emitter.EmitDiskRasters(manifest, usage.Used, raster.Formats, raster.Sizes));
                foreach (var name in usage.Used)
                {
                    if (!manifest.Data.TryGetValue(name, out var icon))
                    {
                        continue;
                    }

                    IReadOnlyCollection<string> unsupported;
                    try
                    {
                        unsupported = SvgRenderer.Analyse(icon.Body);
                    }
                    catch
                    {
                        // The build task reports icons it cannot render (IB0003).
                        continue;
                    }

                    if (unsupported.Count > 0)
                    {
                        productionContext.ReportDiagnostic(Diagnostic.Create(Diagnostics.UnsupportedSvgFeatures, Location.None, manifest.Prefix, name, string.Join(", ", unsupported)));
                    }
                }
            });

        // Resource and embedded mode rasters: render each used icon (cached per icon, so an unchanged icon is
        // not rendered again) and embed the bytes. Embedded mode ignores Disk mode, so its rasters are
        // embedded too.
        var rendered = packUsages.Combine(raster).Combine(disk).Combine(embedded)
            .SelectMany(static (data, _) =>
            {
                var (((usage, raster), disk), embedded) = data;
                var jobs = ImmutableArray.CreateBuilder<RasterJob>();
                if ((disk && !embedded) ||
                    !raster.Enabled)
                {
                    return jobs.ToImmutable();
                }

                var manifest = usage.Manifest;
                foreach (var name in usage.Used)
                {
                    if (manifest.Data.TryGetValue(name, out var icon))
                    {
                        jobs.Add(new(manifest.Prefix, manifest.ClassName, name, icon, raster));
                    }
                }

                return jobs.ToImmutable();
            })
            .Select(static (job, _) => job.Render());

        context.RegisterSourceOutput(
            rendered.Collect().Combine(embedded).Combine(hasPacks.Combine(raster)),
            static (productionContext, data) =>
            {
                var ((icons, embedded), (hasPacks, raster)) = data;
                var all = new List<(string Prefix, RenderedRaster Raster)>();
                foreach (var pack in icons.GroupBy(_ => (_.Job.Prefix, _.Job.ClassName)))
                {
                    var rasters = new List<RenderedRaster>();
                    foreach (var icon in pack)
                    {
                        var job = icon.Job;
                        if (icon.Error != null)
                        {
                            productionContext.ReportDiagnostic(Diagnostic.Create(Diagnostics.RasterFailed, Location.None, job.Prefix, job.Name, icon.Error));
                            continue;
                        }

                        if (icon.Unsupported.Count > 0)
                        {
                            productionContext.ReportDiagnostic(Diagnostic.Create(Diagnostics.UnsupportedSvgFeatures, Location.None, job.Prefix, job.Name, string.Join(", ", icon.Unsupported)));
                        }

                        rasters.AddRange(icon.Rasters);
                    }

                    if (embedded)
                    {
                        all.AddRange(rasters.Select(_ => (pack.Key.Prefix, _)));
                    }
                    else if (rasters.Count > 0)
                    {
                        productionContext.AddSource($"{pack.Key.ClassName}.Rasters.g.cs", Emitter.EmitResourceRasters(pack.Key.Prefix, pack.Key.ClassName, rasters));
                    }
                }

                // One table for every pack, there whenever the embedded Icon has raster members (see
                // EmitEmbeddedCore), even before any icon is used.
                if (embedded &&
                    hasPacks &&
                    raster.Enabled)
                {
                    productionContext.AddSource("IconifyBundle.Rasters.g.cs", Emitter.EmitEmbeddedRasters(all));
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

    // Member name -> icon name, built once per manifest (the used set is recomputed on every edit, and for
    // the largest packs the three name sets are tens of thousands of entries).
    static readonly ConditionalWeakTable<Manifest, Dictionary<string, string>> memberLookups = new();

    static Dictionary<string, string> MemberLookup(Manifest manifest) =>
        memberLookups.GetValue(manifest, static manifest =>
        {
            var memberToIcon = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (icon, member) in Emitter.Members(manifest))
            {
                memberToIcon[member] = icon;
            }

            // Path members (Disk mode) count as a use of their icon too, as do the raster path members.
            foreach (var (icon, member) in Emitter.PathMembers(manifest))
            {
                memberToIcon[member] = icon;
            }

            foreach (var (icon, png, bmp) in Emitter.RasterPathMembers(manifest))
            {
                memberToIcon[png] = icon;
                memberToIcon[bmp] = icon;
            }

            return memberToIcon;
        });

    static List<string> ResolveUsed(
        Manifest manifest,
        IEnumerable<(string ClassName, string Member)> usages)
    {
        var memberToIcon = MemberLookup(manifest);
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
