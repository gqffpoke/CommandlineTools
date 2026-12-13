using Convert_ArchiveToCb7.Images;
using Convert_ArchiveToCb7.Infrastructure;
using static Convert_ArchiveToCb7.Images.ImageConverter;

namespace Convert_ArchiveToCb7.Tests;

public sealed class ImageConverterTests
{
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task PlacementNeverRequiresChangingTheSource(bool failPlacement)
    {
        Sandbox.RequireEncoder();
        using var s = new Sandbox();
        var source = s.At("page.ppm");
        byte[] pixels = [.. "P6\n64 64\n255\n"u8, .. new byte[64 * 64 * 3]];
        File.WriteAllBytes(source, pixels);
        var converter = new ImageConverter(1, false, false, default);
        var plan = converter.Planner.Plan(new Dictionary<string, long> { ["page.ppm"] = pixels.Length });
        var workspace = new ConversionWorkspace(s.At("unused.cb7"));
        using (workspace)
        {
            Directory.CreateDirectory(workspace.Root);
            var conversion = converter.ConvertImagesAsync(s.Root, workspace.Root, plan, Place, (_, _) => { }, default);
            if (failPlacement)
            {
                var error = await Assert.That(async () => await conversion).Throws<IOException>();
                await Assert.That(error?.Message).Contains("placement failed");
            }
            else
            {
                var result = (await conversion).Single();
                await Assert.That(result.Path).IsEqualTo("page.jxl");
                await Assert.That(result.Size).IsEqualTo(new FileInfo(s.At("selected")).Length);
                await Assert.That(Directory.GetFiles(workspace.Root)).IsEmpty();
            }
        }

        await Assert.That(Directory.Exists(workspace.Root)).IsFalse();
        await Assert.That(File.ReadAllBytes(source).SequenceEqual(pixels)).IsTrue();
        await Assert.That(File.Exists(s.At("page.jxl"))).IsFalse();

        void Place(ImageJob image, string? encoded)
        {
            if (encoded is null || image.Source != "page.ppm")
            {
                throw new InvalidOperationException("Expected a JPEG XL candidate.");
            }

            if (failPlacement)
            {
                throw new IOException("placement failed");
            }

            File.Move(encoded, s.At("selected"));
        }
    }

    [Test]
    [Arguments(120, 110, "original")]
    [Arguments(80, 90, "lossless")]
    [Arguments(90, 80, "lossy")]
    [Arguments(100, 100, "original")]
    [Arguments(80, 80, "lossless")]
    [Arguments(100, 80, "lossy")]
    [Arguments(100, 0, "original")]
    [Arguments(99, 0, "lossless")]
    public async Task SmallestWinsWithStableTies(int lossless, int lossy, string expected)
    {
        List<(string Path, long Size, string Name)> candidates = [("original", 100, ""), ("lossless", lossless, "")];
        if (lossy > 0)
        {
            candidates.Add(("lossy", lossy, ""));
        }

        await Assert.That(SelectSmallest(candidates).Path).IsEqualTo(expected);
    }
}
