# Convert-Video

Windows x64 用の動画一括変換 CLI です。FFmpeg と FFprobe を PATH に追加して使用します。変換は1件ずつ進み、キューが空になると終了します。

FFmpeg の起動直後に Windows のプロセス優先度を最低の `Idle` に設定します。ほかのアプリが CPU を必要とするときはそちらを優先し、空いている CPU は変換に利用します。設定に失敗した場合は警告を表示して処理を続けます。CLI 本体と FFprobe の優先度は変更しません。

## 最初の変換

`Convert-Video config`、`Convert-Video config -h`、`Convert-Video config --help` で設定コマンドの一覧を表示できます。各操作の説明は `Convert-Video config init -h` のように確認できます。ヘルプの表示で設定ファイルは作成されません。

```powershell
Convert-Video config init
Convert-Video config path
Convert-Video config validate
Convert-Video profiles
Convert-Video -p av1 --dry-run .\movie.mp4
Convert-Video -p av1 .\movie.mp4
```

`config init` は [サンプル設定](config.yaml) を `%USERPROFILE%\.config\convert-video\config.yaml` に作成します。既存設定は上書きしません。初期設定では AV1 10bit、CRF 32、preset 5 で映像を変換し、音声をコピーして `movie.av1.mkv` を作ります。
`config validate` は定義したエンコーダーの有無も検査します。個々の入力とオプションの互換性は実行時に決まります。

## 変換時間と速度

`Elapsed` はジョブの今回の試行で PC が稼働していた時間です。スリープと休止状態の時間は常に除外し、ディスク I/O や CPU の割り当てを待つ時間は含めます。開始・終了日時とログのタイムスタンプは実際の UTC 日時のままです。再試行やファイルの再変換では計測をやり直します。異常終了後に完成品を復旧し、所要時間を復元できない場合は `N/A` と表示します。

通常は FFmpeg の速度と FPS を使用します。スリープ復帰後は FFmpeg 起動時からの稼働時間と、出力済みの再生時間・フレーム数から平均速度と FPS を求め、残り時間（ETA）にも反映します。FFmpeg の起動準備を含むため、内部計測とわずかにずれる場合があります。

## 引数の順序

`Convert-Video [サブコマンド] [オプション...] [位置引数...]` の順で指定します。オプションはすべて最初のパスやジョブ ID より前に置きます。位置引数に入った後に `-` で始まる引数があると、登録・変換開始前に終了コード 2 で拒否します。

`--` より後ろはすべて文字どおりの位置引数です。先頭がハイフンのファイルやコマンド名と同じパスを指定するときに使います。**区切りの後ろの `--dry-run` はファイル名になります。** 事前確認のオプションは区切りより前に置いてください。

```powershell
Convert-Video --dry-run -- -movie.mkv
Convert-Video add -p av1 --first .\a.mkv .\b.mkv
Convert-Video remove --force 42 43
```

## 入出力

```powershell
Convert-Video -p av1-opus a.mp4 b.mov
Convert-Video --video av1-hq --audio opus -d E:\Converted .\Videos
Convert-Video --no-recursive .\Videos
Convert-Video -o E:\Converted\custom.mkv --overwrite .\movie.mp4
Convert-Video --list .\videos.txt -p remux
```

- 出力先の既定値は元ファイルと同じフォルダです。元ファイルは保持します。
- `-o / --output` は単一ファイル専用です。ファイル名テンプレートを使わず、拡張子とコンテナの一致を求めます。
- `-d / --output-dir` は単一ファイルまたは単一フォルダ専用です。フォルダ内の相対パスを維持します。必要なディレクトリは変換時に作ります。
- `-o` と `-d` は併用できません。複数入力と `--list` ではどちらも使えません。
- `--list` は位置引数と併用できません。UTF-8 の1行1パスで、空行と先頭が # の行を無視します。前後の二重引用符を外し、相対パスはリストのあるフォルダを基準に解決します。フォルダも指定できます。
- フォルダは登録時に再帰探索し、自然順で登録します。再解析ポイントを除き、mp4、mkv、avi、mov、wmv、webm、m4v、ts、m2ts、mts、mpg、mpeg、flv が対象です。ファイルを直接指定すると拡張子制限はありません。
- **以前の出力も探索対象です。** 繰り返し実行するときは入力ツリー外の出力先を指定するか、`--dry-run` で対象を確認してください。事前確認では登録・ディレクトリ作成・動画検査を行いません。
- 出力が既にある場合はスキップします。`--overwrite` では変換と検証が成功した後に置換します。別ジョブの入力を上書きする指定や、同じ出力への競合はエラーです。

## YAML

