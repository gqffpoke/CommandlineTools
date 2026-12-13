using static Convert_ArchiveToCb7.Images.ImageConverter;

namespace Convert_ArchiveToCb7.Tests;

public sealed class ImageConverterTests
{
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
