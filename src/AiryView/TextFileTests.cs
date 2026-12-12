using System.Text;

namespace AiryView;

internal static class TextFileTests
{
    internal static async Task RunAsync()
    {
        string folder = System.IO.Path.GetFullPath("artifacts/text-file-tests");
        Directory.CreateDirectory(folder);
        var results = new List<string>();
        void Check(bool condition, string label)
        {
            if (!condition) throw new Exception("FAIL: " + label);
            results.Add("PASS: " + label);
        }
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var tabs = new MainWindow();
        tabs.Show();
        await tabs.NewTextAsync();
        var shared = (TextBox)tabs.FindName("TextEditor");
        shared.SelectedText = "最初の文書";
        string first = Path.Combine(folder, "first.txt");
        Check(tabs.SaveTextToPathForTest(first), "最初の文書を保存");
        await tabs.NewTextAsync();
        tabs.UpdateLayout();
        Check(!shared.CanUndo && !shared.CanRedo && shared.Text == "", "新しいタブで別の文書を元に戻せない");
        shared.SelectedText = "次の文書";
        Check(shared.Undo() && shared.Text == "" && shared.Redo() && shared.Text == "次の文書", "現在の文書の元に戻す・やり直す");
        string log = Path.Combine(folder, "keep.log");
        File.WriteAllText(log, "元のログ");
        Check(!tabs.SaveTextToPathForTest(log) && File.ReadAllText(log) == "元のログ", "閲覧専用の拡張子への別名保存を拒否");
        shared.AppendText("を追記");
        string second = Path.Combine(folder, "second.txt");
        Check(tabs.SaveTextToPathForTest(second) && File.ReadAllText(second) == "次の文書を追記", "保存を断った後の追記を保持");
        shared.Text = "最初の文書";
        await tabs.OpenPathsAsync([first]);
        Check(!shared.CanUndo && !shared.CanRedo, "同じ本文のタブを選んでも履歴を混在させない");
        await tabs.OpenPathsAsync([second]);
        shared.Text = File.ReadAllText(second);
        string legacy = Path.Combine(folder, "duplicate-code.csv");
        string legacyCopy = Path.Combine(folder, "duplicate-code-2.csv");
        byte[] bytes = [0xED, 0x40];
        File.WriteAllBytes(legacy, bytes);
        await tabs.OpenPathsAsync([legacy]);
        Check(tabs.SaveTextForTest() && File.ReadAllBytes(legacy).SequenceEqual(bytes), "未編集のShift-JIS拡張文字を再符号化しない");
        using (File.Open(legacy, FileMode.Open, FileAccess.Read, FileShare.None))
            Check(tabs.SaveTextToPathForTest(legacyCopy) && File.ReadAllBytes(legacyCopy).SequenceEqual(bytes),
                "元ファイルのロック中も未編集のShift-JIS拡張文字を別名保存");
        shared.AppendText("追記");
        Check(tabs.SaveTextForTest() && tabs.SaveTextForTest()
            && File.ReadAllText(legacyCopy, Encoding.GetEncoding(932)) == "纊追記", "編集後の再保存で変更前に戻らない");
        string markdown = Path.Combine(folder, "note.md");
        File.WriteAllText(markdown, "# 文書");
        await tabs.OpenPathsAsync([markdown]);
        Check(!tabs.SaveTextToPathForTest(Path.Combine(folder, "note.txt"))
            && tabs.SaveTextToPathForTest(Path.Combine(folder, "note.MARKDOWN")), "Markdownの別名保存は同形式のみ許可");
        tabs.Close();
        Check(MainWindow.DecodeText([0xED, 0x40]).Text == "纊", "WindowsのShift-JIS拡張文字を読み込む");
        try { MainWindow.DecodeText([0x81]); throw new Exception("不完全なShift-JIS文字を受理"); }
        catch (IOException) { Check(true, "途中で切れたShift-JIS文字の読み込みを拒否"); }
        foreach (var fixture in new[]
        {
            (Name: "utf8.JSON", Encoding: (Encoding)new UTF8Encoding(false), Text: "{\n  \"名前\": \"日本語\",\n  \"値\": 0\n}\n"),
            (Name: "bom.json", Encoding: (Encoding)new UTF8Encoding(true), Text: "{\"名前\":\"日本語\"}\r\n"),
            (Name: "utf16.json", Encoding: (Encoding)new UnicodeEncoding(false, true), Text: "{\"値\":1}\r\n"),
            (Name: "utf8.csv", Encoding: (Encoding)new UTF8Encoding(false), Text: "名前,備考\n日本語,\"カンマ,引用\"\n\"複数\n行\",\"引用\"\"符\"\n"),
            (Name: "bom.CSV", Encoding: (Encoding)new UTF8Encoding(true), Text: "名前,値\r\n日本語,0\r\n"),
            (Name: "shift-jis.csv", Encoding: Encoding.GetEncoding(932), Text: "名前,値\r\n日本語,0\r\n")
        })
        {
            string path = System.IO.Path.Combine(folder, fixture.Name);
            File.WriteAllText(path, fixture.Text, fixture.Encoding);
            byte[] original = File.ReadAllBytes(path);
            var window = new MainWindow(); window.Show();
            await window.OpenPathsAsync([path]); window.UpdateLayout();
            var editor = (TextBox)window.FindName("TextEditor");
            Check(editor.IsVisible && !editor.IsReadOnly && editor.Text == fixture.Text, fixture.Name + "を文字編集画面で開く");
            Check(((Button)window.FindName("MarkdownModeButton")).Visibility == Visibility.Collapsed, fixture.Name + "をMarkdownとして扱わない");
            Check(window.SaveTextForTest() && File.ReadAllBytes(path).SequenceEqual(original), fixture.Name + "を保存して引用符・改行・BOM・文字コードを保持");
            if (fixture.Encoding.CodePage == 932)
            {
                editor.AppendText("🌲");
                Check(!window.SaveTextForTest() && editor.Text.EndsWith("🌲") &&
                    File.ReadAllBytes(path).SequenceEqual(original), "Shift-JISで表せない文字を保存すると原本と編集内容を保持");
                editor.Text = fixture.Text;
            }
            Check(window.SearchTextForTest(fixture.Text.Contains("名前") ? "名前" : "値") == 1, fixture.Name + "で検索を利用できる");
            string edited = fixture.Text.Replace("日本語", "編集後").Replace(":1", ":2");
            editor.Text = edited;
            Check(window.SaveTextForTest(), fixture.Name + "の編集を上書き保存");
            Check(File.ReadAllBytes(path).SequenceEqual(fixture.Encoding.GetPreamble().Concat(fixture.Encoding.GetBytes(edited))), fixture.Name + "の編集後も文字コードを保持");
            var format = TextFileFormats.SaveFormat(path);
            string extension = System.IO.Path.GetExtension(path).ToLowerInvariant();
            Check(format.Extension == extension && format.Filter.Contains("*" + extension), fixture.Name + "の別名保存の拡張子を維持");
            string copy = System.IO.Path.Combine(folder, "copy-" + fixture.Name);
            Check(window.SaveTextToPathForTest(copy) && File.ReadAllBytes(copy).SequenceEqual(File.ReadAllBytes(path)), fixture.Name + "を別名保存");
            window.Close();

            var reopened = new MainWindow(); reopened.Show();
            await reopened.OpenPathsAsync([copy]); reopened.UpdateLayout();
            var reopenedEditor = (TextBox)reopened.FindName("TextEditor");
            Check(reopenedEditor.Text == edited, fixture.Name + "をアプリの再起動後に再読込");
            File.AppendAllText(copy, " ", fixture.Encoding);
            Check(reopened.CurrentTextHasExternalChangeForTest(), fixture.Name + "の外部変更を検知");
            Capture(reopened, System.IO.Path.Combine(folder, fixture.Name + ".png"));
            reopened.Close();
        }
        foreach (var encoding in new Encoding[] { new UTF8Encoding(true), new UnicodeEncoding(false, true), Encoding.GetEncoding(932) })
        {
            string path = System.IO.Path.Combine(folder, $"read-only-{encoding.CodePage}.LOG");
            string text = "[INFO] 日本語の処理記録\r\n[ERROR] エラーの確認\r\n";
            File.WriteAllText(path, text, encoding);
            byte[] original = File.ReadAllBytes(path);
            var logWindow = new MainWindow(); logWindow.Show();
            try
            {
                await logWindow.OpenDroppedPathsAsync([path]); logWindow.UpdateLayout();
                var editor = (TextBox)logWindow.FindName("TextEditor");
                Check(editor.IsVisible && editor.IsReadOnly && editor.Text == text, $"ログ{encoding.CodePage}: 閲覧専用でドロップから開く");
                Check(logWindow.SearchTextForTest("エラー") == 1, $"ログ{encoding.CodePage}: 日本語を検索");
                Check(((Button)logWindow.FindName("SaveTextButton")).Visibility == Visibility.Collapsed && !logWindow.SaveTextForTest(), $"ログ{encoding.CodePage}: 保存を禁止");
                editor.Text = "変更を試す";
                Check(!logWindow.SaveTextToPathForTest(path) && File.ReadAllBytes(path).SequenceEqual(original), $"ログ{encoding.CodePage}: 原本のBOM・文字コード・改行を維持");
                await logWindow.OpenPathsAsync([System.IO.Path.Combine(folder, "utf8.JSON")]);
                Check(!editor.IsReadOnly, $"ログ{encoding.CodePage}: 編集可能な文書へ切り替えると編集を復元");
            }
            finally { logWindow.Close(); }
        }
        Check(TextFileFormats.OpenFilter.Contains("*.log"), "開くダイアログでログを選べる");
        var dropWindow = new MainWindow(); dropWindow.Show();
        foreach (string name in new[] { "utf8.JSON", "bom.CSV" })
        {
            string path = System.IO.Path.Combine(folder, name);
            int before = dropWindow.TabCountForTest;
            await dropWindow.OpenDroppedPathsAsync([path]);
            dropWindow.UpdateLayout();
            Check(dropWindow.TabCountForTest == before + 1 && ((TextBox)dropWindow.FindName("TextEditor")).IsVisible, name + "をドラッグ＆ドロップで開く");
        }
        string otherPath = System.IO.Path.Combine(folder, "utf8.JSON");
        byte[] otherBytes = File.ReadAllBytes(otherPath);
        Check(!dropWindow.SaveTextToPathForTest(otherPath) && File.ReadAllBytes(otherPath).SequenceEqual(otherBytes),
            "他のタブで開いている保存先の内容を保持");
        dropWindow.Close();
        var searchWindow = new MainWindow();
        searchWindow.Show();
        await searchWindow.NewTextAsync();
        var body = (TextBox)searchWindow.FindName("TextEditor");
        body.Text = "apple apple pear";
        Check(searchWindow.SearchTextForTest("apple") == 2, "本文に2か所一致");
        ((TextBox)searchWindow.FindName("TextSearchInput")).Text = "pear";
        var next = ((WrapPanel)searchWindow.FindName("TextSearchBar")).Children.OfType<Button>().Single(b => Equals(b.Content, "次"));
        next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(body.SelectedText == "pear", "検索語を変更して「次」を押すと新しい語を選択");
        body.Text = "pear";
        next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(body.SelectedText == "pear" && body.SelectionStart == 0, "本文を編集した後も現在の位置で検索");
        body.Text = "";
        searchWindow.Close();
        Check(TextFileFormats.OpenFilter.Contains("*.json") && TextFileFormats.OpenFilter.Contains("*.csv"), "開くダイアログでJSON・CSVを選べる");
        File.WriteAllLines("artifacts/text-file-test-results.txt", results);
    }

    private static void Capture(Window window, string path)
    {
        window.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(window);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path); encoder.Save(stream);
    }
}
