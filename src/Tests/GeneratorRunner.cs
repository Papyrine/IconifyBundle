static class GeneratorRunner
{
    public static GeneratorDriverRunResult Run(
        string? data,
        bool disk,
        string prefix = "feather",
        string source = "public class Dummy;",
        string? razor = null,
        bool runtime = true,
        string? rasterFormats = null,
        string? rasterSizes = null,
        string? rasterColor = null) =>
        Drive(data, disk, prefix, source, razor, runtime, rasterFormats, rasterSizes, rasterColor, out _, out _).GetRunResult();

    /// <summary>
    /// Runs the generator and returns the errors of the compilation it produces, so a test can prove the
    /// generated source (with the consumer's code) builds.
    /// </summary>
    public static IReadOnlyList<Diagnostic> CompileErrors(
        string? data,
        string source,
        bool runtime = true,
        string? rasterFormats = null,
        string? rasterSizes = null) =>
        Compile(data, source, runtime, rasterFormats, rasterSizes)
            .Where(_ => _.Severity == DiagnosticSeverity.Error)
            .ToList();

    /// <summary>Every diagnostic of the generator run and of the compilation it produces.</summary>
    public static IReadOnlyList<Diagnostic> Compile(
        string? data,
        string source,
        bool runtime = true,
        string? rasterFormats = null,
        string? rasterSizes = null)
    {
        Drive(data, false, "feather", source, null, runtime, rasterFormats, rasterSizes, null, out var output, out var generatorDiagnostics);
        return
        [
            .. generatorDiagnostics,
            .. output.GetDiagnostics()
        ];
    }

    /// <summary>
    /// Runs the generator, compiles what it produces with <paramref name="source"/>, and loads the result,
    /// so a test can call the generated code. Embedded mode only: without the runtime there is nothing
    /// else for the assembly to load.
    /// </summary>
    public static System.Reflection.Assembly LoadEmbedded(
        string data,
        string source,
        string? rasterFormats = null,
        string? rasterSizes = null)
    {
        Drive(data, false, "feather", source, null, false, rasterFormats, rasterSizes, null, out var output, out _);
        using var stream = new MemoryStream();
        var result = output.Emit(stream);
        if (!result.Success)
        {
            throw new(string.Join(Environment.NewLine, result.Diagnostics));
        }

        return new System.Runtime.Loader.AssemblyLoadContext(null, isCollectible: true).LoadFromStream(new MemoryStream(stream.ToArray()));
    }

    /// <summary>
    /// Runs the generator over <paramref name="source"/>, then again after it is replaced by
    /// <paramref name="edited"/>, as the IDE does on a keystroke. Returns the second run, which records
    /// whether each step ran again or was reused.
    /// </summary>
    public static GeneratorRunResult RunEdit(string data, string source, string edited)
    {
        var parseOptions = new CSharpParseOptions(LanguageVersion.Preview);
        var tree = CSharpSyntaxTree.ParseText(source, parseOptions);
        var compilation = CSharpCompilation.Create(
            "GeneratorTest",
            [tree],
            references,
            new(OutputKind.DynamicallyLinkedLibrary));

        var driver = CSharpGeneratorDriver
            .Create(
                generators: [new IconifyBundleGenerator().AsSourceGenerator()],
                additionalTexts: [new TestAdditionalText("pack.icondata", data)],
                parseOptions: parseOptions,
                optionsProvider: new TestOptionsProvider(false, "feather", null, null, null),
                driverOptions: new(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true))
            .RunGenerators(compilation);

        var next = compilation.ReplaceSyntaxTree(tree, CSharpSyntaxTree.ParseText(edited, parseOptions));
        return driver
            .RunGenerators(next)
            .GetRunResult()
            .Results
            .Single();
    }

    static GeneratorDriver Drive(
        string? data,
        bool disk,
        string prefix,
        string source,
        string? razor,
        bool runtime,
        string? rasterFormats,
        string? rasterSizes,
        string? rasterColor,
        out Compilation output,
        out ImmutableArray<Diagnostic> diagnostics)
    {
        var parseOptions = new CSharpParseOptions(LanguageVersion.Preview);

        // Without the runtime the compilation is the embedded-mode consumer: the packs were referenced
        // build-time only, so neither IconifyBundle nor any pack assembly is a reference.
        var compilation = CSharpCompilation.Create(
            "GeneratorTest",
            [CSharpSyntaxTree.ParseText(source, parseOptions)],
            runtime ? references : platformReferences,
            new(OutputKind.DynamicallyLinkedLibrary));

        // Razor markup is handed to the compiler as an AdditionalFile (the Razor SDK does this so its own
        // generator can read it); the icon data is an AdditionalFile too. Both flow through AdditionalTexts.
        var additionalTexts = ImmutableArray.CreateBuilder<AdditionalText>();
        if (data is not null)
        {
            additionalTexts.Add(new TestAdditionalText("pack.icondata", data));
        }

        if (razor is not null)
        {
            additionalTexts.Add(new TestAdditionalText("Component.razor", razor));
        }

        var driver = CSharpGeneratorDriver.Create(
            generators: [new IconifyBundleGenerator().AsSourceGenerator()],
            additionalTexts: additionalTexts.ToImmutable(),
            parseOptions: parseOptions,
            optionsProvider: new TestOptionsProvider(disk, prefix, rasterFormats, rasterSizes, rasterColor));

        return driver.RunGeneratorsAndUpdateCompilation(compilation, out output, out diagnostics);
    }

    // The platform, without the IconifyBundle runtime. The test host loads IconifyBundle (the tests reference
    // it), so it is in the trusted platform assemblies and has to be filtered out.
    static List<MetadataReference> platformReferences =
        ((string) AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Where(_ => _.Length > 0 &&
                    !Path.GetFileName(_).StartsWith("IconifyBundle", StringComparison.OrdinalIgnoreCase))
        .Select(MetadataReference (_) => MetadataReference.CreateFromFile(_))
        .ToList();

    // The IconifyBundle runtime, so [IconifyPack]/Icon resolve and usage detection works.
    static List<MetadataReference> references =
    [
        ..platformReferences,
        MetadataReference.CreateFromFile(typeof(IconifyPackAttribute).Assembly.Location)
    ];

    sealed class TestAdditionalText(string path, string text) : AdditionalText
    {
        public override string Path { get; } = path;

        public override SourceText GetText(Cancel cancel = default) =>
            SourceText.From(text);
    }

    sealed class TestOptionsProvider(bool disk, string prefix, string? rasterFormats, string? rasterSizes, string? rasterColor) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new GlobalOptionsImpl(disk, rasterFormats, rasterSizes, rasterColor);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => EmptyOptions.Instance;

        // Only the pack data file carries the IconifyBundlePack metadata; razor files (and anything else)
        // are plain additional files, matching how the real build tags them.
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile)
        {
            if (textFile.Path.EndsWith(".icondata", StringComparison.Ordinal))
            {
                return new FileOptions(prefix);
            }

            return EmptyOptions.Instance;
        }
    }

    sealed class GlobalOptionsImpl(bool disk, string? rasterFormats, string? rasterSizes, string? rasterColor) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
        {
            if (key == "build_property.IconifyBundleMode")
            {
                value = disk ? "Disk" : "Resource";
                return true;
            }

            // The names and forms IconifyBundle.targets hands over (comma lists, colour without '#').
            value = key switch
            {
                "build_property._IconifyBundleRasterFormat" => rasterFormats,
                "build_property._IconifyBundleRasterSizes" => rasterSizes,
                "build_property._IconifyBundleRasterColor" => rasterColor,
                _ => null
            };
            return value != null;
        }
    }

    sealed class FileOptions(string prefix) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
        {
            if (key == "build_metadata.AdditionalFiles.IconifyBundlePack")
            {
                value = prefix;
                return true;
            }

            value = null;
            return false;
        }
    }

    sealed class EmptyOptions : AnalyzerConfigOptions
    {
        public static readonly EmptyOptions Instance = new();

        public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
        {
            value = null;
            return false;
        }
    }
}
