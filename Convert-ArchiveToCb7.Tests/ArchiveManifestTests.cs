using static Convert_ArchiveToCb7.Archives.ArchiveManifest;

namespace Convert_ArchiveToCb7.Tests;

public sealed class ArchiveManifestTests
{
    private static Dictionary<string, long> Parse(string entries, string header = "Type = zip") =>
        ParseListing($"{header}\n----------\n{entries}", "test.zip", ["zip"], default);

    [Test]
    public async Task NormalizesPathsAndInfersParentFolders()
    {
        var entries = Parse("Path = a/b/c.txt\nSize = 3\n\nPath = empty/\nFolder = +\nSize = 0");
        await Assert.That(entries.Count).IsEqualTo(4);
        await Assert.That(entries[@"a\b\c.txt"]).IsEqualTo(3);
        await Assert.That(entries["a"]).IsEqualTo(-1);
        await Assert.That(entries[@"a\b"]).IsEqualTo(-1);
        await Assert.That(entries["empty"]).IsEqualTo(-1);
    }

    [Test]
    [Arguments("../outside")]
    [Arguments("/absolute")]
    [Arguments("C:/book")]
    [Arguments("a//b")]
    [Arguments("folder/NUL.jpg")]
    [Arguments("COM1")]
    [Arguments("name.")]
    [Arguments("name ")]
    [Arguments("a:b")]
    public async Task RejectsUnsafePaths(string path) =>
        await Assert.That(() => Parse($"Path = {path}\nSize = 1")).Throws<InvalidDataException>();

    [Test]
    [Arguments("Encrypted = +")]
    [Arguments("Split After = +")]
    [Arguments("Split Before = +")]
    [Arguments("Hard Link = target")]
    [Arguments("Symbolic Link = target")]
    [Arguments("Reparse = +")]
    [Arguments("Attributes = A lrwxrwxrwx")]
    [Arguments("Size = 1")]
    [Arguments("\nPath = A\nSize = 2")]
    [Arguments("\nPath = a\nSize = 2")]
    [Arguments("\nPath = a/file\nSize = 2")]
    public async Task RejectsUnsafeOrAmbiguousEntries(string extra) =>
        await Assert.That(() => Parse($"Path = a\nSize = 1\n{extra}")).Throws<InvalidDataException>();

    [Test]
    [Arguments("Type = 7z")]
    [Arguments("Type = zip\nEncrypted = +")]
    [Arguments("Type = zip\nMultivolume = +")]
    [Arguments("Type = zip\nVolumes = 2")]
    public async Task RejectsInvalidHeaders(string header) =>
        await Assert.That(() => Parse("Path = a\nSize = 1", header)).Throws<InvalidDataException>();

    [Test]
    [Arguments("a", 2)]
    [Arguments("a", -1)]
    [Arguments("A", 1)]
    public async Task DetectsSizeTypeAndPathChanges(string name, int size)
    {
        var expected = Parse("Path = a\nSize = 1");
        await Assert.That(() => AssertSameManifest(expected, new() { [name] = size }, "test"))
            .Throws<InvalidDataException>();
    }
}
