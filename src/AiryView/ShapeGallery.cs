using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using IconPath = System.Windows.Shapes.Path;

namespace AiryView;

internal static class ShapeNames
{
    private static readonly ShapePreset[] Lines =
    [
        new("line", "直線", "線", false), new("arrow", "矢印", "線", false), new("doubleArrow", "双方向矢印", "線", false),
        new("elbow", "カギ線コネクタ", "線", false), new("elbowArrow", "カギ線矢印", "線", false), new("elbowBoth", "カギ線双方向矢印", "線", false),
        new("curved", "曲線コネクタ", "線", false), new("curvedArrow", "曲線矢印", "線", false), new("curvedBoth", "曲線双方向矢印", "線", false),
        new("curve", "曲線", "線", false), new("freeform", "フリーフォーム", "線", false), new("scribble", "フリーハンド", "線", false)
    ];
    private static readonly ShapePreset[] Boxes = [new("text", "横書きテキスト ボックス", "基本図形", false), new("verticalText", "縦書きテキスト ボックス", "基本図形")];
    internal static readonly ShapePreset[] All = [.. Lines, .. ShapeCatalog.All, .. Boxes];
    private static readonly Dictionary<string, ShapePreset> ByKind = All.ToDictionary(p => p.Kind);
    internal static bool IsFigure(string kind) => ByKind.TryGetValue(kind, out var p) && p.Group != "線" && kind != "text";
    internal static bool CanFill(string kind) => ByKind.TryGetValue(kind, out var p) && p.Closed;
    internal static string Label(string kind) => ByKind.TryGetValue(kind, out var p) ? p.Name : "ハイライト";
    internal static bool IsConnector(string kind) => kind is "doubleArrow" or "elbow" or "elbowArrow" or "elbowBoth" or "curved" or "curvedArrow" or "curvedBoth";
    internal static Point[] Sample(string kind) => kind switch
    {
        "curve" => [new(1, 13), new(8, 2), new(16, 17), new(21, 13)],
        "freeform" => [new(2, 17), new(2, 8), new(10, 1), new(18, 1), new(14, 9), new(21, 12), new(21, 17), new(2, 17)],
        _ => [new(4, 1), new(1, 9), new(4, 13), new(15, 9), new(19, 3), new(11, 4), new(5, 13), new(7, 18), new(20, 15)]
    };

