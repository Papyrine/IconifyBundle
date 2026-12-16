// What one keystroke costs the generator in the IDE. Every edit is a new compilation, handed to the
// driver kept from the run before, which decides what it can reuse. The edit here changes a string in
// one method body of one file, so nothing a consumer would see changes: no usage appears or goes away.
//
// EditOnly is the edit with nothing to run, so Generator minus EditOnly is the generator's cost.
// CompileDiagnostics binds every method body of the same edited compilation, for scale: it is roughly
// what a build spends binding the project once.

[MemoryDiagnoser]
public class EditBenchmarks
{
    [Params(25, 100)]
    public int FileCount { get; set; }

    CSharpCompilation compilation = null!;
    SyntaxTree edited = null!;
    SyntaxTree[] edits = null!;
    GeneratorDriver driver = null!;
    GeneratorDriver idleDriver = null!;
    int edit;

    [GlobalSetup]
    public void Setup()
    {
        var trees = new List<SyntaxTree>
        {
            Parse(pack)
        };
        for (var index = 0; index < FileCount; index++)
        {
            trees.Add(Parse(Source(index, "first")));
        }

        edited = trees[^1];
        edits =
        [
            Parse(Source(FileCount - 1, "second")),
            Parse(Source(FileCount - 1, "third"))
        ];

        compilation = CSharpCompilation.Create(
            "Benchmark",
            trees,
            references,
            new(OutputKind.DynamicallyLinkedLibrary));

        var errors = compilation
            .GetDiagnostics()
            .Where(_ => _.Severity == DiagnosticSeverity.Error)
            .ToList();
        if (errors.Count > 0)
        {
            throw new(string.Join(Environment.NewLine, errors));
        }

        driver = CSharpGeneratorDriver
            .Create(
                generators: [new IconifyBundleGenerator().AsSourceGenerator()],
                additionalTexts: [new Text("feather.icondata", data)],
                parseOptions: parseOptions,
                optionsProvider: new Options())
            .RunGenerators(compilation);

        // The registration lists the icons the corpus uses, so the usages were found
        var registration = driver
            .GetRunResult()
            .GeneratedTrees
            .SingleOrDefault(_ => _.FilePath.EndsWith("Feather.Registration.g.cs", StringComparison.Ordinal));
        if (registration == null ||
            !registration.ToString().Contains("\"activity\"") ||
            !registration.ToString().Contains("\"alert-circle\""))
        {
            throw new("The generator did not register the icons the corpus uses");
        }

        idleDriver = CSharpGeneratorDriver.Create([], parseOptions: parseOptions);
    }

    // Dropping this case's compilations and driver state, then a full collection, starts the next
    // case on a clean heap, so a case measures the same in a full run as it does alone
    [GlobalCleanup]
    public void Cleanup()
    {
        compilation = null!;
        driver = null!;
        idleDriver = null!;
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }

    [Benchmark(Baseline = true)]
    public GeneratorDriver EditOnly() =>
        idleDriver.RunGenerators(Next());

    [Benchmark]
    public GeneratorDriver Generator() =>
        driver = driver.RunGenerators(Next());

    [Benchmark]
    public int CompileDiagnostics() =>
        Next().GetDiagnostics().Length;

    // A new compilation every time, as the IDE makes one per edit, alternating between two edits so
    // the edited file always differs from the run before
    Compilation Next()
    {
        edit++;
        return compilation.ReplaceSyntaxTree(edited, edits[edit % 2]);
    }

    static SyntaxTree Parse(string source) =>
        CSharpSyntaxTree.ParseText(source, parseOptions);

    static CSharpParseOptions parseOptions = new(LanguageVersion.Preview);

    // The pack data file, cut to a few icons. Its size only matters when the outputs are rebuilt, and an edit
    // that changes no pack access leaves them cached.
    const string data =
        """
        prefix=feather
        class=Feather

        activity	24	24	<path d="M22 12h-4l-3 9L9 3l-3 9H2"/>
        airplay	24	24	<path d="M5 17H4a2 2 0 0 1-2-2V5"/>
        alert-circle	24	24	<circle cx="12" cy="12" r="10"/>

        """;

