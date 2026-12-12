using System.Globalization;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media.Effects;
using System.Windows.Automation;
using ShapePath = System.Windows.Shapes.Path;
using Microsoft.Win32;

namespace AiryView;

internal sealed class ToolIconConverter : IValueConverter
{
    internal static Geometry For(string name) => name switch
    {
        "文字" => Geometry.Parse("M 4,2 L 16,2 Q 18,2 18,4 L 18,16 Q 18,18 16,18 L 4,18 Q 2,18 2,16 L 2,4 Q 2,2 4,2 Z M 5,6 L 15,6 M 10,6 L 10,14"),
        "矢印" => Geometry.Parse("M 3,16 L 16,3 M 9,3 L 16,3 L 16,10"),
        "線" => Geometry.Parse("M 3,17 L 17,3"),
        "四角形" => Geometry.Parse("M 3,4 H 17 V 16 H 3 Z"),
        "円・楕円" => Geometry.Parse("M 2,10 A 8,6 0 1 1 18,10 A 8,6 0 1 1 2,10 Z"),
        "ハイライト" => Geometry.Parse("M 7,13 L 12,4 L 16,6 L 11,15 Z M 7,13 L 11,15 L 9,18 L 4,18 Z M 3,19 L 18,19"),
        "範囲指定" => Geometry.Parse("M 2,2 L 7,2 M 13,2 L 18,2 L 18,7 M 18,13 L 18,18 L 13,18 M 7,18 L 2,18 L 2,13 M 2,7 L 2,2 M 7,7 L 13,7 L 13,13 L 7,13 Z"),
        "フリーハンド" => Geometry.Parse("M 2,15 C 4,4 7,18 10,10 C 12,3 15,16 18,5 M 15,4 L 18,5 L 17,8"),
        _ => Geometry.Empty
    };
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => For(value as string ?? "");
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

internal sealed class EditSurface : Canvas
{
    internal int EditingMarkIndex = -1;
    internal InlineShapeEditor? PreviewShape;
    internal Point[] ConnectionPoints = [];
    internal EditFrame? Frame;
    internal BitmapSource? BackgroundImage;
    internal EditMark? PendingMark;
    internal Rect? PendingTextBox;
    internal Rect? CropRect;
    internal string? CropSizeText;
    internal double CropHandleUnit = 1;
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (Frame == null) return;
        dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, Width, Height));
        var marks = PreviewShape == null
            ? Frame.Marks.Where((_, index) => index != EditingMarkIndex)
            : Frame.Marks.Select((mark, index) => index == EditingMarkIndex ? PreviewShape.Mark : mark.Follow(PreviewShape.Mark.FigureId, PreviewShape.Mark));
        EditDrawing.Draw(dc, Frame.Image ?? BackgroundImage, Width, Height, marks);
        if (PendingMark != null) EditDrawing.DrawMark(dc, PendingMark);
        foreach (Point point in ConnectionPoints)
        {
            bool attached = PendingMark is { } line && (line.Start == point || line.End == point);
            dc.DrawEllipse(attached ? Brushes.DodgerBlue : Brushes.White, new Pen(Brushes.DodgerBlue, 1.5 * CropHandleUnit), point, 4 * CropHandleUnit, 4 * CropHandleUnit);
        }
        if (PendingTextBox is { } textBox)
            dc.DrawRectangle(null, new Pen(Brushes.DodgerBlue, CropHandleUnit) { DashStyle = DashStyles.Dash }, textBox);
        if (PendingMark is { Kind: "arrow" } arrow)
        {
            // 描画中だけ起点を示す。保存する矢印には目印を含めない。
            dc.DrawEllipse(Brushes.Transparent, new Pen(Brushes.DodgerBlue, 1.2 * CropHandleUnit), arrow.Start, 6 * CropHandleUnit, 6 * CropHandleUnit);
            var label = new FormattedText("起点", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface("Yu Gothic UI"), 11 * CropHandleUnit, Brushes.RoyalBlue, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            var point = new Point(Math.Clamp(arrow.Start.X + 9 * CropHandleUnit, 0, Math.Max(0, Width - label.Width)),
                Math.Clamp(arrow.Start.Y + 9 * CropHandleUnit, 0, Math.Max(0, Height - label.Height)));
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)), null, new Rect(point, new Size(label.Width, label.Height)));
            dc.DrawText(label, point);
        }
        if (CropRect is { } crop)
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(35, 0, 100, 255)), new Pen(Brushes.DodgerBlue, 2 * CropHandleUnit) { DashStyle = DashStyles.Dash }, crop);
            foreach (Point corner in new[] { crop.TopLeft, crop.TopRight, crop.BottomRight, crop.BottomLeft })
                dc.DrawRectangle(Brushes.White, new Pen(Brushes.DodgerBlue, CropHandleUnit), new Rect(corner.X - 5 * CropHandleUnit, corner.Y - 5 * CropHandleUnit, 10 * CropHandleUnit, 10 * CropHandleUnit));
            if (!string.IsNullOrEmpty(CropSizeText))
            {
                var label = new FormattedText(CropSizeText, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    new Typeface("Yu Gothic UI"), 12 * CropHandleUnit, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                double x = Math.Clamp(crop.Left, 0, Math.Max(0, Width - label.Width - 12 * CropHandleUnit));
                double y = Math.Clamp(crop.Top + 7 * CropHandleUnit, 0, Math.Max(0, Height - label.Height - 8 * CropHandleUnit));
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(225, 29, 41, 57)), null,
                    new Rect(x, y, label.Width + 12 * CropHandleUnit, label.Height + 8 * CropHandleUnit), 5 * CropHandleUnit, 5 * CropHandleUnit);
                dc.DrawText(label, new Point(x + 6 * CropHandleUnit, y + 4 * CropHandleUnit));
            }
        }
    }
}