```yaml
defaultProfile: av1
output:
  filename: "{name}.{profile}.{ext}"
video:
  av1:
    codec: libsvtav1
    args:
      preset: 5
      crf: 32
      g: 240
      pix_fmt: yuv420p10le
      svtav1-params: "tune=0:film-grain=8"
  fast:
    extends: av1
    args:
      preset: 8
      svtav1-params: null
audio:
  opus:
    codec: libopus
    args: ["-b:a", "128k"]
profiles:
  av1:
    video: av1
  compact:
    extends: av1
    video: fast
    audio: opus
    container: mkv
    inputArgs: ["-hwaccel", "auto"]
    outputArgs: ["-max_muxing_queue_size", "4096"]
```

`-p / --profile` と個別の `--video`・`--audio` は排他的です。両方を省略したときは defaultProfile を使用します。未指定のストリーム設定は組み込みの copy、コンテナは mkv です。両方 copy なら再多重化します。対応コンテナは mkv、mp4、webm、mov、avi、ts、m4v です。

名前は英数字・アンダースコアで始め、以降はハイフンとピリオドも使えます。大文字小文字は区別しません。各グループ内で extends による単一継承が可能です。args のマッピングはキーごとに上書きし、null で削除します。配列や異なる形式への変更は全置換です。マッピングのキーには自動でハイフンが付きます。配列は1要素を1引数として渡します。

引数の順序は inputArgs、入力指定、全ストリーム選択とコピー、動画、音声、outputArgs、コンテナ、出力です。通常の映像には `-c:V`、音声には `-c:a` を使います。任意の引数のストリーム指定子は補正しません。非対応ストリームは自動削除しません。設定は信頼できるものだけを使用し、ファイルの追加指定や CLI が管理する引数は含めないでください。

ファイル名には `{name}`（拡張子なし）、`{sourceExt}`、`{profile}`、`{video}`、`{audio}`、`{ext}` を使えます。個別指定時のプロファイル名は動画名と音声名をハイフンで結合します。

## キューの操作

```powershell
Convert-Video add -p av1 .\Videos
Convert-Video add --first .\urgent.mp4
Convert-Video run
# 以下は別のターミナルからも操作可能
Convert-Video status
Convert-Video status --json
Convert-Video list --all
Convert-Video list --failed
Convert-Video list --json | ConvertFrom-Json
Convert-Video remove 12 13
Convert-Video remove --force 14
Convert-Video stop --after-current
Convert-Video stop
Convert-Video resume
Convert-Video retry 15
Convert-Video log --attempt 1 15
Convert-Video clean --older-than 30d
```

引数なしは status、resume は run と同じです。ユーザーごとのキューは `%LOCALAPPDATA%\Convert-Video\queue.db` に保存します。通常の変換コマンドは登録後にワーカーを起動します。起動済みなら追加だけ行います。add と retry はワーカーを起動しません。優先登録、中断済み、通常登録の順で処理します。重複ジョブは登録しません。

登録時の設定を保存し、YAML の実効設定が変わると警告します。元動画のファイルサイズと最終更新日時を変換前後に比較し、変更があると失敗します。内容全体のハッシュは計算しません。retry は失敗ジョブを同じ条件で末尾へ戻します。ID を省略すると全失敗ジョブが対象です。新しい条件で実行するには remove 後に再登録してください。

Ctrl+C または stop で中断します。stop --after-current は現在のジョブ完了後に停止します。実行中の remove には --force が必要です。出力確定中の削除は拒否され、停止は確定後まで待ちます。強制終了後は run で復旧します。未完了の変換はファイルの先頭からやり直します。

出力と同じフォルダに作成した .partial を FFprobe で検証し、上書き時は一時バックアップを使用します。復旧時に判定できないファイルは保持するため、警告に表示されたパスを確認してください。検証は全編のデコードを含みません。

ログは DB と同じフォルダの logs 以下に試行ごとに保存します。log は既定で最新試行を表示します。clean は完了・スキップの履歴と対応するログを削除します。remove での履歴削除も完成した動画には影響しません。

| 終了コード | 意味 |
|---:|---|
| 0 | 成功、既存出力のスキップを含む |
| 1 | 個別の入力・ジョブの失敗 |
| 2 | 引数・設定エラー |
| 3 | キュー・DB エラー |
| 4 | 実行環境エラー |
| 130 | ユーザーによる中断 |

## 開発

リポジトリのルートから .NET 11 SDK と Native AOT 用の Visual C++ ツールチェーンを使用します。

```powershell
dotnet run --project Convert-Video.Tests -c Release
dotnet publish Convert-Video -c Release -r win-x64
```

発行時に EXE を `%USERPROFILE%\.local\bin` にコピーします。TUnit の統合テストは実際の FFmpeg と FFprobe を使います。テストでは CONVERT_VIDEO_HOME に一時フォルダを指定して設定とキューを隔離します。VIDEO_TEST_EXE に発行済み EXE の絶対パスを設定すると同じテストを Native AOT 版で実行できます。
