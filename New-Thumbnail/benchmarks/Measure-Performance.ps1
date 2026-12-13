#requires -Version 7.4
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $Executable,
    [Parameter(Mandatory)][string] $InputDirectory,
    [ValidateRange(1, 8)][int[]] $Jobs = @(1, 2, 4, 8),
    [ValidateRange(1, 100)][int] $Iterations = 5,
    [string] $BaselineExecutable,
    [string] $WorkDirectory = [IO.Path]::GetTempPath()
)

$ErrorActionPreference = 'Stop'
$files = @(Get-ChildItem -LiteralPath $InputDirectory -File |
    Where-Object Extension -In '.mp4', '.mkv', '.mov', '.webm', '.m4v', '.avi', '.wmv', '.mpg', '.mpeg', '.ts', '.m2ts', '.mts', '.flv', '.ogv', '.vob', '.3gp' |
    Sort-Object Name)
if (!$files.Count) { throw '入力ディレクトリ直下に動画がありません。' }
$exe = (Get-Item -LiteralPath $Executable).FullName
if ($BaselineExecutable) {
    $baseline = (Get-Item -LiteralPath $BaselineExecutable).FullName
}
$parent = (Get-Item -LiteralPath $WorkDirectory).FullName
$name = 'thumbnail-bench-' + [guid]::NewGuid().ToString('N')
$work = (New-Item -ItemType Directory -Path (Join-Path $parent $name)).FullName

function Invoke-ThumbnailSample([int] $Limit) {
    $info = [Diagnostics.ProcessStartInfo]::new($(if ($Limit) { $exe } else { $baseline }))
    $info.UseShellExecute = $false
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.StandardErrorEncoding = [Text.Encoding]::UTF8
    if ($Limit) {
        $info.ArgumentList.Add('-j')
        $info.ArgumentList.Add("$Limit")
    }
    foreach ($arg in '--overwrite', '-c', '6', '-r', '6', '-m', '9', '-g', '8', '-w', '2000', '-d', '1', $work) {
        $info.ArgumentList.Add($arg)
    }

    $peak = 0L
    $maxChildren = 0
    $cpu = @{}
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $process = [Diagnostics.Process]::Start($info)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        while (!$process.WaitForExit(100)) {
            $process.Refresh()
            $memory = $process.WorkingSet64
            $children = 0
            foreach ($tool in Get-Process -Name ffmpeg, ffprobe -ErrorAction SilentlyContinue) {
                try {
                    if ($tool.Parent.Id -eq $process.Id) {
                        $children++
                        $memory += $tool.WorkingSet64
                        $cpu[$tool.Id] = $tool.TotalProcessorTime.TotalSeconds
                    }
                }
                catch [InvalidOperationException] { } # サンプル取得中に終了
                finally { $tool.Dispose() }
            }
            $peak = [Math]::Max($peak, [long]$memory)
            $maxChildren = [Math]::Max($maxChildren, $children)
        }
        $watch.Stop()
        $lines = $stdout.GetAwaiter().GetResult().Split([char]10, [StringSplitOptions]::RemoveEmptyEntries)
        $log = $stderr.GetAwaiter().GetResult()
        if ($process.ExitCode -ne 0 -or $lines.Count -ne $files.Count) { throw "変換失敗 $log" }
        $seconds = $watch.Elapsed.TotalSeconds
        $used = $process.TotalProcessorTime.TotalSeconds + ($cpu.Values | Measure-Object -Sum).Sum
        [pscustomobject]@{
            Seconds = $seconds
            CpuPercent = 100 * $used / $seconds / [Environment]::ProcessorCount
            PeakMiB = $peak / 1MB
            MaxChildren = $maxChildren
        }
    }
    finally {
        if (!$process.HasExited) {
            $process.Kill($true)
            $process.WaitForExit()
        }
        $process.Dispose()
    }
}

try {
    foreach ($file in $files) {
        Copy-Item -LiteralPath $file.FullName -Destination $work
    }
    $limits = @(
        if ($BaselineExecutable) { 0 }
        $Jobs | Sort-Object -Unique
    )
    $reference = $null
    foreach ($limit in $limits) {
        Invoke-ThumbnailSample $limit | Out-Null
        $samples = @(foreach ($i in 1..$Iterations) { Invoke-ThumbnailSample $limit })
        $times = @($samples.Seconds | Sort-Object)
        $median = ($times[[Math]::Floor(($Iterations - 1) / 2)] + $times[[Math]::Floor($Iterations / 2)]) / 2
        if ($null -eq $reference) { $reference = $median }
        [pscustomobject]@{
            Jobs = if ($limit) { $limit } else { 'baseline' }
            Files = $files.Count
            MedianSeconds = $median
            MinSeconds = $times[0]
            MaxSeconds = $times[-1]
            SecondsPerFile = $median / $files.Count
            FilesPerMinute = 60 * $files.Count / $median
            Speedup = $reference / $median
            CpuPercent = ($samples.CpuPercent | Measure-Object -Average).Average
            PeakMiB = ($samples.PeakMiB | Measure-Object -Maximum).Maximum
            MaxChildren = ($samples.MaxChildren | Measure-Object -Maximum).Maximum
        }
    }
}
finally {
    $resolved = (Get-Item -LiteralPath $work -Force).FullName
    if ($resolved -eq (Join-Path $parent $name)) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
