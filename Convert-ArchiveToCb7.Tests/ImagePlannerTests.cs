using Convert_ArchiveToCb7.Images;

namespace Convert_ArchiveToCb7.Tests;

public sealed class ImagePlannerTests
{
    private const string Help = "usage\n  the input can be JXL, JPEG, APNG, PPM\n";

    [Test]
    public async Task PlansOnlyAdvertisedFormatsAndSkipsDirectories()
    {
        var planner = ImagePlanner.FromHelp(Help);
        var plan = planner.Plan(new Dictionary<string, long>
        {
            ["a.JFIF"] = 1,
            ["b.JXL"] = 2,
            ["c.apng"] = 3,
            ["d.pgm"] = 4,
            ["e.png"] = 5,
            ["f.jpg"] = -1,
            ["notes.txt"] = 7
        });
        await Assert.That(plan.Count).IsEqualTo(4);
        await Assert.That(plan[0]).IsEqualTo(new ImageJob("a.JFIF", "a.jxl", ImageMode.LosslessJpeg));
        await Assert.That(plan[1]).IsEqualTo(new ImageJob("b.JXL", "b.jxl", ImageMode.ReencodeJxl));
        await Assert.That(plan[2].Mode).IsEqualTo(ImageMode.Smallest);
        await Assert.That(plan[3].Mode).IsEqualTo(ImageMode.Smallest);
    }

    [Test]
    [Arguments("unknown")]
    [Arguments("the input can be JPEG")]
    [Arguments("the input can be JXL")]
    public async Task RequiresBothJpegAndJxl(string help) =>
        await Assert.That(() => ImagePlanner.FromHelp(help)).Throws<IOException>();

    [Test]
    [Arguments("A.jxl", 2)]
    [Arguments("a.jxl", -1)]
    [Arguments("A.ppm", 3)]
    public async Task ReservesNamesBeforeConversion(string other, int size)
    {
        var planner = ImagePlanner.FromHelp(Help);
        var entries = new Dictionary<string, long> { ["a.jpg"] = 1, [other] = size };
        await Assert.That(() => planner.Plan(entries)).Throws<IOException>();
    }
}
