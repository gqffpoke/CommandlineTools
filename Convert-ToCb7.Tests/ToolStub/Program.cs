using System.Diagnostics;

if (File.Exists("detect-tool-start"))
{
    File.WriteAllText("tool-started", Environment.ProcessPath);
    return 1;
}

// cjxl の復元データ生成失敗と、再試行時の部分ファイル削除を再現する。
if (args[0] == "--help")
{
    Console.WriteLine("the input can be JXL, JPEG, PNG");
    return 0;
}

// 可逆・非可逆の両方で同サイズの候補を作り、採用結果を内容で識別する。
if (args.Contains("--distance=0") || args.Contains("--distance=1"))
{
    File.WriteAllBytes(args[1], args.Contains("--distance=0") ? [10, 10] : [20, 20]);
    return 0;
}

if (args.Contains("--lossless_jpeg=1"))
{
    if (args[^2] == "--allow_jpeg_reconstruction" && args[^1] == "0")
    {
        if (File.Exists(args[1]))
        {
            return 2;
        }

        File.WriteAllBytes(args[1], [42]);
        return 0;
    }

    File.WriteAllBytes(args[1], [1, 2]);
    Console.Error.WriteLine("JPEG bitstream reconstruction data could not be created.");
    return 1;
}

// 7z t に限って検証失敗または中断待ちにする。ほかの操作は実物に委譲する。
if (args[0] == "t")
{
    var root = Path.GetDirectoryName(args[^1])!;
    if (File.Exists(Path.Combine(root, "wait")))
    {
        File.WriteAllLines(Path.Combine(root, "started.tmp"), [Environment.ProcessId.ToString(), Environment.CurrentDirectory]);
        File.Move(Path.Combine(root, "started.tmp"), Path.Combine(root, "started"));
        Thread.Sleep(TimeSpan.FromSeconds(30));
    }

    Console.Error.WriteLine("verification failed");
    return 1;
}

var start = new ProcessStartInfo(@"C:\Program Files\7-Zip\7z.exe") { UseShellExecute = false };
foreach (var arg in args)
{
    start.ArgumentList.Add(arg);
}

using var process = Process.Start(start)!;
process.WaitForExit();
return process.ExitCode;
