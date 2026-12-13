# New-FontOverrideCss

サイトが指定したファミリー名に、手元のフォントを割り当てる Windows 用 CLI。
通常の CSS を生成します。フォントファイルの配布やブラウザ設定の変更は行いません。

## 使い始める

win-x64 の Publish 出力を PATH の通った場所に置くか、実行ファイルのパスを指定します。
以下はこのディレクトリで実行する PowerShell の例です。

```powershell
Copy-Item config.example.yaml config.yaml
New-FontOverrideCss inspect "UD新ゴ"
# config.yaml を編集してから実行
New-FontOverrideCss --check-fonts -o override.css
```

サンプルでは UD新ゴNT、Inter、UD黎ミン、UDEV Gothic NF を使用します。
各グループの `target` を変更すると、ほかの定義に切り替えられます。
環境に合わせて名前を確認し、不要なグループを削除してください。
未使用のフォント定義は残せます。

## CLI

```powershell
New-FontOverrideCss [-c <path>] [-o <path>] [--overwrite] [--check-fonts]
New-FontOverrideCss inspect [query]
New-FontOverrideCss --help
New-FontOverrideCss --version
New-FontOverrideCss inspect --help
```

| 指定 | 動作 |
|---|---|
| `-c`, `--config` | 省略時のみ作業ディレクトリの `config.yaml` を読む。明示指定に失敗した場合の再探索はなし |
| `-o`, `--output` | 省略または `-` で標準出力。通常ファイルを指定した場合は保存後に絶対パスを表示 |
| `--overwrite` | ファイル出力の上書きを許可。標準出力との併用は不可 |
| `--check-fonts` | 使用する各フェイスの候補が1つ以上見つかるか確認。失敗時は出力しない |
| `inspect` | 設定不要。全言語のファミリー名、フルネーム、PostScript名を大文字・小文字を無視して部分一致検索。省略時は全件 |

相対パスは作業ディレクトリ基準です。出力先の親ディレクトリは事前に作成してください。
入力と同一のファイルには出力できません。拡張子は自動付与しません。
同じディレクトリの一時ファイルに書き終えてから移動します。
シェルのリダイレクトではツールの上書き防止が働かないため、保存には `-o` を推奨します。

```powershell
New-FontOverrideCss -c fonts.yaml --check-fonts > $null
New-FontOverrideCss -c fonts.yaml -o override.css --overwrite
New-FontOverrideCss | Set-Clipboard
```

診断は標準エラー出力に書き込みます。終了コードは成功 0（検索結果なしを含む）、
設定・入出力・フォント確認の失敗 1、引数エラー 2、捕捉した中断 130 です。

## 設定

UTF-8（BOM可）の単一YAMLドキュメントを用意します。最小構成の例です。

```yaml
groups:
  japanese-gothic:
    target: shin-go
    families: [MS PGothic, ＭＳ Ｐゴシック]
fonts:
  shin-go:
    normal:
      100-300: PUDShinGoNTPr6N-Light
      400: [PUDShinGoNTPr6N-Regular, A P-OTF UD Shin Go NT Pr6N R]
      700: PUDShinGoNTPr6N-Bold
```

- `groups` と `fonts` はともに必須です。識別子は日本語可、大文字・小文字を区別します。
- `target` にフォント識別子を指定します。複数グループで共有できます。
- `families` にはサイト側の表記を列挙します。別名も個別に指定します。未インストール名や自己置換も使えます。
- `normal` は必須、`italic` と `oblique` は任意です。指定したスタイルには1件以上のウェイトが必要です。
- キーは1～1000の整数または両端を含む昇順の範囲です。ASCII数字と半角ハイフンを使い、先頭ゼロ・空白・小数は使えません。引用符は任意です。
- 値はフェイス名または優先順のリストです。各候補は同じフェイスの別名として使うことを推奨します。
- 同じスタイル内の範囲重複はエラーです。置換元は設定全体、候補は同一フェイス内で大文字・小文字を無視して一意にします。
- 未知のキー、重複キー、空の名前・リスト、前後の空白、制御文字、未定義の参照はエラーです。未使用の定義も検証します。
- アンカー、エイリアス、マージキー、明示的なタグ、ファイルの読み込みには対応しません。

### フェイスの選び方

