using System.Windows.Controls.Primitives;
using System.Windows.Media.Imaging;

namespace AiryView;

internal static class PagePreviewTests
{
    internal static async Task RunAsync(string path)
    {
        string settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AiryView", "window.json");
        string? before = File.Exists(settings) ? File.ReadAllText(settings) : null;
        var originalTheme = ThemeManager.CurrentTheme;
        var main = new MainWindow();
        try
        {
            main.Show(); main.WindowState = WindowState.Normal; main.Width = 1180; main.Height = 840;
            Directory.CreateDirectory("artifacts/page-preview-tests");
            string other = Path.GetFullPath("artifacts/page-preview-tests/other.pdf");
            File.Copy(path, other, true);
            await main.OpenPathsAsync([other, path]); ThemeManager.Apply(AppTheme.Modern);
            if (main.SaveCurrentPdfForTest(other)) throw new Exception("別タブのPDFに上書きできた");
            var tabs = (TabControl)main.FindName("Tabs");
            var background = (TabItem)tabs.Items[0];
            var pageImage = (Image)((Grid)((Panel)main.FindName("PagesHost")).Children[0]).Children[0];
            pageImage.Source = null;
            var rendering = main.RenderVisibleForTest();
            ((StackPanel)background.Header).Children.OfType<Button>().Single().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await rendering;
            if (pageImage.Source == null) throw new Exception("別のタブを閉じたことで描画が中断された");
            main.TogglePagePreviewForTest();
            for (int i = 0; i < 600 && main.PagePreviewCountForTest < 3; i++) await Task.Delay(50);
            var items = (StackPanel)main.FindName("PagePreviewItems");
            if (items.Children.Count < 3) throw new Exception("複数ページのサムネイルが揃わない");
            var button = (Button)items.Children[2];
            var image = (Image)((StackPanel)button.Content).Children[0];
            var bitmap = (BitmapSource)image.Source;
            if (bitmap.PixelWidth < 600 || image.MaxWidth <= 150) throw new Exception("サムネイルの解像度・表示幅が不足");
            var sidebar = (Border)main.FindName("PagePreviewSidebar");
            var resize = Find<Thumb>(sidebar).First(thumb => thumb.Width == 8);
            resize.RaiseEvent(new DragDeltaEventArgs(140, 0)); main.UpdateLayout();
            if (sidebar.Width != 400 || image.MaxWidth != 344) throw new Exception("一覧幅と画像サイズが追従しない");
            main.ClickPagePreviewForTest(2);
            if (main.CurrentPdfPageForTest != 2) throw new Exception("ページ移動が失敗");
            var tip = (ToolTip)image.ToolTip; tip.IsOpen = true; await Task.Delay(150); main.UpdateLayout();
            if (!tip.IsOpen || Find<Image>(tip).First().Source != image.Source) throw new Exception("鮮明な拡大画像を表示できない");
            Capture(main, "sidebar"); Capture(tip, "hover"); tip.IsOpen = false;
            ((Button)main.FindName("RotationControls")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (!main.SaveCurrentPdfForTest("artifacts/page-preview-tests/rotated.pdf")) throw new Exception("回転後の保存が失敗");
            for (int i = 0; i < 600 && main.PagePreviewCountForTest < 3; i++) await Task.Delay(50);
            var rotatedImage = (Image)((StackPanel)((Button)items.Children[2]).Content).Children[0];
            var rotated = (BitmapSource)rotatedImage.Source;
            if (rotated == bitmap || Math.Sign(rotated.PixelWidth - rotated.PixelHeight) != -Math.Sign(bitmap.PixelWidth - bitmap.PixelHeight)
                || ((StackPanel)((ToolTip)rotatedImage.ToolTip).Content).Children.OfType<Image>().Single().Source != rotated)
                throw new Exception("回転後の一覧・拡大画像が旧向きのまま");
            rotatedImage.BringIntoView();
            await main.RenderVisibleForTest();
            await main.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var rotatedPage = (Image)((Grid)((Panel)main.FindName("PagesHost")).Children[2]).Children[0];
            if (rotatedPage.Source is not BitmapSource page
                || Math.Sign(page.PixelWidth - page.PixelHeight) != Math.Sign(rotated.PixelWidth - rotated.PixelHeight))
                throw new Exception("回転後の本文と縮小一覧が一致しない");
            Capture(main, "rotated");
            main.TogglePagePreviewForTest();
            if (main.PagePreviewVisibleForTest) throw new Exception("一覧が閉じない");
            File.WriteAllLines("artifacts/page-preview-test-results.txt",
                ["PASS: 別タブのPDFへの上書きを防止", "PASS: 別タブを閉じても描画を継続",
                 "PASS: 高解像度・幅変更・ページ移動・拡大表示・一覧終了", "PASS: 回転後に縮小一覧と拡大画像も更新"]);
        }
        finally
        {
            main.Close(); ThemeManager.Apply(originalTheme);
            if (before != null) File.WriteAllText(settings, before); else if (File.Exists(settings)) File.Delete(settings);
        }
    }
    private static IEnumerable<T> Find<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) yield return match;
            foreach (var nested in Find<T>(child)) yield return nested;
        }
    }
    private static void Capture(FrameworkElement element, string name)
    {
        var bitmap = new RenderTargetBitmap((int)element.ActualWidth, (int)element.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create($"artifacts/page-preview-tests/{name}.png"); encoder.Save(stream);
    }
}