    // The pack class as the Feather pack assembly exposes it
    const string pack =
        """
        namespace IconifyBundle
        {
            [IconifyPack("feather")]
            public static class Feather
            {
                public static Icon Activity => default;
                public static Icon AlertCircle => default;
            }
        }

        namespace Sample
        {
            public class Item
            {
                public string Name { get; set; } = "";
                public int Count { get; set; }
                public System.DateTime Created { get; set; }
            }
        }
        """;

    // Ordinary service code: member accesses on types, locals, parameters, fields and lambda
    // parameters, as most of a project is. Every tenth file uses an icon.
    static string Source(int index, string variant)
    {
        var icon = "";
        if (index % 10 == 0)
        {
            icon = $"public static Icon Icon => Feather.{(index % 20 == 0 ? "Activity" : "AlertCircle")};";
        }

        return $$"""
                 #nullable enable
                 using System;
                 using System.Collections.Generic;
                 using System.Linq;
                 using System.Text;
                 using IconifyBundle;

                 namespace Sample;

                 public class Service{{index}}
                 {
                     readonly List<Item> items = new();
                     readonly Dictionary<string, Item> byName = new(StringComparer.Ordinal);

                     {{icon}}

                     public void Add(Item item)
                     {
                         if (string.IsNullOrWhiteSpace(item.Name))
                         {
                             throw new ArgumentException("{{variant}}", nameof(item));
                         }

                         items.Add(item);
                         byName[item.Name.Trim()] = item;
                         Console.WriteLine(item.Name.Length);
                     }

                     public string Describe(Item item)
                     {
                         var builder = new StringBuilder();
                         builder.Append(item.Name.Trim());
                         builder.Append(Environment.NewLine);
                         builder.Append(Math.Max(item.Count, items.Count));
                         builder.Append(item.Created.Year);
                         foreach (var other in items.Where(_ => _.Name.Length > 0).OrderBy(_ => _.Count))
                         {
                             builder.Append(other.Name.ToUpperInvariant());
                         }

                         return builder.ToString();
                     }

                     public int Total() =>
                         items.Sum(_ => _.Count) + byName.Count + DateTime.Now.Day;

                     public Item? Find(string name)
                     {
                         if (byName.TryGetValue(name, out var item))
                         {
                             return item;
                         }

                         return items.FirstOrDefault(_ => string.Equals(_.Name, name, StringComparison.OrdinalIgnoreCase));
                     }

                     public IEnumerable<string> Recent(int days)
                     {
                         var cutoff = DateTime.UtcNow.AddDays(-days);
                         return items
                             .Where(_ => _.Created > cutoff)
                             .Select(_ => _.Name.ToLowerInvariant())
                             .Distinct(StringComparer.Ordinal);
                     }

                     public string Summary() =>
                         string.Join(", ", items.Select(_ => $"{_.Name}: {_.Count}")) + Environment.NewLine;
                 }
                 """;
    }

    // The platform and IconifyBundle runtime, so [IconifyPack] and Icon bind, as for a consumer
    // referencing the packages
    static List<MetadataReference> references =
        ((string) AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Where(_ => _.Length > 0)
        .Select(MetadataReference (_) => MetadataReference.CreateFromFile(_))
        .ToList();

    sealed class Text(string path, string text) : AdditionalText
    {
        public override string Path { get; } = path;

        public override SourceText GetText(CancellationToken cancel = default) =>
            SourceText.From(text);
    }

    sealed class Options : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new Values("build_property.IconifyBundleMode", "Resource");

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) =>
            Values.Empty;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) =>
            new Values("build_metadata.AdditionalFiles.IconifyBundlePack", "feather");
    }

    sealed class Values(string? key, string? value) : AnalyzerConfigOptions
    {
        public static readonly Values Empty = new(null, null);

        public override bool TryGetValue(string name, [NotNullWhen(true)] out string? result)
        {
            if (name == key)
            {
                result = value!;
                return true;
            }

            result = null;
            return false;
        }
    }
}
