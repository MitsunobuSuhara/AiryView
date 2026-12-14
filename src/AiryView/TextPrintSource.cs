using System.Windows.Documents;
namespace AiryView;

// 印刷プレビューと印刷処理が使う文書の共通部分。PDFとテキストで同じ画面を使う。
public interface IPrintSource
{
    string Path { get; }
    int Count { get; }
    bool CanPrint { get; }
    double PrintPercent { get; set; }
    PrintMode LastPrintMode { get; set; }
    double PosterOverlap { get; set; }
    bool BookletRightBinding { get; set; }
    Size SizeMm(int index);
    BitmapSource Render(int index, int width, int height, bool lcdText = false);
    void DrawToPrinter(IntPtr dc, int index, int x, int y, int width, int height);
}

// テキストをA4縦のページへ割り付ける。描画はWPFのUIスレッドで行い、
// プレビューと印刷はPDFと同じ倍率・割付・用紙選択の処理を通す。
public sealed class TextPrintSource : IPrintSource
{
    internal const double PageWidthMm = 210, PageHeightMm = 297, MarginMm = 15;
    private const double DipPerMm = 96 / 25.4;
    private readonly System.Windows.Threading.Dispatcher dispatcher;
    private readonly DocumentPaginator paginator;
    private readonly FlowDocument document;
    public string Path { get; }
    public int Count { get; }
    public bool CanPrint => true;
    public double PrintPercent { get; set; } = 100;
    public PrintMode LastPrintMode { get; set; } = PrintMode.Scale;
    public double PosterOverlap { get; set; } = 5;
    public bool BookletRightBinding { get; set; }

    public TextPrintSource(string text, string path)
    {
        dispatcher = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        Path = path;
        document = LightweightTextRenderer.BuildPlain(text);
        document.Foreground = Brushes.Black;
        document.Background = Brushes.White;
        document.FontSize = 13;
        document.LineHeight = double.NaN;
        document.PageWidth = PageWidthMm * DipPerMm;
        document.PageHeight = PageHeightMm * DipPerMm;
        document.PagePadding = new Thickness(MarginMm * DipPerMm);
        document.ColumnWidth = double.PositiveInfinity;
        document.ColumnGap = 0;
        paginator = ((IDocumentPaginatorSource)document).DocumentPaginator;
        paginator.PageSize = new Size(document.PageWidth, document.PageHeight);
        paginator.ComputePageCount();
        Count = Math.Max(1, paginator.PageCount);
        if (Count > PdfSecurityLimits.MaxPages) throw new IOException("印刷するページ数が上限を超えています。");
    }

    private void CheckPage(int index) { if (index < 0 || index >= Count) throw new ArgumentOutOfRangeException(nameof(index)); }
    public Size SizeMm(int index) { CheckPage(index); return new Size(PageWidthMm, PageHeightMm); }

    public BitmapSource Render(int index, int width, int height, bool lcdText = false)
    {
        CheckPage(index);
        if (width <= 0 || height <= 0 || (long)width * height > 24_000_000) throw new ArgumentOutOfRangeException(nameof(width));
        // プレビュー・印刷は別スレッドから呼ぶため、文書を持つUIスレッドで描画する。
        return dispatcher.CheckAccess() ? RenderOnOwner(index, width, height) : dispatcher.Invoke(() => RenderOnOwner(index, width, height));
    }

    private BitmapSource RenderOnOwner(int index, int width, int height)
    {
        var root = new ContainerVisual();
        var paper = new DrawingVisual();
        using (var context = paper.RenderOpen()) context.DrawRectangle(Brushes.White, null, new Rect(0, 0, document.PageWidth, document.PageHeight));
        root.Children.Add(paper);
        using DocumentPage page = paginator.GetPage(index);
        root.Children.Add(page.Visual);
        root.Transform = new ScaleTransform(width / document.PageWidth, height / document.PageHeight);
        try
        {
            var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            target.Render(root);
            var converted = new FormatConvertedBitmap(target, PixelFormats.Bgr32, null, 0);
            converted.Freeze();
            return converted;
        }
        finally { root.Children.Clear(); }
    }

    public void DrawToPrinter(IntPtr dc, int index, int x, int y, int width, int height)
    {
        CheckPage(index);
        if (width <= 0 || height <= 0 || width > 100000 || height > 100000) throw new IOException("印刷サイズが不正です。");
        PrinterOutput.DrawBitmap(dc, x, y, width, height, (w, h) => Render(index, w, h));
    }
}