    private static readonly string RecentFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AiryView", "recent-shapes.txt");
    private static List<string>? recent;
    internal static IEnumerable<ShapePreset> Recent
    {
        get
        {
            if (recent == null)
            {
                recent = [];
                if (!MainWindow.SuppressRecentFilesForTest)
                {
                    try { recent.AddRange(File.ReadLines(RecentFile).Take(12).Where(ByKind.ContainsKey).Distinct()); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
            }
            return recent.Select(key => ByKind[key]);
        }
    }
    internal static void Remember(string kind)
    {
        if (!ByKind.ContainsKey(kind)) return;
        recent = Recent.Select(p => p.Kind).Prepend(kind).Distinct().Take(12).ToList();
        if (MainWindow.SuppressRecentFilesForTest) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(RecentFile)!);
            File.WriteAllLines(RecentFile, recent);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

internal sealed class ShapeGallery
{
    private readonly Popup popup;
    private readonly StackPanel sections = new();
    private readonly ScrollViewer scroller;
    private readonly Action<ShapePreset> insert;
    internal Button Launcher { get; } = new() { Height = 36, Padding = new Thickness(9, 2, 9, 2), ToolTip = "図形の挿入" };
    internal FrameworkElement Panel => (FrameworkElement)popup.Child;
    internal bool IsOpen => popup.IsOpen;
    internal IEnumerable<Button> ButtonsForTest => sections.Children.OfType<WrapPanel>().SelectMany(row => row.Children.OfType<Button>());
    internal void Close() => popup.IsOpen = false;

    internal ShapeGallery(Action<ShapePreset> insert)
    {
        this.insert = insert;
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        var symbol = new IconPath { Data = Geometry.Parse("M1,1 H13 V5 M1,1 V13 H5 M18,12 A6,6 0 1 1 6,12 A6,6 0 1 1 18,12 Z"), StrokeThickness = 1.5, VerticalAlignment = VerticalAlignment.Center };
        symbol.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "AiryAccent");
        header.Children.Add(symbol);
        header.Children.Add(new TextBlock { Text = "図形", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 7, 0) });
        var chevron = new IconPath { Data = Geometry.Parse("M0,0 L4,4 8,0"), StrokeThickness = 1.5, VerticalAlignment = VerticalAlignment.Center };
        chevron.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "AiryInkSecondary");
        header.Children.Add(chevron);
        Launcher.Content = header;
        AutomationProperties.SetName(Launcher, "図形の挿入");
        scroller = new ScrollViewer { Content = sections, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        var card = new Border { Child = scroller, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1), Padding = new Thickness(8, 4, 4, 8), Width = 373 };
        card.SetResourceReference(Border.BackgroundProperty, "AiryPopupBackground");
        card.SetResourceReference(Border.BorderBrushProperty, "AiryStroke");
        popup = new Popup { PlacementTarget = Launcher, Placement = PlacementMode.Bottom, VerticalOffset = 3, Child = card, StaysOpen = false, AllowsTransparency = true };
        Launcher.Click += (_, _) => Open();
        card.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { Close(); Launcher.Focus(); e.Handled = true; }
        };
        KeyboardNavigation.SetDirectionalNavigation(card, KeyboardNavigationMode.Contained);
        KeyboardNavigation.SetTabNavigation(card, KeyboardNavigationMode.Cycle);
    }

    internal void Open()
    {
        sections.Children.Clear();
        if (ShapeNames.Recent.Any()) AddSection("最近使用した図形", ShapeNames.Recent);
        foreach (var group in ShapeNames.All.GroupBy(p => p.Group))
            AddSection(group.Key, group.OrderByDescending(p => p.Kind is "text" or "verticalText"));
        Point anchor = Launcher.PointToScreen(new Point());
        var screen = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point((int)anchor.X, (int)anchor.Y));
        double available = screen.WorkingArea.Height / VisualTreeHelper.GetDpi(Launcher).DpiScaleY;
        scroller.MaxHeight = Math.Max(160, Math.Min(870, available - 160));
        scroller.ScrollToTop();
        popup.IsOpen = true;
        sections.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }

    private void AddSection(string title, IEnumerable<ShapePreset> items)
    {
        var label = new TextBlock { Text = title, FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(5, 6, 0, 4) };
        label.SetResourceReference(TextBlock.ForegroundProperty, "AiryInk");
        var border = new Border { Child = label, BorderThickness = new Thickness(0, sections.Children.Count > 0 ? 1 : 0, 0, 0), Margin = new Thickness(1, 0, 5, 0) };
        border.SetResourceReference(Border.BorderBrushProperty, "AiryStroke");
        sections.Children.Add(border);
        var row = new WrapPanel { Margin = new Thickness(0, 0, 0, 5), Width = 336, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var item in items)
        {
            var button = new Button { Content = Icon(item), ToolTip = item.Name, Tag = item, Height = 27, MinHeight = 0, Width = 28, Margin = default, Padding = default,
                Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(button, item.Name);
            ToolTipService.SetInitialShowDelay(button, 250);
            button.Click += (_, _) => { Close(); insert(item); };
            row.Children.Add(button);
        }
        sections.Children.Add(row);
    }

    private static FrameworkElement Icon(ShapePreset item)
    {
        var path = new IconPath { Width = 20, Height = 19, Stretch = Stretch.Uniform, StrokeThickness = 1.25, StrokeLineJoin = PenLineJoin.Round };
        if (item.Group == "線")
        {
            var points = item.Kind is "curve" or "freeform" or "scribble" ? ShapeNames.Sample(item.Kind) : null;
            path.Data = EditDrawing.ShapeGeometry(new(item.Kind, new(1, 1), new(22, 19), "", Colors.Black, 1.5, StrokePoints: points));
            path.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "AiryIconStroke");
        }
        else
        {
            bool narrow = item.Kind is "leftBracket" or "rightBracket" or "leftBrace" or "rightBrace";
            bool wide = item.Group is "四角形" or "フローチャート" || item.Kind is "ellipse" or "leftRightArrow" or "rightArrow" or "leftArrow";
            path.Data = item.Kind switch
            {
                "text" => Geometry.Parse("M0,1 H21 V17 H0 Z M6,14 L10.5,4 L15,14 M8,10 H13"),
                "verticalText" => Geometry.Parse("M2,0 H18 V20 H2 Z M6,9 L10,3 L14,9 M8,7 H12 M10,11 V17 M7,14 L10,17 L13,14"),
                _ => ShapeCatalog.Create(item.Kind, new Rect(0, 0, narrow ? 7 : 20, wide ? 15 : 19))
            };
            path.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "AiryIconStroke");
            if (item.Kind.StartsWith("callout", StringComparison.Ordinal) || item.Kind.StartsWith("accentCallout", StringComparison.Ordinal))
                path.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "AiryStroke");
        }
        string? count = item.Kind switch
        {
            "heptagon" => "7", "octagon" => "8", "decagon" => "10", "dodecagon" => "12",
            "star8" or "star10" or "star12" or "star16" or "star24" or "star32" => item.Kind[4..],
            _ => null
        };
        if (count == null) return path;
        var grid = new Grid();
        grid.Children.Add(path);
        var number = new TextBlock { Text = count, FontFamily = new FontFamily("Segoe UI"), FontSize = 8, FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        number.SetResourceReference(TextBlock.ForegroundProperty, "AiryIconStroke");
        grid.Children.Add(number);
        return grid;
    }
}
