public class IconResolverTests
{
    // Every way an iconify alias can resolve. "wide" has a non-zero left/top so the offset handling shows.
    const string pack =
        """
        {
          "prefix": "test",
          "width": 24,
          "height": 24,
          "icons": {
            "arrow": { "body": "<path d=\"M1 1\"/>" },
            "wide": { "body": "<rect/>", "width": 32, "left": 2, "top": 1 }
          },
          "aliases": {
            "renamed": { "parent": "arrow" },
            "renamed-again": { "parent": "renamed" },
            "flipped": { "parent": "arrow", "hFlip": true },
            "flipped-vertical": { "parent": "arrow", "vFlip": true },
            "flipped-both": { "parent": "arrow", "hFlip": true, "vFlip": true },
            "flipped-twice": { "parent": "flipped", "hFlip": true },
            "turned": { "parent": "wide", "rotate": 1 },
            "turned-twice": { "parent": "turned", "rotate": 1 },
            "turned-back": { "parent": "wide", "rotate": 3 },
            "sized": { "parent": "arrow", "width": 20, "height": 18 },
            "offset": { "parent": "arrow", "left": 4 },
            "arrow": { "parent": "wide" },
            "dangling": { "parent": "missing" },
            "loop-a": { "parent": "loop-b" },
            "loop-b": { "parent": "loop-a" }
          }
        }
        """;

    static List<IconResolver.ResolvedIcon> ResolvePack()
    {
        using var document = JsonDocument.Parse(pack);
        return IconResolver.Resolve(document.RootElement);
    }

    [Test]
    public Task Resolves_icons_then_aliases() =>
        Verify(ResolvePack());

    // A plain rename (lucide's bold -> letter-b) is the parent icon under the old name, unchanged.
    [Test]
    public async Task Rename_is_the_parent_unchanged()
    {
        var icons = ResolvePack().ToDictionary(_ => _.Name);
        var arrow = icons["arrow"];
        await Assert.That(icons["renamed"] with
        {
            Name = "arrow",
            RenamedTo = null
        }).IsEqualTo(arrow);
        await Assert.That(icons["renamed-again"] with
        {
            Name = "arrow",
            RenamedTo = null
        }).IsEqualTo(arrow);
        await Assert.That(icons["flipped-twice"] with
        {
            Name = "arrow"
        }).IsEqualTo(arrow);
    }

    // Only an alias whose whole chain sets nothing but its parent is a rename (its member is marked obsolete);
    // one that flips, rotates or resizes anywhere on the chain is a variant, even if the flips cancel out.
    [Test]
    public async Task Only_plain_aliases_are_renames()
    {
        var renames = ResolvePack()
            .Where(_ => _.RenamedTo is not null)
            .ToDictionary(_ => _.Name, _ => _.RenamedTo);
        await Assert.That(renames).IsEquivalentTo(
            new Dictionary<string, string?>
            {
                ["renamed"] = "arrow",
                ["renamed-again"] = "arrow"
            });
    }

    // An alias of the same name as a real icon, a dangling alias and a cycle are all dropped.
    [Test]
    public async Task Skips_shadowing_dangling_and_cyclic_aliases()
    {
        var icons = ResolvePack();
        var names = icons.Select(_ => _.Name).ToList();
        await Assert.That(names.Count(_ => _ == "arrow")).IsEqualTo(1);
        await Assert.That(icons.Single(_ => _.Name == "arrow").Body).IsEqualTo("<path d=\"M1 1\"/>");
        await Assert.That(names).DoesNotContain("dangling");
        await Assert.That(names).DoesNotContain("loop-a");
        await Assert.That(names).DoesNotContain("loop-b");
    }

    // A pack with no aliases resolves exactly as before: each icon's own size or the pack default.
    [Test]
    public async Task Pack_without_aliases()
    {
        using var document = JsonDocument.Parse(
            """
            {
              "prefix": "plain",
              "icons": {
                "a": { "body": "<circle/>" },
                "b": { "body": "<rect/>", "width": 20 }
              }
            }
            """);
        var icons = IconResolver.Resolve(document.RootElement);
        await Assert.That(icons)
            .IsEquivalentTo<IList<IconResolver.ResolvedIcon>, IconResolver.ResolvedIcon>(
            [
                new("a", 16, 16, "<circle/>"),
                new("b", 20, 16, "<rect/>")
            ]);
    }
}
