# New-Thumbnail

動画の場面を時系列順に並べたコンタクトシートを、動画1本につきJPEG XL 1枚として作成します。

## 準備

- Windows x64
- `libjxl`、`-skip_frame nokey`、`-/filter_complex` を使えるFFmpeg
- FFmpegとffprobeの実行ファイルを `PATH` に追加してください。

## 使い方

動画を指定すると、元動画の隣に `movie.mkv.jxl` のように、元のファイル名へ `.jxl` を付けた名前で出力します。ファイルとフォルダーは混在できます。

列数 `-c`、行数 `-r`、完成幅 `-w` は必須です。コマンドラインと設定ファイルを組み合わせて指定できます。

```powershell
New-Thumbnail.exe -c 6 -r 6 -w 2000 ".\動画 1.mkv"
New-Thumbnail.exe -c 5 -r 3 -w 1600 ".\動画 1.mkv" ".\動画 フォルダー"
New-Thumbnail.exe -c 6 -r 6 -w 2000 --recursive ".\動画 フォルダー"
```

フォルダーは既定で直下だけを検索します。`--recursive` を指定するとサブフォルダーも検索します。フォルダー列挙では再解析ポイントをたどりません。絶対パスが同じ動画は、大文字小文字の違いを含めて1回だけ処理します。

動画ファイルを1件だけ直接指定する場合、`--output` または `-o` でファイル名まで含めた出力パスを指定できます。相対パスは実行時の作業フォルダーが基準です。出力先の親フォルダーが存在しない場合は生成時に作成します。指定した名前でJPEG XLを保存します。

```powershell
New-Thumbnail.exe -c 6 -r 6 -w 2000 -o ".\出力 先\一覧.jxl" ".\動画 1.mkv"
```

対象の拡張子は `.mkv`、`.mp4`、`.m4v`、`.mov`、`.avi`、`.webm`、`.wmv`、`.mpg`、`.mpeg`、`.ts`、`.m2ts`、`.mts`、`.flv`、`.ogv`、`.vob`、`.3gp` です。

## オプション

| オプション | 既定値 | 動作 |
| --- | ---: | --- |
| `-c`、`--columns N` | — | 必須。コマの列数。1以上 |
| `-r`、`--rows N` | — | 必須。コマの行数。1以上。列数との積は最大64 |
| `-m`、`--margin N` | 9 | 外周の余白。単位はpx |
| `-g`、`--gap N` | 8 | コマ間の余白。単位はpx |
| `-w`、`--width N` | — | 必須。余白込みの完成幅。最大8192 px |
| `-d`、`--distance N` | 1 | 画質を指定する距離。0は可逆。正の値は15まで指定でき、小さいほど高画質 |
| `--recursive` | オフ | サブフォルダーを含めて動画を探す |
| `--overwrite` | オフ | 新しい画像の生成成功後、既存の出力を置き換える |
| `-o`、`--output PATH` | | 動画1本を直接指定したときの出力先 |
| `-h`、`--help` | | ヘルプを表示 |
| `-v`、`--version` | | 単独で指定してバージョンを表示 |

外周と間隔を引いた後、黒枠込みで1列につき最低3 pxが必要です。完成高さは動画の表示アスペクト比と行数から計算し、最大8192 pxかつ32 Miピクセルまでを扱います。動画区間を均等に分けた目標時刻の付近からキーフレームを選ぶため、同じ場面が複数コマに入ることがあります。JPEG XLのエンコード労力は9固定です。

## 設定ファイル

ホームフォルダーの `~/.config/new-thumbnail/config` があれば、`-c`、`-r`、`-m`、`-g`、`-w`、`-d` の値を読み込みます。短い形式と長い形式を混在でき、`#` 以降はコメントです。コマンドラインで指定した項目は設定ファイルより優先します。ファイル内で同じ項目を複数回指定した場合は最後の値を使います。

```text
# 5列×4行、幅1600 px
-c 5 --rows 4
-m 12 -g 6
--width=1600
--distance 0.8
```

## 出力と終了コード

変換に成功した出力の絶対パスを標準出力へ1行ずつ書きます。進捗、スキップ、診断は標準エラーに出力します。動画単位のエラーが起きた場合は次の動画に進みます。`Ctrl+C` で中断すると実行中の外部プロセスを停止し、一時出力を片付けます。

| 終了コード | 意味 |
| --- | --- |
| `0` | 成功。対象なしと全件スキップを含みます |
| `1` | 依存ツールや変換、ファイル処理の失敗。一部の動画だけの失敗を含みます |
| `2` | 引数やパス指定の誤り |
| `130` | 処理を中断しました |

## Native AOTでの発行と確認

.NET 11 SDKと、Visual Studioの「C++によるデスクトップ開発」ワークロードを用意します。リポジトリのルートで実行してください。

```powershell
dotnet build .\CommandlineTools.slnx -c Release
$publish = Join-Path $env:TEMP 'New-Thumbnail-aot'
dotnet publish .\New-Thumbnail\New-Thumbnail.csproj -c Release -r win-x64 -o $publish
$exe = Join-Path $publish 'New-Thumbnail.exe'
& $exe --help
```

- 動画のコピーを使い、日本語や空白を含むパス、ファイルとフォルダーの混在、`--recursive` での重複除外、`--output` での出力先指定を確認します。
- 再実行でスキップされ、`--overwrite` では再生成されることを確認します。既存出力がある状態で変換を中断し、既存出力が保たれることも確認します。
- 出力は `ffprobe -count_frames` でコーデック、寸法、フレーム数を確認できます。16:9の動画に `-c 6 -r 6 -w 2000 -m 9 -g 8` を指定すると、2000×1156のJPEG XL 1フレームが生成されます。
- `-d 0` と `-d 1` で同じ動画から生成した画像を復号し、合成画像のRGB24ハッシュと比較して可逆性を確認します。

## 実行時間の計測

6列×6行、幅2000 px、距離1でウォームアップを1回行い、続いて5回の経過時間を測ります。計測には動画情報取得、シーク、合成、JPEG XLエンコード、出力確定を含みます。動画のコピーを `$video` に指定してください。

```powershell
$options = @('--overwrite', '-c', '6', '-r', '6', '-m', '9', '-g', '8', '-w', '2000', '-d', '1')
& $exe @options $video
if ($LASTEXITCODE -ne 0) { throw 'ウォームアップに失敗しました。' }

$times = foreach ($attempt in 1..5) {
    $elapsed = Measure-Command {
        & $exe @options $video | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'コンタクトシートの生成に失敗しました。' }
        if (-not (Test-Path -LiteralPath "$video.jxl" -PathType Leaf)) {
            throw 'JPEG XLが見つかりません。'
        }
    }
    $elapsed.TotalSeconds
}
$sorted = @($times | Sort-Object)
[pscustomobject]@{
    MedianSeconds = $sorted[2]
    MinSeconds = $sorted[0]
    MaxSeconds = $sorted[4]
    OutputBytes = (Get-Item -LiteralPath "$video.jxl").Length
}
```
