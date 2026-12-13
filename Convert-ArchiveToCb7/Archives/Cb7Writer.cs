using Convert_ArchiveToCb7.Infrastructure;
using static Convert_ArchiveToCb7.Archives.ArchiveManifest;
using static Convert_ArchiveToCb7.Infrastructure.ProcessRunner;

namespace Convert_ArchiveToCb7.Archives;

/// <summary>作業ツリーをCB7に圧縮し、整合性と収録内容を検証します。</summary>
internal sealed class Cb7Writer(string sevenZip)
{
    internal void WriteAndVerify(ConversionWorkspace workspace, Dictionary<string, long> entries,
        ArchiveProgress progress, CancellationToken token)
    {
        var staged = workspace.StagedArchive;
        progress.ReportStage($"CB7に再圧縮中 ({entries.Count:N0} 項目)");
        Directory.CreateDirectory(workspace.DestinationDirectory);
        RunTool(sevenZip, workspace.Tree, token, "a", "-t7z", "-mx=7", "-mtm=on", "-sccUTF-8", "-bsp0",
            "-bso0", "--", staged, "*");
        progress.ReportStage("CB7の整合性と収録内容を検証中");
        RunTool(sevenZip, workspace.Root, token, "t", "-sccUTF-8", "-bsp0", "-bso0", "--", staged);
        AssertSameManifest(entries, ReadManifest(sevenZip, staged, ["7z"], token), "再圧縮結果");
        token.ThrowIfCancellationRequested();
    }
}
