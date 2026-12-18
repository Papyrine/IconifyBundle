# IconifyBundle


[![Build status](https://github.com/Papyrine/IconifyBundle/actions/workflows/build.yml/badge.svg)](https://github.com/Papyrine/IconifyBundle/actions/workflows/build.yml)
[![NuGet Status](https://img.shields.io/nuget/v/IconifyBundle.svg)](https://www.nuget.org/packages/IconifyBundle/)

Strongly-typed [Iconify](https://iconify.design/) icons for .NET. Only the referenced icons are bundled - either baked into the consuming assembly (Resource mode) or written to the build output as `.svg` files (Disk mode), optionally with [PNG/BMP renderings](#png-and-bmp) made at build time. Blazor helpers included.


## Open Source Maintenance Fee

This project participates in the [Open Source Maintenance Fee](https://opensourcemaintenancefee.org). The source code is freely available under the terms of the [license](license.txt). To support sustainable maintenance, use of the project's official binary releases in revenue-generating activities and all government agencies requires adherence to the [Open Source Maintenance Fee EULA](OsmfEula.txt). The fee is paid by [sponsoring Papyrine](https://github.com/sponsors/Papyrine).

This project uses [SponsorCheck](https://github.com/SimonCropp/SponsorCheck) to surface a build-time reminder in consuming projects that are not yet sponsoring.


## How it works

* **`IconifyBundle`** — the core runtime (`Icon`, `IconPack`, `SvgBuilder`, `IconRegistry`).
* **`IconifyBundle.<Pack>`** — one NuGet per Iconify pack (e.g. `IconifyBundle.Feather`). Each pack ships a precompiled, strongly-typed class (e.g. `Feather`) with a member per icon (e.g. `Feather.Activity`), the pack's icon data (a build-time file, **not** embedded in the assembly), and the IconifyBundle source generator (as an analyzer). So a **single reference** to the pack suffices - it pulls the `IconifyBundle` runtime in transitively and runs the generator in the consuming project. These packages are produced on demand by the `PackBuilder` test, which downloads each pack from the Iconify data and packs it; they are *not* committed to source control.
* The generator detects which icons are referenced (member accesses like `Feather.Activity`) and **materialises only those** - so the pack assemblies stay tiny and the build only carries the icons in  use.


## Delivery

The two modes are mutually exclusive, selected by the `IconifyBundleMode` MSBuild property.


### Resource mode (default)

The referenced icons are baked into the consuming assembly, so the generated API exposes string/stream
access with no files on disk (`Feather.Activity.Svg`, `Feather.Activity.OpenStream()`). Nothing to
configure - reference a pack and use it.


### Disk mode

The referenced icons are written to the build and publish output as `.svg` files (under `iconifybundle/<prefix>/`, e.g. to serve them as static assets), and the generated API additionally exposes file paths (`Feather.ActivityPath`):

```xml
<PropertyGroup>
  <IconifyBundleMode>Disk</IconifyBundleMode>
</PropertyGroup>
```

`Feather.ActivityPath` (and `Feather.PathOf("activity")`) return the path under the output directory. The strongly-typed `...Path` members require C# 14 (emitted as static extension properties).

> Only icons referenced through the strongly-typed API are materialised. Dynamic, string-based lookups
> (`Feather.PathOf(name)`, the `IconPack` indexer) resolve only icons that were *also* referenced
> statically somewhere; otherwise they throw.
>
> This selection happens at **compile time**, not at trim or publish time. A
> `not materialised` error means the icon was never referenced through a member access
> the generator could see - not that trimming removed it. Materialised icons run their
> registration from a module initializer that the trimmer preserves.


### PNG and BMP

For UI stacks that cannot draw SVG (WinForms, for example), the referenced icons can also be rendered to
PNG or BMP **at build time**, in any mode, so the app needs no SVG renderer at runtime. For an app that
should carry nothing but the images, [build-time only](#build-time-only-no-runtime-dependency) references
embed the rasters with no IconifyBundle assembly at runtime:

```xml
<PropertyGroup>
  <IconifyBundleRasterSizes>16;20;24;32</IconifyBundleRasterSizes>
  <IconifyBundleRasterFormat>png</IconifyBundleRasterFormat>
  <IconifyBundleRasterColor>#1E90FF</IconifyBundleRasterColor>
</PropertyGroup>
```

| Property | Value | Default |
|---|---|---|
| `IconifyBundleRasterSizes` | Pixel sizes, separated by `;` or `,` (1 to 1024). Rasters are produced only when this is set. | none |
| `IconifyBundleRasterFormat` | `png`, `bmp`, or `png;bmp`. | `png` |
| `IconifyBundleRasterColor` | The colour used for `currentColor`: `#RGB`, `#RRGGBB`, `#RRGGBBAA`, or a CSS colour name. Colours written into an icon itself are kept. | `#000000` |

Each raster is a square of the given size, with the icon scaled to fit and centred (as an `<svg>` of that
width and height would show it), on a transparent background. The selection rule is the same as for the
SVG: only icons referenced through the strongly-typed API are rendered. Each listed size is rendered
separately, so list every size the app draws at (for example its icon sizes at each DPI scale: 16px and
20px icons at 100-200% need `16;20;24;25;28;30;32;35;40`). The colour is fixed at build time.

In **Resource mode** the bytes are baked into the assembly next to the SVG:

<!-- snippet: RasterResourceUsage -->
<a id='snippet-RasterResourceUsage'></a>
```cs
// A PNG rendered at build time, at any size listed in IconifyBundleRasterSizes...
using var stream = Feather.Activity.OpenPng(24);

// ...or its bytes, e.g. for a data: URI.
var png = Feather.Activity.Png(16);

// The sizes produced for the icon: [16, 24].
var sizes = Feather.Activity.PngSizes;
```
<sup><a href='/IntegrationTests/IntegrationTests/RasterTests.cs#L13-L22' title='Snippet source file'>snippet source</a> | <a href='#snippet-RasterResourceUsage' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

In **Disk mode** the files are written to the build and publish output as
`iconifybundle/<prefix>/<size>/<name>.<format>`, with a path member per format. `Icon.OpenPng` and `Icon.Png`
read those files, so the same code works in both modes:

<!-- snippet: RasterDiskUsage -->
<a id='snippet-RasterDiskUsage'></a>
```cs
// iconifybundle/feather/16/activity.png under the output directory.
var path = Feather.ActivityPngPath(16);

// The same file, for an icon picked by name.
var byName = Feather.PngPathOf("activity", 16);

// Icon.OpenPng/Png read the file in Disk mode, so the code is the same in both modes.
using var stream = Feather.Activity.OpenPng(16);
```
<sup><a href='/IntegrationTests/DiskModeConsumer/DiskRasterTests.cs#L10-L19' title='Snippet source file'>snippet source</a> | <a href='#snippet-RasterDiskUsage' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

`OpenBmp`, `Bmp` and `BmpSizes` (and `...BmpPath(size)`/`BmpPathOf` in Disk mode) are the BMP equivalents.
Asking for a size or format that was not produced throws a `KeyNotFoundException` naming the sizes that were.

A WinForms example, picking the size for the control's DPI:

```csharp
var size = (int)Math.Round(16 * control.DeviceDpi / 96.0);
// GDI+ reads the stream for the bitmap's lifetime, so it is not disposed here.
var bitmap = new Bitmap(Fluent.Folder24Regular.OpenPng(size));
```

PNGs are 8 bits per channel with alpha, stored as RGBA, grey+alpha or a palette, whichever compresses
smallest; every PNG decoder reads them back to the same RGBA pixels. BMPs are 32-bit BGRA with a
`BITMAPV5HEADER` alpha mask, which GDI+ and WIC load with transparency. Both are tagged 96 DPI.

#### Rendering

The rasters are drawn by a small rasteriser built into IconifyBundle's source generator (Resource mode) and
build task (Disk mode); it adds nothing to the runtime package. It is fully managed, so it runs inside the
compiler and MSBuild on any OS, and its output (including the PNG compression) does not depend on the host,
so builds stay deterministic and both modes produce identical bytes.

It covers what monochrome icon sets are made of: `path`, the basic shapes (`rect`, `circle`, `ellipse`,
`line`, `polyline`, `polygon`), `g` and `use`, nonzero and even-odd fills, strokes (caps, joins, miter limit),
opacity, transforms, `style` attributes and `currentColor` - every icon in sets such as Feather, Fluent,
Lucide, Material Design Icons, Material Symbols, Tabler or Phosphor, and about 95% of all Iconify icons.
Masks, clip paths, filters, dashes, animation and text are not rendered, and gradients are drawn in the
average of their stops; these occur mostly in the multicolour emoji sets and the animated sets.

Build diagnostics:

* `IB0001` (error): the raster properties are not valid.
* `IB0002` (warning): a referenced icon uses SVG features the rasteriser does not render, so its PNG/BMP may
  differ from the SVG.
* `IB0003` (warning): a referenced icon could not be rasterised; it gets no PNG/BMP.


## Usage

```csharp
Icon icon = Feather.Activity;

// full <svg> document
string svg = icon.Svg;
using Stream stream = icon.OpenStream();
```

The lower-level runtime API (the same `Icon` type the generated members return):

<!-- snippet: RuntimeUsage -->
<a id='snippet-RuntimeUsage'></a>
```cs
// An Icon carries the pack prefix, the icon name, the inner SVG body, and intrinsic size.
var icon = new Icon(
    "feather",
    "activity",
    """<path stroke="currentColor" d="M12 2v20"/>""",
    24,
    24);

// full <svg> document
var svg = icon.Svg;

// UTF-8 stream of the SVG
using var stream = icon.OpenStream();
```
<sup><a href='/src/Tests/Snippets.cs#L6-L20' title='Snippet source file'>snippet source</a> | <a href='#snippet-RuntimeUsage' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->


## Blazor

```razor
@using IconifyBundle

<Iconify Value="Feather.Activity" Width="32" Height="32" class="text-primary" />
```

The `<Iconify>` component renders the icon as an inline `<svg>` (extra attributes like `class`/`style` are splatted onto it). There is also an `Icon.ToMarkup()` extension returning a `MarkupString`.


## Build-time only (no runtime dependency)

A library can use icons without taking a runtime dependency on any IconifyBundle assembly, so neither its
package nor the apps that consume it carry one. Reference the packs build-time only:

```xml
<PackageReference Include="IconifyBundle" PrivateAssets="all" IncludeAssets="build;buildtransitive" />
<PackageReference Include="IconifyBundle.Feather" PrivateAssets="all" IncludeAssets="build;buildtransitive" />
```

Only the build assets flow: the generator and the pack's icon data. With no IconifyBundle assembly referenced,
the generator embeds everything the code needs into the consuming assembly as `internal` types:

* `Icon` and `SvgBuilder`, plus the `ToMarkup` extensions when the project references Blazor.
* The pack class (e.g. `Feather`), with a member for each icon the assembly uses and only those, each
  carrying its icon data inline.
* With [PNG or BMP](#png-and-bmp) rendering on, `Icon`'s raster members (`OpenPng(size)`, `Png(size)`,
  `PngSizes` and the `Bmp` equivalents) and the rendered bytes, as constant data in the assembly.

Code is written exactly as against the runtime (`Feather.Activity`, `icon.Svg`, `icon.ToMarkup()`). The
embedded types are internal, so:

* They cannot appear in the library's public API.
* The `<Iconify>` component is not available (Razor only binds public components). Render with
  `@icon.ToMarkup()` instead.
* The runtime-only APIs (`IconPack`, `IconRegistry`, `IconifyJson`, `PathOf`, `PngPathOf`) are not embedded,
  and Disk mode is ignored: the icon data, and any rasters, are always baked in.

Embedded mode is chosen automatically when the compilation has no `IconifyBundle` assembly reference.
Naming `IconifyBundle` directly, as above, ensures the build gets a generator version that supports it.


## Iconify JSON

The static `IconifyJson` class reads and writes the [iconify JSON format](https://iconify.design/docs/types/iconify-json.html)- the same shape published as `@iconify-json/*` and consumed by tooling like [Mermaid](https://github.com/mermaid-js/mermaid) and [Naiad](https://github.com/Papyrine/Naiad) - so IconifyBundle icons can be handed to any iconify-format consumer and arbitrary iconify JSON can be parsed back into `Icon`s. Three flows are supported.


### Writing iconify JSON

Serialise any set of `Icon`s as iconify-format JSON - to a string, a stream, or a file (sync and async). The pack prefix is taken from the icons (every `Icon` carries its pack `Prefix`), so callers do not pass it separately - and mixing icons from different packs in one call is rejected. Width/height shared by every icon are hoisted to the top level and omitted per-icon (the canonical shape; pass `IconifyJsonOptions { HoistCommonSize = false }` to opt out).

<!-- snippet: IconifyJsonSerialise -->
<a id='snippet-IconifyJsonSerialise'></a>
```cs
// The strongly-typed members from any IconifyBundle.<Pack> (e.g. Feather.Box,
// AntDesign.HomeOutlined) are the icons - just pass them in. Each Icon carries its pack
// prefix, so the prefix is derived from the icons - no need to pass it.

// As a JSON string...
var json = IconifyJson.Serialize(Feather.Box, Feather.Database);

// ...or as a stream (handy for feeding into a consumer that takes iconify JSON, e.g.
// Naiad's IconPack.Load).
using var stream = IconifyJson.OpenReadStream(Feather.Box, Feather.Database);

// ...or write directly to a file (sync/async).
IconifyJson.WriteToFile("sample.json", [Feather.Box, Feather.Database]);
```
<sup><a href='/IntegrationTests/IntegrationTests/ConsumeTests.cs#L46-L60' title='Snippet source file'>snippet source</a> | <a href='#snippet-IconifyJsonSerialise' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->


Options:

* `Indented` - pretty-print, default off.
* `HoistCommonSize` - default on; factors a shared width/height up to the pack root. Set `false` to keep dimensions on every icon even when they match.
* `Info` - the iconify `info` block: name, author, license.

Equivalent `IconPack` overloads serialise the materialised icons of a runtime pack, e.g. `IconifyJson.Serialize(IconPack.ForPrefix("feather"))`.


### Reading iconify JSON

Parse iconify JSON (from a string, stream, or file) into an `IconifyPack` - the prefix, the icons, and any `info` block:

<!-- snippet: IconifyJsonRead -->
<a id='snippet-IconifyJsonRead'></a>
```cs
// Parse iconify-format JSON back into an IconifyPack (prefix + icons + optional info).
const string source =
    """
    {
      "prefix": "sample",
      "width": 24,
      "height": 24,
      "icons": {
        "box": {
          "body": "<rect/>"
        }
      }
    }
    """;
var pack = IconifyJson.Parse(source);
// "sample"
Console.WriteLine(pack.Prefix);
// 1
Console.WriteLine(pack.Icons.Count);
foreach (var icon in pack.Icons)
{
    Console.WriteLine($"{icon.Name}: {icon.Body} ({icon.Width}x{icon.Height})");
}
```
<sup><a href='/src/Tests/Snippets.cs#L28-L52' title='Snippet source file'>snippet source</a> | <a href='#snippet-IconifyJsonRead' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

Per-icon `width`/`height` fall back to the top-level defaults (16×16 if neither is specified, matching the iconify spec).


### Upstream pack passthrough

Every `IconifyBundle.<Pack>` assembly embeds its full upstream pack data as a manifest resource, so the entire `@iconify-json/<pack>` dataset is available at runtime - not only the icons a consumer has materialised. Pass the pack class to `IconifyJson.OpenPackStream` / `ReadPack`:

<!-- snippet: IconifyJsonUpstream -->
<a id='snippet-IconifyJsonUpstream'></a>
```cs
// Open the full upstream pack data embedded in any IconifyBundle.<Pack> assembly. Pass the
// strongly-typed pack class (e.g. typeof(Feather)) - the result is the entire
// @iconify-json/<pack> dataset, not just the icons your project has materialised.
using var stream = IconifyJson.OpenPackStream(packClass);

// Or get the parsed pack back directly.
var pack = IconifyJson.ReadPack(packClass);
Console.WriteLine($"{pack.Prefix}: {pack.Icons.Count} icons");
```
<sup><a href='/src/Tests/Snippets.cs#L57-L66' title='Snippet source file'>snippet source</a> | <a href='#snippet-IconifyJsonUpstream' title='Start of snippet'>anchor</a></sup>
<!-- endSnippet -->

Use this when the whole pack is needed (for example handing the full Feather set to [Naiad](https://github.com/Papyrine/Naiad)'s `IconPack.Load`); for a slim, build-time-checked subset, prefer the write APIs above with the strongly-typed members directly.


## Building locally

```
dotnet build src -c Release
src\PackBuilder\bin\Release\net10.0\PackBuilder.exe   # downloads packs, builds IconifyBundle.<Pack> nugets
dotnet build IntegrationTests -c Release
dotnet build sample -c Release
```


## Notes

https://github.com/iconify/icon-sets/blob/master/collections.md


## NuGet packages

https://www.nuget.org/packages/IconifyBundle/

One NuGet per Iconify pack. The list is generated when the packs are built.

> **Note:** some Iconify packs are not published because their license is incompatible with redistribution in a public, commercially-consumable NuGet:<!-- include: packs. path: /src/packs.include.md -->
> - **Non-commercial (CC BY-NC*)**: [cbi](https://icon-sets.iconify.design/cbi/), [ps](https://icon-sets.iconify.design/ps/)
> - **Copyleft (GPL)**: [dashicons](https://icon-sets.iconify.design/dashicons/), [et](https://icon-sets.iconify.design/et/), [gala](https://icon-sets.iconify.design/gala/), [gridicons](https://icon-sets.iconify.design/gridicons/), [icomoon-free](https://icon-sets.iconify.design/icomoon-free/), [wordpress](https://icon-sets.iconify.design/wordpress/)

| Package | Iconify | License | NuGet size | Assembly size |
|---|---|---|--:|--:|
| [IconifyBundle.Academicons](https://www.nuget.org/packages/IconifyBundle.Academicons) | [academicons](https://icon-sets.iconify.design/academicons/) | [OFL](https://scripts.sil.org/cms/scripts/page.php?site_id=nrsi&id=OFL) | 276.6KB | 300.5KB |
| [IconifyBundle.AkarIcons](https://www.nuget.org/packages/IconifyBundle.AkarIcons) | [akar-icons](https://icon-sets.iconify.design/akar-icons/) | [MIT](https://github.com/artcoholic/akar-icons/blob/master/LICENSE) | 138.4KB | 208KB |
| [IconifyBundle.Andrsrxn](https://www.nuget.org/packages/IconifyBundle.Andrsrxn) | [andrsrxn](https://icon-sets.iconify.design/andrsrxn/) | [MIT](https://github.com/andrsrxn/icons/blob/main/LICENSE) | 1.2MB | 2.9MB |
| [IconifyBundle.AntDesign](https://www.nuget.org/packages/IconifyBundle.AntDesign) | [ant-design](https://icon-sets.iconify.design/ant-design/) | [MIT](https://github.com/ant-design/ant-design-icons/blob/master/LICENSE) | 372.9KB | 714KB |
| [IconifyBundle.Arcticons](https://www.nuget.org/packages/IconifyBundle.Arcticons) | [arcticons](https://icon-sets.iconify.design/arcticons/) | [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/) | 6.6MB | 12.3MB |
| [IconifyBundle.AtIcons](https://www.nuget.org/packages/IconifyBundle.AtIcons) | [at-icons](https://icon-sets.iconify.design/at-icons/) | [MIT](https://github.com/Voxybuns/at-icons/blob/main/LICENSE) | 185KB | 292KB |
| [IconifyBundle.Basil](https://www.nuget.org/packages/IconifyBundle.Basil) | [basil](https://icon-sets.iconify.design/basil/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 213.5KB | 376.5KB |
| [IconifyBundle.Bi](https://www.nuget.org/packages/IconifyBundle.Bi) | [bi](https://icon-sets.iconify.design/bi/) | [MIT](https://github.com/twbs/icons/blob/main/LICENSE.md) | 522.7KB | 1.2MB |
| [IconifyBundle.BitcoinIcons](https://www.nuget.org/packages/IconifyBundle.BitcoinIcons) | [bitcoin-icons](https://icon-sets.iconify.design/bitcoin-icons/) | [MIT](https://github.com/BitcoinDesign/Bitcoin-Icons/blob/main/LICENSE-MIT) | 107KB | 167.5KB |
| [IconifyBundle.Boxicons](https://www.nuget.org/packages/IconifyBundle.Boxicons) | [boxicons](https://icon-sets.iconify.design/boxicons/) | [MIT](https://github.com/box-icons/boxicons-core/blob/main/LICENSE) | 689.2KB | 1.7MB |
| [IconifyBundle.Bpmn](https://www.nuget.org/packages/IconifyBundle.Bpmn) | [bpmn](https://icon-sets.iconify.design/bpmn/) | [OFL](https://github.com/bpmn-io/bpmn-font/blob/master/LICENSE) | 202KB | 289KB |
| [IconifyBundle.Brandico](https://www.nuget.org/packages/IconifyBundle.Brandico) | [brandico](https://icon-sets.iconify.design/brandico/) | [CC BY SA](https://creativecommons.org/licenses/by-sa/3.0/) | 83.9KB | 64.5KB |
| [IconifyBundle.Bx](https://www.nuget.org/packages/IconifyBundle.Bx) | [bx](https://icon-sets.iconify.design/bx/) | [MIT](https://github.com/box-icons/boxicons/blob/main/LICENSE) | 456KB | 747.5KB |
| [IconifyBundle.Bxl](https://www.nuget.org/packages/IconifyBundle.Bxl) | [bxl](https://icon-sets.iconify.design/bxl/) | [MIT](https://github.com/box-icons/boxicons-core/blob/main/LICENSE) | 249.4KB | 281.5KB |
| [IconifyBundle.Bxs](https://www.nuget.org/packages/IconifyBundle.Bxs) | [bxs](https://icon-sets.iconify.design/bxs/) | [MIT](https://github.com/box-icons/boxicons/blob/main/LICENSE) | 158.3KB | 247KB |
| [IconifyBundle.Bytesize](https://www.nuget.org/packages/IconifyBundle.Bytesize) | [bytesize](https://icon-sets.iconify.design/bytesize/) | [MIT](https://github.com/danklammer/bytesize-icons/blob/master/LICENSE.md) | 40KB | 29.5KB |
| [IconifyBundle.Carbon](https://www.nuget.org/packages/IconifyBundle.Carbon) | [carbon](https://icon-sets.iconify.design/carbon/) | [Apache 2.0](https://www.apache.org/licenses/LICENSE-2.0) | 728.5KB | 1.3MB |
| [IconifyBundle.Catppuccin](https://www.nuget.org/packages/IconifyBundle.Catppuccin) | [catppuccin](https://icon-sets.iconify.design/catppuccin/) | [MIT](https://github.com/catppuccin/vscode-icons/blob/main/LICENSE) | 163.4KB | 332.5KB |
| [IconifyBundle.Charm](https://www.nuget.org/packages/IconifyBundle.Charm) | [charm](https://icon-sets.iconify.design/charm/) | [MIT](https://github.com/jaynewey/charm-icons/blob/main/LICENSE) | 57.2KB | 85KB |
| [IconifyBundle.Ci](https://www.nuget.org/packages/IconifyBundle.Ci) | [ci](https://icon-sets.iconify.design/ci/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 162KB | 308.5KB |
| [IconifyBundle.Cib](https://www.nuget.org/packages/IconifyBundle.Cib) | [cib](https://icon-sets.iconify.design/cib/) | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) | 965.9KB | 1.2MB |
| [IconifyBundle.Cif](https://www.nuget.org/packages/IconifyBundle.Cif) | [cif](https://icon-sets.iconify.design/cif/) | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) | 2MB | 3.3MB |
| [IconifyBundle.Cil](https://www.nuget.org/packages/IconifyBundle.Cil) | [cil](https://icon-sets.iconify.design/cil/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 215KB | 304.5KB |
| [IconifyBundle.CircleFlags](https://www.nuget.org/packages/IconifyBundle.CircleFlags) | [circle-flags](https://icon-sets.iconify.design/circle-flags/) | [MIT](https://github.com/HatScripts/circle-flags/blob/gh-pages/LICENSE) | 249.7KB | 490KB |
| [IconifyBundle.Circum](https://www.nuget.org/packages/IconifyBundle.Circum) | [circum](https://icon-sets.iconify.design/circum/) | [MPL 2.0](https://github.com/Klarr-Agency/Circum-Icons/blob/main/LICENSE) | 137.6KB | 196.5KB |
| [IconifyBundle.Clarity](https://www.nuget.org/packages/IconifyBundle.Clarity) | [clarity](https://icon-sets.iconify.design/clarity/) | [MIT](https://github.com/vmware/clarity-assets/blob/master/LICENSE) | 311.2KB | 840.5KB |
| [IconifyBundle.Codex](https://www.nuget.org/packages/IconifyBundle.Codex) | [codex](https://icon-sets.iconify.design/codex/) | [MIT](https://github.com/davidabou/icons/blob/master/LICENSE) | 60.7KB | 71KB |
| [IconifyBundle.Codicon](https://www.nuget.org/packages/IconifyBundle.Codicon) | [codicon](https://icon-sets.iconify.design/codicon/) | [CC BY 4.0](https://github.com/microsoft/vscode-codicons/blob/main/LICENSE) | 268.3KB | 418KB |
| [IconifyBundle.Coolicons](https://www.nuget.org/packages/IconifyBundle.Coolicons) | [coolicons](https://icon-sets.iconify.design/coolicons/) | [MIT](https://github.com/krystonschwarze/coolicons/blob/main/LICENSE) | 1.8MB | 11.3MB |
| [IconifyBundle.Covid](https://www.nuget.org/packages/IconifyBundle.Covid) | [covid](https://icon-sets.iconify.design/covid/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 83.2KB | 117.5KB |
| [IconifyBundle.Cryptocurrency](https://www.nuget.org/packages/IconifyBundle.Cryptocurrency) | [cryptocurrency](https://icon-sets.iconify.design/cryptocurrency/) | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) | 514.2KB | 658KB |
| [IconifyBundle.CryptocurrencyColor](https://www.nuget.org/packages/IconifyBundle.CryptocurrencyColor) | [cryptocurrency-color](https://icon-sets.iconify.design/cryptocurrency-color/) | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) | 517.7KB | 651KB |
| [IconifyBundle.Cuida](https://www.nuget.org/packages/IconifyBundle.Cuida) | [cuida](https://icon-sets.iconify.design/cuida/) | [Apache 2.0](https://github.com/Sysvale/cuida-icons/blob/main/LICENSE) | 120.3KB | 160.5KB |
| [IconifyBundle.Devicon](https://www.nuget.org/packages/IconifyBundle.Devicon) | [devicon](https://icon-sets.iconify.design/devicon/) | [MIT](https://github.com/devicons/devicon/blob/master/LICENSE) | 3.9MB | 5.5MB |
| [IconifyBundle.DeviconPlain](https://www.nuget.org/packages/IconifyBundle.DeviconPlain) | [devicon-plain](https://icon-sets.iconify.design/devicon-plain/) | [MIT](https://github.com/devicons/devicon/blob/master/LICENSE) | 2.4MB | 2.8MB |
| [IconifyBundle.DinkieIcons](https://www.nuget.org/packages/IconifyBundle.DinkieIcons) | [dinkie-icons](https://icon-sets.iconify.design/dinkie-icons/) | [MIT](https://github.com/atelier-anchor/dinkie-icons/blob/main/LICENSE) | 155KB | 328.5KB |
| [IconifyBundle.DoodleIcons](https://www.nuget.org/packages/IconifyBundle.DoodleIcons) | [doodle-icons](https://icon-sets.iconify.design/doodle-icons/) | [MIT](https://github.com/oreo-design/doodle-icons/blob/main/LICENSE) | 87.2KB | 107KB |
| [IconifyBundle.DuoIcons](https://www.nuget.org/packages/IconifyBundle.DuoIcons) | [duo-icons](https://icon-sets.iconify.design/duo-icons/) | [MIT](https://github.com/fazdiu/duo-icons/blob/master/LICENSE) | 64.7KB | 65.5KB |
| [IconifyBundle.Ei](https://www.nuget.org/packages/IconifyBundle.Ei) | [ei](https://icon-sets.iconify.design/ei/) | [MIT](https://github.com/evil-icons/evil-icons/blob/master/LICENSE.txt) | 51.3KB | 40KB |
| [IconifyBundle.El](https://www.nuget.org/packages/IconifyBundle.El) | [el](https://icon-sets.iconify.design/el/) | [OFL](https://scripts.sil.org/cms/scripts/page.php?site_id=nrsi&id=OFL) | 186.1KB | 200.5KB |
| [IconifyBundle.Emojione](https://www.nuget.org/packages/IconifyBundle.Emojione) | [emojione](https://icon-sets.iconify.design/emojione/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 1.4MB | 2.9MB |
| [IconifyBundle.EmojioneMonotone](https://www.nuget.org/packages/IconifyBundle.EmojioneMonotone) | [emojione-monotone](https://icon-sets.iconify.design/emojione-monotone/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 2.2MB | 2.7MB |
| [IconifyBundle.EmojioneV1](https://www.nuget.org/packages/IconifyBundle.EmojioneV1) | [emojione-v1](https://icon-sets.iconify.design/emojione-v1/) | [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/) | 7.3MB | 9.9MB |
| [IconifyBundle.EnergyIcons](https://www.nuget.org/packages/IconifyBundle.EnergyIcons) | [energy-icons](https://icon-sets.iconify.design/energy-icons/) | [MIT](https://github.com/Sam-r-passmore/energy-icons/blob/main/LICENSE) | 3MB | 6.4MB |
| [IconifyBundle.Entypo](https://www.nuget.org/packages/IconifyBundle.Entypo) | [entypo](https://icon-sets.iconify.design/entypo/) | [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/) | 130.8KB | 153KB |
| [IconifyBundle.EntypoSocial](https://www.nuget.org/packages/IconifyBundle.EntypoSocial) | [entypo-social](https://icon-sets.iconify.design/entypo-social/) | [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/) | 76.4KB | 61.5KB |
| [IconifyBundle.EosIcons](https://www.nuget.org/packages/IconifyBundle.EosIcons) | [eos-icons](https://icon-sets.iconify.design/eos-icons/) | [MIT](https://gitlab.com/SUSE-UIUX/eos-icons/-/blob/master/LICENSE) | 109.7KB | 153KB |
| [IconifyBundle.Ep](https://www.nuget.org/packages/IconifyBundle.Ep) | [ep](https://icon-sets.iconify.design/ep/) | [MIT](https://github.com/element-plus/element-plus-icons/blob/main/packages/svg/package.json) | 100.2KB | 133KB |
| [IconifyBundle.Eva](https://www.nuget.org/packages/IconifyBundle.Eva) | [eva](https://icon-sets.iconify.design/eva/) | [MIT](https://github.com/akveo/eva-icons/blob/master/LICENSE.txt) | 105.2KB | 217.5KB |
| [IconifyBundle.Evicons](https://www.nuget.org/packages/IconifyBundle.Evicons) | [evicons](https://icon-sets.iconify.design/evicons/) | [MIT](https://github.com/evicons/evicons/blob/main/LICENSE) | 44.8KB | 41.5KB |
| [IconifyBundle.F7](https://www.nuget.org/packages/IconifyBundle.F7) | [f7](https://icon-sets.iconify.design/f7/) | [MIT](https://github.com/framework7io/framework7-icons/blob/master/LICENSE) | 662KB | 1.1MB |
| [IconifyBundle.Fa](https://www.nuget.org/packages/IconifyBundle.Fa) | [fa](https://icon-sets.iconify.design/fa/) | [OFL](https://scripts.sil.org/cms/scripts/page.php?site_id=nrsi&id=OFL) | 305.9KB | 416.5KB |
| [IconifyBundle.Fa6Brands](https://www.nuget.org/packages/IconifyBundle.Fa6Brands) | [fa6-brands](https://icon-sets.iconify.design/fa6-brands/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 452.2KB | 519.5KB |
| [IconifyBundle.Fa6Regular](https://www.nuget.org/packages/IconifyBundle.Fa6Regular) | [fa6-regular](https://icon-sets.iconify.design/fa6-regular/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 92.5KB | 119KB |
| [IconifyBundle.Fa6Solid](https://www.nuget.org/packages/IconifyBundle.Fa6Solid) | [fa6-solid](https://icon-sets.iconify.design/fa6-solid/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 518.7KB | 920.5KB |
| [IconifyBundle.Fa7Brands](https://www.nuget.org/packages/IconifyBundle.Fa7Brands) | [fa7-brands](https://icon-sets.iconify.design/fa7-brands/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 510.8KB | 632.5KB |
| [IconifyBundle.Fa7Regular](https://www.nuget.org/packages/IconifyBundle.Fa7Regular) | [fa7-regular](https://icon-sets.iconify.design/fa7-regular/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 112.9KB | 195.5KB |
| [IconifyBundle.Fa7Solid](https://www.nuget.org/packages/IconifyBundle.Fa7Solid) | [fa7-solid](https://icon-sets.iconify.design/fa7-solid/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 608.8KB | 1.2MB |
| [IconifyBundle.FaBrands](https://www.nuget.org/packages/IconifyBundle.FaBrands) | [fa-brands](https://icon-sets.iconify.design/fa-brands/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 417.9KB | 478.5KB |
| [IconifyBundle.Fad](https://www.nuget.org/packages/IconifyBundle.Fad) | [fad](https://icon-sets.iconify.design/fad/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 135.1KB | 156KB |
| [IconifyBundle.Famicons](https://www.nuget.org/packages/IconifyBundle.Famicons) | [famicons](https://icon-sets.iconify.design/famicons/) | [MIT](https://github.com/familyjs/famicons/blob/main/LICENSE) | 458.8KB | 803.5KB |
| [IconifyBundle.FaRegular](https://www.nuget.org/packages/IconifyBundle.FaRegular) | [fa-regular](https://icon-sets.iconify.design/fa-regular/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 93.9KB | 114KB |
| [IconifyBundle.FaSolid](https://www.nuget.org/packages/IconifyBundle.FaSolid) | [fa-solid](https://icon-sets.iconify.design/fa-solid/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 453.1KB | 693KB |
| [IconifyBundle.Fe](https://www.nuget.org/packages/IconifyBundle.Fe) | [fe](https://icon-sets.iconify.design/fe/) | [MIT](https://github.com/feathericon/feathericon/blob/master/LICENSE) | 75.2KB | 89KB |
| [IconifyBundle.Feather](https://www.nuget.org/packages/IconifyBundle.Feather) | [feather](https://icon-sets.iconify.design/feather/) | [MIT](https://github.com/feathericons/feather/blob/master/LICENSE) | 58.1KB | 86KB |
| [IconifyBundle.FileIcons](https://www.nuget.org/packages/IconifyBundle.FileIcons) | [file-icons](https://icon-sets.iconify.design/file-icons/) | [ISC](https://github.com/file-icons/icons/blob/master/LICENSE.md) | 1.1MB | 1.3MB |
| [IconifyBundle.Flag](https://www.nuget.org/packages/IconifyBundle.Flag) | [flag](https://icon-sets.iconify.design/flag/) | [MIT](https://github.com/lipis/flag-icons/blob/main/LICENSE) | 2.1MB | 3.6MB |
| [IconifyBundle.Flagpack](https://www.nuget.org/packages/IconifyBundle.Flagpack) | [flagpack](https://icon-sets.iconify.design/flagpack/) | [MIT](https://github.com/Yummygum/flagpack-core/blob/main/LICENSE) | 613.6KB | 891KB |
| [IconifyBundle.FlatColorIcons](https://www.nuget.org/packages/IconifyBundle.FlatColorIcons) | [flat-color-icons](https://icon-sets.iconify.design/flat-color-icons/) | [MIT](https://opensource.org/license/mit) | 131.6KB | 180.5KB |
| [IconifyBundle.FlatUi](https://www.nuget.org/packages/IconifyBundle.FlatUi) | [flat-ui](https://icon-sets.iconify.design/flat-ui/) | [MIT](https://github.com/designmodo/Flat-UI/blob/master/LICENSE) | 133.6KB | 165KB |
| [IconifyBundle.Flowbite](https://www.nuget.org/packages/IconifyBundle.Flowbite) | [flowbite](https://icon-sets.iconify.design/flowbite/) | [MIT](https://github.com/themesberg/flowbite-icons/blob/main/LICENSE) | 216.5KB | 386KB |
| [IconifyBundle.Fluent](https://www.nuget.org/packages/IconifyBundle.Fluent) | [fluent](https://icon-sets.iconify.design/fluent/) | [MIT](https://github.com/microsoft/fluentui-system-icons/blob/main/LICENSE) | 5.3MB | 13.6MB |
| [IconifyBundle.FluentColor](https://www.nuget.org/packages/IconifyBundle.FluentColor) | [fluent-color](https://icon-sets.iconify.design/fluent-color/) | [MIT](https://github.com/microsoft/fluentui-system-icons/blob/main/LICENSE) | 564.3KB | 1.6MB |
| [IconifyBundle.FluentEmoji](https://www.nuget.org/packages/IconifyBundle.FluentEmoji) | [fluent-emoji](https://icon-sets.iconify.design/fluent-emoji/) | [MIT](https://github.com/microsoft/fluentui-emoji/blob/main/LICENSE) | 27.5MB | 93.4MB |
| [IconifyBundle.FluentEmojiFlat](https://www.nuget.org/packages/IconifyBundle.FluentEmojiFlat) | [fluent-emoji-flat](https://icon-sets.iconify.design/fluent-emoji-flat/) | [MIT](https://github.com/microsoft/fluentui-emoji/blob/main/LICENSE) | 2.4MB | 8.7MB |
| [IconifyBundle.FluentEmojiHighContrast](https://www.nuget.org/packages/IconifyBundle.FluentEmojiHighContrast) | [fluent-emoji-high-contrast](https://icon-sets.iconify.design/fluent-emoji-high-contrast/) | [MIT](https://github.com/microsoft/fluentui-emoji/blob/main/LICENSE) | 2.1MB | 2.7MB |
| [IconifyBundle.FluentMdl2](https://www.nuget.org/packages/IconifyBundle.FluentMdl2) | [fluent-mdl2](https://icon-sets.iconify.design/fluent-mdl2/) | [MIT](https://github.com/microsoft/fluentui/blob/master/packages/react-icons-mdl2/LICENSE) | 534KB | 906.5KB |
| [IconifyBundle.Fontelico](https://www.nuget.org/packages/IconifyBundle.Fontelico) | [fontelico](https://icon-sets.iconify.design/fontelico/) | [CC BY SA](https://creativecommons.org/licenses/by-sa/3.0/) | 70.3KB | 56KB |
| [IconifyBundle.Fontisto](https://www.nuget.org/packages/IconifyBundle.Fontisto) | [fontisto](https://icon-sets.iconify.design/fontisto/) | [MIT](https://github.com/kenangundogan/fontisto/blob/master/LICENSE) | 609.6KB | 804KB |
| [IconifyBundle.Formkit](https://www.nuget.org/packages/IconifyBundle.Formkit) | [formkit](https://icon-sets.iconify.design/formkit/) | [MIT](https://github.com/formkit/formkit/blob/master/packages/icons/LICENSE) | 81.5KB | 92.5KB |
| [IconifyBundle.Foundation](https://www.nuget.org/packages/IconifyBundle.Foundation) | [foundation](https://icon-sets.iconify.design/foundation/) | [MIT](https://opensource.org/license/mit) | 206.7KB | 263KB |
| [IconifyBundle.Fxemoji](https://www.nuget.org/packages/IconifyBundle.Fxemoji) | [fxemoji](https://icon-sets.iconify.design/fxemoji/) | [Apache 2.0](https://mozilla.github.io/fxemoji/LICENSE.md) | 2.1MB | 2.7MB |
| [IconifyBundle.GameIcons](https://www.nuget.org/packages/IconifyBundle.GameIcons) | [game-icons](https://icon-sets.iconify.design/game-icons/) | [CC BY 3.0](https://github.com/game-icons/icons/blob/master/license.txt) | 5.5MB | 6.4MB |
| [IconifyBundle.Garden](https://www.nuget.org/packages/IconifyBundle.Garden) | [garden](https://icon-sets.iconify.design/garden/) | [Apache 2.0](https://github.com/zendeskgarden/svg-icons/blob/main/LICENSE.md) | 398.4KB | 790.5KB |
| [IconifyBundle.Gcp](https://www.nuget.org/packages/IconifyBundle.Gcp) | [gcp](https://icon-sets.iconify.design/gcp/) | [Apache 2.0](https://www.apache.org/licenses/LICENSE-2.0) | 135.3KB | 173KB |
| [IconifyBundle.Geo](https://www.nuget.org/packages/IconifyBundle.Geo) | [geo](https://icon-sets.iconify.design/geo/) | [MIT](https://github.com/cugos/geoglyphs/blob/main/LICENSE.md) | 58.2KB | 50KB |
| [IconifyBundle.Gg](https://www.nuget.org/packages/IconifyBundle.Gg) | [gg](https://icon-sets.iconify.design/gg/) | [MIT](https://github.com/astrit/css.gg/blob/master/LICENSE) | 133.9KB | 240KB |
| [IconifyBundle.Ginetex](https://www.nuget.org/packages/IconifyBundle.Ginetex) | [ginetex](https://icon-sets.iconify.design/ginetex/) | [MIT](https://github.com/yessir-web-tech/ginetex-icons/blob/main/LICENSE) | 47.6KB | 47KB |
| [IconifyBundle.Gis](https://www.nuget.org/packages/IconifyBundle.Gis) | [gis](https://icon-sets.iconify.design/gis/) | [CC BY 4.0](https://github.com/Viglino/font-gis/blob/main/LICENSE-CC-BY.md) | 717.6KB | 934.5KB |
| [IconifyBundle.Glyphs](https://www.nuget.org/packages/IconifyBundle.Glyphs) | [glyphs](https://icon-sets.iconify.design/glyphs/) | [MIT](https://github.com/gorango/glyphs/blob/main/license) | 1.4MB | 3.4MB |
| [IconifyBundle.GlyphsPoly](https://www.nuget.org/packages/IconifyBundle.GlyphsPoly) | [glyphs-poly](https://icon-sets.iconify.design/glyphs-poly/) | [MIT](https://github.com/gorango/glyphs/blob/main/license) | 582KB | 1.1MB |
| [IconifyBundle.GravityUi](https://www.nuget.org/packages/IconifyBundle.GravityUi) | [gravity-ui](https://icon-sets.iconify.design/gravity-ui/) | [MIT](https://github.com/gravity-ui/icons/blob/main/LICENSE) | 261KB | 486.5KB |
| [IconifyBundle.GriddyIcons](https://www.nuget.org/packages/IconifyBundle.GriddyIcons) | [griddy-icons](https://icon-sets.iconify.design/griddy-icons/) | [MIT](https://github.com/griddy-icons/griddy-icons/blob/main/LICENSE) | 568.4KB | 1.1MB |
| [IconifyBundle.GrommetIcons](https://www.nuget.org/packages/IconifyBundle.GrommetIcons) | [grommet-icons](https://icon-sets.iconify.design/grommet-icons/) | [Apache 2.0](https://www.apache.org/licenses/LICENSE-2.0) | 201.2KB | 267.5KB |
| [IconifyBundle.Guidance](https://www.nuget.org/packages/IconifyBundle.Guidance) | [guidance](https://icon-sets.iconify.design/guidance/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 125.8KB | 163KB |
| [IconifyBundle.Healthicons](https://www.nuget.org/packages/IconifyBundle.Healthicons) | [healthicons](https://icon-sets.iconify.design/healthicons/) | [MIT](https://github.com/resolvetosavelives/healthicons/blob/main/LICENSE) | 1.6MB | 3.1MB |
| [IconifyBundle.Heroicons](https://www.nuget.org/packages/IconifyBundle.Heroicons) | [heroicons](https://icon-sets.iconify.design/heroicons/) | [MIT](https://github.com/tailwindlabs/heroicons/blob/master/LICENSE) | 315.5KB | 691KB |
| [IconifyBundle.HeroiconsOutline](https://www.nuget.org/packages/IconifyBundle.HeroiconsOutline) | [heroicons-outline](https://icon-sets.iconify.design/heroicons-outline/) | [MIT](https://github.com/tailwindlabs/heroicons/blob/master/LICENSE) | 92.5KB | 156.5KB |
| [IconifyBundle.HeroiconsSolid](https://www.nuget.org/packages/IconifyBundle.HeroiconsSolid) | [heroicons-solid](https://icon-sets.iconify.design/heroicons-solid/) | [MIT](https://github.com/tailwindlabs/heroicons/blob/master/LICENSE) | 109.2KB | 177.5KB |
| [IconifyBundle.Hugeicons](https://www.nuget.org/packages/IconifyBundle.Hugeicons) | [hugeicons](https://icon-sets.iconify.design/hugeicons/) | [MIT](https://opensource.org/license/mit) | 1.7MB | 3.6MB |
| [IconifyBundle.Humbleicons](https://www.nuget.org/packages/IconifyBundle.Humbleicons) | [humbleicons](https://icon-sets.iconify.design/humbleicons/) | [MIT](https://github.com/zraly/humbleicons/blob/master/license) | 69.8KB | 97KB |
| [IconifyBundle.Ic](https://www.nuget.org/packages/IconifyBundle.Ic) | [ic](https://icon-sets.iconify.design/ic/) | [Apache 2.0](https://github.com/material-icons/material-icons/blob/master/LICENSE) | 2.4MB | 4.8MB |
| [IconifyBundle.Iconamoon](https://www.nuget.org/packages/IconifyBundle.Iconamoon) | [iconamoon](https://icon-sets.iconify.design/iconamoon/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 194.8KB | 730KB |
| [IconifyBundle.Iconito](https://www.nuget.org/packages/IconifyBundle.Iconito) | [iconito](https://icon-sets.iconify.design/iconito/) | [MIT](https://github.com/iconi-to/free-food/blob/main/LICENSE) | 324.7KB | 356.5KB |
| [IconifyBundle.Iconmind](https://www.nuget.org/packages/IconifyBundle.Iconmind) | [iconmind](https://icon-sets.iconify.design/iconmind/) | [MIT](https://github.com/Iconmind/iconmind/blob/main/LICENSE) | 1.6MB | 15MB |
| [IconifyBundle.Iconoir](https://www.nuget.org/packages/IconifyBundle.Iconoir) | [iconoir](https://icon-sets.iconify.design/iconoir/) | [MIT](https://github.com/iconoir-icons/iconoir/blob/main/LICENSE) | 296.9KB | 722KB |
| [IconifyBundle.Iconoven](https://www.nuget.org/packages/IconifyBundle.Iconoven) | [iconoven](https://icon-sets.iconify.design/iconoven/) | [MIT](https://opensource.org/license/mit) | 1.9MB | 7.4MB |
| [IconifyBundle.IconPark](https://www.nuget.org/packages/IconifyBundle.IconPark) | [icon-park](https://icon-sets.iconify.design/icon-park/) | [Apache 2.0](https://github.com/bytedance/IconPark/blob/master/LICENSE) | 742.8KB | 1.5MB |
| [IconifyBundle.IconParkOutline](https://www.nuget.org/packages/IconifyBundle.IconParkOutline) | [icon-park-outline](https://icon-sets.iconify.design/icon-park-outline/) | [Apache 2.0](https://github.com/bytedance/IconPark/blob/master/LICENSE) | 507.8KB | 1.1MB |
| [IconifyBundle.IconParkSolid](https://www.nuget.org/packages/IconifyBundle.IconParkSolid) | [icon-park-solid](https://icon-sets.iconify.design/icon-park-solid/) | [Apache 2.0](https://github.com/bytedance/IconPark/blob/master/LICENSE) | 430KB | 1013KB |
| [IconifyBundle.IconParkTwotone](https://www.nuget.org/packages/IconifyBundle.IconParkTwotone) | [icon-park-twotone](https://icon-sets.iconify.design/icon-park-twotone/) | [Apache 2.0](https://github.com/bytedance/IconPark/blob/master/LICENSE) | 437.4KB | 1MB |
| [IconifyBundle.Icons8](https://www.nuget.org/packages/IconifyBundle.Icons8) | [icons8](https://icon-sets.iconify.design/icons8/) | [MIT](https://opensource.org/license/mit) | 102.2KB | 111KB |
| [IconifyBundle.Il](https://www.nuget.org/packages/IconifyBundle.Il) | [il](https://icon-sets.iconify.design/il/) | [MIT](https://opensource.org/license/mit) | 53.9KB | 37KB |
| [IconifyBundle.Ion](https://www.nuget.org/packages/IconifyBundle.Ion) | [ion](https://icon-sets.iconify.design/ion/) | [MIT](https://github.com/ionic-team/ionicons/blob/main/LICENSE) | 926KB | 1.5MB |
| [IconifyBundle.Iwwa](https://www.nuget.org/packages/IconifyBundle.Iwwa) | [iwwa](https://icon-sets.iconify.design/iwwa/) | [Apache 2.0](https://www.apache.org/licenses/LICENSE-2.0) | 122.1KB | 139KB |
| [IconifyBundle.Ix](https://www.nuget.org/packages/IconifyBundle.Ix) | [ix](https://icon-sets.iconify.design/ix/) | [MIT](https://github.com/siemens/ix-icons/blob/main/LICENSE.md) | 544.9KB | 935.5KB |
| [IconifyBundle.Jam](https://www.nuget.org/packages/IconifyBundle.Jam) | [jam](https://icon-sets.iconify.design/jam/) | [MIT](https://github.com/cyberalien/jam-backup/blob/main/LICENSE) | 239.7KB | 448.5KB |
| [IconifyBundle.K8s](https://www.nuget.org/packages/IconifyBundle.K8s) | [k8s](https://icon-sets.iconify.design/k8s/) | [Apache 2.0](https://www.apache.org/licenses/LICENSE-2.0) | 52.9KB | 77KB |
| [IconifyBundle.KeylineIcons](https://www.nuget.org/packages/IconifyBundle.KeylineIcons) | [keyline-icons](https://icon-sets.iconify.design/keyline-icons/) | [MIT](https://github.com/keyline-icons/keyline-icons/blob/main/LICENSE) | 2.3MB | 10.9MB |
| [IconifyBundle.La](https://www.nuget.org/packages/IconifyBundle.La) | [la](https://icon-sets.iconify.design/la/) | [Apache 2.0](https://www.apache.org/licenses/LICENSE-2.0) | 764.4KB | 1.1MB |
| [IconifyBundle.LetsIcons](https://www.nuget.org/packages/IconifyBundle.LetsIcons) | [lets-icons](https://icon-sets.iconify.design/lets-icons/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 418.1KB | 949.5KB |
| [IconifyBundle.Lineicons](https://www.nuget.org/packages/IconifyBundle.Lineicons) | [lineicons](https://icon-sets.iconify.design/lineicons/) | [MIT](https://github.com/LineiconsHQ/Lineicons/blob/main/LICENSE.md) | 587.1KB | 814KB |
| [IconifyBundle.LineMd](https://www.nuget.org/packages/IconifyBundle.LineMd) | [line-md](https://icon-sets.iconify.design/line-md/) | [MIT](https://github.com/cyberalien/line-md/blob/main/license.txt) | 185.7KB | 1.4MB |
| [IconifyBundle.Logos](https://www.nuget.org/packages/IconifyBundle.Logos) | [logos](https://icon-sets.iconify.design/logos/) | [CC0](https://raw.githubusercontent.com/gilbarbara/logos/master/LICENSE.txt) | 6.1MB | 8.3MB |
| [IconifyBundle.Ls](https://www.nuget.org/packages/IconifyBundle.Ls) | [ls](https://icon-sets.iconify.design/ls/) | [OFL](https://scripts.sil.org/cms/scripts/page.php?site_id=nrsi&id=OFL) | 179.2KB | 192.5KB |
| [IconifyBundle.Lsicon](https://www.nuget.org/packages/IconifyBundle.Lsicon) | [lsicon](https://icon-sets.iconify.design/lsicon/) | [MIT](https://github.com/wisdesignsystem/lsicon/blob/main/LICENSE) | 147.4KB | 264KB |
| [IconifyBundle.Lucide](https://www.nuget.org/packages/IconifyBundle.Lucide) | [lucide](https://icon-sets.iconify.design/lucide/) | [ISC](https://github.com/lucide-icons/lucide/blob/main/LICENSE) | 280KB | 765.5KB |
| [IconifyBundle.LucideExtended](https://www.nuget.org/packages/IconifyBundle.LucideExtended) | [lucide-extended](https://icon-sets.iconify.design/lucide-extended/) | [ISC](https://github.com/applifted/lucide-extended/blob/main/LICENSE) | 666.3KB | 1.8MB |
| [IconifyBundle.LucideLab](https://www.nuget.org/packages/IconifyBundle.LucideLab) | [lucide-lab](https://icon-sets.iconify.design/lucide-lab/) | [ISC](https://github.com/lucide-icons/lucide-lab/blob/main/LICENSE) | 87KB | 140.5KB |
| [IconifyBundle.Mage](https://www.nuget.org/packages/IconifyBundle.Mage) | [mage](https://icon-sets.iconify.design/mage/) | [Apache 2.0](https://github.com/Mage-Icons/mage-icons/blob/main/License.txt) | 323.2KB | 630KB |
| [IconifyBundle.Majesticons](https://www.nuget.org/packages/IconifyBundle.Majesticons) | [majesticons](https://icon-sets.iconify.design/majesticons/) | [MIT](https://github.com/halfmage/majesticons/blob/main/LICENSE) | 198.5KB | 461.5KB |
| [IconifyBundle.Maki](https://www.nuget.org/packages/IconifyBundle.Maki) | [maki](https://icon-sets.iconify.design/maki/) | [CC0](https://creativecommons.org/publicdomain/zero/1.0/) | 159.1KB | 201.5KB |
| [IconifyBundle.Map](https://www.nuget.org/packages/IconifyBundle.Map) | [map](https://icon-sets.iconify.design/map/) | [OFL](https://scripts.sil.org/cms/scripts/page.php?site_id=nrsi&id=OFL) | 144KB | 145KB |
| [IconifyBundle.Marketeq](https://www.nuget.org/packages/IconifyBundle.Marketeq) | [marketeq](https://icon-sets.iconify.design/marketeq/) | [MIT](https://opensource.org/license/mit) | 126.3KB | 284.5KB |
| [IconifyBundle.MaterialIconTheme](https://www.nuget.org/packages/IconifyBundle.MaterialIconTheme) | [material-icon-theme](https://icon-sets.iconify.design/material-icon-theme/) | [MIT](https://github.com/material-extensions/vscode-material-icon-theme/blob/main/LICENSE) | 569.5KB | 916.5KB |
| [IconifyBundle.MaterialSymbols](https://www.nuget.org/packages/IconifyBundle.MaterialSymbols) | [material-symbols](https://icon-sets.iconify.design/material-symbols/) | [Apache 2.0](https://github.com/google/material-design-icons/blob/master/LICENSE) | 2.7MB | 9MB |
| [IconifyBundle.MaterialSymbolsLight](https://www.nuget.org/packages/IconifyBundle.MaterialSymbolsLight) | [material-symbols-light](https://icon-sets.iconify.design/material-symbols-light/) | [Apache 2.0](https://github.com/google/material-design-icons/blob/master/LICENSE) | 3.9MB | 10.9MB |
| [IconifyBundle.Matita](https://www.nuget.org/packages/IconifyBundle.Matita) | [matita](https://icon-sets.iconify.design/matita/) | [MIT](https://github.com/matita-dev/icons/blob/main/LICENSE) | 194.3KB | 287KB |
| [IconifyBundle.Mdi](https://www.nuget.org/packages/IconifyBundle.Mdi) | [mdi](https://icon-sets.iconify.design/mdi/) | [Apache 2.0](https://github.com/Templarian/MaterialDesign/blob/master/LICENSE) | 1.5MB | 3.1MB |
| [IconifyBundle.MdiLight](https://www.nuget.org/packages/IconifyBundle.MdiLight) | [mdi-light](https://icon-sets.iconify.design/mdi-light/) | [OFL](https://github.com/Templarian/MaterialDesignLight/blob/master/LICENSE.md) | 81.8KB | 108KB |
| [IconifyBundle.MedicalIcon](https://www.nuget.org/packages/IconifyBundle.MedicalIcon) | [medical-icon](https://icon-sets.iconify.design/medical-icon/) | [MIT](https://github.com/samcome/webfont-medical-icons/blob/master/LICENSE) | 192.9KB | 212.5KB |
| [IconifyBundle.Memory](https://www.nuget.org/packages/IconifyBundle.Memory) | [memory](https://icon-sets.iconify.design/memory/) | [Apache 2.0](https://github.com/Pictogrammers/Memory/blob/main/LICENSE) | 91KB | 219KB |
| [IconifyBundle.Meteocons](https://www.nuget.org/packages/IconifyBundle.Meteocons) | [meteocons](https://icon-sets.iconify.design/meteocons/) | [MIT](https://github.com/basmilius/weather-icons/blob/dev/LICENSE) | 214.1KB | 1.2MB |
| [IconifyBundle.MeteorIcons](https://www.nuget.org/packages/IconifyBundle.MeteorIcons) | [meteor-icons](https://icon-sets.iconify.design/meteor-icons/) | [MIT](https://github.com/zkreations/icons/blob/main/LICENSE) | 70.7KB | 122.5KB |
| [IconifyBundle.Mi](https://www.nuget.org/packages/IconifyBundle.Mi) | [mi](https://icon-sets.iconify.design/mi/) | [MIT](https://github.com/mono-company/mono-icons/blob/master/LICENSE.md) | 63.8KB | 73.5KB |
| [IconifyBundle.Mingcute](https://www.nuget.org/packages/IconifyBundle.Mingcute) | [mingcute](https://icon-sets.iconify.design/mingcute/) | [Apache 2.0](https://github.com/Richard9394/MingCute/blob/main/LICENSE) | 2.5MB | 4.1MB |
| [IconifyBundle.MonoIcons](https://www.nuget.org/packages/IconifyBundle.MonoIcons) | [mono-icons](https://icon-sets.iconify.design/mono-icons/) | [MIT](https://github.com/mono-company/mono-icons/blob/master/LICENSE.md) | 63.9KB | 73.5KB |
| [IconifyBundle.Mynaui](https://www.nuget.org/packages/IconifyBundle.Mynaui) | [mynaui](https://icon-sets.iconify.design/mynaui/) | [MIT](https://github.com/praveenjuge/mynaui-icons/blob/main/LICENSE) | 578.8KB | 1.6MB |
| [IconifyBundle.Nimbus](https://www.nuget.org/packages/IconifyBundle.Nimbus) | [nimbus](https://icon-sets.iconify.design/nimbus/) | [MIT](https://github.com/cyberalien/nimbus-icons/blob/main/LICENSE) | 78.3KB | 82KB |
| [IconifyBundle.Nonicons](https://www.nuget.org/packages/IconifyBundle.Nonicons) | [nonicons](https://icon-sets.iconify.design/nonicons/) | [MIT](https://github.com/yamatsum/nonicons/blob/master/LICENSE) | 71.9KB | 65KB |
| [IconifyBundle.Noto](https://www.nuget.org/packages/IconifyBundle.Noto) | [noto](https://icon-sets.iconify.design/noto/) | [Apache 2.0](https://github.com/googlefonts/noto-emoji/blob/main/svg/LICENSE) | 6.5MB | 23.7MB |
| [IconifyBundle.NotoV1](https://www.nuget.org/packages/IconifyBundle.NotoV1) | [noto-v1](https://icon-sets.iconify.design/noto-v1/) | [Apache 2.0](https://github.com/googlefonts/noto-emoji/blob/main/svg/LICENSE) | 3.2MB | 7.9MB |
| [IconifyBundle.Nrk](https://www.nuget.org/packages/IconifyBundle.Nrk) | [nrk](https://icon-sets.iconify.design/nrk/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 154.6KB | 271KB |
| [IconifyBundle.Octicon](https://www.nuget.org/packages/IconifyBundle.Octicon) | [octicon](https://icon-sets.iconify.design/octicon/) | [MIT](https://github.com/primer/octicons/blob/main/LICENSE) | 311.1KB | 549KB |
| [IconifyBundle.Oi](https://www.nuget.org/packages/IconifyBundle.Oi) | [oi](https://icon-sets.iconify.design/oi/) | [MIT](https://github.com/iconic/open-iconic/blob/master/ICON-LICENSE) | 62.4KB | 62.5KB |
| [IconifyBundle.Ooui](https://www.nuget.org/packages/IconifyBundle.Ooui) | [ooui](https://icon-sets.iconify.design/ooui/) | [MIT](https://github.com/wikimedia/oojs-ui/blob/master/LICENSE-MIT) | 116.8KB | 153KB |
| [IconifyBundle.Openmoji](https://www.nuget.org/packages/IconifyBundle.Openmoji) | [openmoji](https://icon-sets.iconify.design/openmoji/) | [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/) | 2.5MB | 8.9MB |
| [IconifyBundle.Osmic](https://www.nuget.org/packages/IconifyBundle.Osmic) | [osmic](https://icon-sets.iconify.design/osmic/) | [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) | 75.5KB | 71.5KB |
| [IconifyBundle.Oui](https://www.nuget.org/packages/IconifyBundle.Oui) | [oui](https://icon-sets.iconify.design/oui/) | [Apache 2.0](https://github.com/opensearch-project/oui/blob/main/LICENSE.txt) | 179.4KB | 248.5KB |
| [IconifyBundle.Pajamas](https://www.nuget.org/packages/IconifyBundle.Pajamas) | [pajamas](https://icon-sets.iconify.design/pajamas/) | [MIT](https://gitlab.com/gitlab-org/gitlab-svgs/-/blob/main/LICENSE) | 132.5KB | 208KB |
| [IconifyBundle.Pepicons](https://www.nuget.org/packages/IconifyBundle.Pepicons) | [pepicons](https://icon-sets.iconify.design/pepicons/) | [CC BY 4.0](https://github.com/CyCraft/pepicons/blob/dev/LICENSE) | 241.2KB | 409KB |
| [IconifyBundle.PepiconsPencil](https://www.nuget.org/packages/IconifyBundle.PepiconsPencil) | [pepicons-pencil](https://icon-sets.iconify.design/pepicons-pencil/) | [CC BY 4.0](https://github.com/CyCraft/pepicons/blob/dev/LICENSE) | 242KB | 1.2MB |
| [IconifyBundle.PepiconsPop](https://www.nuget.org/packages/IconifyBundle.PepiconsPop) | [pepicons-pop](https://icon-sets.iconify.design/pepicons-pop/) | [CC BY 4.0](https://github.com/CyCraft/pepicons/blob/dev/LICENSE) | 243.7KB | 1.2MB |
| [IconifyBundle.PepiconsPrint](https://www.nuget.org/packages/IconifyBundle.PepiconsPrint) | [pepicons-print](https://icon-sets.iconify.design/pepicons-print/) | [CC BY 4.0](https://github.com/CyCraft/pepicons/blob/dev/LICENSE) | 338KB | 1.9MB |
| [IconifyBundle.Ph](https://www.nuget.org/packages/IconifyBundle.Ph) | [ph](https://icon-sets.iconify.design/ph/) | [MIT](https://github.com/phosphor-icons/core/blob/main/LICENSE) | 2.1MB | 5MB |
| [IconifyBundle.Picon](https://www.nuget.org/packages/IconifyBundle.Picon) | [picon](https://icon-sets.iconify.design/picon/) | [OFL](https://github.com/yne/picon/blob/master/OFL.txt) | 94.5KB | 135.5KB |
| [IconifyBundle.Pinhead](https://www.nuget.org/packages/IconifyBundle.Pinhead) | [pinhead](https://icon-sets.iconify.design/pinhead/) | [CC0](https://creativecommons.org/publicdomain/zero/1.0/) | 999.8KB | 1.8MB |
| [IconifyBundle.Pixel](https://www.nuget.org/packages/IconifyBundle.Pixel) | [pixel](https://icon-sets.iconify.design/pixel/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 103.8KB | 201KB |
| [IconifyBundle.Pixelarticons](https://www.nuget.org/packages/IconifyBundle.Pixelarticons) | [pixelarticons](https://icon-sets.iconify.design/pixelarticons/) | [MIT](https://github.com/halfmage/pixelarticons/blob/master/LICENSE) | 152.2KB | 343.5KB |
| [IconifyBundle.Prime](https://www.nuget.org/packages/IconifyBundle.Prime) | [prime](https://icon-sets.iconify.design/prime/) | [MIT](https://github.com/primefaces/primeicons/blob/master/LICENSE) | 117KB | 174.5KB |
| [IconifyBundle.Proicons](https://www.nuget.org/packages/IconifyBundle.Proicons) | [proicons](https://icon-sets.iconify.design/proicons/) | [MIT](https://github.com/ProCode-Software/proicons/blob/main/LICENSE) | 152.6KB | 268KB |
| [IconifyBundle.QlementineIcons](https://www.nuget.org/packages/IconifyBundle.QlementineIcons) | [qlementine-icons](https://icon-sets.iconify.design/qlementine-icons/) | [MIT](https://github.com/oclero/qlementine-icons/blob/master/LICENSE) | 526.5KB | 915.5KB |
| [IconifyBundle.Quill](https://www.nuget.org/packages/IconifyBundle.Quill) | [quill](https://icon-sets.iconify.design/quill/) | [MIT](https://github.com/yourtempo/tempo-quill-icons/blob/main/LICENSE) | 58KB | 60.5KB |
| [IconifyBundle.RadixIcons](https://www.nuget.org/packages/IconifyBundle.RadixIcons) | [radix-icons](https://icon-sets.iconify.design/radix-icons/) | [MIT](https://github.com/radix-ui/icons/blob/master/LICENSE) | 132.1KB | 201.5KB |
| [IconifyBundle.Raphael](https://www.nuget.org/packages/IconifyBundle.Raphael) | [raphael](https://icon-sets.iconify.design/raphael/) | [MIT](https://opensource.org/license/mit) | 192.3KB | 218KB |
| [IconifyBundle.Reicon](https://www.nuget.org/packages/IconifyBundle.Reicon) | [reicon](https://icon-sets.iconify.design/reicon/) | [MIT](https://github.com/dqev/reicon/blob/main/LICENSE) | 2.5MB | 5.7MB |
| [IconifyBundle.Ri](https://www.nuget.org/packages/IconifyBundle.Ri) | [ri](https://icon-sets.iconify.design/ri/) | [Apache 2.0](https://github.com/cyberalien/RemixIcon/blob/master/License) | 613.4KB | 1.2MB |
| [IconifyBundle.RivetIcons](https://www.nuget.org/packages/IconifyBundle.RivetIcons) | [rivet-icons](https://icon-sets.iconify.design/rivet-icons/) | [BSD 3-Clause](https://github.com/indiana-university/rivet-icons/blob/develop/LICENSE) | 61.9KB | 65.5KB |
| [IconifyBundle.Roentgen](https://www.nuget.org/packages/IconifyBundle.Roentgen) | [roentgen](https://icon-sets.iconify.design/roentgen/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 173.5KB | 324.5KB |
| [IconifyBundle.Selfhst](https://www.nuget.org/packages/IconifyBundle.Selfhst) | [selfhst](https://icon-sets.iconify.design/selfhst/) | [CC BY 4.0](https://github.com/selfhst/icons/blob/main/LICENSE) | 5.7MB | 13.8MB |
| [IconifyBundle.Si](https://www.nuget.org/packages/IconifyBundle.Si) | [si](https://icon-sets.iconify.design/si/) | [MIT](https://github.com/planetabhi/sargam-icons/blob/main/LICENSE.txt) | 234.5KB | 701.5KB |
| [IconifyBundle.Sidekickicons](https://www.nuget.org/packages/IconifyBundle.Sidekickicons) | [sidekickicons](https://icon-sets.iconify.design/sidekickicons/) | [MIT](https://github.com/ndri/sidekickicons/blob/master/LICENSE) | 226.9KB | 424.5KB |
| [IconifyBundle.SiGlyph](https://www.nuget.org/packages/IconifyBundle.SiGlyph) | [si-glyph](https://icon-sets.iconify.design/si-glyph/) | [CC BY SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/) | 350.8KB | 471.5KB |
| [IconifyBundle.SimpleIcons](https://www.nuget.org/packages/IconifyBundle.SimpleIcons) | [simple-icons](https://icon-sets.iconify.design/simple-icons/) | [CC0 1.0](https://github.com/simple-icons/simple-icons/blob/develop/LICENSE.md) | 3.8MB | 4.7MB |
| [IconifyBundle.SimpleLineIcons](https://www.nuget.org/packages/IconifyBundle.SimpleLineIcons) | [simple-line-icons](https://icon-sets.iconify.design/simple-line-icons/) | [MIT](https://github.com/thesabbir/simple-line-icons/blob/master/LICENSE.md) | 184.2KB | 208.5KB |
| [IconifyBundle.SkillIcons](https://www.nuget.org/packages/IconifyBundle.SkillIcons) | [skill-icons](https://icon-sets.iconify.design/skill-icons/) | [MIT](https://github.com/tandpfun/skill-icons/blob/main/LICENSE) | 1MB | 1.6MB |
| [IconifyBundle.Solar](https://www.nuget.org/packages/IconifyBundle.Solar) | [solar](https://icon-sets.iconify.design/solar/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 5.2MB | 13.1MB |
| [IconifyBundle.Stash](https://www.nuget.org/packages/IconifyBundle.Stash) | [stash](https://icon-sets.iconify.design/stash/) | [MIT](https://github.com/stash-ui/icons/blob/master/LICENSE) | 517.6KB | 1.1MB |
| [IconifyBundle.Streamline](https://www.nuget.org/packages/IconifyBundle.Streamline) | [streamline](https://icon-sets.iconify.design/streamline/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 1.1MB | 2.2MB |
| [IconifyBundle.StreamlineBlock](https://www.nuget.org/packages/IconifyBundle.StreamlineBlock) | [streamline-block](https://icon-sets.iconify.design/streamline-block/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 65.6KB | 87.5KB |
| [IconifyBundle.StreamlineColor](https://www.nuget.org/packages/IconifyBundle.StreamlineColor) | [streamline-color](https://icon-sets.iconify.design/streamline-color/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 597.2KB | 1.3MB |
| [IconifyBundle.StreamlineCyber](https://www.nuget.org/packages/IconifyBundle.StreamlineCyber) | [streamline-cyber](https://icon-sets.iconify.design/streamline-cyber/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 122.6KB | 205KB |
| [IconifyBundle.StreamlineCyberColor](https://www.nuget.org/packages/IconifyBundle.StreamlineCyberColor) | [streamline-cyber-color](https://icon-sets.iconify.design/streamline-cyber-color/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 194.8KB | 384.5KB |
| [IconifyBundle.StreamlineEmojis](https://www.nuget.org/packages/IconifyBundle.StreamlineEmojis) | [streamline-emojis](https://icon-sets.iconify.design/streamline-emojis/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 803.5KB | 2.4MB |
| [IconifyBundle.StreamlineFlex](https://www.nuget.org/packages/IconifyBundle.StreamlineFlex) | [streamline-flex](https://icon-sets.iconify.design/streamline-flex/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 942.7KB | 1.3MB |
| [IconifyBundle.StreamlineFlexColor](https://www.nuget.org/packages/IconifyBundle.StreamlineFlexColor) | [streamline-flex-color](https://icon-sets.iconify.design/streamline-flex-color/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 577.8KB | 1006.5KB |
| [IconifyBundle.StreamlineFreehand](https://www.nuget.org/packages/IconifyBundle.StreamlineFreehand) | [streamline-freehand](https://icon-sets.iconify.design/streamline-freehand/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 2MB | 2.6MB |
| [IconifyBundle.StreamlineFreehandColor](https://www.nuget.org/packages/IconifyBundle.StreamlineFreehandColor) | [streamline-freehand-color](https://icon-sets.iconify.design/streamline-freehand-color/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 2MB | 2.6MB |
| [IconifyBundle.StreamlineKameleonColor](https://www.nuget.org/packages/IconifyBundle.StreamlineKameleonColor) | [streamline-kameleon-color](https://icon-sets.iconify.design/streamline-kameleon-color/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 427.9KB | 930KB |
| [IconifyBundle.StreamlineLogos](https://www.nuget.org/packages/IconifyBundle.StreamlineLogos) | [streamline-logos](https://icon-sets.iconify.design/streamline-logos/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 534.9KB | 849.5KB |
| [IconifyBundle.StreamlineMemes](https://www.nuget.org/packages/IconifyBundle.StreamlineMemes) | [streamline-memes](https://icon-sets.iconify.design/streamline-memes/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 334.4KB | 426.5KB |
| [IconifyBundle.StreamlinePixel](https://www.nuget.org/packages/IconifyBundle.StreamlinePixel) | [streamline-pixel](https://icon-sets.iconify.design/streamline-pixel/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 273.6KB | 666KB |
| [IconifyBundle.StreamlinePlump](https://www.nuget.org/packages/IconifyBundle.StreamlinePlump) | [streamline-plump](https://icon-sets.iconify.design/streamline-plump/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 1.2MB | 1.7MB |
| [IconifyBundle.StreamlinePlumpColor](https://www.nuget.org/packages/IconifyBundle.StreamlinePlumpColor) | [streamline-plump-color](https://icon-sets.iconify.design/streamline-plump-color/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 822KB | 1.4MB |
| [IconifyBundle.StreamlineSharp](https://www.nuget.org/packages/IconifyBundle.StreamlineSharp) | [streamline-sharp](https://icon-sets.iconify.design/streamline-sharp/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 376.3KB | 630.5KB |
| [IconifyBundle.StreamlineSharpColor](https://www.nuget.org/packages/IconifyBundle.StreamlineSharpColor) | [streamline-sharp-color](https://icon-sets.iconify.design/streamline-sharp-color/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 250.8KB | 455KB |
| [IconifyBundle.StreamlineStickiesColor](https://www.nuget.org/packages/IconifyBundle.StreamlineStickiesColor) | [streamline-stickies-color](https://icon-sets.iconify.design/streamline-stickies-color/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 331.4KB | 471.5KB |
| [IconifyBundle.StreamlineUltimate](https://www.nuget.org/packages/IconifyBundle.StreamlineUltimate) | [streamline-ultimate](https://icon-sets.iconify.design/streamline-ultimate/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 772.8KB | 1.4MB |
| [IconifyBundle.StreamlineUltimateColor](https://www.nuget.org/packages/IconifyBundle.StreamlineUltimateColor) | [streamline-ultimate-color](https://icon-sets.iconify.design/streamline-ultimate-color/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 547.5KB | 1.3MB |
| [IconifyBundle.Struq](https://www.nuget.org/packages/IconifyBundle.Struq) | [struq](https://icon-sets.iconify.design/struq/) | [MIT](https://opensource.org/license/mit) | 84.7KB | 271KB |
| [IconifyBundle.Subway](https://www.nuget.org/packages/IconifyBundle.Subway) | [subway](https://icon-sets.iconify.design/subway/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 97.6KB | 125KB |
| [IconifyBundle.SvgSpinners](https://www.nuget.org/packages/IconifyBundle.SvgSpinners) | [svg-spinners](https://icon-sets.iconify.design/svg-spinners/) | [MIT](https://github.com/n3r4zzurr0/svg-spinners/blob/main/LICENSE) | 43.4KB | 59KB |
| [IconifyBundle.SystemUicons](https://www.nuget.org/packages/IconifyBundle.SystemUicons) | [system-uicons](https://icon-sets.iconify.design/system-uicons/) | [Unlicense](https://github.com/CoreyGinnivan/system-uicons/blob/master/LICENSE) | 82.2KB | 151.5KB |
| [IconifyBundle.Tabler](https://www.nuget.org/packages/IconifyBundle.Tabler) | [tabler](https://icon-sets.iconify.design/tabler/) | [MIT](https://github.com/tabler/tabler-icons/blob/master/LICENSE) | 874.1KB | 2.5MB |
| [IconifyBundle.TablerFlags](https://www.nuget.org/packages/IconifyBundle.TablerFlags) | [tabler-flags](https://icon-sets.iconify.design/tabler-flags/) | [MIT](https://github.com/tabler/tabler-flags/blob/main/LICENSE) | 331.5KB | 428.5KB |
| [IconifyBundle.Tdesign](https://www.nuget.org/packages/IconifyBundle.Tdesign) | [tdesign](https://icon-sets.iconify.design/tdesign/) | [MIT](https://github.com/Tencent/tdesign-icons/blob/main/LICENSE) | 464.2KB | 927KB |
| [IconifyBundle.Teenyicons](https://www.nuget.org/packages/IconifyBundle.Teenyicons) | [teenyicons](https://icon-sets.iconify.design/teenyicons/) | [MIT](https://github.com/teenyicons/teenyicons/blob/master/LICENSE) | 263.5KB | 505KB |
| [IconifyBundle.Temaki](https://www.nuget.org/packages/IconifyBundle.Temaki) | [temaki](https://icon-sets.iconify.design/temaki/) | [CC0](https://creativecommons.org/publicdomain/zero/1.0/) | 244.3KB | 349KB |
| [IconifyBundle.Thesvg](https://www.nuget.org/packages/IconifyBundle.Thesvg) | [thesvg](https://icon-sets.iconify.design/thesvg/) | [MIT](https://github.com/glincker/thesvg/blob/main/LICENSE) | 4.1MB | 5.1MB |
| [IconifyBundle.ThesvgColor](https://www.nuget.org/packages/IconifyBundle.ThesvgColor) | [thesvg-color](https://icon-sets.iconify.design/thesvg-color/) | [MIT](https://github.com/glincker/thesvg/blob/main/LICENSE) | 7MB | 9.3MB |
| [IconifyBundle.Token](https://www.nuget.org/packages/IconifyBundle.Token) | [token](https://icon-sets.iconify.design/token/) | [MIT](https://github.com/0xa3k5/web3icons/blob/main/LICENCE) | 1.6MB | 2.1MB |
| [IconifyBundle.TokenBranded](https://www.nuget.org/packages/IconifyBundle.TokenBranded) | [token-branded](https://icon-sets.iconify.design/token-branded/) | [MIT](https://github.com/0xa3k5/web3icons/blob/main/LICENCE) | 7.3MB | 10.5MB |
| [IconifyBundle.Topcoat](https://www.nuget.org/packages/IconifyBundle.Topcoat) | [topcoat](https://icon-sets.iconify.design/topcoat/) | [Apache 2.0](https://github.com/topcoat/icons/blob/master/LICENSE) | 64.7KB | 48.5KB |
| [IconifyBundle.Twemoji](https://www.nuget.org/packages/IconifyBundle.Twemoji) | [twemoji](https://icon-sets.iconify.design/twemoji/) | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) | 3.1MB | 9.9MB |
| [IconifyBundle.Typcn](https://www.nuget.org/packages/IconifyBundle.Typcn) | [typcn](https://icon-sets.iconify.design/typcn/) | [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/) | 156KB | 206.5KB |
| [IconifyBundle.Uil](https://www.nuget.org/packages/IconifyBundle.Uil) | [uil](https://icon-sets.iconify.design/uil/) | [Apache 2.0](https://github.com/Iconscout/unicons/blob/master/LICENSE) | 331.4KB | 646.5KB |
| [IconifyBundle.Uim](https://www.nuget.org/packages/IconifyBundle.Uim) | [uim](https://icon-sets.iconify.design/uim/) | [Apache 2.0](https://github.com/Iconscout/unicons/blob/master/LICENSE) | 125.8KB | 190.5KB |
| [IconifyBundle.Uis](https://www.nuget.org/packages/IconifyBundle.Uis) | [uis](https://icon-sets.iconify.design/uis/) | [Apache 2.0](https://github.com/Iconscout/unicons/blob/master/LICENSE) | 62KB | 85KB |
| [IconifyBundle.Uit](https://www.nuget.org/packages/IconifyBundle.Uit) | [uit](https://icon-sets.iconify.design/uit/) | [Apache 2.0](https://github.com/Iconscout/unicons/blob/master/LICENSE) | 96.2KB | 128.5KB |
| [IconifyBundle.Uiw](https://www.nuget.org/packages/IconifyBundle.Uiw) | [uiw](https://icon-sets.iconify.design/uiw/) | [MIT](https://github.com/uiwjs/icons/blob/master/LICENSE) | 128.7KB | 149.5KB |
| [IconifyBundle.Uix](https://www.nuget.org/packages/IconifyBundle.Uix) | [uix](https://icon-sets.iconify.design/uix/) | [MIT](https://github.com/mdrakibshekh/uix-icons/blob/main/LICENSE) | 5.1MB | 12.6MB |
| [IconifyBundle.UixSharp](https://www.nuget.org/packages/IconifyBundle.UixSharp) | [uix-sharp](https://icon-sets.iconify.design/uix-sharp/) | [MIT](https://github.com/mdrakibshekh/uix-icons/blob/main/LICENSE) | 4MB | 9.8MB |
| [IconifyBundle.UixSolid](https://www.nuget.org/packages/IconifyBundle.UixSolid) | [uix-solid](https://icon-sets.iconify.design/uix-solid/) | [MIT](https://github.com/mdrakibshekh/uix-icons/blob/main/LICENSE) | 13.4MB | 35MB |
| [IconifyBundle.Unjs](https://www.nuget.org/packages/IconifyBundle.Unjs) | [unjs](https://icon-sets.iconify.design/unjs/) | [Apache 2.0](https://www.apache.org/licenses/LICENSE-2.0) | 187.6KB | 219.5KB |
| [IconifyBundle.Vaadin](https://www.nuget.org/packages/IconifyBundle.Vaadin) | [vaadin](https://icon-sets.iconify.design/vaadin/) | [Apache 2.0](https://www.apache.org/licenses/LICENSE-2.0) | 155.8KB | 224KB |
| [IconifyBundle.Vadivam](https://www.nuget.org/packages/IconifyBundle.Vadivam) | [vadivam](https://icon-sets.iconify.design/vadivam/) | [MIT](https://github.com/praveenjuge/vadivam/blob/main/LICENSE) | 414.8KB | 982.5KB |
| [IconifyBundle.Vs](https://www.nuget.org/packages/IconifyBundle.Vs) | [vs](https://icon-sets.iconify.design/vs/) | [OFL](https://scripts.sil.org/cms/scripts/page.php?site_id=nrsi&id=OFL) | 105.8KB | 110KB |
| [IconifyBundle.VscodeIcons](https://www.nuget.org/packages/IconifyBundle.VscodeIcons) | [vscode-icons](https://icon-sets.iconify.design/vscode-icons/) | [MIT](https://github.com/vscode-icons/vscode-icons/blob/master/LICENSE) | 1.7MB | 3MB |
| [IconifyBundle.Websymbol](https://www.nuget.org/packages/IconifyBundle.Websymbol) | [websymbol](https://icon-sets.iconify.design/websymbol/) | [OFL](https://scripts.sil.org/cms/scripts/page.php?site_id=nrsi&id=OFL) | 50.2KB | 34KB |
| [IconifyBundle.Weui](https://www.nuget.org/packages/IconifyBundle.Weui) | [weui](https://icon-sets.iconify.design/weui/) | [MIT](https://opensource.org/license/mit) | 63.9KB | 74.5KB |
| [IconifyBundle.Whh](https://www.nuget.org/packages/IconifyBundle.Whh) | [whh](https://icon-sets.iconify.design/whh/) | [OFL](https://scripts.sil.org/cms/scripts/page.php?site_id=nrsi&id=OFL) | 695.6KB | 1.2MB |
| [IconifyBundle.Wi](https://www.nuget.org/packages/IconifyBundle.Wi) | [wi](https://icon-sets.iconify.design/wi/) | [OFL](https://scripts.sil.org/cms/scripts/page.php?site_id=nrsi&id=OFL) | 188KB | 293KB |
| [IconifyBundle.Withicons](https://www.nuget.org/packages/IconifyBundle.Withicons) | [withicons](https://icon-sets.iconify.design/withicons/) | [MIT](https://github.com/withevergrow/withicons/blob/main/LICENSE) | 4.2MB | 8.3MB |
| [IconifyBundle.WithiconsAnime](https://www.nuget.org/packages/IconifyBundle.WithiconsAnime) | [withicons-anime](https://icon-sets.iconify.design/withicons-anime/) | [MIT](https://github.com/withevergrow/withicons/blob/main/LICENSE) | 1.7MB | 3.1MB |
| [IconifyBundle.WithiconsBauhaus](https://www.nuget.org/packages/IconifyBundle.WithiconsBauhaus) | [withicons-bauhaus](https://icon-sets.iconify.design/withicons-bauhaus/) | [MIT](https://github.com/withevergrow/withicons/blob/main/LICENSE) | 621.8KB | 1.1MB |
| [IconifyBundle.WithiconsBento](https://www.nuget.org/packages/IconifyBundle.WithiconsBento) | [withicons-bento](https://icon-sets.iconify.design/withicons-bento/) | [MIT](https://github.com/withevergrow/withicons/blob/main/LICENSE) | 417KB | 3.2MB |
| [IconifyBundle.WithiconsBrutal](https://www.nuget.org/packages/IconifyBundle.WithiconsBrutal) | [withicons-brutal](https://icon-sets.iconify.design/withicons-brutal/) | [MIT](https://github.com/withevergrow/withicons/blob/main/LICENSE) | 1.4MB | 2.7MB |
| [IconifyBundle.WithiconsChristmas](https://www.nuget.org/packages/IconifyBundle.WithiconsChristmas) | [withicons-christmas](https://icon-sets.iconify.design/withicons-christmas/) | [MIT](https://github.com/withevergrow/withicons/blob/main/LICENSE) | 1.5MB | 4.1MB |
| [IconifyBundle.WithiconsChrome](https://www.nuget.org/packages/IconifyBundle.WithiconsChrome) | [withicons-chrome](https://icon-sets.iconify.design/withicons-chrome/) | [MIT](https://github.com/withevergrow/withicons/blob/main/LICENSE) | 3.5MB | 6.1MB |
| [IconifyBundle.WithiconsClay](https://www.nuget.org/packages/IconifyBundle.WithiconsClay) | [withicons-clay](https://icon-sets.iconify.design/withicons-clay/) | [MIT](https://github.com/withevergrow/withicons/blob/main/LICENSE) | 2.7MB | 6.6MB |
| [IconifyBundle.WithiconsCoquette](https://www.nuget.org/packages/IconifyBundle.WithiconsCoquette) | [withicons-coquette](https://icon-sets.iconify.design/withicons-coquette/) | [MIT](https://github.com/withevergrow/withicons/blob/main/LICENSE) | 3.4MB | 5.8MB |
| [IconifyBundle.WithiconsDock](https://www.nuget.org/packages/IconifyBundle.WithiconsDock) | [withicons-dock](https://icon-sets.iconify.design/withicons-dock/) | [MIT](https://github.com/withevergrow/withicons/blob/main/LICENSE) | 1.8MB | 6MB |
| [IconifyBundle.WithiconsGlass](https://www.nuget.org/packages/IconifyBundle.WithiconsGlass) | [withicons-glass](https://icon-sets.iconify.design/withicons-glass/) | [MIT](https://github.com/withevergrow/withicons/blob/main/LICENSE) | 2.2MB | 4.7MB |
| [IconifyBundle.WithiconsGothic](https://www.nuget.org/packages/IconifyBundle.WithiconsGothic) | [withicons-gothic](https://icon-sets.iconify.design/withicons-gothic/) | [MIT](https://github.com/withevergrow/withicons/blob/main/LICENSE) | 4.5MB | 6.8MB |
| [IconifyBundle.WithiconsHalloween](https://www.nuget.org/packages/IconifyBundle.WithiconsHalloween) | [withicons-halloween](https://icon-sets.iconify.design/withicons-halloween/) | [MIT](https://github.com/withevergrow/withicons/blob/main/LICENSE) | 1.4MB | 4.3MB |
| [IconifyBundle.WithiconsKawaii](https://www.nuget.org/packages/IconifyBundle.WithiconsKawaii) | [withicons-kawaii](https://icon-sets.iconify.design/withicons-kawaii/) | [MIT](https://github.com/withevergrow/withicons/blob/main/LICENSE) | 541.4KB | 1.3MB |
| [IconifyBundle.WithiconsLiquid](https://www.nuget.org/packages/IconifyBundle.WithiconsLiquid) | [withicons-liquid](https://icon-sets.iconify.design/withicons-liquid/) | [MIT](https://github.com/withevergrow/withicons/blob/main/LICENSE) | 3.7MB | 6.5MB |
| [IconifyBundle.WithiconsLunar](https://www.nuget.org/packages/IconifyBundle.WithiconsLunar) | [withicons-lunar](https://icon-sets.iconify.design/withicons-lunar/) | [MIT](https://github.com/withevergrow/withicons/blob/main/LICENSE) | 971.9KB | 2MB |
| [IconifyBundle.WithiconsLuxe](https://www.nuget.org/packages/IconifyBundle.WithiconsLuxe) | [withicons-luxe](https://icon-sets.iconify.design/withicons-luxe/) | [MIT](https://github.com/withevergrow/withicons/blob/main/LICENSE) | 3.7MB | 5.8MB |
| [IconifyBundle.WithiconsPastel](https://www.nuget.org/packages/IconifyBundle.WithiconsPastel) | [withicons-pastel](https://icon-sets.iconify.design/withicons-pastel/) | [MIT](https://github.com/withevergrow/withicons/blob/main/LICENSE) | 1.6MB | 3.3MB |
| [IconifyBundle.WithiconsPlush](https://www.nuget.org/packages/IconifyBundle.WithiconsPlush) | [withicons-plush](https://icon-sets.iconify.design/withicons-plush/) | [MIT](https://github.com/withevergrow/withicons/blob/main/LICENSE) | 2.7MB | 5MB |
| [IconifyBundle.WithiconsRangoli](https://www.nuget.org/packages/IconifyBundle.WithiconsRangoli) | [withicons-rangoli](https://icon-sets.iconify.design/withicons-rangoli/) | [MIT](https://github.com/withevergrow/withicons/blob/main/LICENSE) | 1.1MB | 2.3MB |
| [IconifyBundle.WithiconsRetro](https://www.nuget.org/packages/IconifyBundle.WithiconsRetro) | [withicons-retro](https://icon-sets.iconify.design/withicons-retro/) | [MIT](https://github.com/withevergrow/withicons/blob/main/LICENSE) | 1.2MB | 2.1MB |
| [IconifyBundle.WithiconsSkeuo](https://www.nuget.org/packages/IconifyBundle.WithiconsSkeuo) | [withicons-skeuo](https://icon-sets.iconify.design/withicons-skeuo/) | [MIT](https://github.com/withevergrow/withicons/blob/main/LICENSE) | 2.4MB | 4.8MB |
| [IconifyBundle.WithiconsSoft3d](https://www.nuget.org/packages/IconifyBundle.WithiconsSoft3d) | [withicons-soft3d](https://icon-sets.iconify.design/withicons-soft3d/) | [MIT](https://github.com/withevergrow/withicons/blob/main/LICENSE) | 2.7MB | 7.1MB |
| [IconifyBundle.WithiconsSticker](https://www.nuget.org/packages/IconifyBundle.WithiconsSticker) | [withicons-sticker](https://icon-sets.iconify.design/withicons-sticker/) | [MIT](https://github.com/withevergrow/withicons/blob/main/LICENSE) | 819.1KB | 2MB |
| [IconifyBundle.WithiconsSuite](https://www.nuget.org/packages/IconifyBundle.WithiconsSuite) | [withicons-suite](https://icon-sets.iconify.design/withicons-suite/) | [MIT](https://github.com/withevergrow/withicons/blob/main/LICENSE) | 989.2KB | 2.5MB |
| [IconifyBundle.WithiconsUtsav](https://www.nuget.org/packages/IconifyBundle.WithiconsUtsav) | [withicons-utsav](https://icon-sets.iconify.design/withicons-utsav/) | [MIT](https://github.com/withevergrow/withicons/blob/main/LICENSE) | 1.4MB | 3.1MB |
| [IconifyBundle.WithiconsValentine](https://www.nuget.org/packages/IconifyBundle.WithiconsValentine) | [withicons-valentine](https://icon-sets.iconify.design/withicons-valentine/) | [MIT](https://github.com/withevergrow/withicons/blob/main/LICENSE) | 1.4MB | 3.7MB |
| [IconifyBundle.Wpf](https://www.nuget.org/packages/IconifyBundle.Wpf) | [wpf](https://icon-sets.iconify.design/wpf/) | [MIT](https://opensource.org/license/mit) | 138.8KB | 160KB |
| [IconifyBundle.Zmdi](https://www.nuget.org/packages/IconifyBundle.Zmdi) | [zmdi](https://icon-sets.iconify.design/zmdi/) | [OFL](https://openfontlicense.org/) | 176.1KB | 271.5KB |
| [IconifyBundle.Zondicons](https://www.nuget.org/packages/IconifyBundle.Zondicons) | [zondicons](https://icon-sets.iconify.design/zondicons/) | [MIT](https://github.com/dukestreetstudio/zondicons/blob/master/LICENSE) | 64.8KB | 79KB |
<!-- endInclude -->


## Icon

[Pattern](https://thenounproject.com/icon/pattern-42427/) designed by [gira Park](https://thenounproject.com/creator/gila.bag) from [The Noun Project](https://thenounproject.com).