// 閲覧中は生成しない。PDFも編集中の1ページだけをプレビューに保持する。
internal sealed partial class VisualEditorWindow : Window
{
    internal static int CreatedCount { get; private set; }
    private readonly PdfDocument? pdf;
    private readonly string source;
    private readonly Func<string, Task> open;
    private readonly Func<string, bool> isOpen;
    private readonly Dictionary<int, VisualEditModel> pages = [];
    private VisualEditModel? model;
    private int page;
    private bool busy, sizing, syncingFormat;
    private double zoom = 1;
    private Point? drag;
    private bool textBoxDrag;
    private bool cropMode;
    private Rect? cropSelection;
    private Rect cropAtDragStart;
    private int cropHandle;
    private InlineTextEditor? textEditor;
    private InlineShapeEditor? shapeEditor;
    private readonly List<Point> freehandPoints = [];
    private readonly Dictionary<int, IReadOnlyList<PdfTextCharacter>> highlightCharacters = new();
    private string ToolName => tool.SelectedItem as string == "ハイライト" ? highlightMethod.SelectedItem as string ?? "範囲指定" : tool.SelectedItem as string ?? "文字";
    private bool IsCropTool => cropMode;
    private bool IsRangeHighlightTool => ToolName == "範囲指定";
    private bool IsFreehandTool => ToolName == "フリーハンド";
    private int editingIndex = -1;
    private readonly StackPanel controls = new();
    private readonly StackPanel strokeFieldGroup;
    private readonly EditSurface surface = new() { Focusable = true, ClipToBounds = true };
    private readonly ScrollViewer viewer = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly ComboBox tool = new() { Visibility = Visibility.Collapsed, SelectedIndex = 0 };
    private readonly ComboBox highlightMethod = new() { Visibility = Visibility.Collapsed };
    private readonly Dictionary<string, Button> toolButtons = [];
    private readonly Dictionary<string, Button> methodButtons = [];
    private readonly WrapPanel methodStrip = new() { Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox color = new() { Visibility = Visibility.Collapsed, SelectedIndex = 1 };
    private readonly Border colorSwatch = new() { Width = 22, Height = 22, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(3) };
    private readonly Button colorPicker = new() { Width = 46, Height = 36, Margin = new Thickness(3), Padding = new Thickness(4), ToolTip = "描画色" };
    private EditorColorPalette colorPalette = null!;
    private readonly ComboBox font = new() { Width = 150, Margin = new Thickness(3), ToolTip = "文字のフォント" };
    private readonly ToggleButton bold = new() { Content = "B", ToolTip = "太字", Width = 40, Height = 36, Margin = new Thickness(3), FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox fontSize = Field("24"), stroke = Field("3"), width = Field("1"), height = Field("1");
    private readonly CheckBox aspect = new() { Content = "比率", IsChecked = true, ToolTip = "縦横比を保つ", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6) };
    private readonly TextBlock status = new() { Margin = new Thickness(10), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock centimeters = new() { Margin = new Thickness(10, 0, 10, 5), FontSize = 12 };
    private readonly TextBlock pageLabel = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8) };
    private readonly TextBlock drawingHint = new() { Text = "文字はドラッグで枠を作って入力", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4) };
    private Button undo = null!, redo = null!, saveButton = null!;
    private Button cropButton = null!;
    private readonly Button? resizeButton;
    private Popup? cropPopup;
    private TextBlock? cropPopupSize;
    private static TextBox Field(string value) => new() { Text = value, Width = 60, Margin = new Thickness(4), VerticalContentAlignment = VerticalAlignment.Center };
    private static Button Iconize(Button button, string name, string geometry)
    {
        button.Content = new ShapePath { Data = Geometry.Parse(geometry), Width = 19, Height = 19,
            StrokeThickness = 1.8, Fill = Brushes.Transparent, StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round, Stretch = Stretch.Uniform };
        ((ShapePath)button.Content).SetResourceReference(ShapePath.StrokeProperty, "AiryIconStroke");
        button.Width = 40; button.Height = 36; button.MinWidth = 0; button.MinHeight = 0;
        button.Padding = new Thickness(7); button.Margin = new Thickness(3);
        button.ToolTip = name; AutomationProperties.SetName(button, name);
        return button;
    }
    private static string CommandIcon(string name) => name switch
    {
        "別名で保存" => "M3,2 H15 L18,5 V18 H2 V2 Z M5,2 V8 H14 V2 M5,18 V11 H15 V18",
        "元に戻す" => "M8,4 L3,9 L8,14 M3,9 H12 C16,9 18,12 18,16",
        "やり直す" => "M12,4 L17,9 L12,14 M17,9 H8 C4,9 2,12 2,16",
        "全体表示" => "M2,7 V2 H7 M13,2 H18 V7 M18,13 V18 H13 M7,18 H2 V13",
        "前のページ" => "M14,3 L7,10 L14,17",
        "次のページ" => "M6,3 L13,10 L6,17",
        "切り抜き" => "M3,5 H15 V17 M5,3 V15 H17 M8,8 H12 V12 H8 Z",
        "時計回りに90°" => "M16,9 A7,7 0 1 1 9,3 M16,9 L16,3 M16,9 L10,9",
        "サイズ変更" => "M8,2 H2 V8 M12,2 H18 V8 M2,12 V18 H8 M18,12 V18 H12 M5,5 L15,15 M12,15 H15 V12",
        _ => Geometry.Empty.ToString()
    };
    private Button ToolButton(Panel panel, string name, bool method = false)
    {
        var button = Iconize(new Button(), name, ToolIconConverter.For(name).ToString(CultureInfo.InvariantCulture));
        button.Click += (_, _) =>
        {
            if (selectMode || insertion != null || cropMode) SetShapeTool(null, false);
            if (method) highlightMethod.SelectedItem = name; else tool.SelectedItem = name;
            UpdateDrawingHint(); UpdateToolButtons();
        };
        (method ? methodButtons : toolButtons)[name] = button;
        panel.Children.Add(button);
        return button;
    }
    private void UpdateToolButtons()
    {
        bool quick = !selectMode && insertion == null && !cropMode;
        methodStrip.Visibility = quick && tool.SelectedItem as string == "ハイライト" ? Visibility.Visible : Visibility.Collapsed;
        Select(selectButton, selectMode);
        Select(gallery.Launcher, insertion != null);
        foreach (var pair in toolButtons) Select(pair.Value, quick && pair.Key == tool.SelectedItem as string);
        foreach (var pair in methodButtons) Select(pair.Value, pair.Key == highlightMethod.SelectedItem as string);
        static void Select(Button button, bool selected)
        {
            button.SetResourceReference(Control.BorderBrushProperty, selected ? "AiryAccent" : "AiryStroke");
            button.BorderThickness = new Thickness(selected ? 2 : 1);
            AutomationProperties.SetHelpText(button, selected ? "選択中" : "");
        }
    }
    private static DataTemplate ToolTemplate(double width)
    {
        var row = new FrameworkElementFactory(typeof(DockPanel)); row.SetValue(FrameworkElement.WidthProperty, width);
        var icon = new FrameworkElementFactory(typeof(ShapePath));
        icon.SetValue(DockPanel.DockProperty, Dock.Right); icon.SetValue(FrameworkElement.WidthProperty, 20.0); icon.SetValue(FrameworkElement.HeightProperty, 20.0);
        icon.SetValue(FrameworkElement.MarginProperty, new Thickness(4, 0, 9, 0)); icon.SetResourceReference(ShapePath.StrokeProperty, "AiryIconStroke");
        icon.SetValue(ShapePath.StrokeThicknessProperty, 1.7); icon.SetValue(ShapePath.StretchProperty, Stretch.None);
        icon.SetBinding(ShapePath.DataProperty, new Binding { Converter = new ToolIconConverter() }); row.AppendChild(icon);
        var label = new FrameworkElementFactory(typeof(TextBlock)); label.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        label.SetBinding(TextBlock.TextProperty, new Binding()); row.AppendChild(label);
        return new DataTemplate { VisualTree = row };
    }
    private static void Label(Panel panel, string value) => panel.Children.Add(new TextBlock { Text = value, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4) });
    private static StackPanel LabeledField(string label, FrameworkElement editor, string unit)
    {
        // WrapPanelには一組として渡し、項目名だけを前の行に残さない。
        var group = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        Label(group, label);
        group.Children.Add(editor);
        Label(group, unit);
        return group;
    }
    private Button Button(Panel panel, string label, Action action, bool commitFirst = true)
    {
        var button = new Button { Content = label, Padding = new Thickness(9, 5, 9, 5), Margin = new Thickness(3) };
        button.Click += (_, _) => { try { if (commitFirst) CommitEdits(); action(); } catch (Exception ex) { ShowError(ex); } };
        panel.Children.Add(button); return button;
    }
    private Button AsyncButton(Panel panel, string label, Func<Task> action)
    {
        var button = new Button { Content = label, Padding = new Thickness(9, 5, 9, 5), Margin = new Thickness(3) };
        button.Click += async (_, _) => { try { CommitEdits(); await action(); } catch (Exception ex) { ShowError(ex); } };
        panel.Children.Add(button); return button;
    }
    private VisualEditorWindow(string source, bool isPdf, Func<string, Task> open, Func<string, bool> isOpen)
    {
        CreatedCount++; this.source = source; this.open = open; this.isOpen = isOpen;
        Title = isPdf ? "PDFに書き込み — AiryView" : "画像編集 — AiryView";
        Icon = new BitmapImage(new Uri("pack://application:,,,/Assets/icon.ico"));
        Width = 1100; Height = 820; MinWidth = 740; MinHeight = 520; WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontFamily = new FontFamily("Yu Gothic UI"); FontSize = 14;
        var root = new DockPanel(); Content = root;
        WindowTitleBar.Install(this, root);
        SetResourceReference(BackgroundProperty, "AiryEditSurface");
        controls.SetResourceReference(Panel.BackgroundProperty, "AiryEditSurface");
        viewer.SetResourceReference(Control.BackgroundProperty, "AiryEditCanvas");
        DockPanel.SetDock(controls, Dock.Top); root.Children.Add(controls);
        DockPanel.SetDock(status, Dock.Bottom); root.Children.Add(status);
        viewer.Content = new Border { Child = surface, Margin = new Thickness(16), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        root.Children.Add(viewer);
        viewer.PreviewMouseWheel += (_, e) =>
        {
            if (HandleEditorWheel(e.Delta, (Keyboard.Modifiers & ModifierKeys.Control) != 0, e.GetPosition(viewer))) e.Handled = true;
        };
        var commands = new WrapPanel { Margin = new Thickness(5) }; controls.Children.Add(commands);
        saveButton = Iconize(AsyncButton(commands, "別名で保存…", SaveAsync), "別名で保存", CommandIcon("別名で保存"));
        undo = Iconize(Button(commands, "元に戻す", () => ChangeHistory(false)), "元に戻す", CommandIcon("元に戻す"));
        redo = Iconize(Button(commands, "やり直す", () => ChangeHistory(true)), "やり直す", CommandIcon("やり直す"));
        Button(commands, "－", () => SetZoom(zoom / 1.25)).ToolTip = "縮小 / Ctrl＋マウスホイール下";
        Button(commands, "＋", () => SetZoom(zoom * 1.25)).ToolTip = "拡大 / Ctrl＋マウスホイール上";
        Iconize(Button(commands, "全体表示", Fit), "全体表示", CommandIcon("全体表示"));
        selectButton = Iconize(Button(commands, "選択と移動", () => SetShapeTool(null, true)), "選択と移動", "M3,2 L17,11 L10,12 L7,19 Z");
        gallery = new ShapeGallery(preset => SetShapeTool(preset, false));
        commands.Children.Add(gallery.Launcher);
        gallery.Launcher.PreviewMouseLeftButtonDown += (_, _) => CommitEdits();
        if (isPdf)
        {
            Iconize(AsyncButton(commands, "前のページ", () => LoadPage(page - 1)), "前のページ", CommandIcon("前のページ"));
            commands.Children.Add(pageLabel);
            Iconize(AsyncButton(commands, "次のページ", () => LoadPage(page + 1)), "次のページ", CommandIcon("次のページ"));
        }
        var writing = new WrapPanel { Margin = new Thickness(5) }; controls.Children.Add(writing);
        foreach (string name in new[] { "文字", "矢印", "線", "四角形", "円・楕円", "ハイライト" }) tool.Items.Add(name);
        tool.SelectedIndex = 0;
        foreach (string name in new[] { "範囲指定", "フリーハンド" }) highlightMethod.Items.Add(name);
        highlightMethod.SelectedIndex = 0;
        foreach (string name in tool.Items.Cast<string>()) ToolButton(writing, name);
        foreach (string name in highlightMethod.Items.Cast<string>()) ToolButton(methodStrip, name, method: true);
        writing.Children.Add(methodStrip);
        font.ItemsSource = EditorFonts.Choices; font.SelectedIndex = 0;
        AutomationProperties.SetName(font, "文字のフォント");
        writing.Children.Add(font); writing.Children.Add(bold);
        foreach (var choice in EditorInkColors.Choices) color.Items.Add(choice.Name);
        color.SelectedIndex = 1;
        colorPicker.Content = colorSwatch;
        AutomationProperties.SetName(colorPicker, "描画色");
        colorPalette = new EditorColorPalette(colorPicker, EditorInkColors.Choices,
            selected => color.SelectedIndex = EditorInkColors.IndexOf(selected));
        writing.Children.Add(colorPicker);
        writing.Children.Add(LabeledField("A", FontSizeControls.Wrap(fontSize), isPdf ? "pt" : "px"));
        fontSize.ToolTip = "文字サイズ"; AutomationProperties.SetName(fontSize, "文字サイズ");
        strokeFieldGroup = LabeledField("線", FontSizeControls.Wrap(stroke, stroke: true), isPdf ? "pt" : "px");
        stroke.ToolTip = "線の太さ"; AutomationProperties.SetName(stroke, "線の太さ");
        writing.Children.Add(strokeFieldGroup);
        UpdateToolButtons();
        if (!isPdf)
        {
            var dimensions = new WrapPanel { Margin = new Thickness(5) }; controls.Children.Add(dimensions);
            cropButton = Iconize(Button(dimensions, "切り抜き", StartCrop), "切り抜き", CommandIcon("切り抜き"));
            UpdateCropButtons();
            Iconize(Button(dimensions, "時計回りに90°", () => { CancelCrop(); model?.Rotate(1); UpdateSurface(); Fit(); }), "時計回りに90°", CommandIcon("時計回りに90°"));
            Label(dimensions, "幅"); dimensions.Children.Add(width); Label(dimensions, "高さ"); dimensions.Children.Add(height);
            Label(dimensions, "px"); dimensions.Children.Add(aspect);
            AutomationProperties.SetName(aspect, "縦横比を保つ");
            resizeButton = Iconize(Button(dimensions, "サイズ変更", () =>
            {
                if (model == null) return;
                // 確定時に寸法欄が描き直されるので、先に入力値を取得する。
                int nextWidth = int.Parse(width.Text), nextHeight = int.Parse(height.Text);
                VisualEditModel.ValidateDimensions(nextWidth, nextHeight);
                CommitEdits();
                CancelCrop();
                if (model.Frame.Width == nextWidth && model.Frame.Height == nextHeight) return;
                model.Resize(nextWidth, nextHeight); UpdateSurface(); Fit();
            }, commitFirst: false), "サイズ変更", CommandIcon("サイズ変更"));
            controls.Children.Add(centimeters);
            width.TextChanged += (_, _) => { KeepAspect(true); UpdateCentimeters(); };
            height.TextChanged += (_, _) => { KeepAspect(false); UpdateCentimeters(); };
        }
        else { fontSize.Text = "14"; stroke.Text = "2"; }
        status.Text = "用紙をドラッグして追加";
        surface.MouseLeftButtonDown += PointerDown; surface.MouseMove += PointerMove; surface.MouseLeftButtonUp += PointerUp;
        surface.LostMouseCapture += (_, e) => { if (e.OriginalSource == surface) CancelDrag(); };
        surface.MouseRightButtonDown += OpenShapeMenu;
        surface.PreviewTextInput += (_, e) =>
        {
            if (Keyboard.FocusedElement == surface && shapeEditor?.Mark.CanFill == true && labelInput == null &&
                !string.IsNullOrEmpty(e.Text) && !char.IsControl(e.Text[0]))
            {
                EditLabel();
                if (labelInput != null) { labelInput.SelectedText = e.Text; labelInput.CaretIndex = labelInput.Text.Length; e.Handled = true; }
            }
        };
        Deactivated += (_, _) => { if (cropPopup != null) cropPopup.IsOpen = false; };
        Activated += (_, _) => UpdateCropPopup();
        tool.SelectionChanged += (_, _) => { CommitEdits(); CancelCrop(); highlightMethod.Visibility = tool.SelectedItem as string == "ハイライト" ? Visibility.Visible : Visibility.Collapsed; if (IsRangeHighlightTool || IsFreehandTool) color.SelectedIndex = 6; else if (ToolName == "文字") color.SelectedIndex = 1; if (IsFreehandTool) stroke.Text = "14"; };
        tool.SelectionChanged += (_, _) => { UpdateDrawingHint(); UpdateToolButtons(); };
        highlightMethod.SelectionChanged += (_, _) => { CommitEdits(); CancelDrag(); if (IsFreehandTool) stroke.Text = "14"; };
        highlightMethod.SelectionChanged += (_, _) => UpdateToolButtons();
        fontSize.TextChanged += (_, _) =>
        {
            if (!syncingFormat && double.TryParse(fontSize.Text, out double size) && size is > 0 and <= 1000)
            { textEditor?.SetSize(size); UpdateLabelFormat(); }
        };
        stroke.TextChanged += (_, _) => UpdateShapeAppearance();
        color.SelectionChanged += (_, _) =>
        {
            var ink = EditorInkColors.At(color.SelectedIndex);
            colorSwatch.Background = new SolidColorBrush(ink);
            if (syncingFormat) return;
            textEditor?.SetColor(ink);
            UpdateShapeAppearance();
        };
        colorSwatch.Background = new SolidColorBrush(EditorInkColors.At(color.SelectedIndex));
        font.SelectionChanged += (_, _) =>
        {
            if (!syncingFormat && font.SelectedItem is EditorFont selected) { textEditor?.SetFamily(selected.Id); UpdateLabelFormat(); }
        };
        bold.Checked += (_, _) => { if (!syncingFormat) { textEditor?.SetBold(true); UpdateLabelFormat(); } };
        bold.Unchecked += (_, _) => { if (!syncingFormat) { textEditor?.SetBold(false); UpdateLabelFormat(); } };
        PreviewKeyDown += async (_, e) =>
        {
            if (busy) return;
            try { if (ShapeKey(e.Key, Keyboard.Modifiers, Keyboard.FocusedElement)) { e.Handled = true; return; } }
            catch (Exception ex) { e.Handled = true; ShowError(ex); return; }
            if (e.Key == Key.Delete && Keyboard.FocusedElement is not System.Windows.Controls.Primitives.TextBoxBase
                && DeleteSelectedObject()) { e.Handled = true; return; }
            if ((textEditor != null || shapeEditor != null) && e.Key == Key.Escape)
            {
                if (shapeEditor?.CancelRotationDrag() != true) CancelEdits();
                e.Handled = true; return;
            }
            if ((textEditor != null || shapeEditor != null) && e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) != 0) { CommitEdits(); surface.Focus(); e.Handled = true; return; }
            if (e.Key == Key.Escape) { if (cropMode) CancelCrop(); else CancelDrag(); e.Handled = true; }
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
            if (e.Key == Key.S) { e.Handled = true; try { await SaveAsync(); } catch (Exception ex) { ShowError(ex); } }
            if (e.Key is Key.Z or Key.Y) e.Handled = HandleHistoryKey(e.Key, Keyboard.FocusedElement);
        };
        Closing += (_, e) =>
        {
            if (busy) { e.Cancel = true; return; }
            try { FinishInsertion(); CommitEdits(); } catch (Exception ex) { e.Cancel = true; ShowError(ex); return; }
            if (pages.Values.Any(m => m.Dirty) && !SoftConfirmDialog.AskDiscard(this)) e.Cancel = true;
            if (!e.Cancel) { gallery.Close(); if (cropPopup != null) cropPopup.IsOpen = false; }
        };
    }
    internal VisualEditorWindow(string path, BitmapSource image, int rotation, Func<string, Task> open, Func<string, bool> isOpen)
        : this(path, false, open, isOpen)
    {
        if (rotation % 360 != 0) { var rotated = new TransformedBitmap(image, new RotateTransform(rotation)); rotated.Freeze(); image = rotated; }
        model = new VisualEditModel(image, image.PixelWidth, image.PixelHeight); pages[0] = model;
        fontSize.Text = Math.Clamp(Math.Round(image.PixelWidth / 50.0), 14, 120).ToString(CultureInfo.InvariantCulture);
        Loaded += (_, _) => { UpdateSurface(); Fit(); };
    }
    internal VisualEditorWindow(PdfDocument pdf, int page, Func<string, Task> open, Func<string, bool> isOpen)
        : this(pdf.Path, true, open, isOpen)
    {
        this.pdf = pdf; this.page = page;
        Loaded += async (_, _) => await LoadPage(page);
    }
    private void ShowError(Exception ex) => MessageBox.Show(this, ex.Message, "編集できませんでした", MessageBoxButton.OK, MessageBoxImage.Warning);
    internal InlineTextEditor? ActiveTextEditor => textEditor;
    internal InlineShapeEditor? ActiveShapeEditor => shapeEditor;
    internal bool DeleteSelectedObject()
    {
        if (textEditor?.ObjectSelected == true) { textEditor.DeleteSelected(); return true; }
        if (shapeEditor != null) { shapeEditor.DeleteSelected(); return true; }
        return false;
    }
    internal VisualEditModel? CurrentModelForTest => model;
    private bool IsTextEditorChild(DependencyObject item)
    {
        if (textEditor != null && item is TextElement or FlowDocument) return true;
        for (DependencyObject? current = item; current != null; current = current is Visual
            ? VisualTreeHelper.GetParent(current) ?? LogicalTreeHelper.GetParent(current)
            : LogicalTreeHelper.GetParent(current))
            if (ReferenceEquals(current, textEditor) || ReferenceEquals(current, shapeEditor) || ReferenceEquals(current, labelInput)) return true;
        return false;
    }
    internal bool IsTextEditorChildForTest(DependencyObject item) => IsTextEditorChild(item);
    internal void BeginText(Point point, bool create = false)
    {
        if (model == null) return;
        CommitEdits(); editingIndex = create ? -1 : HitText(point);
        EditMark mark = editingIndex >= 0 ? model.Frame.Marks[editingIndex] : create ? NewText(point) : Mark(point, point);
        if (editingIndex < 0 && model.Frame.Marks.Length >= 500) throw new IOException("1ページの書き込みは500個までです。");
        fontSize.Text = mark.Size.ToString(CultureInfo.CurrentCulture);
        font.SelectedItem = EditorFonts.Choices.FirstOrDefault(item => item.Id == mark.FontId) ?? EditorFonts.Choices[0]; bold.IsChecked = mark.Bold;
        color.SelectedIndex = EditorInkColors.IndexOf(mark.Color);
        textEditor = new InlineTextEditor(mark.Start, mark.Text, mark.Size, mark.Color, zoom,
            new Size(model.Frame.Width, model.Frame.Height), CommitEdits, CancelEdits,
            editingIndex >= 0 ? () => { model.Replace(editingIndex, null); CancelEdits(); UpdateSurface(); } : null,
            mark.TextSegments, mark.TextBoxWidth, mark.TextBoxHeight);
        if (mark.TextSegments is { Length: > 0 }) textEditor.SetDefaultFont(mark.FontId, mark.Bold);
        else textEditor.SetFont(mark.FontId, mark.Bold);
        // 枠を開くための本文・書式の設定を、利用者の最初の取り消し対象にしない。
        textEditor.Input.IsUndoEnabled = false;
        textEditor.Input.IsUndoEnabled = true;
        textEditor.AppearanceChanged += SyncInlineFormatting;
        textEditor.SaveRequested += async () => { try { await SaveAsync(); } catch (Exception ex) { ShowError(ex); } };
        textEditor.ZoomRequested += delta => HandleEditorWheel(delta, true, Mouse.GetPosition(viewer));
        surface.EditingMarkIndex = editingIndex; surface.Children.Add(textEditor); surface.InvalidateVisual();
        status.Text = "文字を入力 · Ctrl+Enterで確定 · Escで取消";
    }
    private int HitText(Point point)
    {
        if (model == null) return -1;
        for (int i = model.Frame.Marks.Length - 1; i >= 0; i--)
        {
            var candidate = model.Frame.Marks[i]; if (candidate.Kind != "text") continue;
            Rect box = EditDrawing.Outline(candidate, model.Frame.Width, model.Frame.Height).Bounds;
            box.Union(new Rect(candidate.Start, new Size(1, candidate.Size * 1.3)));
            box.Inflate(6 / zoom, 6 / zoom);
            if (box.Contains(point)) return i;
        }
        return -1;
    }
    internal int HitTextForTest(Point point) => HitText(point);
    private void SyncInlineFormatting()
    {
        if (textEditor == null && shapeEditor == null) return;
        syncingFormat = true;
        try
        {
            EditMark mark = textEditor?.Mark ?? shapeEditor!.Mark;
            if (textEditor != null || mark.CanFill)
            {
                font.SelectedItem = EditorFonts.Choices.FirstOrDefault(item => item.Id == mark.FontId) ?? EditorFonts.Choices[0];
                fontSize.Text = (textEditor != null ? mark.Size : mark.LabelSize).ToString(CultureInfo.CurrentCulture); bold.IsChecked = mark.Bold;
            }
            if (shapeEditor != null) stroke.Text = mark.Size.ToString(CultureInfo.CurrentCulture);
            color.SelectedIndex = EditorInkColors.IndexOf(mark.Color);
        }
        finally { syncingFormat = false; }
    }
    private void UpdateShapeAppearance()
    {
        if (syncingFormat) return;
        var ink = EditorInkColors.At(color.SelectedIndex);
        if (shapeEditor != null && double.TryParse(stroke.Text, out double weight) && double.IsFinite(weight) && weight > 0 && weight <= 1000) shapeEditor.SetAppearance(weight, ink);
    }
    internal void BeginShape(EditMark mark, int index = -1)
    {
        if (model == null) return;
        CommitEdits();
        if (index < 0 && model.Frame.Marks.Length >= 500) throw new IOException("1ページの書き込みは500個までです。");
        editingIndex = index; stroke.Text = mark.Size.ToString(CultureInfo.CurrentCulture);
        color.SelectedIndex = EditorInkColors.IndexOf(mark.Color);
        shapeEditor = new InlineShapeEditor(mark, zoom, new Size(model.Frame.Width, model.Frame.Height), CommitEdits, CancelEdits,
            () => { if (editingIndex >= 0) model.Replace(editingIndex, null); CancelEdits(); UpdateSurface(); }, pdf == null ? "px" : "pt");
        shapeEditor.AppearanceChanged += SyncInlineFormatting;
        shapeEditor.EditCompleted += RecordShapeEdit;
        shapeEditor.EditTextRequested += EditLabel;
        if (mark.IsLinkLine) shapeEditor.SnapEndpoint = (line, first) => Connect(line, first, showPoints: false);
        SyncInlineFormatting();
        shapeEditor.SaveRequested += async () => { try { await SaveAsync(); } catch (Exception ex) { ShowError(ex); } };
        shapeEditor.ZoomRequested += delta => HandleEditorWheel(delta, true, Mouse.GetPosition(viewer));
        surface.EditingMarkIndex = index; surface.Children.Add(shapeEditor); surface.InvalidateVisual();
        UpdatePreviewOrder();
        status.Text = mark.CanRotate ? "ドラッグで移動 · 白い丸でサイズ変更 · ↻ で回転 · Ctrl+D で複製" + (mark.CanFill ? " · ダブルクリックで文字入力" : "") : "両端で長さと向きを調整 · ドラッグで移動";
    }
    private int HitShape(Point point)
    {
        if (model == null) return -1;
        for (int i = model.Frame.Marks.Length - 1; i >= 0; i--)
        {
            EditMark mark = model.Frame.Marks[i]; if (mark.Kind == "text") continue;
            if (EditDrawing.Hit(mark, point, zoom)) return i;
        }
        return -1;
    }
    internal int HitShapeForTest(Point point) => HitShape(point);
    internal Button UndoButtonForTest => undo;
    internal Button RedoButtonForTest => redo;
    internal void ResizeImageForTest(int nextWidth)
    {
        width.Text = nextWidth.ToString(CultureInfo.InvariantCulture);
        resizeButton!.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
    }
    internal bool HandleHistoryKey(Key key, IInputElement? focus)
    {
        // RichTextBoxの入力履歴はWPFに任せ、編集中の項目だけが履歴から消えるのを防ぐ。
        if (focus is TextBoxBase || model == null) return false;
        ChangeHistory(key == Key.Y);
        return true;
    }
    private void ChangeHistory(bool redoEdit)
    {
        if (model == null) return;
        if (insertion != null) SetShapeTool(null, true);
        if (cropMode) CancelCrop();
        if (textEditor != null) CommitEdits();
        if (shapeEditor is { } editor)
        {
            if (editor.CancelRotationDrag()) return;
            bool uncommitted = editingIndex < 0 || editor.Mark != model.Frame.Marks[editingIndex];
            if (redoEdit && uncommitted) return;
            CancelEdits();
            if (uncommitted) return;
        }
        if (redoEdit) model.Redo(); else model.Undo();
        UpdateSurface();
    }
    internal void CommitEdits()
    {
        if (model == null) return;
        if (labelInput != null) FinishLabel(true);
        if (shapeEditor != null)
        {
            if (editingIndex >= 0) model.Replace(editingIndex, shapeEditor.Mark); else model.Add(shapeEditor.Mark);
            CancelEdits(); UpdateSurface(); return;
        }
        if (textEditor == null) return;
        var mark = textEditor.Mark;
        if (editingIndex >= 0) model.Replace(editingIndex, string.IsNullOrWhiteSpace(mark.Text) ? null : mark);
        else if (!string.IsNullOrWhiteSpace(mark.Text)) model.Add(mark);
        CancelEdits(); UpdateSurface();
    }
    internal void CancelEdits()
    {
        if (labelInput != null) FinishLabel(false);
        if (bodyStart != null) EndBodyMove(true);
        if (textEditor != null) { textEditor.ClosePalette(); surface.Children.Remove(textEditor); }
        if (shapeEditor != null) { shapeEditor.ClosePalette(); surface.Children.Remove(shapeEditor); }
        textEditor = null; shapeEditor = null; editingIndex = -1; surface.EditingMarkIndex = -1; surface.PreviewShape = null; surface.InvalidateVisual();
        status.Text = "用紙をドラッグして追加";
    }
    private void SetBusy(bool value) { busy = value; controls.IsEnabled = !value; surface.IsEnabled = !value; }
    private void UpdateSurface()
    {
        if (model == null) return;
        surface.Frame = model.Frame; surface.Width = model.Frame.Width; surface.Height = model.Frame.Height;
        surface.InvalidateVisual(); undo.IsEnabled = model.CanUndo; redo.IsEnabled = model.CanRedo;
        sizing = true; width.Text = Math.Round(model.Frame.Width).ToString(); height.Text = Math.Round(model.Frame.Height).ToString(); sizing = false;
        UpdateCentimeters();
        pageLabel.Text = pdf == null ? "" : $"{page + 1} / {pdf.Count}";
    }
    private void KeepAspect(bool fromWidth)
    {
        if (sizing || model == null || aspect.IsChecked != true) return;
        if (!int.TryParse(fromWidth ? width.Text : height.Text, out int value) || value < 1) return;
        double ratio = model.Frame.Width / model.Frame.Height;
        sizing = true; (fromWidth ? height : width).Text = Math.Max(1, Math.Round(fromWidth ? value / ratio : value * ratio)).ToString(); sizing = false;
    }
    private void UpdateCentimeters()
    {
        if (pdf != null) return;
        if (!int.TryParse(width.Text, out int pixelsWide) || !int.TryParse(height.Text, out int pixelsHigh) || pixelsWide < 1 || pixelsHigh < 1)
        {
            centimeters.Text = "cm換算：幅・高さを数値で入力してください";
            return;
        }
        centimeters.Text = $"cm換算：幅 約{pixelsWide * 2.54 / 96:0.00} cm　高さ 約{pixelsHigh * 2.54 / 96:0.00} cm（96 dpi換算・印刷時の目安）";
    }
    private void SetZoom(double value, Point? anchor = null)
    {
        double target = Math.Clamp(value, .01, 8);
        if (Math.Abs(target - zoom) < .0000001) return;
        viewer.UpdateLayout();
        Point? paperPoint = anchor.HasValue ? viewer.TranslatePoint(anchor.Value, surface) : null;
        zoom = target; surface.LayoutTransform = new ScaleTransform(zoom, zoom);
        surface.CropHandleUnit = 1 / zoom; surface.InvalidateVisual();
        textEditor?.UpdateZoom(zoom);
        shapeEditor?.UpdateZoom(zoom);
        UpdateCropPopup();
        if (paperPoint.HasValue && anchor.HasValue)
        {
            viewer.UpdateLayout();
            Point moved = surface.TranslatePoint(paperPoint.Value, viewer);
            viewer.ScrollToHorizontalOffset(viewer.HorizontalOffset + moved.X - anchor.Value.X);
            viewer.ScrollToVerticalOffset(viewer.VerticalOffset + moved.Y - anchor.Value.Y);
        }
    }
    // 子のテキスト入力欄がホイールを受け取る前に処理し、編集を確定せず表示だけ変える。
    internal bool HandleEditorWheel(int delta, bool control, Point anchor)
    {
        if (!control || delta == 0 || busy || model == null) return false;
        SetZoom(zoom * Math.Pow(1.12, Math.Clamp(delta / 120.0, -10, 10)), anchor);
        return true;
    }
    internal double EditorZoomForTest => zoom;
    internal string CentimeterTextForTest => centimeters.Text;
    internal double SaveButtonWidthForTest => saveButton.ActualWidth;
    internal int ColorChoiceCountForTest => colorPalette.ChoiceCount;
    internal FrameworkElement ColorPaletteVisualForTest => colorPalette.Visual;
    internal void OpenColorPaletteForTest() => colorPalette.OpenForTest();
    internal Color SelectedColorForTest => EditorInkColors.At(color.SelectedIndex);
    internal void SelectColorForTest(int index) => colorPalette.SelectForTest(index);
    internal string[] ToolNamesForTest => tool.Items.Cast<string>().ToArray();
    internal string[] HighlightMethodNamesForTest => highlightMethod.Items.Cast<string>().ToArray();
    internal bool ToolIconsReadyForTest => toolButtons.Count == 6 && methodButtons.Count == 2 &&
        toolButtons.Values.Concat(methodButtons.Values).All(button => button.Content is ShapePath);
    internal bool HighlightMethodVisibleForTest => methodStrip.Visibility == Visibility.Visible;
    internal void SelectToolForTest(string name) => tool.SelectedItem = name;
    internal string DrawingHintForTest => drawingHint.Text;
    private void UpdateDrawingHint()
    {
        drawingHint.Text = ToolName == "矢印" ? "○ 起点を押す → 先端の位置で離す"
            : ToolName == "文字" ? "文字はドラッグで枠を作って入力" : "用紙をドラッグして描く";
        status.Text = "用紙をドラッグして追加";
    }
    internal EditMark DrawingMarkForTest(Point start, Point end) => Mark(start, end);
    internal double ToolWidthForTest => toolButtons["文字"].Width;
    internal bool StrokeFieldGroupedForTest => strokeFieldGroup.Children.Count == 3
        && strokeFieldGroup.Children[0] is TextBlock { Text: "線" }
        && strokeFieldGroup.Children[1] is StackPanel
        && strokeFieldGroup.Children[2] is TextBlock { Text: "px" or "pt" }
        && strokeFieldGroup.Children.Cast<FrameworkElement>()
            .All(child => Math.Abs(child.TranslatePoint(new Point(0, child.ActualHeight / 2), strokeFieldGroup).Y
                - strokeFieldGroup.ActualHeight / 2) < 2);
    internal double HighlightMethodWidthForTest => methodButtons["範囲指定"].Width;
    internal bool CropModeForTest => cropMode;
    internal Rect? CropSelectionForTest => cropSelection;
    internal string CropSizeTextForTest => surface.CropSizeText ?? "";
    internal bool CropPopupOpenForTest => cropPopup?.IsOpen == true;
    internal UIElement? CropPopupContentForTest => cropPopup?.Child;
    internal string CropButtonTextForTest => cropButton.ToolTip?.ToString() ?? "";
    internal void StartCropForTest() => StartCrop();
    internal void SetCropSelectionForTest(Rect value) => SetCropSelection(value);
    internal void ApplyCropForTest() => ApplyCrop();
    internal void CancelCropForTest() => CancelCrop();
    internal void RefreshForTest() { UpdateSurface(); Fit(); }
    private void UpdateCropButtons()
    {
        if (cropButton == null) return;
        cropButton.IsEnabled = !cropMode;
    }
    private Popup CreateCropPopup()
    {
        var root = new StackPanel();
        root.Children.Add(new TextBlock { Text = "内側をドラッグ：移動　角をドラッグ：大きさ変更", FontSize = 12, Margin = new Thickness(0, 0, 0, 7) });
        cropPopupSize = new TextBlock { FontSize = 12, Margin = new Thickness(0, 0, 0, 7), Text = surface.CropSizeText ?? "" };
        root.Children.Add(cropPopupSize);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new TextBlock { Text = "切り抜き", Width = 62, VerticalAlignment = VerticalAlignment.Center });
        foreach (var (label, action) in new (string, Action)[] { ("確定", ApplyCrop), ("取消", CancelCrop) })
        {
            var button = new Button { Content = label, FontSize = 12, Padding = new Thickness(9, 4, 9, 4), Margin = new Thickness(3, 0, 0, 0) };
            if (label == "確定") ThemeManager.PrimaryButton(button);
            button.Click += (_, e) => { e.Handled = true; try { action(); } catch (Exception ex) { ShowError(ex); } };
            row.Children.Add(button);
        }
        root.Children.Add(row);
        var card = new Border { Child = root, Padding = new Thickness(12), Background = new SolidColorBrush(Color.FromArgb(220, 255, 255, 255)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(203, 213, 225)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9),
            Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 3, Opacity = .18, Color = Colors.Black } };
        ThemeManager.StyleCard(card);
        card.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { CancelCrop(); e.Handled = true; } else if (e.Key == Key.Enter) { ApplyCrop(); e.Handled = true; } };
        return new Popup { Child = card, PlacementTarget = surface, Placement = PlacementMode.Relative, AllowsTransparency = true, StaysOpen = true };
    }
    private void UpdateCropPopup()
    {
        if (!cropMode || drag != null || cropSelection is not { Width: >= 1, Height: >= 1 } rect)
        {
            if (cropPopup != null) cropPopup.IsOpen = false;
            return;
        }
        cropPopup ??= CreateCropPopup();
        double x = Math.Clamp(rect.Left * zoom, 0, Math.Max(0, surface.Width * zoom - 290));
        double below = rect.Bottom * zoom + 8;
        double y = below + 70 <= surface.Height * zoom ? below : Math.Max(0, rect.Top * zoom - 70);
        cropPopup.HorizontalOffset = x; cropPopup.VerticalOffset = y; cropPopup.IsOpen = true;
    }
    private void StartCrop()
    {
        if (model == null) return;
        SetShapeTool(null, false); cropMode = true; SetCropSelection(null); UpdateToolButtons();
        status.Text = "切り抜く範囲をドラッグ。選択後は内側をドラッグして移動、角で大きさを調整。近くの操作ウィンドウで確定または取消できます。";
        UpdateCropButtons();
    }
    private void SetCropSelection(Rect? value)
    {
        cropSelection = value is { } rect ? Rect.Intersect(rect, new Rect(0, 0, surface.Width, surface.Height)) : null;
        surface.CropRect = cropSelection;
        surface.CropSizeText = cropSelection is { Width: >= 1, Height: >= 1 } area ? CropSizeLabel(area) : null;
        if (cropPopupSize != null) cropPopupSize.Text = surface.CropSizeText ?? "";
        surface.InvalidateVisual(); UpdateCropButtons(); UpdateCropPopup();
    }
    private static string CropSizeLabel(Rect area)
    {
        int pixelsWide = (int)Math.Ceiling(area.Right) - (int)Math.Floor(area.Left);
        int pixelsHigh = (int)Math.Ceiling(area.Bottom) - (int)Math.Floor(area.Top);
        return $"{pixelsWide} × {pixelsHigh} px　約{pixelsWide * 2.54 / 96:0.00} × {pixelsHigh * 2.54 / 96:0.00} cm（96 dpi）";
    }
    private void ApplyCrop()
    {
        if (model == null || cropSelection is not { } rect) return;
        model.Crop(rect); CancelCrop(); UpdateSurface(); Fit();
        status.Text = "切り抜きました。元に戻すこともできます。別名で保存してください。";
    }
    private void CancelCrop()
    {
        CancelDrag(); cropMode = false; surface.Cursor = Cursors.Arrow; SetCropSelection(null);
        if (cropPopup != null) cropPopup.IsOpen = false;
        UpdateCropButtons(); UpdateToolButtons();
    }
    private int CropHandle(Point p)
    {
        if (cropSelection is not { } rect) return -1;
        double radius = 12 / zoom;
        Point[] corners = [rect.TopLeft, rect.TopRight, rect.BottomRight, rect.BottomLeft];
        for (int i = 0; i < corners.Length; i++) if ((p - corners[i]).Length <= radius) return i;
        return rect.Contains(p) ? 4 : -1;
    }
    private Rect AdjustCrop(Point start, Point current)
    {
        Vector delta = current - start;
        if (cropHandle == -1) return new Rect(start, current);
        if (cropHandle == 4) return new Rect(new Point(Math.Clamp(cropAtDragStart.X + delta.X, 0, surface.Width - cropAtDragStart.Width), Math.Clamp(cropAtDragStart.Y + delta.Y, 0, surface.Height - cropAtDragStart.Height)), cropAtDragStart.Size);
        Point opposite = cropHandle switch { 0 => cropAtDragStart.BottomRight, 1 => cropAtDragStart.BottomLeft, 2 => cropAtDragStart.TopLeft, _ => cropAtDragStart.TopRight };
        return new Rect(opposite, current);
    }
    internal EditMark HighlightForTest(bool freehand, params Point[] points)
    {
        if (points.Length < 2 || model == null) throw new ArgumentException("開始点と終了点が必要です。", nameof(points));
        int previousTool = tool.SelectedIndex, previousMethod = highlightMethod.SelectedIndex, previousColor = color.SelectedIndex;
        string previousStroke = stroke.Text;
        try
        {
            tool.SelectedItem = "ハイライト";
            highlightMethod.SelectedItem = freehand ? "フリーハンド" : "範囲指定";
            freehandPoints.Clear(); freehandPoints.AddRange(points);
            if (IsRangeHighlightTool && pdf != null && !highlightCharacters.ContainsKey(page)) highlightCharacters[page] = pdf.TextCharacters(page);
            return Mark(points[0], points[^1]);
        }
        finally { tool.SelectedIndex = previousTool; highlightMethod.SelectedIndex = previousMethod; color.SelectedIndex = previousColor; stroke.Text = previousStroke; freehandPoints.Clear(); }
    }
    internal Point PaperPointForTest(Point anchor) => viewer.TranslatePoint(anchor, surface);
    private void Fit()
    {
        if (model == null) return;
        viewer.UpdateLayout(); SetZoom(Math.Min(Math.Max(20, viewer.ViewportWidth - 40) / model.Frame.Width, Math.Max(20, viewer.ViewportHeight - 40) / model.Frame.Height));
    }
    private Point Position(MouseEventArgs e)
    {
        Point p = e.GetPosition(surface); return new Point(Math.Clamp(p.X, 0, surface.Width), Math.Clamp(p.Y, 0, surface.Height));
    }
    private EditMark Mark(Point start, Point end)
    {
        string kind = ToolName switch { "文字" => "text", "矢印" => "arrow", "四角形" => "rectangle", "円・楕円" => "ellipse", "範囲指定" => "highlight", _ => "line" };
        Color ink = EditorInkColors.At(color.SelectedIndex);
        if (IsRangeHighlightTool && pdf != null && model != null)
        {
            var boxes = TextHighlightSelection.Select(highlightCharacters[page], new Size(model.Frame.Width, model.Frame.Height), start, end);
            if (boxes.Length > 0)
            {
                Rect bounds = Rect.Empty; foreach (Rect box in boxes) bounds.Union(box);
                return new("highlight-text", bounds.TopLeft, bounds.BottomRight, "", ink, 1, HighlightBoxes: boxes);
            }
        }
        if (kind == "highlight") return new(kind, start, end, "", ink, 1);
        if (!double.TryParse(kind == "text" ? fontSize.Text : stroke.Text, out double size) || !double.IsFinite(size) || size <= 0 || size > 1000)
            throw new IOException("文字サイズ・線の太さは0より大きく1000以下で指定してください。");
        if (IsFreehandTool)
        {
            Point[] points = freehandPoints.ToArray(); Rect bounds = Rect.Empty; foreach (Point point in points) bounds.Union(point);
            if (bounds.IsEmpty) bounds = new Rect(start, end);
            if (bounds.Width < .1) bounds.Width = .1; if (bounds.Height < .1) bounds.Height = .1;
            return new("highlight-freehand", bounds.TopLeft, bounds.BottomRight, "", ink, size, StrokePoints: points);
        }
        return new(kind, start, end, "", ink, size, (font.SelectedItem as EditorFont)?.Id ?? "MS Gothic", bold.IsChecked == true);
    }
    private void PointerDown(object sender, MouseButtonEventArgs e)
    {
        if (model == null || busy) return;
        if (e.OriginalSource is DependencyObject origin && origin != shapeEditor && IsTextEditorChild(origin)) return;
        try
        {
            surface.Focus(); Point p = Position(e); CommitEdits();
            if (IsCropTool)
            {
                cropHandle = CropHandle(p); cropAtDragStart = cropSelection ?? Rect.Empty;
                drag = p; surface.CaptureMouse(); e.Handled = true; return;
            }
            if (insertion != null) { StartInsert(p, e.ClickCount); e.Handled = true; return; }
            int textHit = HitText(p), hit = HitShape(p);
            if (textHit > hit) BeginText(p);
            else if (hit >= 0) SelectAndMove(hit, p, e.ClickCount, Keyboard.Modifiers);
            else if (selectMode) status.Text = "図形または文字をクリックして選択";
            else if (ToolName == "文字") { drag = p; textBoxDrag = true; surface.CaptureMouse(); }
            else
            {
                if (IsRangeHighlightTool && pdf != null && !highlightCharacters.ContainsKey(page)) highlightCharacters[page] = pdf.TextCharacters(page);
                freehandPoints.Clear(); freehandPoints.Add(p);
                if (!IsCropTool) surface.PendingMark = Mark(p, p); drag = p; surface.CaptureMouse(); surface.InvalidateVisual();
            }
            e.Handled = true;
        }
        catch (Exception ex) { CancelDrag(); ShowError(ex); }
    }
    private void PointerMove(object sender, MouseEventArgs e)
    {
        if (bodyStart.HasValue) { MoveBody(Position(e)); return; }
        if (insertion != null) { PreviewInsert(Position(e)); return; }
        if (drag is not { } start)
        {
            if (IsCropTool)
            {
                surface.Cursor = CropHandle(Position(e)) switch { 0 or 2 => Cursors.SizeNWSE, 1 or 3 => Cursors.SizeNESW, 4 => Cursors.SizeAll, _ => Cursors.Cross };
            }
            return;
        }
        try
        {
            Point point = Position(e);
            if (textBoxDrag)
            {
                surface.PendingTextBox = TextDragEnough(start, point) ? new Rect(start, point) : null;
                surface.InvalidateVisual(); return;
            }
            if (IsFreehandTool) AddFreehandPoint(point);
            if (IsCropTool) SetCropSelection(AdjustCrop(start, point)); else surface.PendingMark = Mark(start, point);
            surface.InvalidateVisual();
        }
        catch { CancelDrag(); }
    }
    private void PointerUp(object sender, MouseButtonEventArgs e)
    {
        if (bodyStart.HasValue) { MoveBody(Position(e)); EndBodyMove(false); e.Handled = true; return; }
        if (drag is not { } start || model == null) return;
        Point end = Position(e);
        try
        {
            if (insertion != null) { CompleteInsert(start, end, Keyboard.Modifiers); e.Handled = true; return; }
            if (textBoxDrag)
            {
                CancelDrag(); CompleteTextDrag(start, end); e.Handled = true; return;
            }
            if (IsFreehandTool) AddFreehandPoint(end);
            bool enough = IsFreehandTool ? freehandPoints.Count > 1 : (end - start).Length * zoom >= 3;
            if (IsCropTool) { SetCropSelection(AdjustCrop(start, end)); CancelDrag(); UpdateCropPopup(); e.Handled = true; return; }
            EditMark? mark = enough ? Mark(start, end) : null; CancelDrag();
            if (!enough) return;
            if (mark != null) BeginShape(mark);
        }
        catch (Exception ex) { CancelDrag(); ShowError(ex); }
    }
    private void AddFreehandPoint(Point point)
    {
        if (freehandPoints.Count > 0 && (point - freehandPoints[^1]).Length * zoom < 2) return;
        if (freehandPoints.Count >= 2048) { var reduced = freehandPoints.Where((_, i) => i % 2 == 0).ToArray(); freehandPoints.Clear(); freehandPoints.AddRange(reduced); }
        freehandPoints.Add(point);
    }
    private bool TextDragEnough(Point start, Point end) => Math.Abs(end.X - start.X) * zoom >= 3 && Math.Abs(end.Y - start.Y) * zoom >= 3;
    internal bool CompleteTextDrag(Point start, Point end)
    {
        if (!TextDragEnough(start, end)) return false;
        BeginText(start);
        textEditor?.SetBoxFromDrag(start, end);
        textEditor?.Input.Focus();
        return textEditor != null;
    }
    private void CancelDrag()
    {
        if (bodyStart.HasValue) EndBodyMove(true);
        drag = null; textBoxDrag = false; freehandPoints.Clear(); surface.PendingMark = null; surface.PendingTextBox = null; surface.ConnectionPoints = [];
        if (surface.IsMouseCaptured) surface.ReleaseMouseCapture();
        surface.InvalidateVisual();
    }
    private async Task LoadPage(int target)
    {
        if (busy || pdf == null || target < 0 || target >= pdf.Count) return;
        FinishInsertion(); CommitEdits();
        SetBusy(true);
        try
        {
            var size = pdf.SizeMm(target);
            double scale = Math.Min(144 / 25.4, 1800 / Math.Max(size.Width, size.Height));
            var bitmap = await Task.Run(() => pdf.Render(target, Math.Max(1, (int)Math.Round(size.Width * scale)), Math.Max(1, (int)Math.Round(size.Height * scale))));
            page = target;
            if (!pages.TryGetValue(page, out model)) { model = new VisualEditModel(null, size.Width * 72 / 25.4, size.Height * 72 / 25.4); pages[page] = model; }
            surface.BackgroundImage = bitmap; UpdateSurface(); Fit();
        }
        catch (Exception ex) { ShowError(ex); }
        finally { SetBusy(false); }
    }
    private async Task SaveAsync()
    {
        if (busy || model == null) return;
        FinishInsertion(); CommitEdits();
        var dialog = new SaveFileDialog { Title = "原本を残して別名で保存", InitialDirectory = System.IO.Path.GetDirectoryName(source), FileName = System.IO.Path.GetFileNameWithoutExtension(source) + "_編集済み", Filter = pdf == null ? "PNG画像|*.png|JPEG画像|*.jpg;*.jpeg" : "PDF|*.pdf", DefaultExt = pdf == null ? ".png" : ".pdf", AddExtension = true, OverwritePrompt = true };
        if (dialog.ShowDialog(this) != true) return;
        if (isOpen(dialog.FileName)) throw new IOException("開いているファイルには上書きできません。別の名前を指定してください。");
        SetBusy(true);
        try
        {
            if (pdf == null) model.SaveImage(dialog.FileName, source);
            else await SavePdfAsync(pdf, pages, dialog.FileName);
            status.Text = "保存しました: " + dialog.FileName;
            await open(dialog.FileName);
        }
        finally { SetBusy(false); }
    }
    internal static async Task SavePdfAsync(PdfDocument pdf, IReadOnlyDictionary<int, VisualEditModel> pages, string destination)
    {
        if (!pdf.CanEdit) throw new IOException("署名または編集制限のあるPDFには書き込めません。");
        if (string.Equals(System.IO.Path.GetFullPath(destination), System.IO.Path.GetFullPath(pdf.Path), StringComparison.OrdinalIgnoreCase)) throw new IOException("原本とは別の名前で保存してください。");
        var drawings = pages.Where(p => p.Value.Frame.Marks.Length > 0).Select(p =>
            new PdfDrawingPage(p.Key, p.Value.Frame.Width, p.Value.Frame.Height,
                p.Value.Frame.Marks.SelectMany(m => EditDrawing.PdfLayers(m, p.Value.Frame.Width, p.Value.Frame.Height)).ToArray())).ToArray();
        if (drawings.Length == 0) throw new IOException("書き込みを追加してから保存してください。");
        await Task.Run(() => pdf.SaveDrawings(destination, drawings));
        foreach (var model in pages.Values) model.MarkSaved();
    }
}
