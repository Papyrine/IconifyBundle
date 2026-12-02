public class ManifestParserTests
{
    [Test]
    public async Task Parses_headers_and_names()
    {
        var manifest = Manifest.Parse(
            "ignored",
            """
            prefix=feather
            class=Feather

            activity
            airplay
            alert-circle
            """);

        await Assert.That(manifest.Prefix).IsEqualTo("feather");
        await Assert.That(manifest.ClassName).IsEqualTo("Feather");
        await Assert.That(manifest.IconNames.Count).IsEqualTo(3);
        await Assert.That(manifest.IconNames[0]).IsEqualTo("activity");
        await Assert.That(manifest.IconNames[2]).IsEqualTo("alert-circle");
    }

    [Test]
    public async Task Parses_renamed_headers()
    {
        var manifest = Manifest.Parse(
            "lucide",
            """
            prefix=lucide
            class=Lucide
            renamed=bold letter-b
            renamed=link-2 link-horizontal

            letter-b
            link-horizontal
            bold
            link-2
            """);

        await Assert.That(manifest.IconNames.Count).IsEqualTo(4);
        await Assert.That(manifest.Renamed.Count).IsEqualTo(2);
        await Assert.That(manifest.Renamed["bold"]).IsEqualTo("letter-b");
        await Assert.That(manifest.Renamed["link-2"]).IsEqualTo("link-horizontal");
    }

    [Test]
    public async Task Defaults_class_from_prefix()
    {
        var manifest = Manifest.Parse(
            "simple-icons",
            """
            prefix=simple-icons

            github
            """);

        await Assert.That(manifest.ClassName).IsEqualTo("SimpleIcons");
    }

    [Test]
    public async Task Skips_comments()
    {
        var manifest = Manifest.Parse(
            "feather",
            """
            prefix=feather

            # a comment
            activity
            """);

        await Assert.That(manifest.IconNames.Count).IsEqualTo(1);
        await Assert.That(manifest.IconNames[0]).IsEqualTo("activity");
    }
}
