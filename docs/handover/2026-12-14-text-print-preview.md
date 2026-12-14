# 2026-12-14　TXTの印刷プレビュー（2.1.89）

## 変更

- 利用者の報告「txtで印刷プレビューが出来なかった」に対応。従来のTXT・JSON・CSVの印刷はWindowsの印刷ダイアログを直接開き、プレビューがなかった。
- `IPrintSource`（TextPrintSource.cs）を追加し、印刷プレビュー（PrintWindow）・PrintPaperPlan.Print・PrinterOutput.Draw がPDFとテキストの両方を受ける。PdfDocument も同じインターフェースを実装。PosterOverlap・BookletRightBinding は public に変更。
- `TextPrintSource` は編集中の本文（LiveText）を A4縦・余白15mm・13pt の FlowDocument に割り付ける。描画は文書を持つUIスレッドへ Dispatcher.Invoke で回す（プレビュー・印刷は Task.Run から呼ぶため）。印刷はPDFと同じく画像化してプリンターの解像度で描く（PrinterOutput.DrawBitmap に共通化）。
- 倍率と印刷方法はタブごとに保持（TextTabState.PrintPercent / PrintMode）。用紙サイズを変えても本文の割付はA4縦のまま。A3を選ぶと「原寸」ではA4の大きさで、「用紙に合わせる」では拡大して印刷される。
- 印刷面の表示を「PDF 2ページ」から「2ページ」に、用紙不一致のエラーを「1ページ目」に変更。テキストでも違和感がないようにするため。

## 検証

- 混在用紙テスト（--mixed-paper-test）に TXT 13項目を追加。160行のTXTを開いて3ページ以上・A4縦100%・印刷ボタン有効・面の移動・白地に黒文字・上余白15mm・別スレッド描画・2ページ割付・Microsoft Print to PDF での実出力（ページ数とA4縦が一致）を確認。画像は text-print-preview.png と text-printed-last.png。
- 作業ツリーを scratch にコピーしてビルドし、全8種のテストを実行した。--theme-test の「開いた文字パレットの即時切替」は不安定（変更前のHEADでも失敗→再実行で成功。今回3回中2回成功）。その他7種は成功。
- リポジトリ直下の artifacts\app と bin では、PDFの隔離ワーカーが起動直後に終了して --self-test が失敗する（2026-12-14-release-2.1.88.md 参照）。そのため検証は scratch で行った。
- Program Files への導入、実プリンターでの紙出力は未実施。
