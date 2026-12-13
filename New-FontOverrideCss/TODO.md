# New-FontOverrideCss の確認項目

## 確認済み

- [x] 通常の CSS を Stylus で適用してフォントが切り替わることを手元で確認
- [x] UserCSS の生成、グループ別のフォント選択と Disabled、Publish 時のサンプル生成に対応
- [x] Stylus v2.4.19 の Firefox 版と Chromium 版でサンプルの全選択パターンをコンパイルし、出力ルールを照合

## Firefox と Chromium 系の実ブラウザで確認

- [ ] ローカルの UserCSS をインストールし、既定値、候補の切り替え、個別および全グループの Disabled を確認する
- [ ] 表示名や既定値を変えて更新し、保存した選択が維持される場合と選択肢を削除した場合の挙動を確認する
- [ ] Live Reload が CLI の一時ファイルからの置き換えを検知するか確認する
- [ ] 開発者ツールで太さ、斜体、別名、欠落文字のフォールバック、可変フォントの軸を確認する
- [ ] Firefox の layout.css.system-ui.enabled の違いとサイト側 Web フォントとの競合を確認する
- [ ] ルール数の多い設定で更新時間とページ描画への影響を調べる

## 必要に応じて検討

- [ ] size-adjust などの追加ディスクリプター
- [ ] inspect の結果を YAML で出力する機能
