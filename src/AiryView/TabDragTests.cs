using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Threading;

namespace AiryView;

internal static class TabDragTests
{
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(NativePoint point);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }

    // 実際のマウス入力を短時間使う。他のウィンドウを押さないよう、押す直前に対象を確認する。
    internal static async Task RunAsync()
    {
        Directory.CreateDirectory("artifacts/tab-drag-tests");
        var log = new List<string>();
        void Check(bool ok, string name)
        {
            log.Add((ok ? "OK " : "NG ") + name);
            File.WriteAllLines("artifacts/tab-drag-tests/results.txt", log);
            if (!ok) throw new InvalidOperationException(name);
        }
        var files = Enumerable.Range(1, 12).Select(i => Path.GetFullPath($"artifacts/tab-drag-tests/{(char)('A' + i - 1)}.txt")).ToArray();
        foreach (string file in files) File.WriteAllText(file, Path.GetFileNameWithoutExtension(file) + "の本文");
        var window = new MainWindow { Topmost = true, WindowState = WindowState.Normal, Width = 900, Height = 500, WindowStartupLocation = WindowStartupLocation.CenterScreen };
        window.Show();
        GetCursorPos(out var original);
        bool pressed = false;
        try
        {
            await window.OpenPathsAsync(files[..4]);
            await Settle(window);
            var tabs = (TabControl)window.FindName("Tabs");
            var scroller = (ScrollViewer)window.FindName("TabsScroller");
            var editor = (TextBox)window.FindName("TextEditor");
            string Order() => string.Concat(tabs.Items.Cast<TabItem>().Select(t => Path.GetFileNameWithoutExtension((string)t.ToolTip)));
            TabItem Tab(char name) => tabs.Items.Cast<TabItem>().First(t => Path.GetFileNameWithoutExtension((string)t.ToolTip) == name.ToString());
            Point Center(TabItem tab) => tab.TranslatePoint(new Point(18, tab.ActualHeight / 2), window);
            async Task Move(Point point)
            {
                var screen = window.PointToScreen(point);
                SetCursorPos((int)screen.X, (int)screen.Y);
                await Task.Delay(25);
            }
            async Task Press(Point point)
            {
                await Move(point);
                GetCursorPos(out var at);
                if (WindowFromPoint(at) != new System.Windows.Interop.WindowInteropHelper(window).Handle) throw new InvalidOperationException("テスト画面が前面にないため中止");
                mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero); pressed = true;
                await Task.Delay(80);
            }
            async Task Release() { mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero); pressed = false; await Task.Delay(80); await Settle(window); }
            async Task Drag(Point from, Point to)
            {
                await Press(from);
                for (int i = 1; i <= 10; i++) await Move(from + (to - from) * (i / 10.0));
            }

            Check(Order() == "ABCD", "開いた順に並ぶ");
            var d = Tab('D');
            editor.Text = "未保存の編集"; editor.CaretIndex = 3;
            window.DragTabTo(d, 0);
            Check(Order() == "DABC" && tabs.SelectedItem == d, "末尾のタブを先頭へ移しても選択を保つ");
            Check(editor.Text == "未保存の編集" && editor.CaretIndex == 3, "並べ替えで未保存の内容と編集位置を保つ");
            window.DragTabTo(d, tabs.ActualWidth);
            Check(Order() == "ABCD", "先頭のタブを末尾へ戻す");

            var end = Center(Tab('C'));
            await Drag(Center(Tab('A')), end);
            var a = Tab('A');
            Check(Order() == "BCAD", $"マウスでつかんだタブがドラッグ中に移動する（{Order()}）");
            double width = a.ActualWidth;
            await Task.Delay(200);
            Check(Math.Abs(Mouse.GetPosition(a).X - 18) < 2, "つかんだ位置のままタブがマウスに付いて動く");
            var chrome = (Border)a.Template.FindName("Chrome", a);
            Check(a.Effect != null && Panel.GetZIndex(a) > 0 && chrome.BorderBrush == window.FindResource("AiryAccent") && tabs.Cursor == Cursors.SizeWE, "ドラッグ中のタブを影・強調色の枠・左右矢印で示す");
            var normalTheme = ThemeManager.CurrentTheme;
            foreach (var theme in new[] { AppTheme.Modern, AppTheme.Classic })
            {
                ThemeManager.Apply(theme, window); await Settle(window);
                Save(window, $"artifacts/tab-drag-tests/dragging-{theme}.png");
            }
            ThemeManager.Apply(normalTheme, window); await Settle(window);
            await Release();
            Check(Order() == "BCAD" && !tabs.IsMouseCaptured, "離した位置で並び順が決まる");
            await Task.Delay(200);
            Check(a.Effect == null && Panel.GetZIndex(a) == 0 && chrome.BorderThickness.Left == 1 && tabs.Cursor == null && Math.Abs(a.ActualWidth - width) < 0.5 && a.RenderTransform.Value.IsIdentity, "離すと見た目が元に戻る");
            Check(tabs.SelectedItem == Tab('A') && editor.Text == "Aの本文", "移動したタブの内容を表示する");
            await Drag(Center(Tab('D')), Center(Tab('B')) + new Vector(-10, 200)); await Release();
            Check(Order() == "DBCA" && editor.Text == "未保存の編集", "左へドラッグし、タブ列の外へ下がっても続けられる");

            var c = Center(Tab('C')); await Press(c); await Move(c + new Vector(2, 0)); await Release();
            Check(Order() == "DBCA" && tabs.SelectedItem == Tab('C'), "クリックだけなら並びを変えずに切り替える");
            var close = Tab('B').TranslatePoint(new Point(Tab('B').ActualWidth - 20, Tab('B').ActualHeight / 2), window);
            await Drag(close, Center(Tab('A'))); await Release();
            Check(Order() == "DBCA", "閉じる×からのドラッグでは並べ替えない");
            await Press(close); await Release();
            Check(Order() == "DCA", "閉じる×のクリックは従来どおり");

            await window.OpenPathsAsync(files[4..]); await Settle(window);
            scroller.ScrollToHorizontalOffset(0); await Settle(window);
            Check(scroller.ScrollableWidth > 100, "タブがあふれる状態を用意");
            var edge = scroller.TranslatePoint(new Point(scroller.ViewportWidth - 6, 17), window);
            await Drag(Center(Tab('D')), edge);
            for (int i = 0; i < 100 && !Order().EndsWith('D'); i++) await Task.Delay(50);
            await Release();
            Check(Order() == "CAEFGHIJKLD", $"右端で自動スクロールして見えない末尾まで移動する（{Order()}）");
            double right = Tab('D').TranslatePoint(new Point(Tab('D').ActualWidth, 0), scroller).X;
            Check(scroller.HorizontalOffset > 0 && right <= scroller.ViewportWidth + 1, $"離したタブ全体が見える（右端{right:0}・表示幅{scroller.ViewportWidth:0}）");

            await window.OpenPathsAsync([Path.Combine(AppContext.BaseDirectory, "Samples", "print-check.pdf")]);
            await Settle(window); await window.RenderVisibleForTest(); await Settle(window);
            var pdf = (TabItem)tabs.SelectedItem;
            var viewer = (ScrollViewer)window.FindName("Viewer");
            viewer.ScrollToVerticalOffset(120); await Task.Delay(400); await Settle(window);
            int renders = window.PdfRenderCountForTest; double offset = viewer.VerticalOffset;
            window.DragTabTo(pdf, 0); await Task.Delay(400); await Settle(window);
            Check(tabs.Items.IndexOf(pdf) == 0 && tabs.SelectedItem == pdf, "PDFのタブを先頭へ移しても表示を保つ");
            Check(offset > 0 && viewer.VerticalOffset == offset && window.PdfRenderCountForTest == renders, "PDFの読む位置を保ち、ページを描き直さない");
        }
        finally
        {
            if (pressed) mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
            SetCursorPos(original.X, original.Y);
            // 確認用の未保存内容を保存し、終了確認を出さない。
            var tabs = (TabControl)window.FindName("Tabs");
            if (tabs.Items.Cast<TabItem>().FirstOrDefault(t => (string)t.ToolTip == files[3]) is { } edited)
            {
                tabs.SelectedItem = edited; await Settle(window);
                window.SaveTextToPathForTest(files[3]);
            }
            window.Close();
        }
    }

    private static void Save(Window window, string path)
    {
        var image = new RenderTargetBitmap((int)window.ActualWidth * 2, (int)window.ActualHeight * 2, 192, 192, PixelFormats.Pbgra32);
        image.Render(window);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(new CroppedBitmap(image, new Int32Rect(0, 0, image.PixelWidth, Math.Min(400, image.PixelHeight)))));
        using var stream = File.Create(path); encoder.Save(stream);
    }

    private static async Task Settle(Window window)
    {
        window.UpdateLayout();
        await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
    }
}
