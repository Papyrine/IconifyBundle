public class IconifyBundleGeneratorTests
{
    // The shipped pack data file form: header + "name\twidth\theight\tbody" lines.
    const string featherData =
        """
        prefix=feather
        class=Feather

        activity	24	24	<path d="M12 2v20"/>
        alert-circle	24	24	<circle cx="12"/>
        1password	24	24	<rect width="24"/>

        """;

    // A stub pack class (as the compiled IconifyBundle.Feather assembly would expose) plus a consumer that
    // uses only Feather.Activity - so only that icon should be materialised.
    const string usage =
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

        public class Use
        {
            public static IconifyBundle.Icon A = IconifyBundle.Feather.Activity;
        }
        """;

    [Test]
    public Task No_data() =>
        Verify(GeneratorRunner.Run(data: null, disk: false));

    [Test]
    public Task Resource_mode_with_no_usage_emits_nothing() =>
        Verify(GeneratorRunner.Run(featherData, disk: false));

    [Test]
    public Task Resource_mode_registers_only_used_icons() =>
        Verify(GeneratorRunner.Run(featherData, disk: false, source: usage));

    [Test]
    public Task Disk_mode_emits_path_members_and_registers_only_used_icons() =>
        Verify(GeneratorRunner.Run(featherData, disk: true, source: usage));

    // .razor markup compiles via the Razor source generator, whose output this generator never sees, so
    // pack accesses there are found by scanning the markup text. Covers the unqualified form (the common
    // case, after a `@using IconifyBundle`) and the fully-qualified chain.
    const string razorUsage =
        """
        @namespace Demo
        <Iconify Value="Feather.Activity" />
        <Iconify Value="IconifyBundle.Feather.AlertCircle" />
        """;

    [Test]
    public Task Resource_mode_detects_razor_usage() =>
        Verify(GeneratorRunner.Run(featherData, disk: false, razor: razorUsage));

    // Embedded mode: the packs are referenced build-time only, so neither the runtime nor the pack assembly
    // is a reference and Feather does not bind in the generator's input. The consumer is written exactly as
    // it would be against the runtime.
    const string embeddedUsage =
        """
        using IconifyBundle;

        class Use
        {
            public static Icon A = Feather.Activity;
            public static Icon B = IconifyBundle.Feather._1password;
            public static string Svg = Feather.Activity.Svg;
        }
        """;

    [Test]
    public Task Embedded_mode_emits_core_and_only_used_icons() =>
        Verify(GeneratorRunner.Run(featherData, disk: false, source: embeddedUsage, runtime: false));

    [Test]
    public Task Embedded_mode_ignores_disk_mode() =>
        Verify(GeneratorRunner.Run(featherData, disk: true, source: embeddedUsage, runtime: false));

    [Test]
    public Task Embedded_mode_detects_razor_usage() =>
        Verify(GeneratorRunner.Run(featherData, disk: false, razor: razorUsage, runtime: false));

    [Test]
    public Task Embedded_mode_with_no_usage_emits_only_core() =>
        Verify(GeneratorRunner.Run(featherData, disk: false, runtime: false));

    // Blazor is detected by MarkupString; a stand-in is enough for the generator to add ToMarkup.
    const string componentsUsage =
        """
        namespace Microsoft.AspNetCore.Components
        {
            public readonly struct MarkupString
            {
                public MarkupString(string value) => Value = value;
                public string Value { get; }
            }
        }

        class Use
        {
            public static Microsoft.AspNetCore.Components.MarkupString A =
                IconifyBundle.IconExtensions.ToMarkup(IconifyBundle.Feather.Activity, 32, 32, "big");
        }
        """;

    [Test]
    public Task Embedded_mode_adds_markup_helpers_for_blazor() =>
        Verify(GeneratorRunner.Run(featherData, disk: false, source: componentsUsage, runtime: false));

    [Test]
    public async Task Embedded_mode_compiles_without_the_runtime()
    {
        var errors = GeneratorRunner.CompileErrors(featherData, embeddedUsage, runtime: false);
        await Assert.That(errors.Select(_ => _.ToString())).IsEmpty();
    }

    [Test]
    public async Task Embedded_mode_with_blazor_compiles_without_the_runtime()
    {
        var errors = GeneratorRunner.CompileErrors(featherData, componentsUsage, runtime: false);
        await Assert.That(errors.Select(_ => _.ToString())).IsEmpty();
    }

    // A pack where upstream renamed alert-circle to circle-alert, keeping the old name as an alias.
    const string renamedData =
        """
        prefix=feather
        class=Feather
        renamed=alert-circle circle-alert

        circle-alert	24	24	<circle cx="12"/>
        alert-circle	24	24	<circle cx="12"/>

        """;

    // The old name still compiles, with the obsolete warning naming the new member (and is not an error).
    [Test]
    public async Task Embedded_mode_renamed_icon_warns_with_the_new_name()
    {
        var diagnostics = GeneratorRunner.Compile(
            renamedData,
            """
            using IconifyBundle;

            class Use
            {
                public static Icon A = Feather.AlertCircle;
                public static Icon B = Feather.CircleAlert;
            }
            """,
            runtime: false);

        await Assert.That(diagnostics.Where(_ => _.Severity == DiagnosticSeverity.Error).Select(_ => _.ToString())).IsEmpty();
        var obsolete = diagnostics.Where(_ => _.Id == "CS0618").Select(_ => _.GetMessage()).ToList();
        await Assert.That(obsolete).IsEquivalentTo(
            ["'Feather.AlertCircle' is obsolete: 'Renamed upstream: use CircleAlert ('circle-alert').'"]);
    }

    // An access written through a using alias of the pack class counts as one written with its name.
    const string aliasUsage =
        """
        using F = IconifyBundle.Feather;

        namespace IconifyBundle
        {
            [IconifyPack("feather")]
            public static class Feather
            {
                public static Icon Activity => default;
                public static Icon AlertCircle => default;
            }
        }

        public class Use
        {
            public static IconifyBundle.Icon A = F.AlertCircle;
        }
        """;

    [Test]
    public Task Resource_mode_detects_usage_through_an_alias() =>
        Verify(GeneratorRunner.Run(featherData, disk: false, source: aliasUsage));

    // In embedded mode the aliased pack class exists only once the generator emits it, so a missed
    // alias leaves it ungenerated and the consumer fails to compile.
    [Test]
    public async Task Embedded_mode_detects_usage_through_an_alias()
    {
        var errors = GeneratorRunner.CompileErrors(
            featherData,
            """
            global using F = IconifyBundle.Feather;

            class Use
            {
                public static IconifyBundle.Icon A = F.AlertCircle;
            }
            """,
            runtime: false);
        await Assert.That(errors.Select(_ => _.ToString())).IsEmpty();
    }

    // The IDE runs the generator again on every keystroke. Typing that adds or changes no pack access
    // (here a type name half typed, so it binds to nothing) has to leave every output reused rather than
    // re-resolving the used icons of every pack.
    [Test]
    public async Task Editing_code_that_uses_no_pack_reuses_the_outputs()
    {
        var result = GeneratorRunner.RunEdit(
            featherData,
            usage + "class Edit { void M() => Consol.WriteLine(); }",
            usage + "class Edit { void M() => Consol.WriteLin(); }");

        var reasons = result
            .TrackedOutputSteps
            .SelectMany(_ => _.Value)
            .SelectMany(_ => _.Outputs)
            .Select(_ => _.Reason)
            .ToList();
        await Assert.That(reasons).IsNotEmpty();
        await Assert.That(reasons.Where(_ => _ != IncrementalStepRunReason.Cached).Select(_ => _.ToString())).IsEmpty();
    }

    // With the runtime referenced, nothing is embedded: the existing registration output is unchanged.
    [Test]
    public async Task Runtime_mode_embeds_nothing()
    {
        var result = GeneratorRunner.Run(featherData, disk: false, source: usage);
        var hints = result.GeneratedTrees.Select(_ => Path.GetFileName(_.FilePath)).ToList();
        await Assert.That(hints).IsEquivalentTo(["Feather.Registration.g.cs"]);
    }

    // A real (visible) icon body, so the raster snapshots hold something.
    static readonly string rasterData =
        $"""
         prefix=feather
         class=Feather

         {Manifest.FormatDataLine("activity", 24, 24, RasterTests.FeatherActivity)}
         {Manifest.FormatDataLine("alert-circle", 24, 24, "<circle cx=\"12\" cy=\"12\" r=\"10\"/>")}

         """;

    // Rasters are rendered into the assembly: a module initializer registering each (icon, format, size)
    // slice of one constant byte span.
    [Test]
    public Task Resource_mode_with_rasters_embeds_the_used_icons() =>
        Verify(GeneratorRunner.Run(rasterData, disk: false, source: usage, rasterFormats: "png,bmp", rasterSizes: "8", rasterColor: "336699"));

    // Disk mode: the build task writes the files; the generator registers them and emits the per-format
    // path members.
    [Test]
    public Task Disk_mode_with_rasters_emits_raster_path_members_and_registrations() =>
        Verify(GeneratorRunner.Run(rasterData, disk: true, source: usage, rasterFormats: "png,bmp", rasterSizes: "16,24"));

    // A raster path member (Feather.AlertCirclePngPath(16)) is a use of its icon.
    [Test]
    public async Task Raster_path_member_counts_as_a_use()
    {
        const string source =
            """
            namespace IconifyBundle
            {
                [IconifyPack("feather")]
                public static class Feather;
            }

            public class Use
            {
                public static object A = IconifyBundle.Feather.AlertCirclePngPath(16);
            }
            """;

        var result = GeneratorRunner.Run(rasterData, disk: true, source: source, rasterSizes: "16");
        var registration = result.Results.Single().GeneratedSources.Single(_ => _.HintName == "Feather.Rasters.g.cs");

        await Assert.That(registration.SourceText.ToString()).Contains("""RegisterRasterFile("feather", "alert-circle", "png", 16)""");
    }

    [Test]
    public Task Invalid_raster_properties_report_IB0001() =>
        Verify(GeneratorRunner.Run(rasterData, disk: false, source: usage, rasterFormats: "gif", rasterSizes: "16"));

    [Test]
    public Task Unsupported_svg_features_report_IB0002()
    {
        var data =
            $"""
             prefix=feather
             class=Feather

             {Manifest.FormatDataLine("activity", 24, 24, "<path stroke=\"currentColor\" stroke-dasharray=\"2\" d=\"M0 12h24\"/>")}

             """;

        return Verify(GeneratorRunner.Run(data, disk: false, source: usage, rasterSizes: "4"));
    }

    // Embedded mode: the consumer reads rasters through the generated Icon, as it would through the runtime's.
    const string embeddedRasterUsage =
        """
        using IconifyBundle;

        public static class Use
        {
            public static byte[] Png() => Feather.Activity.Png(16).ToArray();
            public static byte[] Bmp() => Feather.Activity.Bmp(16).ToArray();
            public static int[] PngSizes() => System.Linq.Enumerable.ToArray(Feather.Activity.PngSizes);
            public static int[] AlertSizes() => System.Linq.Enumerable.ToArray(Feather.AlertCircle.BmpSizes);

            public static string Missing()
            {
                try
                {
                    Feather.Activity.OpenPng(99);
                    return "";
                }
                catch (System.Collections.Generic.KeyNotFoundException exception)
                {
                    return exception.Message;
                }
            }
        }
        """;

    // Rasters are embedded with the pack class: one table for every pack, read by Icon's raster members.
    [Test]
    public Task Embedded_mode_with_rasters_embeds_the_used_icons() =>
        Verify(GeneratorRunner.Run(rasterData, disk: false, source: embeddedRasterUsage, runtime: false, rasterFormats: "png,bmp", rasterSizes: "8", rasterColor: "336699"));

    // The embedded rasters read back as the bytes the rasteriser renders, with no runtime to register them.
    [Test]
    public async Task Embedded_mode_rasters_read_back_without_the_runtime()
    {
        var assembly = GeneratorRunner.LoadEmbedded(rasterData, embeddedRasterUsage, rasterFormats: "png,bmp", rasterSizes: "16,24");
        var use = assembly.GetType("Use")!;
        object? Call(string method) => use.GetMethod(method)!.Invoke(null, null);

        await Assert.That((byte[]) Call("Png")!).IsEquivalentTo(IconifyBundle.Raster.IconRaster.Encode(RasterTests.FeatherActivity, 24, 24, 16, 0xFF000000, "png"));
        await Assert.That((byte[]) Call("Bmp")!).IsEquivalentTo(IconifyBundle.Raster.IconRaster.Encode(RasterTests.FeatherActivity, 24, 24, 16, 0xFF000000, "bmp"));
        await Assert.That((int[]) Call("PngSizes")!).IsEquivalentTo([16, 24]);
        await Assert.That((int[]) Call("AlertSizes")!).IsEquivalentTo([16, 24]);
        await Assert.That((string) Call("Missing")!).Contains("Available sizes: 16, 24. Add 99 to IconifyBundleRasterSizes");
    }

    // Icon's raster members name EmbeddedRasters, so it is there, empty, before any icon is used.
    [Test]
    public async Task Embedded_mode_with_rasters_and_no_usage_compiles()
    {
        var errors = GeneratorRunner.CompileErrors(
            rasterData,
            """
            class Use
            {
                static int Count(IconifyBundle.Icon icon) => icon.PngSizes.Count;
            }
            """,
            runtime: false,
            rasterSizes: "16");
        await Assert.That(errors.Select(_ => _.ToString())).IsEmpty();
    }
}
