using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace AiryView;

internal sealed partial class VisualEditorWindow
{
    // --shape-test はテスト用原稿だけを開き、図形の使用履歴はディスクに保存しない。
    internal static async Task TestShapesAsync()
    {
        string folder = System.IO.Path.GetFullPath("artifacts/shape-tests");
        Directory.CreateDirectory(folder);
        using var log = new StreamWriter(folder + "/results.txt") { AutoFlush = true };
        void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
            log.WriteLine("PASS " + message);
        }
        static void Save(BitmapSource image, string path)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var output = File.Create(path); encoder.Save(output);
        }
        static void Capture(FrameworkElement item, string path)
        {
            item.UpdateLayout();
            var image = new RenderTargetBitmap((int)Math.Ceiling(item.ActualWidth), (int)Math.Ceiling(item.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            image.Render(item);
            Save(image, path);
        }
        static Color Pixel(BitmapSource image, int x, int y)
        {
            byte[] pixel = new byte[4];
            new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
            return Color.FromArgb(pixel[3], pixel[2], pixel[1], pixel[0]);
        }

        var sheet = new VisualEditModel(null, 1040, 1040);
        int i = 0;
        foreach (var preset in ShapeNames.All)
        {
            Point start = new(10 + i % 13 * 80, 14 + i / 13 * 80);
            Point end = start + new Vector(60, 52);
            var stroke = preset.Kind is "curve" or "freeform" or "scribble"
                ? ShapeNames.Sample(preset.Kind).Select(p => start + new Vector(p.X * 2.8, p.Y * 2.8)).ToArray() : null;
            var mark = new EditMark(preset.Kind, start, end, preset.Kind is "verticalText" or "text" ? "文字" : "", Colors.Navy, preset.Kind == "text" ? 18 : 1.5,
                StrokePoints: stroke, Fill: preset.Closed ? Colors.LightBlue : null, LabelSize: 15);
            sheet.Add(mark);
            var layers = EditDrawing.PdfLayers(mark, 1040, 1040).ToArray();
            Check(layers.Length > 0 && layers.All(p => p.Geometry.IsFrozen && p.Geometry.GetArea() > 0),
                $"出力用パス {preset.Group} {preset.Name}");
            i++;
        }
        Check(ShapeNames.All.Length == 161 && ShapeNames.All.Select(m => m.Group).Distinct().Count() == 8, "ギャラリーは8分類・161項目");
        var image = sheet.Render(true);
        Save(image, folder + "/shapes.png");

        var blank = new VisualEditModel(null, 900, 640).Render(true);
        var window = new VisualEditorWindow(folder + "/blank.png", blank, 0, _ => Task.CompletedTask, _ => false);
        var edits = window.model!;
        Task Idle() => window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle).Task;
        void Press(Key key, ModifierKeys keys = ModifierKeys.None)
            => Check(window.ShapeKey(key, keys, window.surface), "図形のショートカット " + keys + " " + key);
        void CheckToolbar(VisualEditorWindow editor, string label)
        {
            editor.UpdateLayout();
            Button shapes = editor.gallery.Launcher, text = editor.toolButtons["文字"];
            Point Center(Button button) => button.TranslatePoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2), editor);
            var gap = Center(text).X - Center(shapes).X - (text.ActualWidth + shapes.ActualWidth) / 2;
            Check(shapes.IsVisible && text.IsVisible && gap is >= 0 and < 12 && Math.Abs(Center(shapes).Y - Center(text).Y) < 2,
                label + "で図形ボタンが文字（T）のすぐ左にある");
            Check(Math.Abs(Center(editor.selectButton).Y - Center(editor.saveButton).Y) < 2 &&
                Center(editor.selectButton).Y < Center(shapes).Y && editor.selectButton.ToolTip is string tip &&
                tip.Contains("輪郭") && tip.Contains("枠線"), label + "で選択と移動の矢印を上段に残し、つかむ位置を案内");
            editor.selectButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check(editor.selectMode && editor.insertion == null && editor.status.Text == SelectionHint,
                label + "で矢印を押すと選択モードの説明を表示");
        }
        try
        {
            window.Show(); await Idle();
            CheckToolbar(window, "画像編集");
            var gallery = window.gallery;
            gallery.Launcher.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await Idle();
            Check(gallery.IsOpen && gallery.ButtonsForTest.Count() == 161 &&
                gallery.ButtonsForTest.All(b => b.ActualWidth >= 25 && !string.IsNullOrWhiteSpace(b.ToolTip as string)), "実画面の全図形ボタンを配置");
            Check(ShapeNames.All.Where(p => p.Closed).All(p => window.NewShape(p, new(10, 20), new(80, 90)).Fill == null),
                "すべての閉じた図形は塗りつぶしなしで開始");
            Capture(gallery.Panel, folder + "/gallery.png");
            gallery.ButtonsForTest.Single(b => b.Tag is ShapePreset { Kind: "roundRect" }).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check(window.insertion?.Kind == "roundRect" && !gallery.IsOpen, "ギャラリーから角丸四角形を選択");
            window.CompleteInsert(new(250, 210), new(335, 263), ModifierKeys.Control | ModifierKeys.Shift);
            var editor = window.shapeEditor!;
            var mark = editor.Mark;
            Check(mark.Center == new Point(250, 210) && new Rect(mark.Start, mark.End).Size == new Size(170, 170)
                && window.selectMode && window.insertion == null && edits.Frame.Marks.Length == 1, "Ctrl+Shift で中心から正方形を挿入し自動選択");
            Check(editor.ResizeHandlesForTest.Count == 8 && editor.Children.OfType<Thumb>().Count() == 10, "サイズ8点と回転・調整点");
            Check(mark.Fill == null && window.HitShape(mark.Center) == -1 &&
                window.HitShape(new(mark.Start.X, mark.Center.Y)) == 0 && window.HitShape(mark.Start) == -1,
                "塗りつぶしなしの図形は輪郭だけで選択");
            Check(window.status.Text.Contains("輪郭"), "塗りなしの図形は輪郭をつかむように案内");
            Check(Pixel(edits.Render(), 250, 210) == Colors.White && Pixel(edits.Render(), 165, 210).R < 50,
                "画像で角丸四角形の内側は元の白を保ち、輪郭だけに色が付く");
            await Idle();
            Capture(window, folder + "/selection.png");
            Capture(editor.PaletteForTest, folder + "/palette.png");
            // 合成のドラッグイベントを実画面のつまみに送り、WPFの座標変換と配線も通す。
            var cursor = System.Windows.Forms.Cursor.Position;
            void DragGrip(Thumb thumb, Point to)
            {
                var from = thumb.PointToScreen(new Point(thumb.ActualWidth / 2, thumb.ActualHeight / 2));
                var destination = editor.PointToScreen(to);
                System.Windows.Forms.Cursor.Position = new((int)Math.Round(from.X), (int)Math.Round(from.Y));
                if (!thumb.CaptureMouse()) throw new InvalidOperationException("操作点をつかめませんでした。");
                try
                {
                    TestMouse.NotifyPosition(thumb);
                    var initial = Mouse.GetPosition(editor);
                    thumb.RaiseEvent(new DragStartedEventArgs(0, 0) { RoutedEvent = Thumb.DragStartedEvent });
                    System.Windows.Forms.Cursor.Position = new((int)Math.Round(destination.X), (int)Math.Round(destination.Y));
                    TestMouse.NotifyPosition(thumb);
                    var final = Mouse.GetPosition(editor);
                    File.AppendAllText(folder + "/drag.txt", $"from={initial} to={final} target={to}\n");
                    thumb.RaiseEvent(new DragDeltaEventArgs(final.X - initial.X, final.Y - initial.Y) { RoutedEvent = Thumb.DragDeltaEvent });
                    thumb.RaiseEvent(new DragCompletedEventArgs(0, 0, false) { RoutedEvent = Thumb.DragCompletedEvent });
                }
                finally { thumb.ReleaseMouseCapture(); }
            }
            try
            {
                var extras = editor.Children.OfType<Thumb>().Except(editor.ResizeHandlesForTest).ToArray();
                DragGrip(extras.Single(t => t.ToolTip!.ToString()!.StartsWith("左右")), mark.Center + new Vector(35, -50));
                Check(editor.Mark.Adjustment > .65, "黄色いひし形のドラッグ通知で角丸を調整");
                DragGrip(extras.Single(t => t.ToolTip!.ToString()!.StartsWith("回転")), mark.Center + new Vector(115, 0));
                Check(Math.Abs(editor.Mark.Rotation - 90) < 2, "回転ハンドルのドラッグ通知で右へ90度回転");
                window.ChangeHistory(false); window.ChangeHistory(false);
                Check(edits.Frame.Marks[0] == mark, "回転と形状変更を別々に取り消す");
                window.BeginShape(mark, 0); editor = window.shapeEditor!;
            }
            finally { System.Windows.Forms.Cursor.Position = cursor; }
            editor.ResizeForTest(3, new Vector(20, 12), fromCenter: true);
            Check(editor.Mark.Center == mark.Center && (editor.Mark.End - editor.Mark.Start) == new Vector(210, 170), "辺の中央で幅だけを中心から変更");
            editor.ResizeForTest(4, new Vector(42, 10), keepAspect: true);
            var vector = editor.Mark.End - editor.Mark.Start;
            Check(Math.Abs(vector.X / vector.Y - 210d / 170) < .001, "Shiftで縦横比を維持");
            editor.BeginRotation(editor.Mark.Center + new Vector(0, -90));
            editor.RotateTowards(editor.Mark.Center + new Vector(44, -80), true); editor.FinishRotation(false);
            Check(editor.Mark.Rotation == 30, "Shiftで15度単位に回転");
            editor.SetFill(Colors.ForestGreen);
            Check(window.status.Text.Contains("内側"), "色を塗った直後に移動の案内が切り替わる");
            Check(window.HitShape(editor.Mark.Center) == 0, "塗りつぶしを設定すると内側でも選択できる");
            Press(Key.F2);
            window.labelInput!.Text = "調査中";
            Press(Key.Enter, ModifierKeys.Control);
            Check(edits.Frame.Marks[0] is { Text: "調査中" } m && m.Fill == Colors.ForestGreen, "図形内の日本語と塗り色を確定");
            Press(Key.F2); window.labelInput!.Text = "取消";
            window.bold.IsChecked = true; Press(Key.Escape);
            Check(editor.Mark is { Text: "調査中", Bold: false }, "文字・書式を一緒に取り消し");
            var original = editor.Mark;
            Press(Key.Right, ModifierKeys.Shift);
            Check(edits.Frame.Marks[0].Center == original.Center + new Vector(10, 0), "Shiftと方向キーで10単位移動");
            Check(!window.ShapeKey(Key.Down, ModifierKeys.None, window.font), "フォント欄の方向キーは横取りしない");
            Press(Key.D, ModifierKeys.Control);
            Check(edits.Frame.Marks.Length == 2 && edits.Frame.Marks[1].Text == "調査中", "複製と書式の維持");
            Press(Key.X, ModifierKeys.Control); Press(Key.V, ModifierKeys.Control);
            Check(edits.Frame.Marks.Length == 2, "切り取り・貼り付け");
            var top = edits.Frame.Marks[1];
            window.ReorderShape(0);
            Check(edits.Frame.Marks[0] == top, "最背面へ移動");
            window.ChangeHistory(false); Check(edits.Frame.Marks[1] == top, "重なり順の取り消し");
            window.SelectAndMove(1, top.Center, 1, ModifierKeys.Control);
            window.MoveBody(top.Center + new Vector(230, 20)); window.EndBodyMove(false);
            Check(edits.Frame.Marks.Length == 3 && edits.Frame.Marks[1] == top, "Ctrlドラッグで元の図形を残して複製");
            window.CommitEdits();
            var last = edits.Frame.Marks[2];
            window.SelectAndMove(2, last.Center, 1, ModifierKeys.None);
            window.MoveBody(last.Center + new Vector(-100, 10)); window.EndBodyMove(true);
            Check(window.shapeEditor!.Mark == last && edits.Frame.Marks.Length == 3, "ドラッグ取消で元の位置と個数を保持");
            void Choose(string kind) => window.SetShapeTool(ShapeNames.All.Single(p => p.Kind == kind), false);
            Choose("star5"); window.CompleteInsert(new(898, 639), new(898, 639), ModifierKeys.None);
            Check(window.shapeEditor!.Mark.Fill == null && edits.Frame.Marks[0].Fill == Colors.ForestGreen,
                "色付き図形を編集した後もクリック挿入した次の星は塗りつぶしなし");
            Check(window.shapeEditor!.Mark.End.X <= 900 && window.shapeEditor.Mark.End.Y <= 640, "用紙の隅でもクリック挿入がはみ出さない");
            Choose("curve"); window.StartInsert(new(30, 430), 1); window.StartInsert(new(150, 400), 1);
            window.StartInsert(new(250, 500), 2);
            Check(edits.Frame.Marks[^1].StrokePoints?.Length == 3, "曲線を複数クリックとダブルクリックで入力");
            int count = edits.Frame.Marks.Length;
            Choose("verticalText"); window.CompleteInsert(new(610, 320), new(700, 530), ModifierKeys.None);
            Press(Key.Escape);
            Check(window.shapeEditor == null && edits.Frame.Marks.Length == count, "空の縦書き枠を取り消すと図形や履歴が残らない");
            Choose("verticalText"); window.CompleteInsert(new(610, 320), new(700, 530), ModifierKeys.None);
            window.labelInput!.Text = "縦書き"; Press(Key.Enter, ModifierKeys.Control);
            Check(EditDrawing.PdfLayers(edits.Frame.Marks[^1], 900, 640).Single().Geometry.Bounds.Height > 35, "縦書きを上から下に配置");
            Choose("text"); window.CompleteInsert(new(30, 20), new(30, 20), ModifierKeys.None);
            window.textEditor!.PlainText = "見出し"; window.CommitEdits();
            Check(edits.Frame.Marks[^1] is { Kind: "text", Text: "見出し" }, "テキストボックスをクリック挿入");
            window.BeginText(edits.Frame.Marks[^1].Start);
            Check(window.status.Text.Contains("枠線をドラッグ") && window.textEditor!.MoveEdgesUseSizeAllForTest,
                "追加済みの文字を選んだときは枠線で移動できると案内");
            window.CancelEdits();
            Check(window.status.Text == SelectionHint, "選択を解除しても新規追加の案内に戻らない");
            gallery.Open(); await Idle();
            Check(gallery.ButtonsForTest.First().Tag is ShapePreset { Kind: "text" }, "最近使用した図形を先頭に表示");
            Capture(gallery.Panel, folder + "/recent.png"); gallery.Close();
            var theme = ThemeManager.CurrentTheme;
            ThemeManager.Apply(AppTheme.Modern); gallery.Open(); await Idle();
            Capture(gallery.Panel, folder + "/modern.png"); gallery.Close();
            ThemeManager.Apply(AppTheme.Classic); gallery.Open(); await Idle();
            Capture(gallery.Panel, folder + "/classic.png"); gallery.Close();
            ThemeManager.Apply(theme);
            Save(edits.Render(true), folder + "/edited.png");
            Choose("rectangle"); window.CompleteInsert(new(50, 520), new(230, 610), ModifierKeys.None);
            var left = window.shapeEditor!.Mark;
            Choose("ellipse"); window.CompleteInsert(new(540, 530), new(700, 630), ModifierKeys.None);
            var right = window.shapeEditor!.Mark;
            Check(left.Fill == null && right.Fill == null, "従来の囲み線を図形メニューの長方形・楕円で描ける");
            Choose("elbowArrow"); window.CompleteInsert(new(229, 565), new(542, 581), ModifierKeys.None);
            var connected = window.shapeEditor!.Mark;
            Check(connected.StartLink?.Id == left.FigureId && connected.EndLink?.Id == right.FigureId,
                "カギ線の両端を別々の図形に接続");
            window.CommitEdits();
            int leftIndex = edits.Frame.Marks.Length - 3;
            window.BeginShape(left, leftIndex);
            Press(Key.Up, ModifierKeys.Shift);
            Check(edits.Frame.Marks[^1].Start == connected.Start + new Vector(0, -10) && edits.Frame.Marks[^1].End == connected.End,
                "図形と接続した端だけが一緒に動く");
            window.ChangeHistory(false);
            Check(edits.Frame.Marks[^1] == connected, "接続した図形と線を一度で元に戻す");
            edits.Replace(leftIndex, null);
            Check(edits.Frame.Marks[^1].StartLink == null && edits.Frame.Marks[^1].EndLink != null, "削除した側の接続だけを解除");
            edits.Undo();
            edits.Reorder(leftIndex, 0);
            edits.Replace(0, left with { Rotation = 90 });
            Check((edits.Frame.Marks[^1].Start - new Point(140, 655)).Length < .01, "重なり順を変えてから回転しても接続先を保持");
            window.SelectColorForTest(0); window.stroke.Text = "3";
            window.SelectToolForTest("ハイライト");
            window.methodButtons["フリーハンド"].RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check(window.IsFreehandTool && window.SelectedColorForTest == Colors.Yellow && window.stroke.Text == "14",
                "フリーハンドのハイライトを選ぶと黄色の太いペンになる");
            foreach (string kind in new[] { "arrow", "line", "rectangle", "ellipse" })
            {
                gallery.Launcher.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); await Idle();
                gallery.ButtonsForTest.Last(button => button.Tag is ShapePreset p && p.Kind == kind)
                    .RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                if (kind == "arrow")
                    Check(window.status.Text.Contains("起点を押す") && window.status.Text.Contains("先端の位置で離す"),
                        "図形メニューで矢印を選んだときに描く方向を案内する");
                window.CompleteInsert(new(10, 20), new(90, 40), ModifierKeys.None);
                var inserted = window.shapeEditor!.Mark;
                Check(inserted.Kind == kind && inserted.Start == new Point(10, 20) && inserted.End == new Point(90, 40)
                    && inserted.Fill == null && inserted.Color == Colors.Red && inserted.Size == 3 && !window.HighlightMethodVisibleForTest,
                    "図形メニューから挿入し、蛍光ペンの色と太さが残らない " + kind);
            }
            window.SelectToolForTest("ハイライト");
            Check(window.HighlightMethodVisibleForTest && window.IsFreehandTool && window.SelectedColorForTest == Colors.Yellow,
                "図形からハイライトに戻ると描画方法を再表示");
            window.SelectToolForTest("文字");
            Check(!window.HighlightMethodVisibleForTest && !window.selectMode && window.insertion == null && window.SelectedColorForTest == Colors.Red,
                "文字に戻るとハイライトと図形モードを終了");
        }
        finally { window.CancelEdits(); edits.MarkSaved(); window.Close(); }

        string pdfPath = folder + "/source.pdf";
        SelfTest.CreateFixture(pdfPath, 2);
        using var pdf = new PdfDocument(pdfPath);
        var pdfWindow = new VisualEditorWindow(pdf, 0, _ => Task.CompletedTask, _ => false);
        try
        {
            pdfWindow.Show();
            for (int n = 0; n < 100 && pdfWindow.model == null; n++) await Task.Delay(50);
            Check(pdfWindow.model != null, "PDF編集画面の準備");
            var initialTheme = ThemeManager.CurrentTheme;
            try
            {
                ThemeManager.Apply(AppTheme.Modern);
                await Idle();
                CheckToolbar(pdfWindow, "PDF書き込み");
                Capture(pdfWindow, folder + "/pdf-selection.png");
                double savedWidth = pdfWindow.Width;
                pdfWindow.Width = pdfWindow.MinWidth; await Idle();
                CheckToolbar(pdfWindow, "最小幅のPDF書き込み");
                pdfWindow.Width = savedWidth;
            }
            finally { ThemeManager.Apply(initialTheme); }
            pdfWindow.SetShapeTool(ShapeNames.All.Single(p => p.Kind == "rectangle"), false);
            pdfWindow.CompleteInsert(new(120, 120), new(320, 220), ModifierKeys.None);
            var outline = pdfWindow.shapeEditor!.Mark;
            Check(outline.Fill == null && EditDrawing.PdfLayers(outline, 595, 842).Single().Geometry.FillContains(outline.Center) == false,
                "PDF画面で挿入した長方形は輪郭だけを出力する");
            pdfWindow.ChangeHistory(false);
            pdfWindow.SetShapeTool(ShapeNames.All.Single(p => p.Kind == "freeform"), false);
            pdfWindow.StartInsert(new(90, 90), 1); pdfWindow.StartInsert(new(170, 130), 1);
            await pdfWindow.LoadPage(1);
            Check(pdfWindow.pages[0].Frame.Marks.Single().Kind == "freeform" && pdfWindow.model!.Frame.Marks.Length == 0 &&
                pdfWindow.freehandPoints.Count == 0 && pdfWindow.surface.PendingMark == null, "ページ移動で描きかけの線を元ページだけに確定");
        }
        finally { foreach (var m in pdfWindow.pages.Values) m.MarkSaved(); pdfWindow.Close(); }
        await SavePdfAsync(pdf, new Dictionary<int, VisualEditModel> { [0] = sheet }, folder + "/all-shapes.pdf");
        using (var all = new PdfDocument(folder + "/all-shapes.pdf"))
        {
            var rendered = all.Render(0, 1040, 1040);
            Save(rendered, folder + "/all-shapes-rendered.png");
            byte[] pixels = new byte[1040 * 1040 * 4];
            rendered.CopyPixels(pixels, 1040 * 4, 0);
            for (int n = 0; n < ShapeNames.All.Length; n++)
            {
                int blue = 0;
                for (int y = n / 13 * 80 + 8; y < n / 13 * 80 + 72; y++)
                    for (int x = n % 13 * 80 + 6; x < n % 13 * 80 + 74; x++)
                    {
                        int k = (y * 1040 + x) * 4;
                        if (pixels[k] - pixels[k + 2] > 30) blue++;
                    }
                Check(blue > 20, "PDF再読込 " + ShapeNames.All[n].Name);
            }
        }
        var page = new VisualEditModel(null, 595, 842);
        page.Add(new("donut", new(50, 120), new(240, 310), "", Colors.Navy, 4, Fill: Colors.RoyalBlue));
        page.Add(new("roundRect", new(80, 390), new(480, 530), "日本語", Colors.Navy, 4, Rotation: 25, Fill: Colors.ForestGreen, LabelSize: 42));
        page.Add(new("elbowBoth", new(60, 640), new(430, 780), "", Colors.Red, 3));
        page.SaveImage(folder + "/layers.png", "source.png");
        await SavePdfAsync(pdf, new Dictionary<int, VisualEditModel> { [0] = page }, folder + "/result.pdf");
        using var saved = new PdfDocument(folder + "/result.pdf");
        var raster = saved.Render(0, 595, 842);
        Save(raster, folder + "/result.png");
        var paper = pdf.Render(0, 595, 842);
        Check(Pixel(raster, 145, 215) == Pixel(paper, 145, 215) && Pixel(raster, 81, 215).B > 200 && Pixel(raster, 81, 215).R < 110,
            "PDF再読込でドーナツの穴と塗りを確認");
        var sample = page.Render(true);
        int colored = 0, difference = 0, letters = 0;
        for (int y = 340; y < 580; y += 3)
            for (int x = 70; x < 490; x += 3)
            {
                Color a = Pixel(sample, x, y), b = Pixel(raster, x, y);
                if (a.R < 70 && a.G > 85) { colored++; if (b.R > 100 || b.G < 65) difference++; }
                if (x is > 225 and < 335 && y is > 440 and < 480 && a.R > 230 && b.R > 230) letters++;
            }
        Check(colored > 3000 && difference < colored * .02 && letters > 15, "PDF再読込で回転・塗りと白抜き文字を画像に照合");
        Check(Pixel(raster, 245, 710).R > 190 && Pixel(raster, 245, 710).G < 100, "PDF再読込でカギ線の曲がり位置を確認");
    }
}