`inspect` の PostScript name と Full name を参照します。ファミリー名だけでは個別の太さを指定できません。
DirectWrite で取得した実フェイスを対象とし、合成された斜体・太字を除きます。
存在確認にはPostScript名、米国英語のフルネーム（なければ先頭）を使います。
ウェイトとスタイルは意図的に変更できるため照合しません。候補は全て設定順に出力します。

`100-300` は `font-weight: 100 300;` になります。静的フォントは範囲内で同じフェイスを使い、
可変フォントはブラウザで利用可能な軸に応じて描画されます。可変フォントの名前付きインスタンスが
可変軸全体を利用できるとは限りません。未定義の太さやスタイルはブラウザが選択します。
例えば400と700だけなら通常500は400、600は700が選ばれます。合成の可否は変更しません。

CSS はグループ・ファミリーの記述順、normal → italic → oblique、ウェイト昇順で出力します。
UTF-8 BOMなし、LF、スペース2個で、日時やコメントを含みません。

## Stylus とブラウザでの確認

1. `New-FontOverrideCss --check-fonts | Set-Clipboard` で生成し、終了コードが0であることを確認します。
2. Stylusで通常のスタイルを新規作成し、CSSを貼り付けて適用範囲を選び、保存します。UserCSSメタデータは含みません。
3. 対象ページを再読み込みし、開発者ツールで文字を含む要素を選択します。Chromium系は Elements → Computed → Rendered Fonts、Firefoxはインスペクターのフォント欄で実際の描画フォントを確認します。計算済みのファミリー名だけでは判定できません。

拡張機能を使わずに確認するには [preview.html](preview.html) を両ブラウザで開き、
自分で生成したCSSを選択します。Stylusの二重適用を避け、チェックボックスで前後を比較します。
太さ、斜体、日英の別名、未導入のファミリー、欠落した文字、同名のページ側定義を確認できます。
Helvetica Neue の行はローカルソースを使った競合例です。実際のWebフォントとの競合は対象サイトでも確認してください。

### 制約

- 同名のインストール済みフォントよりページの `@font-face` が先に検索されます。置換元が未導入でも新しい候補になり、従来のフォールバック順に影響します。
- 置換先を利用できない場合、元の同名フォントに戻る保証はありません。欠落文字はブラウザがフォールバックします。
- サイトのWebフォントと競合した場合、スタイル、ウェイト、文字範囲、定義順が選択に影響します。Google Fonts等のダウンロードや適用を必ず阻止できるわけではありません。
- Stylusや自作拡張の挿入方法・時点、ブラウザのプライバシー設定によって結果は変わります。DirectWriteでの検出はブラウザでの利用を保証しません。
- 総称名にも通常の引用符付きルールを生成します。キーワードとして解釈される `serif`、`sans-serif`、`monospace` はブラウザの設定を併用してください。
- Firefoxの対応バージョンでは `about:config` の `layout.css.system-ui.enabled` を `false` にすると `system-ui` が通常名として解釈されます。設定変更はブラウザ全体に影響します。

参考 [CSS Fonts 4](https://www.w3.org/TR/css-fonts-4/) ・ [Stylus](https://github.com/openstyles/stylus)

## ビルドとテスト

Windows、.NET 11 SDK、Native AOT用のVisual Studio C++ビルドツールを使用します。
リポジトリルートで実行します。

```powershell
dotnet build New-FontOverrideCss
dotnet run --project New-FontOverrideCss.Tests
dotnet publish New-FontOverrideCss -c Release -r win-x64
$env:FONT_CSS_TEST_EXE = (Resolve-Path New-FontOverrideCss/bin/Release/net11.0-windows/win-x64/publish/New-FontOverrideCss.exe).Path
try { dotnet run --project New-FontOverrideCss.Tests } finally { Remove-Item Env:FONT_CSS_TEST_EXE }
```

Windows で `win-x64` 向けに Publish すると、発行した実行ファイルが
[config.example.yaml](config.example.yaml) を読み、プロジェクト直下の
[output.example.css](output.example.css) を上書きします。
生成時にフォントの存在確認は行いません。生成に失敗すると Publish も失敗します。

環境変数はCLI統合テストの実行対象だけを変更します。実行ファイルの自動配置は行いません。
未検証の項目と次期機能は [TODO.md](TODO.md) にまとめています。
