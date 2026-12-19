using System.Diagnostics;
using System.Drawing.Printing;
using System.Text;
using System.Windows.Input;

namespace AiryView;

public static class SelfTest
{
    private static readonly List<string> Results = [];
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("FAIL: " + name);
        Results.Add("PASS: " + name);
    }
    private static bool Near(double a, double b, double tolerance = .05) => Math.Abs(a - b) <= tolerance;
    internal static void RunDialog()
    {
        Directory.CreateDirectory("artifacts");
        var owner = new Window { Width = 200, Height = 120, ShowInTaskbar = false };
        owner.Show();
        try
        {
            foreach (var (label, expected) in new (string, MessageBoxResult)[]
            {
                ("保存", MessageBoxResult.Yes), ("保存せず閉じる", MessageBoxResult.No), ("キャンセル", MessageBoxResult.Cancel)
            })
            {
                var dialog = SoftConfirmDialog.CreateSave(owner, "確認.pdf");
                dialog.Loaded += (_, _) => dialog.Dispatcher.BeginInvoke(() =>
                    FindButtons(dialog).First(button => button.Content as string == label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
                dialog.ShowDialog();
                Check(dialog.ChoiceForTest == expected, "未保存の確認: " + label);
            }
            var keyboardDialog = SoftConfirmDialog.CreateSave(owner, "確認.pdf");
            keyboardDialog.Loaded += (_, _) => keyboardDialog.Dispatcher.BeginInvoke(() =>
            {
                Check((Keyboard.FocusedElement as Button)?.Content as string == "保存", "保存確認の初期選択");
                keyboardDialog.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(keyboardDialog), 0, Key.Right)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                Check((Keyboard.FocusedElement as Button)?.Content as string == "保存せず閉じる", "右矢印で次の選択肢へ移動");
                keyboardDialog.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(keyboardDialog), 0, Key.Enter)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            });
            keyboardDialog.ShowDialog();
            Check(keyboardDialog.ChoiceForTest == MessageBoxResult.No, "矢印で選んだ項目をEnterで実行");
            foreach (var (label, expected) in new (string, MessageBoxResult)[]
            {
                ("破棄して閉じる", MessageBoxResult.Yes), ("編集に戻る", MessageBoxResult.Cancel)
            })
            {
                var dialog = SoftConfirmDialog.CreateDiscard(owner);
                dialog.Loaded += (_, _) => dialog.Dispatcher.BeginInvoke(() =>
                {
                    Check((Keyboard.FocusedElement as Button)?.Content as string == "編集に戻る", "破棄確認の初期選択は編集に戻る");
                    FindButtons(dialog).First(button => button.Content as string == label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                });
                dialog.ShowDialog();
                Check(dialog.ChoiceForTest == expected, "編集画面を閉じる確認: " + label);
            }
            File.WriteAllLines("artifacts/dialog-test-results.txt", Results);
        }
        finally { owner.Close(); }
    }
    public static async Task RunStartupAsync()
    {
        Directory.CreateDirectory("artifacts");
        string pdf = System.IO.Path.GetFullPath("artifacts/startup-check.pdf");
        CreateFixture(pdf, 5);
        string png = System.IO.Path.GetFullPath("artifacts/startup-check.png");
        byte[] pixels = Enumerable.Repeat((byte)200, 1600 * 900 * 3).ToArray();
        SaveImage(BitmapSource.Create(1600, 900, 96, 96, PixelFormats.Bgr24, null, pixels, 1600 * 3), png);
        string jpg = System.IO.Path.GetFullPath("artifacts/startup-check.jpg");
        var jpeg = new JpegBitmapEncoder();
        jpeg.Frames.Add(BitmapFrame.Create(new Uri(png)));
        using (var file = File.Create(jpg)) jpeg.Save(file);
        string txt = System.IO.Path.GetFullPath("artifacts/startup-check.txt");
        string md = System.IO.Path.GetFullPath("artifacts/startup-check.md");
        File.WriteAllText(txt, "直接表示の確認"); File.WriteAllText(md, "# 直接表示の確認");
        foreach (string path in new[] { pdf, txt, md, png })
        {
            var concurrent = new MainWindow(showWelcome: false);
            concurrent.Show();
            await Task.WhenAll(concurrent.OpenPathsAsync([path]), concurrent.OpenPathsAsync([path]));
            Check(concurrent.TabCountForTest == 1, System.IO.Path.GetExtension(path) + "の同時読み込みでタブが1枚");
            concurrent.Close();
        }
        var closing = new MainWindow(showWelcome: false);
        closing.Show();
        var pending = closing.OpenPathsAsync([pdf, txt]);
        closing.Close();
        await pending;
        Check(closing.TabCountForTest == 0, "読み込み中に閉じたウィンドウへPDFと後続ファイルを追加しない");
        string snapshotSource = System.IO.Path.GetFullPath("artifacts/startup-snapshot-source.pdf");
        string snapshotCopy = System.IO.Path.GetFullPath("artifacts/startup-snapshot-rotated.pdf");
        string annotated = System.IO.Path.GetFullPath("artifacts/startup-snapshot-note.pdf");
        File.Copy(pdf, snapshotSource, true);
        using (var opened = new PdfDocument(snapshotSource))
        {
            File.Delete(snapshotSource);
            Check(opened.ReadForTools().SequenceEqual(File.ReadAllBytes(pdf)), "読み込み後に原本を移動しても署名確認用の元バイト列を保持");
            opened.Rotate(0, 1);
            opened.SaveCopy(snapshotCopy);
            await PdfHelper.RunAsync(new() { ["operation"] = "write", ["source"] = snapshotSource,
                ["destination"] = annotated, ["note"] = "回転後の付箋" }, opened);
            using var reopened = new PdfDocument(annotated);
            Check(!opened.Dirty && reopened.SizeMm(0) == opened.SizeMm(0), "回転を別名保存した後の注釈付きPDFを再読込して向きを確認");
        }
        await CheckSmoothOpenAsync(pdf, png);
        foreach (string path in new[] { pdf, png, jpg, txt, md })
        foreach (WindowState state in new[] { WindowState.Normal, WindowState.Maximized })
        {
            var launch = new MainWindow(showWelcome: false, initialPath: path) { Width = 1000, Height = 760, WindowState = state };
            bool visibleWithContent = false;
            launch.IsVisibleChanged += (_, _) =>
            {
                if (!launch.IsVisible) return;
                bool content = path == pdf
                    ? ((StackPanel)launch.FindName("PagesHost")).Children.OfType<Grid>().FirstOrDefault()?.Children.OfType<Image>().FirstOrDefault()?.Source is BitmapSource
                    : path == png || path == jpg ? ((Image)launch.FindName("ReaderImage")).Source is BitmapSource
                    : launch.CurrentPathForTest == path;
                visibleWithContent = content;
            };
            var frame = new TaskCompletionSource<double>(TaskCreationOptions.RunContinuationsAsynchronously);
            EventHandler firstFrame = (_, _) => { if (launch.IsVisible) frame.TrySetResult(launch.ActiveZoomForTest); };
            CompositionTarget.Rendering += firstFrame;
            try
            {
                await launch.ShowFilesAsync([path]);
                double zoomAtFirstFrame = await frame.Task.WaitAsync(TimeSpan.FromSeconds(3));
                Check(visibleWithContent, System.IO.Path.GetExtension(path) + " " + state + " のファイル起動は内容を準備してから枠を表示する");
                if (path == png || path == jpg)
                {
                    var reader = (Image)launch.FindName("ReaderImage");
                    var viewer = (ScrollViewer)launch.FindName("ImageViewer");
                    Check(Near(zoomAtFirstFrame, launch.ActiveZoomForTest, .00001) && reader.ActualWidth <= viewer.ViewportWidth,
                        state + " 画像起動の最初の描画フレームから画面幅に合っている");
                }
            }
            finally { CompositionTarget.Rendering -= firstFrame; launch.Close(); }
        }
        foreach (string path in new[] { pdf, png, jpg, txt, md })
        {
            var direct = new MainWindow(showWelcome: false);
            var welcome = (FrameworkElement)direct.FindName("Welcome");
            var icon = (Image)direct.FindName("WelcomeIcon");
            bool welcomeWasShown = false;
            welcome.IsVisibleChanged += (_, _) => welcomeWasShown |= welcome.IsVisible;
            try
            {
                Check(welcome.Visibility == Visibility.Collapsed && icon.Source == null, "ファイル起動はShow前から案内と専用画像の読込を省く");
                direct.Show();
                await direct.OpenPathsAsync(new[] { path });
                await direct.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
                Check(!welcomeWasShown && !welcome.IsVisible && icon.Source == null && direct.TabCountForTest == 1,
                    System.IO.Path.GetExtension(path) + " は案内画面を一度も挟まず開く");
                direct.CloseCurrentTabForTest();
                Check(welcome.Visibility == Visibility.Visible && icon.Source != null, "最後のファイルを閉じるとアイコン付きの開始画面へ戻る");
            }
            finally { direct.Close(); }
        }
        var standalone = new MainWindow();
        try
        {
            standalone.Show();
            Check(((FrameworkElement)standalone.FindName("Welcome")).IsVisible, "単独起動は従来の案内を表示");
            standalone.PrepareFileOpen();
            App.BringWindowToFront(standalone);
            Check(!((FrameworkElement)standalone.FindName("Welcome")).IsVisible, "外部ファイルの受信時は画面復帰より先に案内を隠す");
            await standalone.OpenPathsAsync(Array.Empty<string>());
            Check(((FrameworkElement)standalone.FindName("Welcome")).IsVisible, "ファイルを開かず終了した場合は案内へ戻る");
        }
        finally { standalone.Close(); }
        foreach (string path in new[] { pdf, png })
        foreach (string mode in new[] { "normal", "before-show", "minimized", "repeat" })
        {
            var window = new MainWindow { Width = 1000, Height = 760, WindowState = WindowState.Normal };
            try
            {
                if (mode != "before-show") window.Show();
                if (mode == "minimized") window.WindowState = WindowState.Minimized;
                await window.OpenPathsAsync(new[] { path });
                if (mode == "repeat") await window.OpenPathsAsync(new[] { path });
                if (mode == "before-show") window.Show();
                if (mode == "minimized") App.BringWindowToFront(window);
                bool Ready()
                {
                    if (path == png) return ((Image)window.FindName("ReaderImage")).Source is BitmapSource
                        && ((Image)window.FindName("ReaderImage")).ActualWidth > 0 && window.ActiveZoomForTest < 1;
                    var pages = (StackPanel)window.FindName("PagesHost");
                    return pages.Children.OfType<Grid>().FirstOrDefault()?.Children.OfType<Image>().FirstOrDefault()?.Source is BitmapSource { PixelWidth: > 100 };
                }
                var watch = Stopwatch.StartNew();
                // UpdateLayoutやマウス入力で初期表示の欠落を隠さない。
                while (!Ready() && watch.ElapsedMilliseconds < 3000) await Task.Delay(20);
                Check(Ready(), System.IO.Path.GetExtension(path) + " " + mode + " は入力なしで初期表示が完了");
                Check(window.TabCountForTest == 1, mode + " で重複タブを作らない");
                if (mode == "normal")
                {
                    var frame = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    EventHandler presented = (_, _) => frame.TrySetResult();
                    CompositionTarget.Rendering += presented;
                    try { await frame.Task.WaitAsync(TimeSpan.FromSeconds(3)); }
                    finally { CompositionTarget.Rendering -= presented; }
                    Capture(window, path == pdf ? "artifacts/startup-pdf-window.png" : "artifacts/startup-image-window.png");
                    Check(true, System.IO.Path.GetExtension(path) + " は入力なしでWPF描画フレームが進む");
                }
            }
            finally { window.Close(); }
        }
        using (var rendered = new PdfDocument(pdf))
        {
            var first = rendered.Render(0, 371, 509);
            var repeated = rendered.Render(0, 371, 509);
            byte[] firstPixels = new byte[371 * 509 * 4];
            byte[] repeatedPixels = new byte[firstPixels.Length];
            first.CopyPixels(firstPixels, 371 * 4, 0);
            repeated.CopyPixels(repeatedPixels, 371 * 4, 0);
            Check(firstPixels.SequenceEqual(repeatedPixels) && firstPixels.Any(value => value < 128)
                && rendered.SizeMm(0).Width > 0, "PDF画像の連続転送後も画素と次の応答を正しく受け取る");
        }
        var slowWindow = new MainWindow { RecentHistory = new RecentFileHistory(_ => System.Threading.Thread.Sleep(1500)) };
        try
        {
            slowWindow.Show();
            var watch = Stopwatch.StartNew();
            await slowWindow.OpenPathsAsync(new[] { png });
            Check(watch.ElapsedMilliseconds < 1000, "Windows履歴登録が1.5秒止まってもファイル表示を待たせない");
        }
        finally { slowWindow.Close(); }
        var registered = new List<string>();
        var historyComplete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var history = new RecentFileHistory(path =>
        {
            if (path == "failure") throw new IOException("Injected shell error");
            lock (registered) registered.Add(path);
            if (path == "second") historyComplete.TrySetResult();
        });
        history.Enqueue("first"); history.Enqueue("failure"); history.Enqueue("second");
        await historyComplete.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Check(registered.SequenceEqual(new[] { "first", "second" }), "履歴登録失敗後も順番を保って後続を登録");

        var pipeWindow = new MainWindow(); pipeWindow.Show();
        using var cancellation = new System.Threading.CancellationTokenSource();
        string pipeName = "AiryView.StartupTest." + Guid.NewGuid().ToString("N");
        var listener = App.StartFileListener(pipeWindow, cancellation.Token, pipeName);
        try
        {
            using (var stalled = new System.IO.Pipes.NamedPipeClientStream(".", pipeName, System.IO.Pipes.PipeDirection.Out, System.IO.Pipes.PipeOptions.Asynchronous))
            {
                await stalled.ConnectAsync(3000);
                using var writer = new BinaryWriter(stalled, Encoding.UTF8, leaveOpen: true);
                writer.Write(1); writer.Flush();
                await Task.Delay(100);
                // ファイル名の送信が止まっていても、同じウィンドウで別の読込と描画が進む。
                await pipeWindow.OpenPathsAsync(new[] { png }).WaitAsync(TimeSpan.FromSeconds(3));
                Check(pipeWindow.CurrentPathForTest == png, "外部起動の送信待ち中もUIでファイルを開ける");
            }
            Check(await FileLaunch.ForwardFilesAsync([pdf], pipeName: pipeName),
                "途中で切れた送信の後に通常の外部起動クライアントで送信");
            var watch = Stopwatch.StartNew();
            while (pipeWindow.CurrentPathForTest != pdf && watch.ElapsedMilliseconds < 3000) await Task.Delay(20);
            Check(pipeWindow.CurrentPathForTest == pdf, "途中で切れた送信の次の外部起動を受信");
        }
        finally { cancellation.Cancel(); await listener.WaitAsync(TimeSpan.FromSeconds(3)); pipeWindow.Close(); }
        File.WriteAllLines("artifacts/startup-test-results.txt", Results);
    }
    private static async Task CheckSmoothOpenAsync(string pdf, string png)
    {
        var checks = new List<(bool Passed, string Name)>();
        var observations = new List<string>();
        var window = new MainWindow(showWelcome: false) { Width = 1000, Height = 760, WindowState = WindowState.Normal };
        try
        {
            window.Show();
            var watch = Stopwatch.StartNew();
            await window.OpenPathsAsync([png]);
            checks.Add((window.ActiveZoomForTest < 1, "画像は読込完了時点で表示幅が確定し、次の描画待ちで縮まない"));
            observations.Add($"image_open_ms={watch.Elapsed.TotalMilliseconds:F2}; zoom_at_return={window.ActiveZoomForTest:F4}");
            await window.OpenPathsAsync([pdf]);
            await window.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
            var pages = (StackPanel)window.FindName("PagesHost");
            Image firstImage = pages.Children.OfType<Grid>().First().Children.OfType<Image>().First();
            var firstSource = firstImage.Source;
            int renders = window.PdfRenderCountForTest;
            watch.Restart();
            await window.OpenPathsAsync([pdf]);
            checks.Add((ReferenceEquals(firstImage, pages.Children.OfType<Grid>().First().Children.OfType<Image>().First())
                && ReferenceEquals(firstSource, firstImage.Source) && window.PdfRenderCountForTest == renders,
                "表示中のPDFをもう一度開いても画像を消したり再描画したりしない"));
            observations.Add($"repeat_pdf_ms={watch.Elapsed.TotalMilliseconds:F2}; new_renders={window.PdfRenderCountForTest - renders}");
            // 拡大直後にLoaded等から同一サイズの描画要求が重なる状況を再現する。
            window.ZoomByWheel(120);
            renders = window.PdfRenderCountForTest;
            await Task.WhenAll(window.RenderVisibleForTest(), window.RenderVisibleForTest());
            int visiblePages = pages.Children.OfType<Grid>().Count(p => p.Children.OfType<Image>().First().Source != null);
            checks.Add((window.PdfRenderCountForTest - renders == visiblePages, "重なったPDF描画要求は同じページを一度だけ処理する"));
            observations.Add($"overlapping_pdf_renders={window.PdfRenderCountForTest - renders}; visible_pages={visiblePages}");
        }
        finally { window.Close(); }
        File.WriteAllLines("artifacts/smooth-open-observations.txt", observations.Concat(checks.Select(c => $"{(c.Passed ? "PASS" : "FAIL")}: {c.Name}")));
        foreach (var check in checks) Check(check.Passed, check.Name);
    }
    public static async Task RunMixedPaperAsync()
    {
        Directory.CreateDirectory("artifacts");
        string path = Environment.GetEnvironmentVariable("AIRYVIEW_MIXED_PDF")
            ?? System.IO.Path.Combine(AppContext.BaseDirectory, "Samples", "print-check.pdf");
        using var doc = new PdfDocument(path);
        int current = Enumerable.Range(0, doc.Count).First(i => doc.SizeMm(i).Width > 400);
        var print = new PrintWindow(doc, current, null);
        try
        {
            ((ComboBox)print.FindName("PrinterBox")).SelectedItem = "Microsoft Print to PDF";
            print.Show(); await print.RefreshAsync();
            var planned = (List<Sheet>)typeof(PrintWindow).GetField("sheets", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(print)!;
            File.WriteAllLines("artifacts/mixed-paper-observations.csv", new[] { "page,source_width,source_height,paper_width,paper_height" }
                .Concat(planned.SelectMany(s => s.Items.Select(p => FormattableString.Invariant($"{p.Page + 1},{doc.SizeMm(p.Page).Width:F2},{doc.SizeMm(p.Page).Height:F2},{s.Paper.Width:F2},{s.Paper.Height:F2}")))));
            Check(planned.Count == doc.Count, "混在PDFの全ページを印刷対象にする");
            Check(planned.All(s => s.Items.All(p => Near(s.Paper.Width, doc.SizeMm(p.Page).Width, .6)
                && Near(s.Paper.Height, doc.SizeMm(p.Page).Height, .6) && Near(p.Scale, 1))),
                "A3ページから開いてもページごとに原本の用紙と向き・100%を保つ");
            Check(((CheckBox)print.FindName("MatchOriginalBox")).IsChecked == true
                && ((FrameworkElement)print.FindName("FixedPaperSettings")).Visibility == Visibility.Collapsed,
                "既定は原本ごとの用紙・向きで、一律用紙の入力を隠す");
            await print.ShowSideForTest(current);
            Check(((Canvas)print.FindName("Preview")).Width > ((Canvas)print.FindName("Preview")).Height
                && ((TextBlock)print.FindName("SideLabel")).Text.Contains("A3 横"), "A3横の面ではプレビューの形と用紙表示も切り替わる");
            Capture(print, "artifacts/mixed-paper-preview.png");
            using var printer = new PrintDocument();
            printer.PrinterSettings.PrinterName = "Microsoft Print to PDF";
            printer.PrinterSettings.Duplex = Duplex.Simplex;
            printer.OriginAtMargins = false;
            printer.PrintController = new StandardPrintController();
            printer.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);
            var plan = PrintPaperPlan.Build(printer, doc.SizeMm, Enumerable.Range(0, doc.Count).ToArray(), new(PrintMode.Scale), true);
            string output = System.IO.Path.GetFullPath("artifacts/mixed-paper-printed.pdf");
            printer.PrinterSettings.PrintToFile = true; printer.PrinterSettings.PrintFileName = output;
            Check(PrintPaperPlan.Print(doc, printer, plan), "混在用紙をWindowsの印刷経路でPDF出力する");
            using (var result = new PdfDocument(output))
            {
                Check(result.Count == doc.Count && Enumerable.Range(0, doc.Count).All(i =>
                    Near(result.SizeMm(i).Width, doc.SizeMm(i).Width, .6) && Near(result.SizeMm(i).Height, doc.SizeMm(i).Height, .6)),
                    "実出力PDFも全ページの原本サイズ・向きを保つ");
                SaveImage(result.Render(current, 840, 594), "artifacts/mixed-paper-printed-a3.png");
            }
            var subset = PrintPaperPlan.Build(printer, doc.SizeMm, [current, 0], new(PrintMode.Scale, 75), true);
            Check(subset.SelectMany(s => s.Layout.Items).Select(p => p.Page).SequenceEqual([current, 0])
                && subset.All(s => Near(s.Layout.Items[0].Scale, .75)), "ページ範囲の順番と指定倍率は用紙自動選択でも維持");
            var duplex = PrintPaperPlan.PadDuplex(plan);
            Check(duplex.SelectMany(s => s.Layout.Items).Select(p => p.Page).SequenceEqual(Enumerable.Range(0, doc.Count))
                && Enumerable.Range(0, duplex.Count / 2).All(i => duplex[i * 2].Layout.Paper == duplex[i * 2 + 1].Layout.Paper)
                && duplex.Any(s => s.Layout.Items.Count == 0), "両面の用紙変更時は裏面を空白にし、本文の順番を保つ");
            var a4 = printer.PrinterSettings.PaperSizes.Cast<PaperSize>().First(p => p.Kind == PaperKind.A4);
            Check(PrintPaperPlan.MatchPaper([a4], new Size(420, 297)) == null, "未対応のA3を勝手にA4へ置き換えない");
            try { PrintPaperPlan.Build(printer, _ => new Size(123, 234), [0], new(PrintMode.Scale), true); Check(false, "未対応用紙の拒否"); }
            catch (ArgumentException ex) { Check(ex.Message.Contains("1ページ目"), "未対応用紙は対象ページを示して印刷を止める"); }
            ((CheckBox)print.FindName("MatchOriginalBox")).IsChecked = false;
            await print.RefreshAsync();
            Check(print.PlanForTest.All(s => s.Settings.PaperSize.Kind == PaperKind.A3 && s.Layout.Paper.Width > s.Layout.Paper.Height),
                "自動をオフにすると従来通り全ページを指定のA3横へ統一できる");
            ((CheckBox)print.FindName("MatchOriginalBox")).IsChecked = true;
            ((ComboBox)print.FindName("ModeBox")).SelectedIndex = 2;
            await print.RefreshAsync();
            Check(!((CheckBox)print.FindName("MatchOriginalBox")).IsEnabled && print.PlanForTest.Count == (doc.Count + 1) / 2,
                "2ページを1枚へまとめる印刷では指定用紙を使用する");
            ((ComboBox)print.FindName("ModeBox")).SelectedIndex = 0;
            await print.RefreshAsync();
            Check(print.PlanForTest.Count == doc.Count && ((CheckBox)print.FindName("MatchOriginalBox")).IsEnabled,
                "原寸へ戻すと原本ごとの用紙選択に戻る");
            using var rotated = new PdfDocument(System.IO.Path.Combine(AppContext.BaseDirectory, "Samples", "print-check.pdf"));
            rotated.Rotate(2, 1);
            var portrait = PrintPaperPlan.Build(printer, rotated.SizeMm, [2], new(PrintMode.Scale), true);
            Check(portrait[0].Settings.PaperSize.Kind == PaperKind.A3 && !portrait[0].Settings.Landscape
                && portrait[0].Layout.Paper.Height > portrait[0].Layout.Paper.Width, "回転した原本にもA3縦を選ぶ");
            ((TextBox)print.FindName("RangeBox")).Text = "1";
            await print.RefreshAsync();
            Check(print.PlanForTest.Count == 1 && print.PlanForTest[0].Settings.PaperSize.Kind == PaperKind.A4,
                "A3を表示中でも範囲を1ページにするとA4縦だけを選ぶ");
        }
        finally { print.Close(); }
        await RunTextPrintPreviewAsync();
        File.WriteAllLines("artifacts/mixed-paper-test-results.txt", Results);
    }
    private static async Task RunTextPrintPreviewAsync()
    {
        string fixture = System.IO.Path.GetFullPath("artifacts/text-print-check.txt");
        string body = string.Join("\n", Enumerable.Range(1, 160).Select(i => $"{i:000}行目 印刷プレビューの確認用の日本語テキストです。ABC abc 123"));
        File.WriteAllText(fixture, body, new UTF8Encoding(false));
        var window = new MainWindow(); window.Show();
        PrintWindow? print = null;
        try
        {
            await window.OpenPathsAsync([fixture]); window.UpdateLayout();
            var fileMenu = (WindowTitleBar)((DockPanel)window.Content).Children[0];
            Check(fileMenu.FilePrintItem?.IsEnabled == true, "TXTで印刷を有効にする");
            var editor = (TextBox)window.FindName("TextEditor");
            double fontSize = editor.FontSize;
            window.ZoomByWheel(120);
            Check(editor.FontSize > fontSize && editor.Text == body, "TXTの表示倍率を上げても本文はそのまま");
            print = window.OpenTextPrintPreviewForTest();
            Check(print != null, "TXTの印刷で印刷プレビューを開く");
            if (print == null) return;
            ((ComboBox)print.FindName("PrinterBox")).SelectedItem = "Microsoft Print to PDF";
            print.Show(); await print.RefreshAsync();
            Check(print.PlanForTest.Count >= 3, "長いTXTを複数ページへ割り付けてプレビューする");
            Check(print.PlanForTest.All(s => s.Settings.PaperSize.Kind == PaperKind.A4 && !s.Settings.Landscape
                && s.Layout.Items.All(p => Near(p.Scale, 1))), "画面を拡大したTXTも既定でA4縦・100%で印刷する");
            Check(((Button)print.FindName("PrintButton")).IsEnabled, "TXTのプレビュー完了後に印刷可能");
            var preview = (Canvas)print.FindName("Preview");
            Check(preview.Children.OfType<Image>().Any() && preview.Height > preview.Width, "TXTのページ画像を縦長の用紙に表示");
            await print.ShowSideForTest(1);
            Check(((TextBlock)print.FindName("SideLabel")).Text.StartsWith("2 /"), "TXTのプレビューで次の面へ移動");
            Capture(print, "artifacts/text-print-preview.png");
            var source = new TextPrintSource(editor.Text, fixture);
            var first = source.Render(0, 420, 594);
            byte[] pixels = new byte[420 * 594 * 4]; first.CopyPixels(pixels, 420 * 4, 0);
            int dark = 0; for (int i = 0; i < pixels.Length; i += 4) if (pixels[i] < 128 && pixels[i + 1] < 128 && pixels[i + 2] < 128) dark++;
            int topMargin = 0; for (int y = 0; y < 594 && Enumerable.Range(0, 420).All(x => pixels[(y * 420 + x) * 4] > 200); y++) topMargin++;
            Check(dark > 500 && pixels[0] > 240 && pixels[1] > 240 && pixels[2] > 240, "TXTのページを白い用紙に黒い文字で描画");
            Check(topMargin >= 594 * 15 / 297 - 2, "TXTの上余白を15mm以上確保");
            await Task.Run(() => source.Render(source.Count - 1, 210, 297));
            Check(true, "別スレッドからのTXTページ描画");
            ((ComboBox)print.FindName("ModeBox")).SelectedIndex = 2;
            await print.RefreshAsync();
            Check(print.PlanForTest.Count == (source.Count + 1) / 2, "TXTでも2ページを1枚にまとめて印刷");
            ((ComboBox)print.FindName("ModeBox")).SelectedIndex = 0;
            await print.RefreshAsync();
            using var printer = new PrintDocument();
            printer.PrinterSettings.PrinterName = "Microsoft Print to PDF";
            printer.PrinterSettings.Duplex = Duplex.Simplex;
            printer.OriginAtMargins = false;
            printer.PrintController = new StandardPrintController();
            printer.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);
            var plan = PrintPaperPlan.Build(printer, source.SizeMm, Enumerable.Range(0, source.Count).ToArray(), new(PrintMode.Scale), true);
            string output = System.IO.Path.GetFullPath("artifacts/text-printed.pdf");
            if (File.Exists(output)) File.Delete(output);
            printer.PrinterSettings.PrintToFile = true; printer.PrinterSettings.PrintFileName = output;
            Check(await Task.Run(() => PrintPaperPlan.Print(source, printer, plan)), "TXTをWindowsの印刷経路でPDF出力する");
            using (var result = new PdfDocument(output))
            {
                Check(result.Count == source.Count && Enumerable.Range(0, result.Count).All(i => Near(result.SizeMm(i).Width, 210, .6) && Near(result.SizeMm(i).Height, 297, .6)),
                    "TXTの実出力PDFはプレビューと同じページ数・A4縦");
                SaveImage(result.Render(result.Count - 1, 420, 594), "artifacts/text-printed-last.png");
            }
        }
        finally { print?.Close(); window.Close(); }
    }
    public static async Task RunOpenBenchmarkAsync()
    {
        Directory.CreateDirectory("artifacts");
        var rows = new List<string> { "pages,run,dimensions_ms,open_visible_ms" };
        foreach (int pages in new[] { 5, 100 })
        {
            string path = System.IO.Path.GetFullPath($"artifacts/open-benchmark-{pages}.pdf");
            CreateFixture(path, pages, 2000);
            // 同じ入力・画面寸法で比較。最初の1回はJITとディスクキャッシュのウォームアップ。
            for (int run = 0; run <= 5; run++)
            {
                var watch = Stopwatch.StartNew();
                using (var doc = new PdfDocument(path))
                    for (int i = 0; i < doc.Count; i++) _ = doc.SizeMm(i);
                double dimensions = watch.Elapsed.TotalMilliseconds;
                var window = new MainWindow { Width = 1180, Height = 840, WindowState = WindowState.Normal };
                window.Show(); window.UpdateLayout();
                watch.Restart();
                await window.OpenPathsAsync(new[] { path });
                double open = watch.Elapsed.TotalMilliseconds;
                Check(window.TabCountForTest == 1, "速度測定のPDFが開く");
                window.Close();
                if (run > 0) rows.Add(FormattableString.Invariant($"{pages},{run},{dimensions:F3},{open:F3}"));
            }
        }
        File.WriteAllLines("artifacts/open-benchmark.csv", rows);
    }
    public static async Task RunMediaBenchmarkAsync()
    {
        Directory.CreateDirectory("artifacts/media-benchmark");
        byte[] pixels = new byte[1600 * 1200 * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int x = i / 4 % 1600, y = i / 4 / 1600;
            pixels[i] = (byte)(x + y); pixels[i + 1] = (byte)(x / 3); pixels[i + 2] = (byte)(y / 2); pixels[i + 3] = 255;
        }
        var bitmap = BitmapSource.Create(1600, 1200, 96, 96, PixelFormats.Bgra32, null, pixels, 6400);
        foreach (var entry in new (string Extension, BitmapEncoder Encoder)[] {
            ("jpg", new JpegBitmapEncoder()), ("png", new PngBitmapEncoder()), ("bmp", new BmpBitmapEncoder()),
            ("tiff", new TiffBitmapEncoder()), ("gif", new GifBitmapEncoder()) })
        {
            entry.Encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create($"artifacts/media-benchmark/sample.{entry.Extension}"); entry.Encoder.Save(file);
        }
        using (var sk = SkiaSharp.SKBitmap.Decode("artifacts/media-benchmark/sample.png"))
        using (var image = SkiaSharp.SKImage.FromBitmap(sk))
        using (var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Webp, 90))
            File.WriteAllBytes("artifacts/media-benchmark/sample.webp", data.ToArray());
        File.Copy("assets/icons/AiryView.ico", "artifacts/media-benchmark/sample.ico", true);
        File.WriteAllText("artifacts/media-benchmark/sample.svg", "<svg xmlns='http://www.w3.org/2000/svg' width='800' height='600'><rect width='800' height='600' fill='#0088cc'/><circle cx='400' cy='300' r='200' fill='#ee9900' opacity='.5'/></svg>");
        File.WriteAllText("artifacts/media-benchmark/sample.txt", string.Join("\n", Enumerable.Repeat("速度確認用の日本語文章です。", 2000)));
        File.WriteAllText("artifacts/media-benchmark/sample.md", string.Join("\n\n", Enumerable.Repeat("## 見出し\n\n日本語の**文章**です。", 100)));
        var rows = new List<string> { "format,run,open_layout_ms" };
        foreach (string ext in new[] { "jpg", "png", "bmp", "tiff", "gif", "ico", "webp", "svg", "txt", "md" })
            for (int run = 0; run <= 5; run++)
            {
                var window = new MainWindow { Width = 1180, Height = 840, WindowState = WindowState.Normal };
                window.Show(); window.UpdateLayout();
                var watch = Stopwatch.StartNew();
                await window.OpenPathsAsync(new[] { System.IO.Path.GetFullPath($"artifacts/media-benchmark/sample.{ext}") });
                window.UpdateLayout();
                await window.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
                double elapsed = watch.Elapsed.TotalMilliseconds;
                Check(window.TabCountForTest == 1, ext + "の速度測定で開く");
                window.Close();
                if (run > 0) rows.Add(FormattableString.Invariant($"{ext},{run},{elapsed:F3}"));
            }
        File.WriteAllLines("artifacts/media-benchmark.csv", rows);
        var profiled = new JpegBitmapEncoder();
        var highDpi = BitmapSource.Create(1600, 1200, 144, 144, PixelFormats.Bgra32, null, pixels, 6400);
        profiled.Frames.Add(BitmapFrame.Create(highDpi, null, null,
            new System.Collections.ObjectModel.ReadOnlyCollection<ColorContext>(new[] { new ColorContext(PixelFormats.Bgra32) })));
        using (var file = File.Create("artifacts/media-benchmark/sample.profile.jpg")) profiled.Save(file);
        // ストリームを閉じた後も元の画素・透過・解像度を維持することを確認。
        foreach (string ext in new[] { "jpg", "png", "bmp", "tiff", "gif", "ico", "webp", "profile.jpg" })
        {
            byte[] bytes = File.ReadAllBytes($"artifacts/media-benchmark/sample.{ext}");
            var actual = await MainWindow.DecodeImageAsync(bytes, "." + ext);
            byte[] referenceBytes = bytes;
            if (ext == "webp")
            {
                using var sk = SkiaSharp.SKBitmap.Decode(bytes);
                using var image = SkiaSharp.SKImage.FromBitmap(sk);
                using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
                referenceBytes = data.ToArray();
            }
            var reference = new BitmapImage(); reference.BeginInit(); reference.CacheOption = BitmapCacheOption.OnLoad;
            using (var stream = new MemoryStream(referenceBytes)) { reference.StreamSource = stream; reference.EndInit(); }
            Check(actual.IsFrozen && actual.PixelWidth == reference.PixelWidth && actual.PixelHeight == reference.PixelHeight, ext + "寸法とスレッド間共有");
            Check(Near(actual.DpiX, reference.DpiX) && Near(actual.DpiY, reference.DpiY), ext + "解像度を維持");
            byte[] Pixels(BitmapSource source)
            {
                var converted = new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0);
                var result = new byte[converted.PixelWidth * converted.PixelHeight * 4];
                converted.CopyPixels(result, converted.PixelWidth * 4, 0); return result;
            }
            Check(Pixels(actual).SequenceEqual(Pixels(reference)), ext + "従来のデコードと全画素一致");
        }
        var transparent = await MainWindow.DecodeImageAsync(Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg' width='2' height='1'><rect width='1' height='1' fill='#ff0000' opacity='.5'/></svg>"), ".svg");
        var rgba = new byte[transparent.PixelWidth * transparent.PixelHeight * 4];
        transparent.CopyPixels(rgba, transparent.PixelWidth * 4, 0);
        Check(rgba[0] == 0 && rgba[1] == 0 && rgba[2] == rgba[3] && Math.Abs(rgba[3] - 128) <= 1 && rgba[7 * 4 + 3] == 0, "SVGの半透明赤と透明領域を保持");
        File.WriteAllLines("artifacts/media-validation.txt", Results);
    }
    public static async Task RunUiAsync()
    {
        Directory.CreateDirectory("artifacts");
        string fixture = System.IO.Path.GetFullPath("artifacts/dimension-check.pdf");
        CreateFixture(fixture, 5);
        var window = new MainWindow(); window.Show();
        window.UpdateLayout();
        var tooltip = new ToolTip { Content = "操作の説明" };
        tooltip.Style = (Style)System.Windows.Application.Current.FindResource(typeof(ToolTip));
        tooltip.ApplyTemplate();
        Check(System.Windows.Media.VisualTreeHelper.GetChild(tooltip, 0) is Border { CornerRadius: { TopLeft: 8 } }, "カーソルの説明を角丸の共通デザインにする");
        Check(window.TabCountForTest == 0 && ((FrameworkElement)window.FindName("Welcome")).IsVisible && !((FrameworkElement)window.FindName("TextEditorArea")).IsVisible, "単体起動の初期画面はメモを自動作成せず案内を表示");
        var fileMenu = (WindowTitleBar)((DockPanel)window.Content).Children[0];
        Check(!((FrameworkElement)window.FindName("PageControls")).IsVisible && fileMenu.FilePrintItem?.IsEnabled == false, "初期表示にPDF用操作の一瞬の表示を挟まない");
        Capture(window, "artifacts/welcome-window.png");
        await window.NewTextAsync(); window.UpdateLayout();
        int firstTabCount = window.TabCountForTest;
        await window.NewTextAsync(); window.UpdateLayout();
        Check(window.TabCountForTest == firstTabCount + 1, "＋／Ctrl＋T相当で新しいメモタブを追加");
        Check(FindButtons((DependencyObject)((TabControl)window.FindName("Tabs")).SelectedItem).Any(b => b.Content as string == "×"), "各タブ内に閉じる×を表示");
        var blankEditor = (TextBox)window.FindName("TextEditor");
        blankEditor.Text = "新しいメモ";
        string blankPath = System.IO.Path.GetFullPath("artifacts/new-note.txt");
        Check(window.SaveTextToPathForTest(blankPath) && File.ReadAllText(blankPath, Encoding.UTF8) == "新しいメモ", "単体起動用の白紙TXTを作成して保存");
        string markdownFixture = System.IO.Path.GetFullPath("artifacts/markdown-view.md");
        File.WriteAllText(markdownFixture, "# 見出し\n\n本文と**太字**です。\n\n- 項目\n\n> 引用\n\n" + string.Join("\n\n", Enumerable.Repeat("スクロール確認用の本文です。", 80)));
        await window.OpenPathsAsync([markdownFixture]); window.UpdateLayout();
        var markdownViewer = (System.Windows.Controls.FlowDocumentScrollViewer)window.FindName("MarkdownViewer");
        Check(markdownViewer.Visibility == Visibility.Visible && markdownViewer.Document.Blocks.Count >= 4, "MarkdownをPDFと同じタブ内で整形表示");
        Check(((SolidColorBrush)markdownViewer.Document.Foreground).Color == ((SolidColorBrush)System.Windows.Application.Current.Resources["AiryEditorForeground"]).Color,
            "Markdownプレビューの文字色をテーマに合わせる");
        var selectionBadge = (FrameworkElement)window.FindName("TextSelectionBadge");
        var selectionInfo = (TextBlock)window.FindName("TextSelectionInfo");
        var markdownModeButton = (Button)window.FindName("MarkdownModeButton");
        Check(markdownModeButton.Visibility == Visibility.Visible && selectionInfo.Text.Contains("プレビュー") && selectionInfo.Text.Contains("MD"), "MarkdownのPreview状態と切替アイコンを表示");
        await window.ToggleMarkdownModeAsync(); window.UpdateLayout();
        var markdownEditor = (TextBox)window.FindName("TextEditor");
        Check(markdownEditor.IsVisible && markdownEditor.Text.Contains("# 見出し") && selectionInfo.Text.Contains("ソース"), "MarkdownをSource表示へ切り替え");
        Check(window.ToggleWrapForTest() && markdownEditor.TextWrapping == TextWrapping.Wrap && markdownEditor.HorizontalScrollBarVisibility == ScrollBarVisibility.Disabled && selectionInfo.Text.Contains("折り返しあり"), "Markdown Sourceの折り返しをON");
        Check(!window.ToggleWrapForTest() && markdownEditor.TextWrapping == TextWrapping.NoWrap && markdownEditor.HorizontalScrollBarVisibility == ScrollBarVisibility.Auto && selectionInfo.Text.Contains("折り返しなし"), "Markdown Sourceの折り返しをOFF");
        Check(string.Equals(MainWindow.LastRecentFileForTest, markdownFixture, StringComparison.OrdinalIgnoreCase), "開いたMarkdownをWindows Recent登録対象にする");
        markdownEditor.Text += "\n\n## 編集確認\n保存される本文";
        string editedMarkdown = System.IO.Path.GetFullPath("artifacts/markdown-edited.md");
        Check(window.SaveTextToPathForTest(editedMarkdown) && File.ReadAllText(editedMarkdown, Encoding.UTF8).Contains("編集確認"), "Markdown Sourceを安全に保存");
        await window.ToggleMarkdownModeAsync(); window.UpdateLayout();
        Check(markdownViewer.Visibility == Visibility.Visible && window.SearchTextForTest("編集確認") == 1, "編集内容をPreview切替時に再整形");
        Check(((FrameworkElement)window.FindName("DocumentToolbar")).Visibility == Visibility.Visible && ((FrameworkElement)window.FindName("PageControls")).Visibility == Visibility.Collapsed && fileMenu.FilePrintItem?.IsEnabled == false, "Markdownは文章用の倍率操作だけを表示");
        double markdownZoom = window.ActiveZoomForTest; window.ZoomByWheel(120); window.UpdateLayout();
        Check(window.ActiveZoomForTest > markdownZoom && markdownViewer.Zoom > 100, "Markdown・TXTをCtrlホイール相当で文字拡大");
        Check(window.SearchTextForTest("本文") >= 1 && ((FrameworkElement)window.FindName("TextSearchBar")).Visibility == Visibility.Visible, "Ctrl＋F用の文章検索と強調表示");
        window.ScrollMarkdownByWheel(-120); window.UpdateLayout();
        Check(window.MarkdownOffset >= 170, "Markdownのホイール1段で十分な距離をスクロール");
        Capture(window, "artifacts/markdown-window.png");        string textFixture = System.IO.Path.GetFullPath("artifacts/text-view.txt");
        File.WriteAllText(textFixture, "1行目\n2行目", Encoding.UTF8);
        await window.OpenPathsAsync([textFixture]); window.UpdateLayout();
        var textEditor = (TextBox)window.FindName("TextEditor");
        Check(textEditor.Visibility == Visibility.Visible && textEditor.IsReadOnly == false, "TXTを同じタブで編集表示");
        Check(window.SearchTextForTest("1行目") == 1 && textEditor.SelectedText == "1行目", "TXTをCtrl＋F相当で検索");
        var characterCount = MainWindow.CountCharacterWidths("ＡあA1");
        Check(characterCount == (4, 2, 2, 6), "全角・半角・半角換算の文字数を区別");
        Check(selectionBadge.Visibility == Visibility.Visible && selectionInfo.Text.Contains("選択 3字") && selectionInfo.Text.Contains("全角 2") && selectionInfo.Text.Contains("半角 1") && selectionInfo.Text.Contains("幅 5"), "TXTの選択文字数を右下に表示");
        textEditor.Select(0, 0); window.UpdateLayout();
        Check(selectionInfo.Text.Contains("行 1") && selectionInfo.Text.Contains("列 1") && selectionInfo.Text.Contains("UTF-8") && selectionInfo.Text.Contains("改行形式 LF"), "選択していないTXTで行・列・文字コードを表示");
        int textTabCount = window.TabCountForTest;
        await window.OpenPathsAsync([textFixture]); window.UpdateLayout();
        Check(window.TabCountForTest == textTabCount && string.Equals(window.CurrentPathForTest, textFixture, StringComparison.OrdinalIgnoreCase), "同じTXTを再度開くと既存タブへ移動");
        textEditor.Text += "\n追記"; window.SaveTextForTest();
        Check(File.ReadAllText(textFixture, Encoding.UTF8).Contains("追記"), "TXTをCtrl＋S相当で上書き保存");
        Check(fileMenu.FilePrintItem?.IsEnabled == true, "TXTでファイルメニューの印刷を有効にする");
        var tabs = (TabControl)window.FindName("Tabs");
        var firstTextTab = tabs.Items.Cast<TabItem>().First(t => string.Equals(t.ToolTip?.ToString(), textFixture, StringComparison.OrdinalIgnoreCase));
        textEditor.Text = "1つ目の未保存内容";
        await window.NewTextAsync(); window.UpdateLayout();
        var secondTextTab = (TabItem)tabs.SelectedItem;
        textEditor.Text = "2つ目の未保存内容";
        tabs.SelectedItem = firstTextTab; await Task.Delay(100); window.UpdateLayout();
        Check(textEditor.Text == "1つ目の未保存内容", "複数TXTタブを切り替えて1つ目の未保存内容を保持");
        string firstSaved = System.IO.Path.GetFullPath("artifacts/multi-tab-first.txt");
        Check(window.SaveTextToPathForTest(firstSaved) && File.ReadAllText(firstSaved) == "1つ目の未保存内容", "選択中のTXTタブだけを正しく保存");
        tabs.SelectedItem = secondTextTab; await Task.Delay(100); window.UpdateLayout();
        Check(textEditor.Text == "2つ目の未保存内容", "複数TXTタブを切り替えて2つ目の未保存内容を保持");
        string secondSaved = System.IO.Path.GetFullPath("artifacts/multi-tab-second.txt");
        Check(window.SaveTextToPathForTest(secondSaved) && File.ReadAllText(secondSaved) == "2つ目の未保存内容", "別タブの内容を混ぜずに保存");
        Check(!Directory.EnumerateFiles(System.IO.Path.GetDirectoryName(secondSaved)!, ".*.tmp").Any(), "安全な置換保存後に一時ファイルを残さない");
        string utf16Fixture = System.IO.Path.GetFullPath("artifacts/utf16-view.txt");
        File.WriteAllText(utf16Fixture, "UTF-16 日本語", new UnicodeEncoding(false, true));
        await window.OpenPathsAsync([utf16Fixture]); window.UpdateLayout();
        Check(textEditor.Text == "UTF-16 日本語", "UTF-16のBOMを本文へ混ぜずに読み込む");
        File.WriteAllText(utf16Fixture, "外部アプリの変更", new UnicodeEncoding(false, true));
        Check(window.CurrentTextHasExternalChangeForTest(), "開いた後の外部変更を検知");
        Check(window.FindName("TabsScroller") is ScrollViewer { HorizontalScrollBarVisibility: ScrollBarVisibility.Auto }, "多数のタブを横スクロール可能にする");
        var toolbar = (WrapPanel)window.FindName("DocumentToolbar");
        var tabsScroller = (ScrollViewer)window.FindName("TabsScroller");
        var tabsControl = (TabControl)window.FindName("Tabs");
        Check(Double.IsNaN(toolbar.Height) && toolbar.Margin.Top == 5 && toolbar.Margin.Bottom == 5 && tabsScroller.Margin.Bottom == 3 && tabsControl.MinHeight == 34 && tabsControl.Items.OfType<TabItem>().All(tab => tab.MinHeight == 34), "操作行とタブ行を省スペースに保つ");
        var extremeSvg = MainWindow.SvgRasterSize(1e30, 1);
        Check(extremeSvg.Width <= 8192 && extremeSvg.Height >= 1, "極端に細長いSVGのメモリ使用量を制限");
        var largeSvg = MainWindow.SvgRasterSize(100000, 100000);
        Check((long)largeSvg.Width * largeSvg.Height <= 16_000_000, "SVG描画を1600万画素以下に制限");
        bool invalidSvgRejected = false;
        try { MainWindow.SvgRasterSize(double.NaN, 100); } catch (IOException) { invalidSvgRejected = true; }
        Check(invalidSvgRejected, "不正なSVG寸法を描画前に拒否");
        string svgFixture = System.IO.Path.GetFullPath("artifacts/vector-view.svg");
        File.WriteAllText(svgFixture, "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"640\" height=\"360\" viewBox=\"0 0 640 360\"><rect width=\"640\" height=\"360\" fill=\"#E6F3FF\"/><circle cx=\"180\" cy=\"180\" r=\"110\" fill=\"#2563EB\"/><text x=\"320\" y=\"205\" font-size=\"48\" fill=\"#192432\">SVG</text></svg>", Encoding.UTF8);
        await window.OpenPathsAsync([svgFixture]); window.UpdateLayout(); await Task.Delay(100);
        Check(((Image)window.FindName("ReaderImage")).Source is BitmapSource { PixelWidth: > 0 } && string.Equals(window.CurrentPathForTest, svgFixture, StringComparison.OrdinalIgnoreCase), "SVGを同じタブで表示");
        string webpFixture = System.IO.Path.GetFullPath("artifacts/webp-view.webp");
        using (var webpBitmap = new SkiaSharp.SKBitmap(48, 32))
        {
            webpBitmap.Erase(SkiaSharp.SKColors.CornflowerBlue);
            using var webpImage = SkiaSharp.SKImage.FromBitmap(webpBitmap);
            using var webpData = webpImage.Encode(SkiaSharp.SKEncodedImageFormat.Webp, 100);
            File.WriteAllBytes(webpFixture, webpData.ToArray());
        }
        await window.OpenPathsAsync([webpFixture]); window.UpdateLayout(); await Task.Delay(100);
        Check(((Image)window.FindName("ReaderImage")).Source is BitmapSource { PixelWidth: 48 } && string.Equals(window.CurrentPathForTest, webpFixture, StringComparison.OrdinalIgnoreCase), "WebPを同じタブで表示");
        string imageFixture = System.IO.Path.GetFullPath("artifacts/image-view.png");
        var testBitmap = new System.Windows.Media.Imaging.WriteableBitmap(3200, 1800, 96, 96, PixelFormats.Bgra32, null);
        byte[] pixels = Enumerable.Repeat((byte)180, 3200 * 1800 * 4).ToArray(); testBitmap.WritePixels(new Int32Rect(0, 0, 3200, 1800), pixels, 3200 * 4, 0);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder(); encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(testBitmap));
        using (var imageFile = File.Create(imageFixture)) encoder.Save(imageFile);
        await window.OpenPathsAsync([imageFixture]); window.UpdateLayout(); await Task.Delay(100); window.UpdateLayout();
        Check(((FrameworkElement)window.FindName("ImageViewer")).Visibility == Visibility.Visible && ((Image)window.FindName("ReaderImage")).Source is BitmapSource source && source.PixelWidth == 3200 && window.ActiveZoomForTest < 1, "大きなPNGを初回から画面幅に合わせて表示");
        double imageZoom = window.ActiveZoomForTest; window.ZoomByWheel(120); window.UpdateLayout();
        Check(window.ActiveZoomForTest > imageZoom && ((Image)window.FindName("ReaderImage")).Width > 0, "画像をCtrlホイール相当で拡大");
        var clockwiseRotation = (Button)window.FindName("RotationControls");
        Check(clockwiseRotation.Visibility == Visibility.Visible && ((FrameworkElement)window.FindName("FitWidthButton")).Visibility == Visibility.Visible, "画像の時計回り回転・画面内フィットを表示");
        var imageEditButton = (Button)window.FindName("VisualEditButton");
        Check(Near(clockwiseRotation.ActualHeight, imageEditButton.ActualHeight, 1), "時計回りボタンの枠の高さを主操作ボタンと揃える");
        Check(clockwiseRotation.ToolTip?.ToString()?.Contains("時計回り") == true, "残す回転方向を明示する");
        int tabsBeforeClose = window.TabCountForTest;
        window.CloseCurrentTabForTest(); window.UpdateLayout();
        Check(window.TabCountForTest == tabsBeforeClose - 1, "保存済みタブを閉じて復元履歴へ追加");
        Check(await window.RestoreClosedTabAsync(), "閉じたタブの復元を実行");
        window.UpdateLayout();
        Check(window.TabCountForTest == tabsBeforeClose && string.Equals(window.CurrentPathForTest, imageFixture, StringComparison.OrdinalIgnoreCase), "閉じた画像タブを同じファイルから復元");
        Check(!await window.RestoreClosedTabAsync(), "復元済みの履歴を重複して開かない");
        Capture(window, "artifacts/image-window.png");
        string selectablePath = System.IO.Path.Combine(AppContext.BaseDirectory, "Samples", "print-check.pdf");
        await window.OpenPathsAsync([selectablePath]); window.UpdateLayout();
        string selectedPdfText = window.SelectPdfTextForTest(0, 0, 100);
        Check(!string.IsNullOrWhiteSpace(selectedPdfText), "PDFの文字情報を選択対象として取得");
        var selectionCanvas = (Canvas)((Grid)((StackPanel)window.FindName("PagesHost")).Children[0]).Children[1];
        Check(selectionCanvas.Children.Count > 0, "PDFの選択範囲を青い層で表示");
        var locked = new System.Runtime.InteropServices.COMException("OpenClipboard", unchecked((int)0x800401D0));
        int attempts = 0;
        Check(await window.CopySelectedPdfAsync(_ => { if (++attempts == 1) throw locked; }) && attempts == 2,
            "クリップボードが一時的に使えないときは再試行する");
        attempts = 0;
        Check(!await window.CopySelectedPdfAsync(_ => { attempts++; throw locked; }) && attempts == 3
            && ((TextBlock)window.FindName("Status")).Text.Contains("コピーできません"), "クリップボードの使用中は例外で終了せず通知する");
        Check(await window.CopySelectedPdfAsync() && Clipboard.GetText() == selectedPdfText, "選択したPDF文字をクリップボードへコピー");
        using (var selectableDocument = new PdfDocument(selectablePath)) Check(selectableDocument.TextCharacters(0).Any(c => !c.RelativeBox.IsEmpty), "PDF文字の画面座標を取得");
        string uiPath = Environment.GetEnvironmentVariable("AIRYVIEW_UI_PDF") ?? fixture;
        using var uiDocument = new PdfDocument(uiPath);
        int pageTotal = uiDocument.Count;
        Check(pageTotal >= 2, "連続表示の検証対象が複数ページ");
        await window.OpenPathsAsync([uiPath]);
        window.UpdateLayout();
        Check(Near(clockwiseRotation.ActualHeight, imageEditButton.ActualHeight, 1), "PDF画面でも時計回りボタンの枠の高さを揃える");
        var pageButtons = FindButtons((DependencyObject)window.FindName("PageControls")).ToArray();
        Check(pageButtons.Length == 2 && pageButtons.All(b => Near(b.ActualHeight, imageEditButton.ActualHeight, 1)), $"ページ送りボタンの高さを主操作ボタンと揃える ({string.Join(",", pageButtons.Select(b => b.ActualHeight))} vs {imageEditButton.ActualHeight})");
        Check(selectionBadge.Visibility == Visibility.Visible && selectionInfo.Text.Contains("縦") && selectionInfo.Text.Contains("原寸") && selectionInfo.Text.Contains("100%"), "PDFの原本サイズ・印刷モード・倍率を表示");
        int pdfTabCount = window.TabCountForTest;
        await window.OpenPathsAsync([uiPath]); window.UpdateLayout();
        Check(window.TabCountForTest == pdfTabCount && string.Equals(window.CurrentPathForTest, uiPath, StringComparison.OrdinalIgnoreCase), "同じPDFを再度開くと既存タブへ移動");
        window.WindowState = WindowState.Minimized; App.BringWindowToFront(window); window.UpdateLayout();
        Check(window.WindowState != WindowState.Minimized && window.IsVisible, "外部からファイルを開くと既存画面を最小化解除して表示");
        window.WindowState = WindowState.Maximized; App.BringWindowToFront(window); window.UpdateLayout();
        Check(window.WindowState == WindowState.Maximized, "外部からファイルを開いても最大化状態を維持");
        window.WindowState = WindowState.Minimized; App.BringWindowToFront(window); window.UpdateLayout();
        Check(window.WindowState == WindowState.Maximized, "最大化から最小化しても元の最大化状態へ復帰");
        Capture(window, "artifacts/viewer-window.png");
        var viewer = (ScrollViewer)window.FindName("Viewer");
        var host = (StackPanel)window.FindName("PagesHost");
        var pageNumber = (TextBox)window.FindName("PageNumber");
        var pageCount = (TextBlock)window.FindName("PageCount");
        Check(pageNumber.TextAlignment == TextAlignment.Center && pageNumber.HorizontalContentAlignment == HorizontalAlignment.Center && pageNumber.VerticalContentAlignment == VerticalAlignment.Center && pageCount.VerticalAlignment == VerticalAlignment.Center, "ページ番号と総ページ数を中央高さで整列");
        double pageCountGap = pageButtons[1].TranslatePoint(new Point(0, 0), window).X - pageCount.TranslatePoint(new Point(pageCount.ActualWidth, 0), window).X;
        Check(pageCountGap >= 0 && pageCountGap <= 20, $"総ページ数と次ページボタンの余白を抑える ({pageCountGap:0.#}px)");
        Check(host.Children.Count == pageTotal, "PDFの全ページを連続して配置");
        var firstSurface = (Grid)host.Children[0];
        var firstBitmap = (BitmapSource)((Image)firstSurface.Children[0]).Source;
        Check(Math.Abs(firstBitmap.PixelWidth - firstSurface.ActualWidth * VisualTreeHelper.GetDpi(window).DpiScaleX) <= 1, "100％表示を画面画素に合わせて二重縮小を避ける");
        Check(Near(firstSurface.Width, uiDocument.SizeMm(0).Width * 96 / 25.4), "高解像度でも100％の表示寸法を保持");
        Check(host.Children.Cast<Grid>().Select(g => ((Image)g.Children[0]).Source).OfType<BitmapSource>().Sum(b => (long)b.PixelWidth * b.PixelHeight) < 12_100_000, "高解像度描画も画面付近の画像予算内");
        viewer.ScrollToTop(); window.ScrollPdfByWheel(-120); window.UpdateLayout();
        Check(viewer.VerticalOffset >= 119, "PDFのホイール1段で120px進む");
        viewer.ScrollToTop();
        // ScrollToOffsetだけでは実際のホイール経路の不具合を見落とすため、入力イベントでも検証する。
        for (int i = 0; i < 35; i++)
        {
            ((Grid)host.Children[0]).RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, -120)
            { RoutedEvent = System.Windows.Input.Mouse.MouseWheelEvent });
            await Task.Delay(20);
        }
        await Task.Delay(800); window.UpdateLayout();
        Check(viewer.VerticalOffset > ((Grid)host.Children[0]).Height, "ホイール操作で1ページ目を越えて進む");
        viewer.ScrollToTop(); await Task.Delay(400);
        var second = (Grid)host.Children[1];
        viewer.ScrollToVerticalOffset(second.TranslatePoint(new Point(), host).Y - 150);
        await Task.Delay(600); window.UpdateLayout();
        Check(((Image)((Grid)host.Children[0]).Children[0]).Source != null && ((Image)second.Children[0]).Source != null, "境目で前後のページを同時に描画");
        Capture(window, "artifacts/continuous-boundary.png");
        viewer.ScrollToBottom(); await Task.Delay(600); window.UpdateLayout();
        Check(pageNumber.Text == pageTotal.ToString(), "スクロールで最終ページに移動しページ番号を更新");
        Check(((Image)((Grid)host.Children[pageTotal - 1]).Children[0]).Source != null, "最終ページの内容を描画");
        Check(((Image)((Grid)host.Children[0]).Children[0]).Source == null, "画面から離れたページの画像を解放");
        var zoomButton = FindButtons((DependencyObject)window.FindName("DocumentToolbar")).First(b => b.Content as string == "＋");
        double oldHeight = second.Height;
        zoomButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await Task.Delay(600); window.UpdateLayout();
        Check(second.Height > oldHeight && pageNumber.Text == pageTotal.ToString(), "連続表示の拡大後も閲覧ページを維持");
        Check(Near(window.ActiveZoomForTest * 100, Math.Round(window.ActiveZoomForTest * 100), .000001), "＋ボタンの倍率を整数％にする");
        var zoomInput = (TextBox)window.FindName("ZoomText");
        void EnterZoom(string text)
        {
            zoomInput.Text = text;
            zoomInput.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), Environment.TickCount, System.Windows.Input.Key.Enter) { RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent });
        }
        EnterZoom("100");
        await Task.Delay(300); window.UpdateLayout();
        Check(Near(second.Height, oldHeight) && zoomInput.Text == "100", "倍率手入力で100％へ正確に戻す");
        EnterZoom("125.55"); window.UpdateLayout();
        Check(zoomInput.Text == "125.55", "小数点付きの倍率を欠けずに表示する");
        Capture(window, "artifacts/zoom-decimal-window.png");
        zoomButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(zoomInput.Text == "151", "小数倍率から＋ボタンを押しても整数％へ揃える");
        EnterZoom("125%");
        Check(Near(second.Height, oldHeight * 1.25), "％付きの倍率手入力を反映");
        EnterZoom("NaN");
        Check(Near(second.Height, oldHeight * 1.25) && zoomInput.Text == "125", "不正な表示倍率で状態を壊さない");
        EnterZoom("95"); window.ZoomByWheel(120);
        Check(Near(second.Height, oldHeight) && zoomInput.Text == "100", "Ctrlホイール拡大で100％に止まる");
        window.ZoomByWheel(120);
        Check(Near(second.Height, oldHeight), "連続ホイールでも100％で短く停止");
        await Task.Delay(500); window.ZoomByWheel(120);
        Check(second.Height > oldHeight, "100％から次のホイールで拡大できる");
        window.ZoomByWheel(120);
        Check(zoomInput.Text == "125" && Near(window.ActiveZoomForTest * 100, 125, .000001), "連続Ctrl＋ホイールでも倍率を整数％にする");
        EnterZoom("105"); window.ZoomByWheel(-120);
        Check(Near(second.Height, oldHeight) && zoomInput.Text == "100", "Ctrlホイール縮小で100％に止まる");
        await Task.Delay(500); window.ZoomByWheel(-120);
        Check(second.Height < oldHeight, "100％から次のホイールで縮小できる");
        EnterZoom("100");
        Check(!FindButtons(window).Any(b => b.Content as string == "100%"), "100％ボタンを削除");
        var fit = (Button)window.FindName("FitWidthButton");
        Check(((Panel)fit.Parent).Children[((Panel)fit.Parent).Children.Count - 1] == fit, "画面幅に合わせるを右端に配置");
        Check(window.FindName("SelectRegion") == null && fit.ToolTip?.ToString() == "画面幅に合わせる", "範囲選択を削除して画面幅の文言に変更");
        window.WindowState = WindowState.Normal; window.Width = 860;
        await Task.Delay(200); window.UpdateLayout();
        fit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(second.Height < oldHeight, "画面幅に合わせて100％未満の倍率にする");
        fit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(Near(second.Height, oldHeight) && zoomInput.Text == "100", "画面幅に合わせるを2回押すと100％へ戻る");
        fit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(second.Height < oldHeight, "100％から画面幅に合わせて表示できる");
        for (int i = 0; i < 40 && !Near(second.Height, oldHeight); i++) window.ZoomByWheel(120);
        Check(Near(second.Height, oldHeight) && zoomInput.Text == "100", "画面幅調整後の連続ホイールも100％で停止");
        fit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for (int i = 0; i < 40 && !Near(second.Height, oldHeight); i++) zoomButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(Near(second.Height, oldHeight) && zoomInput.Text == "100", "画面幅調整後の＋ボタンも100％で停止");
        EnterZoom("105");
        FindButtons(window).First(b => b.Content as string == "−").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(Near(second.Height, oldHeight), "−ボタンも100％で停止");
        Capture(window, "artifacts/continuous-last.png");
        viewer.ScrollToTop(); window.UpdateLayout();
        EnterZoom("10"); window.UpdateLayout();
        EnterZoom("400"); window.UpdateLayout();
        var visibleSurface = (Grid)host.Children[window.CurrentPdfPageForTest];
        double visibleTop = visibleSurface.TranslatePoint(new Point(), viewer).Y;
        Check(visibleTop < viewer.ViewportHeight && visibleTop + visibleSurface.ActualHeight > 0,
            "複数ページを縮小表示して拡大し直したときに現在ページが画面内にある");
        EnterZoom("100");
        viewer.ScrollToTop(); await Task.Delay(600); window.UpdateLayout();
        Check(pageNumber.Text == "1", "スクロールで先頭ページへ戻れる");
        using var doc = new PdfDocument(fixture);
        string geometryFixture = "artifacts/page-geometry.pdf";
        CreateFixture(geometryFixture, 4, mixedGeometry: true);
        using (var geometry = new PdfDocument(geometryFixture))
        {
            for (int i = 0; i < geometry.Count; i++)
            {
                void CheckSize()
                {
                    Size actual = geometry.SizeMm(i), expected = geometry.LoadedSizeMmForTest(i);
                    Check(Near(actual.Width, expected.Width) && Near(actual.Height, expected.Height), "CropBox・継承寸法・回転の一致 " + i);
                    Check(geometry.SizeMm(i) == actual, "寸法の再取得 " + i);
                }
                CheckSize(); geometry.Rotate(i, 1); CheckSize(); geometry.ResetRotation(i); CheckSize();
            }
            try { geometry.SizeMm(-1); Check(false, "負のページ"); } catch (ArgumentOutOfRangeException) { }
            try { geometry.SizeMm(geometry.Count); Check(false, "ページ上限"); } catch (ArgumentOutOfRangeException) { }
            geometry.Dispose();
            try { geometry.SizeMm(0); Check(false, "解放済みの寸法"); } catch (ObjectDisposedException) { }
        }
        var print = new PrintWindow(doc, 0, null) { Owner = window };
        print.Show();
        await Task.Delay(1200);
        print.UpdateLayout();
        Capture(print, "artifacts/print-window.png");
        var printButton = (Button)print.FindName("PrintButton");
        Check(printButton.IsEnabled, "印刷プレビュー完了後に印刷可能");
        Check(print.InputBindings.OfType<System.Windows.Input.KeyBinding>().Any(b => b.Command == System.Windows.Input.ApplicationCommands.Print && b.Key == System.Windows.Input.Key.Enter && b.Modifiers == System.Windows.Input.ModifierKeys.Control), "Ctrl＋Enterを印刷コマンドに割り当て");
        Check(System.Windows.Input.ApplicationCommands.Print.CanExecute(null, print), "プレビュー完了時だけショートカットで印刷可能");
        print.FitToWorkArea(new Rect(0, 0, 1024, 600));
        print.UpdateLayout();
        Check(print.Top >= 0 && print.Top + print.ActualHeight <= 600, "小さい画面でも印刷ウィンドウを画面内に収める");
        Point printLocation = printButton.TranslatePoint(new Point(), print);
        Check(printButton.IsVisible && printLocation.Y >= 0 && printLocation.Y + printButton.ActualHeight < print.ActualHeight && printLocation.Y > print.ActualHeight / 2, "小画面でも下部の印刷ボタンを常時表示");
        Capture(print, "artifacts/print-small-window.png");
        var previewScroller = (ScrollViewer)print.FindName("PreviewScroller");
        var sideText = (TextBlock)print.FindName("SideLabel");
        void PreviewScroll(int delta) => previewScroller.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, delta) { RoutedEvent = System.Windows.Input.Mouse.PreviewMouseWheelEvent });
        previewScroller.ScrollToBottom(); print.UpdateLayout();
        PreviewScroll(-120);
        for (int i = 0; i < 100 && !sideText.Text.StartsWith("2 /"); i++) await Task.Delay(100);
        Check(sideText.Text.StartsWith("2 /"), "印刷プレビューの下端でホイールから次の面へ");
        previewScroller.ScrollToTop(); print.UpdateLayout();
        PreviewScroll(120);
        for (int i = 0; i < 100 && !sideText.Text.StartsWith("1 /"); i++) await Task.Delay(100);
        Check(sideText.Text.StartsWith("1 /"), "印刷プレビューの上端でホイールから前の面へ");
        previewScroller.ScrollToTop(); print.UpdateLayout(); PreviewScroll(120);
        Check(sideText.Text.StartsWith("1 /"), "印刷プレビューの先頭から範囲外へ進まない");
        var modeBox = (ComboBox)print.FindName("ModeBox");
        modeBox.IsDropDownOpen = true;
        await print.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        Check(modeBox.Template.FindName("PART_Popup", modeBox) is System.Windows.Controls.Primitives.Popup { IsOpen: true, Child: Border }, "丸い選択欄でも印刷方法の候補を開ける");
        modeBox.IsDropDownOpen = false;
        modeBox.SelectedIndex = 2;
        Check(!printButton.IsEnabled, "設定変更後は古いプレビューで印刷させない");
        await print.RefreshAsync();
        Check(printButton.IsEnabled, "2アップのプレビュー更新後に印刷可能");
        Capture(print, "artifacts/print-two-up.png");
        var percentBox = (TextBox)print.FindName("PercentBox");
        foreach (string name in new[] { "PercentBox", "CopiesBox", "OverlapBox" })
        {
            var numberInput = (TextBox)print.FindName(name);
            numberInput.Select(0, 0);
            numberInput.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, Environment.TickCount, System.Windows.Input.MouseButton.Left) { RoutedEvent = System.Windows.Input.Mouse.PreviewMouseDownEvent });
            Check(numberInput.SelectionLength == numberInput.Text.Length, "印刷入力欄クリックで全選択: " + name);
        }
        FindButtons(print).First(b => (string?)b.Tag == "PercentBox:1").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(percentBox.Text == "101", "倍率の上矢印で1％増やす");
        var copiesInput = (TextBox)print.FindName("CopiesBox");
        FindButtons(print).First(b => (string?)b.Tag == "CopiesBox:1").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(copiesInput.Text == "2", "部数の上矢印で1部増やす");
        copiesInput.Text = "1";
        FindButtons(print).First(b => (string?)b.Tag == "CopiesBox:-1").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(copiesInput.Text == "1", "部数の下矢印で1部未満にしない");
        modeBox.SelectedIndex = 0;
        percentBox.Text = "50";
        for (int i = 0; i < 100 && !printButton.IsEnabled; i++) await Task.Delay(100);
        Check(printButton.IsEnabled && ((TextBlock)print.FindName("SideLabel")).Text.Contains("50%"), "倍率変更が更新ボタンなしで自動反映");
        percentBox.Text = "150"; percentBox.Text = "75";
        for (int i = 0; i < 100 && !printButton.IsEnabled; i++) await Task.Delay(100);
        Check(printButton.IsEnabled && ((TextBlock)print.FindName("SideLabel")).Text.Contains("75%"), "連続入力では最後の倍率を反映");
        percentBox.Text = "NaN";
        await print.RefreshAsync();
        Check(!printButton.IsEnabled, "不正な倍率入力で印刷を止める");
        Check(sideText.Text == "", "無効な設定で前の面番号・倍率を残さない");
        Check(!System.Windows.Input.ApplicationCommands.Print.CanExecute(null, print), "不正な倍率ならCtrl＋Enterの印刷も無効");
        percentBox.Text = "100";
        Check(((FrameworkElement)print.FindName("PosterSettings")).Visibility == Visibility.Collapsed, "通常の印刷で貼り合わせ幅を隠す");
        modeBox.SelectedIndex = 5;
        Check(((FrameworkElement)print.FindName("PosterSettings")).Visibility == Visibility.Visible, "ポスター選択時だけ貼り合わせ幅を表示");
        ((TextBox)print.FindName("OverlapBox")).Text = "7.5";
        await print.RefreshAsync();
        Check(printButton.IsEnabled, "ポスターのプレビュー更新");
        var restoredPoster = new PrintWindow(doc, 0, null);
        Check(((FrameworkElement)restoredPoster.FindName("PosterSettings")).Visibility == Visibility.Visible
            && ((TextBox)restoredPoster.FindName("OverlapBox")).Text == "7.5", "ポスターを開き直して貼り合わせ幅の表示と値を復元");
        restoredPoster.Close();
        doc.LastPrintMode = PrintMode.Booklet;
        doc.BookletRightBinding = true;
        var restoredBooklet = new PrintWindow(doc, 0, null);
        Check(((ComboBox)restoredBooklet.FindName("OrientationBox")).SelectedIndex == 1
            && ((ComboBox)restoredBooklet.FindName("DuplexBox")).SelectedIndex == 2
            && ((CheckBox)restoredBooklet.FindName("RightBindingBox")).IsChecked == true, "小冊子の横・両面短辺とじ・右とじを復元");
        restoredBooklet.Close();
        Capture(print, "artifacts/print-poster.png");
        // 登録済みの物理プリンターもプレビューだけ検証する。印刷ジョブは送らない。
        var printerBox = (ComboBox)print.FindName("PrinterBox");
        foreach (string printerName in printerBox.Items.Cast<string>().ToArray())
        {
            printerBox.SelectedItem = printerName;
            modeBox.SelectedIndex = 0;
            await print.RefreshAsync();
            Check(printButton.IsEnabled, "プリンター切替・プレビュー: " + printerName);
        }
        printerBox.SelectedItem = "Microsoft Print to PDF";
        modeBox.SelectedIndex = 0;
        await print.RefreshAsync();
        var jobPrinter = (PrintDocument)typeof(PrintWindow).GetField("printer", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(print)!;
        var copyOrder = (ComboBox)print.FindName("CopyOrderBox");
        Check(copyOrder.SelectedIndex == 0 && jobPrinter.PrinterSettings.Collate, "既定は従来の部単位印刷");
        copiesInput.Text = "3"; copyOrder.SelectedIndex = 1;
        await print.RefreshAsync();
        Check(printButton.IsEnabled && jobPrinter.PrinterSettings.Copies == 3 && !jobPrinter.PrinterSettings.Collate
            && ((TextBlock)print.FindName("Summary")).Text.Contains("ページ単位で印刷"), "3部のページ単位指定をプリンター設定と表示に反映");
        copyOrder.BringIntoView();
        await print.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        Capture(print, "artifacts/print-page-order.png");
        copyOrder.SelectedIndex = 0;
        await print.RefreshAsync();
        Check(jobPrinter.PrinterSettings.Collate && ((TextBlock)print.FindName("Summary")).Text.Contains("部単位で印刷"),
            "部単位へ戻すとプリンター設定と表示も戻る");
        copiesInput.Text = "1"; await print.RefreshAsync();
        var originalPointer = System.Windows.Forms.Cursor.Position;
        try
        {
            print.Activate();
            var pointer = printButton.PointToScreen(new Point(printButton.ActualWidth / 2, printButton.ActualHeight / 2));
            System.Windows.Forms.Cursor.Position = new System.Drawing.Point((int)pointer.X, (int)pointer.Y);
            for (int i = 0; i < 25 && !printButton.IsMouseOver; i++) await Task.Delay(20);
            var chrome = (Border)printButton.Template.FindName("Chrome", printButton);
            Check(printButton.IsMouseOver && Equals(chrome.Background, print.FindResource("AiryAccent")) &&
                Equals(printButton.Foreground, print.FindResource("AiryOnAccent")), "カーソルを合わせても印刷ボタンの背景と文字の配色を維持");
            Capture(print, "artifacts/print-button-hover.png");
        }
        finally { System.Windows.Forms.Cursor.Position = originalPointer; }
        var originalController = jobPrinter.PrintController;
        using (var release = new System.Threading.ManualResetEventSlim())
        {
            var cancelled = new CancelPrintController(release);
            jobPrinter.PrintController = cancelled;
            try
            {
                printButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Check(Equals(printButton.Content, "プリンターへ送信中…") && !printButton.IsEnabled,
                    "ボタンを押すと即座に送信中の表示に切り替わる");
                await cancelled.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                Check(!System.Windows.Input.ApplicationCommands.Print.CanExecute(null, print), "送信中はキー操作で重複送信しない");
                print.Close();
                Check(print.IsVisible, "送信中はプレビューを閉じない");
                Capture(print, "artifacts/print-button-sending.png");
            }
            finally { release.Set(); }
            for (int i = 0; i < 100 && !printButton.IsEnabled; i++) await Task.Delay(50);
            Check(print.IsVisible && printButton.IsEnabled, "印刷を取り消した場合は設定を残して再試行できる");
        }
        jobPrinter.PrintController = originalController;
        string jobPath = System.IO.Path.GetFullPath("artifacts/preview-print-job.pdf");
        jobPrinter.PrinterSettings.PrintToFile = true;
        jobPrinter.PrinterSettings.PrintFileName = jobPath;
        printButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        for (int i = 0; i < 400 && print.IsVisible; i++) await Task.Delay(50);
        Check(!print.IsVisible && File.Exists(jobPath), "印刷データ送信成功後にプレビューを自動で閉じる");
        print.Close();
        using (var landscapeDoc = new PdfDocument(System.IO.Path.Combine(AppContext.BaseDirectory, "Samples", "print-check.pdf")))
        {
            var landscapePrint = new PrintWindow(landscapeDoc, 1, null) { Owner = window };
            ((TextBox)landscapePrint.FindName("RangeBox")).Text = "2";
            landscapePrint.Show();
            var landscapeButton = (Button)landscapePrint.FindName("PrintButton");
            for (int i = 0; i < 100 && !landscapeButton.IsEnabled; i++) await Task.Delay(100);
            var previewCanvas = (Canvas)landscapePrint.FindName("Preview");
            Check(((ComboBox)landscapePrint.FindName("OrientationBox")).SelectedIndex == 1 && previewCanvas.Width > previewCanvas.Height, "A4横PDFの初回プレビューを横向きにする");
            landscapePrint.Close();
            var a3Print = new PrintWindow(landscapeDoc, 2, null) { Owner = window };
            ((TextBox)a3Print.FindName("RangeBox")).Text = "3";
            a3Print.Show();
            var a3Button = (Button)a3Print.FindName("PrintButton");
            for (int i = 0; i < 100 && !a3Button.IsEnabled; i++) await Task.Delay(100);
            Check(((PaperSize)((ComboBox)a3Print.FindName("PaperBox")).SelectedItem).Kind == PaperKind.A3 && ((ComboBox)a3Print.FindName("OrientationBox")).SelectedIndex == 1, "A3横原本は用紙サイズもA3横に合わせる");
            a3Print.Close();
        }
        if (File.Exists("artifacts/feature-tests/forms.pdf"))
        {
            string formPath = Environment.GetEnvironmentVariable("AIRYVIEW_TOOL_PDF") ?? "artifacts/feature-tests/forms.pdf";
            using var forms = new PdfDocument(formPath);
            var metadata = await PdfHelper.RunAsync(new Dictionary<string,object?> { ["operation"]="inspect", ["source"]=formPath, ["password"]="" });
            int expectedFields = metadata.GetProperty("fields").GetArrayLength();
            var tools = new PdfToolsWindow(forms, 0, _ => { }, _ => Task.CompletedTask, window.IsDestinationInUse) { Owner = window };
            tools.Show();
            for (int i = 0; i < 100 && tools.FieldCount < expectedFields; i++) await Task.Delay(100);
            tools.UpdateLayout();
            Check(tools.FieldCount == expectedFields && tools.StatusMessage.Contains("入力欄"), "フォーム欄としおりを読み込んで表示: " + tools.StatusMessage);
            Check(FindButtons(tools).Any(b => b.Content as string == "入力内容を別名保存"), "フォーム編集画面を表示");
            Capture(tools, "artifacts/pdf-tools-window.png");
            tools.Close();
        }
        string positionText = System.IO.Path.GetFullPath("artifacts/reading-position.txt");
        File.WriteAllText(positionText, string.Join("\n", Enumerable.Range(1, 2000).Select(n => $"Line {n}: reading position")));
        await window.OpenPathsAsync([positionText]); window.UpdateLayout();
        textEditor.Select(500, 12);
        textEditor.ScrollToVerticalOffset(600); window.UpdateLayout();
        double savedTextOffset = textEditor.VerticalOffset;
        await window.OpenPathsAsync([markdownFixture]); window.UpdateLayout();
        await window.OpenPathsAsync([positionText]); window.UpdateLayout();
        Check(savedTextOffset > 0 && Near(textEditor.VerticalOffset, savedTextOffset) && textEditor.SelectionStart == 500 && textEditor.SelectionLength == 12, "TXTのタブ復帰でスクロール位置と選択を復元");

        await window.OpenPathsAsync([markdownFixture]); window.UpdateLayout();
        window.ScrollMarkdownByWheel(-120); window.UpdateLayout();
        double savedMarkdownOffset = window.MarkdownOffset;
        await window.OpenPathsAsync([positionText]); window.UpdateLayout();
        await window.OpenPathsAsync([markdownFixture]); window.UpdateLayout();
        Check(savedMarkdownOffset > 0 && Near(window.MarkdownOffset, savedMarkdownOffset), "Markdownプレビューの読んでいた位置を復元");

        await window.OpenPathsAsync([imageFixture]); window.UpdateLayout();
        var positionZoomInput = (TextBox)window.FindName("ZoomText");
        positionZoomInput.Text = "200";
        positionZoomInput.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), 0, System.Windows.Input.Key.Enter) { RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent });
        window.UpdateLayout();
        var imageViewer = (ScrollViewer)window.FindName("ImageViewer");
        imageViewer.ScrollToVerticalOffset(300); imageViewer.ScrollToHorizontalOffset(200); window.UpdateLayout();
        double savedImageY = imageViewer.VerticalOffset, savedImageX = imageViewer.HorizontalOffset;
        await window.OpenPathsAsync([positionText]); window.UpdateLayout();
        await window.OpenPathsAsync([imageFixture]); window.UpdateLayout();
        Check(savedImageY > 0 && Near(imageViewer.VerticalOffset, savedImageY) && Near(imageViewer.HorizontalOffset, savedImageX), "画像のタブ復帰で縦横スクロール位置を復元");
        var decodeTask = MainWindow.DecodeImageAsync(File.ReadAllBytes(imageFixture), ".png");
        bool dispatcherResponded = false;
        await window.Dispatcher.InvokeAsync(() => dispatcherResponded = true);
        var decodedImage = await decodeTask;
        Check(dispatcherResponded && decodedImage.IsFrozen && decodedImage.PixelWidth == 3200, "画像のバックグラウンド変換とUIへの受け渡し");
        await window.OpenPathsAsync([svgFixture]); window.UpdateLayout();
        var svgDisplay = (Image)window.FindName("ReaderImage");
        positionZoomInput.Text = "200";
        positionZoomInput.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), 0, System.Windows.Input.Key.Enter) { RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent });
        window.UpdateLayout();
        double svgDisplayWidth = svgDisplay.Width;
        imageViewer.ScrollToVerticalOffset(150); window.UpdateLayout();
        double svgScroll = imageViewer.VerticalOffset;
        int pixelsBefore = ((BitmapSource)svgDisplay.Source).PixelWidth;
        var svgWait = System.Diagnostics.Stopwatch.StartNew();
        while (((BitmapSource)svgDisplay.Source).PixelWidth <= pixelsBefore && svgWait.ElapsedMilliseconds < 10000)
            await Task.Delay(50);
        Check(((BitmapSource)svgDisplay.Source).PixelWidth > pixelsBefore, "SVGは拡大操作後に高解像度で再描画");
        Check(Near(svgDisplay.Width, svgDisplayWidth) && Near(imageViewer.VerticalOffset, svgScroll), "SVGの再描画で表示倍率と閲覧位置を維持");
        positionZoomInput.Text = "300";
        positionZoomInput.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), 0, System.Windows.Input.Key.Enter) { RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent });
        await window.OpenPathsAsync([imageFixture]); window.UpdateLayout();
        var pngSource = svgDisplay.Source;
        await Task.Delay(500);
        Check(ReferenceEquals(svgDisplay.Source, pngSource), "SVGの遅延描画が移動先タブの画像を上書きしない");
        window.Close();
        File.WriteAllLines("artifacts/ui-test-results.txt", Results);
    }
    private sealed class CancelPrintController(System.Threading.ManualResetEventSlim release) : PrintController
    {
        internal TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override void OnStartPrint(PrintDocument document, PrintEventArgs e)
        {
            Started.SetResult();
            if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("印刷テストの待機時間を超えました。");
            e.Cancel = true;
        }
    }
    private static IEnumerable<Button> FindButtons(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is Button button) yield return button;
            foreach (var nested in FindButtons(child)) yield return nested;
        }
    }
    private static void Capture(Window window, string path)
    {
        window.UpdateLayout();
        var image = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        image.Render(window); SaveImage(image, path);
    }
    public static void Run()
    {
        Directory.CreateDirectory("artifacts");
        string fixture = System.IO.Path.GetFullPath("artifacts/dimension-check.pdf");
        CreateFixture(fixture, 5);
        string resolvedFixture = DesktopInstaller.ResolveShellPath(fixture);
        Check(File.Exists(resolvedFixture) && File.ReadAllBytes(fixture).SequenceEqual(File.ReadAllBytes(resolvedFixture)), "ショートカット用の実パスが同じファイルを指す");
        Check(!resolvedFixture.StartsWith(@"\\?\", StringComparison.Ordinal), "シェル用のパスから拡張接頭辞を除去");
        if (File.Exists("artifacts/feature-tests/encrypted.pdf"))
        {
            bool refused = false;
            try { using var protectedDoc = new PdfDocument("artifacts/feature-tests/encrypted.pdf", "wrong"); }
            catch (PdfPasswordException) { refused = true; }
            Check(refused, "間違ったPDFパスワードを拒否");
            using var protectedOk = new PdfDocument("artifacts/feature-tests/encrypted.pdf", "secret");
            Check(protectedOk.Count == 2, "パスワード付きPDFを全ページ読込");
            using var filled = new PdfDocument("artifacts/feature-tests/filled.pdf");
            SaveImage(filled.Render(0,595,842), "artifacts/filled-native.png"); Check(filled.Count == 2, "保存した入力欄のPDFium描画");
            using var added = new PdfDocument("artifacts/feature-tests/added.pdf");
            Check(added.PageText(1).Contains("日本語の記入"), "日本語追記をPDFium検索で抽出");
            using var signed = new PdfDocument("artifacts/feature-tests/signed.pdf");
            Check(signed.HasSignatures && !signed.CanEdit, "署名済みPDFの編集を保護");
        }
        var watch = Stopwatch.StartNew();
        string? compat = Environment.GetEnvironmentVariable("AIRYVIEW_COMPAT_PDF");
        if (!string.IsNullOrEmpty(compat))
        {
            using var compatible = new PdfDocument(compat);
            Check(compatible.CanFill && !compatible.CanEdit, "Adobe系PDFのフォーム入力権限を維持");
            for (int i=0;i<compatible.Count;i++) SaveImage(compatible.Render(i,794,1123), $"artifacts/compat-native-{i+1}.png");
        }
        using var doc = new PdfDocument(fixture);
        Check(doc.Count == 5, "PDF読込・5ページ");
        Check(Near(doc.SizeMm(0).Width, 210) && Near(doc.SizeMm(0).Height, 297), "PDFのA4物理寸法");
        Check(doc.PrintPercent == 100, "新しいPDFの印刷倍率100%");
        var image = doc.Render(0, 794, 1123);
        SaveImage(image, "artifacts/pdf-render.png");
        Results.Add($"INFO: 読込＋初回描画 {watch.ElapsedMilliseconds} ms（合格基準未設定）");
        var paper = new Size(210, 297); var printable = new Rect(5, 5, 200, 287);
        var plan = PrintLayout.Build(doc.SizeMm, [0], paper, printable, new(PrintMode.Scale));
        Check(Near(plan[0].Items[0].Destination.Width, 210), "原寸で自動縮小しない");
        Check(PrintLayout.IsClipped(plan[0].Items[0], doc.SizeMm(0), null), "原寸の欠けを検出");
        plan = PrintLayout.Build(doc.SizeMm, [0], paper, printable, new(PrintMode.Scale, 50));
        Check(Near(plan[0].Items[0].Destination.Width, 105), "50%の物理寸法");
        plan = PrintLayout.Build(doc.SizeMm, [0], paper, printable, new(PrintMode.Fit));
        Check(!PrintLayout.IsClipped(plan[0].Items[0], doc.SizeMm(0), null), "用紙に合わせると欠けない");
        var selection = new Rect(10, 20, 100, 100);
        plan = PrintLayout.Build(doc.SizeMm, [0], paper, printable, new(PrintMode.Scale), selection);
        Check(Near(plan[0].Items[0].Clip.Width, 100) && Near(plan[0].Items[0].Clip.Height, 100), "選択範囲100mmを維持");
        plan = PrintLayout.Build(doc.SizeMm, [0, 1, 2, 3, 4], paper, printable, new(PrintMode.FourUp));
        Check(plan.Count == 2 && plan.SelectMany(s => s.Items).Select(p => p.Page).SequenceEqual([0, 1, 2, 3, 4]), "4アップの端数・ページ順");
        var landscape = new Size(297, 210); var wide = new Rect(5, 5, 287, 200);
        plan = PrintLayout.Build(doc.SizeMm, [0, 1, 2, 3], landscape, wide, new(PrintMode.Booklet));
        Check(plan[0].Items.Select(p => p.Page).SequenceEqual([3, 0]) && plan[1].Items.Select(p => p.Page).SequenceEqual([1, 2]), "4ページ小冊子の表裏順序");
        plan = PrintLayout.Build(doc.SizeMm, [0, 1, 2, 3, 4], landscape, wide, new(PrintMode.Booklet));
        Check(plan.Count == 4 && plan.SelectMany(s => s.Items).Count() == 5 && plan[0].Items.Single().Page == 0, "5ページ小冊子の末尾空白補充");
        plan = PrintLayout.Build(doc.SizeMm, [0, 1, 2, 3], landscape, wide, new(PrintMode.Booklet, RightBinding: true));
        Check(plan[0].Items.Select(p => p.Page).SequenceEqual([0, 3]), "右とじ小冊子");
        plan = PrintLayout.Build(doc.SizeMm, [0], paper, printable, new(PrintMode.Poster, 200, 5));
        Check(plan.Count == 9 && Near(plan[0].Items[0].Destination.Width, 420), "200%ポスター分割・倍率維持");
        Check(Near(plan[0].Items[0].Destination.X - plan[1].Items[0].Destination.X, 195), "ポスター5mmの重なり");
        int PosterCount(double w, double h) => PrintLayout.Build(_ => new Size(420, 297), [0], new Size(w, h),
            new Rect(0, 0, w, h), new(PrintMode.Poster)).Count;
        Check(PosterCount(419.989, 297.011) == 1 && PosterCount(420, 296.989) == 1, "原寸A3で用紙寸法の丸め差だけの分割を防ぐ");
        Check(PosterCount(419.9, 297) == 2 && PosterCount(420, 296.9) == 2, "印刷範囲を実際に超えた原稿は分割する");
        try { PrintLayout.Build(_ => new Size(420, 297), [0], new Size(210, 210), new Rect(0, 0, 210, 210),
            new(PrintMode.Poster, 100, 209.9999999999)); Check(false, "分割数の上限"); }
        catch (ArgumentException) { Check(true, "極端に大きな分割数も整数変換の前に拒否する"); }
        Check(PrintLayout.ParsePages("1-3,5", 5).SequenceEqual([0, 1, 2, 4]), "ページ範囲入力");
        try { PrintLayout.ParsePages("0-8", 5); Check(false, "不正な範囲"); } catch (FormatException) { Check(true, "不正な範囲を拒否"); }
        try { PrintLayout.Build(doc.SizeMm, [0], paper, printable, new(PrintMode.Scale, double.NaN)); Check(false, "不正な倍率"); } catch (ArgumentException) { Check(true, "不正な倍率を拒否"); }
        doc.Rotate(0, 1);
        Check(Near(doc.SizeMm(0).Width, 297) && Near(doc.SizeMm(1).Width, 210), "現在ページだけ回転");
        doc.ResetRotation(0);
        Check(Near(doc.SizeMm(0).Width, 210), "現在ページの回転をリセット");
        doc.Rotate(0, 1);
        string copy = System.IO.Path.GetFullPath("artifacts/rotated.pdf");
        doc.SaveCopy(copy);
        using (var reopened = new PdfDocument(copy)) Check(Near(reopened.SizeMm(0).Width, 297) && reopened.Count == 5, "回転の保存・再読込");
        using (var original = new PdfDocument(fixture)) Check(Near(original.SizeMm(0).Width, 210), "元ファイルの維持");
        try { doc.SaveCopy(fixture); Check(false, "原本上書き"); } catch (IOException) { Check(true, "原本への上書きを拒否"); }
        if (File.Exists("artifacts/feature-tests/filled.pdf")) VirtualPrintForm();
        VirtualPrint(fixture, 50);
        VirtualPrint(fixture, 100);
        VirtualPrint(fixture, 200);
        File.WriteAllLines("artifacts/test-results.txt", Results);
    }

    private static void VirtualPrintForm()
    {
        using var doc = new PdfDocument("artifacts/feature-tests/filled.pdf");
        using var printer = new PrintDocument();
        printer.PrinterSettings.PrinterName = "Microsoft Print to PDF";
        if (!printer.PrinterSettings.IsValid) return;
        string output = System.IO.Path.GetFullPath("artifacts/form-printed.pdf");
        printer.PrinterSettings.PrintToFile = true; printer.PrinterSettings.PrintFileName = output;
        printer.PrintController = new StandardPrintController();
        printer.DefaultPageSettings.PaperSize = printer.PrinterSettings.PaperSizes.Cast<PaperSize>().First(p => p.Kind == PaperKind.A4);
        printer.DefaultPageSettings.Margins = new Margins(0,0,0,0);
        var (paper, printable) = PrinterOutput.GetGeometry(printer);
        var sheet = PrintLayout.Build(doc.SizeMm, [0], paper, printable, new(PrintMode.Scale, 100))[0];
        printer.PrintPage += (_, args) => { PrinterOutput.Draw(doc, sheet, args); args.HasMorePages = false; };
        printer.Print();
        using var result = new PdfDocument(output);
        var image = result.Render(0,595,842); SaveImage(image, "artifacts/form-printed.png");
        var pixels = new byte[595*842*4]; image.CopyPixels(pixels,595*4,0);
        int dark = 0;
        for(int y=115;y<140;y++) for(int x=50;x<180;x++) if(pixels[(y*595+x)*4]<160)dark++;
        Check(dark > 100, "日本語入力欄が実印刷経路でも出力される");
    }
    private static void VirtualPrint(string fixture, int percent)
    {
        using var doc = new PdfDocument(fixture);
        using var printer = new PrintDocument();
        printer.PrinterSettings.PrinterName = "Microsoft Print to PDF";
        if (!printer.PrinterSettings.IsValid) { Results.Add("SKIP: Microsoft Print to PDF がありません"); return; }
        string output = System.IO.Path.GetFullPath($"artifacts/printed-{percent}-percent.pdf");
        printer.PrinterSettings.PrintToFile = true; printer.PrinterSettings.PrintFileName = output;
        printer.PrinterSettings.Duplex = Duplex.Simplex;
        printer.PrintController = new StandardPrintController();
        printer.OriginAtMargins = false;
        printer.DefaultPageSettings.PaperSize = printer.PrinterSettings.PaperSizes.Cast<PaperSize>().First(p => p.Kind == (percent == 200 ? PaperKind.A3 : PaperKind.A4));
        printer.DefaultPageSettings.Landscape = percent == 200;
        printer.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);
        var (paper, printable) = PrinterOutput.GetGeometry(printer);
        File.AppendAllText("artifacts/print-diagnostics.txt", $"{percent}% Paper={paper} Printable={printable} Landscape={printer.DefaultPageSettings.Landscape}\n");
        var sheet = PrintLayout.Build(doc.SizeMm, [0], paper, printable, new(PrintMode.Scale, percent))[0];
        printer.PrintPage += (_, args) => { PrinterOutput.Draw(doc, sheet, args); args.HasMorePages = false; };
        printer.Print();
        Check(File.Exists(output) && new FileInfo(output).Length > 100, "実際のWindows印刷経路からPDF出力");
        using var result = new PdfDocument(output);
        Check(result.Count == 1 && Near(result.SizeMm(0).Width, paper.Width, .2), $"{percent}%印刷結果のページ数・用紙寸法");
        int width = (int)Math.Round(result.SizeMm(0).Width * 4);
        int height = (int)Math.Round(result.SizeMm(0).Height * 4);
        BitmapSource rendered = result.Render(0, width, height);
        SaveImage(rendered, $"artifacts/printed-{percent}-render.png");
        var pixels = new byte[width * height * 4]; rendered.CopyPixels(pixels, width * 4, 0);
        var placement = sheet.Items[0];
        int expectedY = (int)Math.Round((placement.Destination.Y + 197 * percent / 100.0) * 4);
        int expectedX = (int)Math.Round((placement.Destination.X + 20 * percent / 100.0) * 4);
        bool Dark(int x, int y)
        {
            int p = (y * width + x) * 4;
            return pixels[p] < 200 && pixels[p + 1] < 200 && pixels[p + 2] < 200;
        }
        int horizontal = 0, vertical = 0;
        for (int y = Math.Max(0, expectedY - 8); y < Math.Min(height, expectedY + 8); y++)
        {
            int run = 0;
            for (int x = 0; x < width; x++) { if (Dark(x, y)) { run++; horizontal = Math.Max(horizontal, run); } else run = 0; }
        }
        for (int x = Math.Max(0, expectedX - 8); x < Math.Min(width, expectedX + 8); x++)
        {
            int run = 0;
            for (int y = 0; y < height; y++) { if (Dark(x, y)) { run++; vertical = Math.Max(vertical, run); } else run = 0; }
        }
        Check(Math.Abs(horizontal - percent * 4) <= 4, $"{percent}%の水平基準線（{horizontal / 4.0:F2}mm、画像上の測定）");
        Check(Math.Abs(vertical - percent * 4) <= 4, $"{percent}%の垂直基準線（{vertical / 4.0:F2}mm、画像上の測定）");
    }

    public static void SaveImage(BitmapSource image, string path)
    {
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(path); encoder.Save(stream);
    }

    public static void CreateFixture(string path, int count, int extraShapes = 0, bool mixedGeometry = false)
    {
        var objects = new List<string>();
        objects.Add("<< /Type /Catalog /Pages 2 0 R >>");
        objects.Add($"<< /Type /Pages /MediaBox [0 0 595.2756 841.8898] /Count {count} /Kids [{string.Join(' ', Enumerable.Range(0, count).Select(i => $"{3 + i * 2} 0 R"))}] >>");
        for (int i = 0; i < count; i++)
        {
            string geometry = mixedGeometry ? $"/CropBox [10 20 {400 + i * 25} 700] /Rotate {i % 4 * 90}" : "/MediaBox [0 0 595.2756 841.8898]";
            objects.Add($"<< /Type /Page /Parent 2 0 R {geometry} /Contents {4 + i * 2} 0 R >>");
            // 横・縦100mmの基準線と、ページごとに数が変わる識別用の四角。
            string content = "0 0 0 RG 0.8 w 56.6929 283.4646 m 340.1575 283.4646 l S 56.6929 283.4646 m 56.6929 566.9292 l S\n";
            for (int n = 0; n <= i; n++) content += $"{60 + 22 * n} 730 14 14 re f\n";
            if (extraShapes > 0) content += string.Join("\n", Enumerable.Range(0, extraShapes).Select(n => $"{n % 100 * 5} {n / 100 * 5} 2 2 re f")) + "\n";
            objects.Add($"<< /Length {Encoding.ASCII.GetByteCount(content)} >>\nstream\n{content}endstream");
        }
        using var stream = File.Create(path); var offsets = new List<long>();
        void Write(string text) { byte[] bytes = Encoding.ASCII.GetBytes(text); stream.Write(bytes); }
        Write("%PDF-1.7\n");
        for (int i = 0; i < objects.Count; i++) { offsets.Add(stream.Position); Write($"{i + 1} 0 obj\n{objects[i]}\nendobj\n"); }
        long xref = stream.Position; Write($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (long offset in offsets) Write($"{offset:0000000000} 00000 n \n");
        Write($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
    }
}
