# New-FontOverrideCss

サイトが指定したファミリー名に、手元のフォントを割り当てる Windows 用 CLI。
通常の CSS または Stylus 用の UserCSS を生成します。フォントの配布やブラウザ設定の変更は行いません。

## 使い始める

win-x64 の Publish 出力を PATH の通った場所に置くか、実行ファイルのパスを指定します。
以下はこのディレクトリで実行する PowerShell の例です。

```powershell
Copy-Item config.example.yaml config.yaml
New-FontOverrideCss inspect "UD新ゴ"
# config.yaml を編集してから実行
New-FontOverrideCss --check-fonts -o override.css
```

サンプルの既定値は UD新ゴNT、Inter、UD黎ミン、Garamond、UDEV Gothic NF です。
各グループの `target` を変更すると、ほかの定義に切り替えられます。
環境に合わせて名前を確認し、不要なグループを削除してください。
未使用のフォント定義は残せます。

## CLI

```powershell
New-FontOverrideCss [-c <path>] [-o <path>] [--overwrite] [--check-fonts] [--usercss]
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

## Stylus 用の UserCSS

```powershell
New-FontOverrideCss --usercss -o override.user.css --overwrite
```

出力形式は `--usercss` で切り替えます。拡張子だけでは切り替わりません。
既存の YAML でも各グループの `target` と **Disabled**（そのグループの置換を停止）を選べます。
選択肢を増やすには、次のように `alternatives` に追加のフォント識別子を並べます。

```yaml
usercss:
  name: Font Override
  namespace: New-FontOverrideCss
  version: 1.0.0
groups:
  latin-sans:
    label: 欧文サンセリフ体
    target: inter
    alternatives: [roboto]
    families: [Arial, Helvetica]
fonts:
  inter:
    label: Inter
    normal:
      400: Inter-Regular
  roboto:
    label: Roboto
    normal:
      400: Roboto-Regular
```

- 通常の CSS には `target` だけを使います。`--check-fonts` は UserCSS 出力時に限り追加候補も確認します。どちらの形式でも明示した設定の妥当性を検証します。
- `alternatives` には `target` や同じ識別子を重ねて指定できません。どのグループからも参照されないフォントは出力しません。
- `label` を省略すると識別子が表示名になります。グループ名同士、各グループ内の選択肢同士は大文字小文字を区別せず一意にします。フォントの表示名には `Disabled` と末尾の `*` を使えません。
- `usercss` は省略可能です。上の例が既定値です。任意で `description`、`author`、`license`、`homepageURL`、`supportURL`、`updateURL` を指定できます。URL は HTTP または HTTPS の絶対 URL にします。
- `@preprocessor` は `less` 固定です。グループごとに `@var select` を生成し、識別子を変数名や選択肢の内部名に変換します。Stylus が LESS を展開するため、CLI に Node.js は不要です。既定の選択で展開したルール数は通常の CSS と同じです。

### インストールと更新

1. Firefox では Ctrl+O で `override.user.css` を開きます。Chromium 系では拡張機能の詳細でファイル URL へのアクセスを許可します。直接開けない場合は Stylus の管理画面にファイルをドロップします。
2. インストールして、Stylus の設定画面でグループごとにフォントを選びます。通常の CSS をすでに適用している場合は二重適用を避けるため停止します。
3. 編集中はインストール画面で Live Reload を有効にし、元ファイルとインストール画面のタブを開いたまま YAML を編集して上のコマンドを再実行します。変更が反映されない場合はファイルを開き直して手動で更新します。

同じスタイルとして更新するには `name` と `namespace` を維持します。保存した選択を引き継ぐにはグループとフォントの識別子を変えず、表示名だけを `label` で変更します。
保存済みの選択が有効な場合、新しい `target` より優先されます。配布先からの更新には `updateURL` を指定し、公開時に `version` を手動で上げます。CLI は自動採番しません。

## 通常の CSS を Stylus とブラウザで確認する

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
[output.example.css](output.example.css) と [output.example.user.css](output.example.user.css) を上書きします。
生成時にフォントの存在確認は行いません。生成に失敗すると Publish も失敗します。

環境変数はCLI統合テストの実行対象だけを変更します。実行ファイルの自動配置は行いません。

任意の互換性テストは Publish 後に Node.js 24 と tar.exe を使って実行します。

```powershell
node New-FontOverrideCss.Tests/UserCss/verify-usercss.mjs
```

初回は Stylus v2.4.19 の Firefox 版と Chromium 版を取得し、SHA-256 を確認してテストプロジェクトの `obj/usercss` にキャッシュします。
両配布版のパーサーとコンパイラーで全選択パターンを検証します。サンプルの構成を変えた場合はスクリプト内の期待値も確認してください。
未検証の項目と次期機能は [TODO.md](TODO.md) にまとめています。
