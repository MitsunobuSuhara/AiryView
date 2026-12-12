using System.Globalization;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media.Effects;

namespace AiryView;

internal sealed class InlineShapeEditor : Canvas
{
    internal EditMark Mark { get; private set; }
    internal bool DrawInSurface { get; set; }
    internal Func<EditMark, bool, EditMark>? SnapEndpoint { get; set; }
    private readonly Thumb start, end;
    private readonly Thumb? move, rotate, adjust;
    private readonly List<Thumb> resizeHandles = [];
    internal IReadOnlyList<Thumb> ResizeHandlesForTest => resizeHandles;
    // 左上から時計回り。0 はその軸の両辺を固定する。
    private static readonly (int X, int Y)[] Sides =
        [(-1,-1), (0,-1), (1,-1), (1,0), (1,1), (0,1), (-1,1), (-1,0)];
    private EditMark? dragStart;
    private Point dragPointer, rotationAnchor, rotationHandle;
    internal event Action<EditMark, EditMark>? EditCompleted;
    internal event Action? EditTextRequested;
    private readonly ArrowLayer? arrowPreview;
    private sealed class ArrowLayer(InlineShapeEditor editor) : FrameworkElement
    {
        protected override void OnRender(DrawingContext context)
        {
            // 太い軸で移動つまみを覆わず、先端だけは重なった丸より手前へ出す。
            context.PushClip(new EllipseGeometry(editor.Mark.End, 4 * editor.unit, 4 * editor.unit));
            EditDrawing.DrawMark(context, editor.Mark); context.Pop();
        }
    }
    private readonly Popup palette;
    internal FrameworkElement PaletteForTest => (FrameworkElement)palette.Child;
    private readonly TextBox sizePicker;
    private readonly Button colorPicker;
    private readonly Border colorSwatch;
    private readonly EditorColorPalette colorPalette;
    private readonly EditorColorPalette? fillPalette;
    private readonly Border? fillSwatch;
    private readonly CheckBox? noOutline;
    private bool paletteVisible = true;
    private readonly TextBlock shortcutHint;
    private readonly Action remove;
    private bool syncing;
    private Window? owner;
    private Point lastScreenPoint;
    internal event Action? AppearanceChanged;
    internal event Action? SaveRequested;
    internal event Action<int>? ZoomRequested;
    internal bool PaletteOpenForTest => palette.IsOpen;
    internal bool ColorPaletteGridForTest => colorPalette.Columns == 4 && colorPalette.SwatchesOnly;
    internal int ColorChoiceCountForTest => colorPalette.ChoiceCount;
    internal bool HandlesClearOfPaletteForTest
    {
        get
        {
            if (!palette.IsOpen || palette.Child is not FrameworkElement card || !card.IsLoaded) return false;
            static Rect ScreenRect(FrameworkElement element) => new(element.PointToScreen(new Point()), element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight)));
            Rect panel = ScreenRect(card);
            return !Children.OfType<Thumb>().Any(t => panel.IntersectsWith(ScreenRect(t)));
        }
    }
    internal void DeleteForTest() => DeleteSelected();
    internal void DeleteSelected() => remove();
    private readonly CheckBox? circleToggle;
    internal void SetCircleForTest(bool enabled) { if (circleToggle != null) circleToggle.IsChecked = enabled; }
    private void MakeCircle()
    {
        Rect rect = new(Mark.Start, Mark.End);
        double diameter = Math.Min(rect.Width, rect.Height);
        Point center = rect.TopLeft + new Vector(rect.Width / 2, rect.Height / 2);
        Mark = Mark with { Start = center - new Vector(diameter / 2, diameter / 2), End = center + new Vector(diameter / 2, diameter / 2) };
        Refresh();
    }
    private double unit;
    internal InlineShapeEditor(EditMark mark, double zoom, Size bounds, Action accept, Action cancel, Action remove, string sizeUnit = "pt")
    {
        Mark = mark; Width = bounds.Width; Height = bounds.Height; unit = 1 / zoom; this.remove = remove;
        shortcutHint = new TextBlock { Text = "Ctrl+Enterで確定  ·  Deleteで削除", IsHitTestVisible = false, Foreground = new SolidColorBrush(Color.FromRgb(140, 140, 140)) };
        shortcutHint.FontSize = 12; shortcutHint.Margin = new Thickness(0, 0, 0, 8);
        bool highlight = mark.Kind.StartsWith("highlight", StringComparison.Ordinal);
        bool area = highlight && mark.Kind != "highlight-freehand";
        bool arrow = mark.Kind == "arrow";
        if (mark.CanRotate)
        {
            for (int i = 0; i < Sides.Length; i++)
            {
                int grip = i;
                var handle = Handle("サイズ変更（Shift で縦横比を維持、Ctrl で中心を固定）", Cursors.SizeAll);
                resizeHandles.Add(handle);
                BindDrag(handle, delta => Resize(grip, delta, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift), Keyboard.Modifiers.HasFlag(ModifierKeys.Control)));
            }
            start = resizeHandles[0]; end = resizeHandles[4];
            rotate = Handle("回転（Shift で15度ずつ）", Cursors.Hand);
            rotate.DragStarted += (_, _) => BeginRotation(Mouse.GetPosition(this));
            rotate.DragDelta += (_, e) => { RotateTowards(Mouse.GetPosition(this), Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)); e.Handled = true; };
            rotate.DragCompleted += (_, e) => FinishRotation(e.Canceled);
            if (ShapeCatalog.Adjustable(mark.Kind))
            {
                adjust = Handle("左右にドラッグして形を調整", Cursors.Hand);
                BindDrag(adjust, delta =>
                {
                    Rect box = new(Mark.Start, Mark.End);
                    double dx = Mark.RotationAroundCenter(-1).Value.Transform(delta).X;
                    Mark = Mark with { Adjustment = Math.Clamp(Mark.Adjustment + dx / Math.Max(1, box.Width * .7), 0, 1) };
                    Refresh();
                });
            }
        }
        else
        {
            bool box = highlight || mark.StrokePoints != null;
            start = Handle(arrow ? "起点をドラッグ" : box ? "角をドラッグして大きさを変更" : "始点をドラッグ", Cursors.Cross);
            end = Handle(arrow ? "先端をドラッグ" : box ? "反対の角をドラッグして大きさを変更" : "終点をドラッグ", Cursors.Cross);
            move = Handle(arrow ? "矢印全体を移動" : "図形を移動", Cursors.SizeAll);
            BindDrag(start, delta => MoveEndpoint(true, delta));
            BindDrag(end, delta => MoveEndpoint(false, delta));
            move.DragStarted += (_, _) => BeginMove(Mouse.GetPosition(this));
            move.DragDelta += (_, e) => { MoveTowards(Mouse.GetPosition(this)); e.Handled = true; };
            move.DragCompleted += (_, e) => FinishMove(e.Canceled);
        }
        if (arrow)
        {
            // つまみが重なっても矢じりを隠さず、操作は下のThumbへ通す。
            arrowPreview = new ArrowLayer(this) { Width = bounds.Width, Height = bounds.Height, IsHitTestVisible = false };
            SetZIndex(arrowPreview, 1); Children.Add(arrowPreview);
        }
        UpdateHandleSizes();
        var root = new StackPanel(); root.Children.Add(shortcutHint);
        var commands = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 9) };
        commands.Children.Add(new TextBlock { Text = highlight ? "ハイライト" : ShapeNames.Label(mark.Kind),
            MaxWidth = 158, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = ShapeNames.Label(mark.Kind),
            Margin = new Thickness(0, 0, 12, 0), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        if (mark.CanFill)
        {
            var editText = new Button { Content = "テキストの編集", Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 0, 10, 0) };
            editText.Click += (_, _) => EditTextRequested?.Invoke();
            commands.Children.Add(editText);
        }
        if (mark.Kind == "ellipse")
        {
            circleToggle = new CheckBox { Content = "真円", VerticalAlignment = VerticalAlignment.Center,
                IsChecked = false,
                ToolTip = "縦横を同じ大きさにして、真円を保つ" };
            circleToggle.Checked += (_, _) => { if (!syncing) ChangeFormat(MakeCircle); };
            commands.Children.Add(circleToggle);
        }
        root.Children.Add(commands);
        if (mark.CanRotate)
            root.Children.Add(new TextBlock { Text = "Shift で縦横比を維持　Ctrl で中心を固定", Margin = new Thickness(0, 0, 0, 7) });
        if (arrow) root.Children.Add(new TextBlock { Text = "○ 起点  ──▶  先端\n端の丸で長さ・向き、中央の移動マークで移動", FontSize = 12,
            Margin = new Thickness(0, 0, 0, 9) });
        var formats = new StackPanel { Orientation = Orientation.Horizontal };
        formats.Children.Add(new TextBlock { Text = "太さ", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) });
        sizePicker = new TextBox { Width = 54, Height = 30, Padding = new Thickness(5, 2, 5, 2), VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "線の太さ", Margin = new Thickness(0, 0, 7, 0) };
        formats.Children.Add(FontSizeControls.Wrap(sizePicker, stroke: true));
        formats.Children.Add(new TextBlock { Text = sizeUnit, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
        if (area) { formats.Children.Clear(); formats.Children.Add(new TextBlock { Text = "角の丸で範囲・中央の移動マークで移動", Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center }); }
        if (mark.CanRotate) formats.Children.Add(new TextBlock { Text = "枠線", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        colorSwatch = new Border { Width = 18, Height = 18, Background = new SolidColorBrush(mark.Color),
            BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(2) };
        colorPicker = new Button { Content = colorSwatch, ToolTip = highlight ? "ハイライトの色" : mark.CanRotate ? "枠線の色" : "矢印・線の色",
            Width = 46, Height = 34 };
        formats.Children.Add(colorPicker); root.Children.Add(formats);
        colorPalette = new EditorColorPalette(colorPicker, EditorInkColors.Choices,
            selected => { SetAppearance(Mark.Size, selected); AppearanceChanged?.Invoke(); });
        if (mark.CanFill)
        {
            var fills = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 7, 0, 0) };
            fills.Children.Add(new TextBlock { Text = "塗りつぶし", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) });
            fillSwatch = new Border { Width = 18, Height = 18, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(2) };
            var picker = new Button { Content = fillSwatch, ToolTip = "塗りつぶしの色", Width = 46, Height = 34 };
            fillPalette = new EditorColorPalette(picker, EditorInkColors.Choices, selected => SetFill(selected));
            var none = new Button { Content = "塗りつぶしなし", Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(8, 0, 0, 0) };
            none.Click += (_, _) => SetFill(null);
            noOutline = new CheckBox { Content = "枠線なし", Margin = new Thickness(10, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center, ToolTip = "塗りつぶしや文字のある図形の枠線を消す" };
            noOutline.Click += (_, _) => ChangeFormat(() => SetMark(Mark with { NoOutline = noOutline.IsChecked == true }));
            fills.Children.Add(picker); fills.Children.Add(none); fills.Children.Add(noOutline);
            root.Children.Add(fills);
        }
        var card = new Border { Child = root, Padding = new Thickness(12), Margin = new Thickness(8), Background = new SolidColorBrush(Color.FromArgb(220, 255, 255, 255)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(203, 213, 225)), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9),
            Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 3, Opacity = .18, Color = Colors.Black } };
        ThemeManager.StyleCard(card);
        card.SetValue(TextElement.FontFamilyProperty, new FontFamily("Yu Gothic UI")); card.SetValue(TextElement.FontSizeProperty, 12.0);
        palette = new Popup { Child = card, PlacementTarget = this, Placement = PlacementMode.Bottom, VerticalOffset = 12, AllowsTransparency = true, StaysOpen = true };
        sizePicker.TextChanged += (_, _) =>
        {
            if (syncing || !double.TryParse(sizePicker.Text, out double size) || !double.IsFinite(size) || size <= 0 || size > 1000) return;
            Mark = Mark with { Size = size }; Refresh(); AppearanceChanged?.Invoke();
        };
        card.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { cancel(); e.Handled = true; }
            else if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && e.Key == Key.Enter) { accept(); e.Handled = true; }
            else if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && e.Key == Key.S) { SaveRequested?.Invoke(); e.Handled = true; }
        };
        card.PreviewMouseWheel += (_, e) => { if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) { ZoomRequested?.Invoke(e.Delta); e.Handled = true; } };
        Loaded += (_, _) =>
        {
            owner = Window.GetWindow(this);
            if (owner != null) { owner.Deactivated += HidePalette; owner.Activated += RestorePalette; }
            RestorePalette();
        };
        Unloaded += (_, _) =>
        {
            ClosePalette();
            if (owner != null) { owner.Deactivated -= HidePalette; owner.Activated -= RestorePalette; }
            owner = null;
        };
        LayoutUpdated += (_, _) => RepositionPalette();
        SetMark(mark);
    }
    private void HidePalette(object? sender, EventArgs e) => ClosePalette();
    private void RestorePalette(object? sender = null, EventArgs? e = null)
    {
        if (IsLoaded && paletteVisible && dragStart == null) palette.IsOpen = true;
    }
    internal void ShowPalette(bool visible)
    {
        paletteVisible = visible;
        if (visible) RestorePalette(); else ClosePalette();
    }
    internal void ClosePalette() { colorPalette.Close(); fillPalette?.Close(); palette.IsOpen = false; }
    private void RepositionPalette()
    {
        // 画面の切替中はUnloaded前でも表示先が外れるため、座標変換できない。
        if (!IsLoaded || !palette.IsOpen || PresentationSource.FromVisual(this) == null) return;
        Point now = PointToScreen(new Point());
        if ((now - lastScreenPoint).Length < .1) return;
        lastScreenPoint = now; palette.HorizontalOffset += .01; palette.HorizontalOffset -= .01;
    }
    internal void SelectFormattingForTest(double size, int colorIndex)
    {
        sizePicker.Text = size.ToString(CultureInfo.CurrentCulture);
        colorPalette.SelectForTest(colorIndex);
    }
    private Thumb Handle(string tip, Cursor cursor)
    {
        var thumb = new Thumb { Width = 18 * unit, Height = 18 * unit, Background = Brushes.LightBlue, BorderBrush = Brushes.DodgerBlue, BorderThickness = new Thickness(unit), Cursor = cursor, ToolTip = tip };
        Children.Add(thumb); return thumb;
    }
    private void UpdateHandleSizes()
    {
        if (rotate != null)
        {
            rotate.Width = rotate.Height = 23 * unit;
            var face = new FrameworkElementFactory(typeof(Border));
            face.SetValue(Border.BackgroundProperty, Brushes.White);
            face.SetValue(Border.BorderBrushProperty, Brushes.DodgerBlue);
            face.SetValue(Border.BorderThicknessProperty, new Thickness(1.2 * unit));
            face.SetValue(Border.CornerRadiusProperty, new CornerRadius(12 * unit));
            var icon = new FrameworkElementFactory(typeof(TextBlock));
            icon.SetValue(TextBlock.TextProperty, "↻");
            icon.SetValue(TextBlock.FontSizeProperty, 17 * unit);
            icon.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(20, 80, 106)));
            icon.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            icon.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
            face.AppendChild(icon);
            rotate.Template = new ControlTemplate(typeof(Thumb)) { VisualTree = face };
        }
        foreach (var thumb in Children.OfType<Thumb>().Where(t => t != rotate))
        {
            thumb.Width = thumb.Height = (thumb == move ? 20 : thumb == adjust ? 9 : Mark.CanRotate ? 11 : 14) * unit;
            thumb.BorderThickness = new Thickness(unit);
            if (thumb == adjust)
            {
                var diamond = new FrameworkElementFactory(typeof(Border));
                diamond.SetValue(Border.BackgroundProperty, Brushes.Gold);
                diamond.SetValue(Border.BorderBrushProperty, Brushes.DarkGoldenrod);
                diamond.SetValue(Border.BorderThicknessProperty, new Thickness(unit));
                thumb.Template = new ControlTemplate(typeof(Thumb)) { VisualTree = diamond };
                thumb.RenderTransformOrigin = new Point(.5, .5);
                thumb.RenderTransform = new RotateTransform(45);
            }
            else if (thumb == move)
            {
                var marker = new FrameworkElementFactory(typeof(Border));
                marker.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(235, 241, 245, 249)));
                marker.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(20, 80, 106)));
                marker.SetValue(Border.BorderThicknessProperty, new Thickness(1.2 * unit));
                marker.SetValue(Border.CornerRadiusProperty, new CornerRadius(3 * unit));
                var symbol = new FrameworkElementFactory(typeof(TextBlock));
                symbol.SetValue(TextBlock.TextProperty, "✥");
                symbol.SetValue(TextBlock.FontSizeProperty, 15 * unit);
                symbol.SetValue(TextBlock.ForegroundProperty, new SolidColorBrush(Color.FromRgb(29, 78, 110)));
                symbol.SetValue(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Center);
                symbol.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
                marker.AppendChild(symbol);
                thumb.Template = new ControlTemplate(typeof(Thumb)) { VisualTree = marker };
            }
            else
            {
                var ring = new FrameworkElementFactory(typeof(System.Windows.Shapes.Ellipse));
                ring.SetValue(System.Windows.Shapes.Shape.FillProperty, Mark.CanRotate ? Brushes.White : Brushes.Transparent);
                ring.SetValue(System.Windows.Shapes.Shape.StrokeProperty, new SolidColorBrush(Color.FromRgb(20, 80, 106)));
                ring.SetValue(System.Windows.Shapes.Shape.StrokeThicknessProperty, 1.2 * unit);
                thumb.Template = new ControlTemplate(typeof(Thumb)) { VisualTree = ring };
            }
        }
    }
    internal void UpdateZoom(double zoom) { unit = 1 / zoom; UpdateHandleSizes(); Refresh(); }
    internal bool ShortcutHintInPaletteForTest => shortcutHint.Parent is StackPanel && shortcutHint.FontSize == 12;
    internal Size TipHandleSizeForTest => new(end.Width, end.Height);
    private Point Clamp(Point point) => new(Math.Clamp(point.X, 0, Width), Math.Clamp(point.Y, 0, Height));
    private static double Angle(Vector vector) => Math.Atan2(vector.Y, vector.X) * 180 / Math.PI;
    private void BindDrag(Thumb thumb, Action<Vector> change)
    {
        thumb.DragStarted += (_, _) => BeginDrag(Mouse.GetPosition(this));
        thumb.DragDelta += (_, e) =>
        {
            if (dragStart == null) return;
            // Thumb 自身も移動するため、常にキャンバス上の開始点を基準にする。
            Mark = dragStart;
            change(Mouse.GetPosition(this) - dragPointer);
            e.Handled = true;
        };
        thumb.DragCompleted += (_, e) => FinishDrag(e.Canceled);
    }
    private void BeginDrag(Point pointer)
    {
        dragStart = Mark;
        dragPointer = pointer;
        ClosePalette();
    }
    private void FinishDrag(bool canceled)
    {
        if (dragStart is not { } original) return;
        dragStart = null;
        if (canceled) { Mark = original; Refresh(); }
        else if (Mark != original) EditCompleted?.Invoke(original, Mark);
        RestorePalette();
    }
    internal void BeginMove(Point pointer) => BeginDrag(pointer);
    internal void MoveTowards(Point pointer, bool? constrain = null)
    {
        if (dragStart == null) return;
        Vector delta = pointer - dragPointer;
        if (constrain ?? Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            if (Math.Abs(delta.X) > Math.Abs(delta.Y)) delta.Y = 0;
            else delta.X = 0;
        }
        Mark = dragStart;
        MoveBy(delta);
    }
    internal void FinishMove(bool canceled) => FinishDrag(canceled);
    internal void BeginRotation(Point pointer)
    {
        if (rotate != null) BeginDrag(pointer);
    }
    internal void RotateTowards(Point pointer, bool snap = false)
    {
        if (dragStart is not { } original || (pointer - original.Center).Length < 2 * unit) return;
        double angle = original.Rotation + Angle(pointer - original.Center) - Angle(dragPointer - original.Center);
        if (snap) angle = Math.Round(angle / 15) * 15;
        angle = Math.IEEERemainder(angle, 360);
        Mark = original with { Rotation = Math.Abs(angle) < .001 ? 0 : angle };
        Refresh();
    }
    internal void FinishRotation(bool canceled) => FinishDrag(canceled);
    internal bool CancelRotationDrag()
    {
        if (Children.OfType<Thumb>().FirstOrDefault(t => t.IsDragging) is not { } active) return false;
        active.CancelDrag();
        return true;
    }
    internal void ResizeForTest(int grip, Vector delta, bool keepAspect = false, bool fromCenter = false)
    {
        BeginDrag(new Point());
        Resize(grip, delta, keepAspect, fromCenter);
        FinishDrag(false);
    }
    private void Resize(int grip, Vector delta, bool keepAspect, bool fromCenter)
    {
        var (sx, sy) = Sides[grip];
        Rect box = new(Mark.Start, Mark.End);
        if (box.Width < .01 || box.Height < .01) return;
        var rotation = Mark.RotationAroundCenter();
        Vector local = Mark.RotationAroundCenter(-1).Value.Transform(delta) * (fromCenter ? 2 : 1);
        double dw = sx * local.X, dh = sy * local.Y;
        if (keepAspect || circleToggle?.IsChecked == true)
        {
            double ratio = Math.Abs(dw / box.Width) >= Math.Abs(dh / box.Height) ? dw / box.Width : dh / box.Height;
            ratio = Math.Max(ratio, Math.Min(1, 1 / Math.Min(box.Width, box.Height)) - 1);
            dw = box.Width * ratio;
            dh = box.Height * ratio;
        }
        else
        {
            dw = Math.Max(Math.Min(0, 1 - box.Width), dw);
            dh = Math.Max(Math.Min(0, 1 - box.Height), dh);
        }

        // 中心の移動量も回転してから加えると、対角または反対辺が画面上で動かない。
        Vector shift = fromCenter ? new Vector() : rotation.Value.Transform(new Vector(sx * dw, sy * dh) * .5);
        double limit = 1;
        foreach (var (x, y) in Sides)
        {
            if (x == 0 || y == 0) continue;
            Point p = rotation.Transform(Mark.Center + new Vector(box.Width * x, box.Height * y) * .5);
            Vector d = shift + rotation.Value.Transform(new Vector(dw * x, dh * y) * .5);
            if (d.X > .00001 && p.X <= Width) limit = Math.Min(limit, (Width - p.X) / d.X);
            if (d.X < -.00001 && p.X >= 0) limit = Math.Min(limit, -p.X / d.X);
            if (d.Y > .00001 && p.Y <= Height) limit = Math.Min(limit, (Height - p.Y) / d.Y);
            if (d.Y < -.00001 && p.Y >= 0) limit = Math.Min(limit, -p.Y / d.Y);
        }
        Point center = Mark.Center + shift * limit;
        Vector half = new((box.Width + dw * limit) / 2, (box.Height + dh * limit) / 2);
        if (Mark.Start.X > Mark.End.X) half.X *= -1;
        if (Mark.Start.Y > Mark.End.Y) half.Y *= -1;
        Mark = Mark with { Start = center - half, End = center + half };
        Refresh();
    }
    internal void MoveEndpoint(bool first, Vector delta)
    {
        if (Mark.CanRotate)
        {
            Point p = first ? Mark.Start : Mark.End;
            int grip = p.Y < Mark.Center.Y ? (p.X < Mark.Center.X ? 0 : 2) : (p.X < Mark.Center.X ? 6 : 4);
            Resize(grip, delta, false, false);
            return;
        }
        Point startPoint = first ? Clamp(Mark.Start + delta) : Mark.Start;
        Point endPoint = first ? Mark.End : Clamp(Mark.End + delta);
        if (Mark.StrokePoints != null || Mark.HighlightBoxes != null)
        {
            Rect old = new(Mark.Start, Mark.End), next = new(startPoint, endPoint);
            if (next.Width < .1 || next.Height < .1) { Refresh(); return; }
            Point Map(Point p) => new(next.Left + (p.X - old.Left) * next.Width / Math.Max(.1, old.Width), next.Top + (p.Y - old.Top) * next.Height / Math.Max(.1, old.Height));
            Mark = Mark with { StrokePoints = Mark.StrokePoints?.Select(Map).ToArray(), HighlightBoxes = Mark.HighlightBoxes?.Select(b => new Rect(Map(b.TopLeft), Map(b.BottomRight))).ToArray() };
        }
        Mark = Mark with { Start = startPoint, End = endPoint };
        if (SnapEndpoint != null) Mark = SnapEndpoint(Mark, first);
        Refresh();
    }
    internal void MoveBy(Vector delta)
    {
        Rect bounds = Mark.RotationAroundCenter().TransformBounds(new Rect(Mark.Start, Mark.End));
        delta.X = Math.Clamp(delta.X, Math.Min(0, -bounds.Left), Math.Max(0, Width - bounds.Right));
        delta.Y = Math.Clamp(delta.Y, Math.Min(0, -bounds.Top), Math.Max(0, Height - bounds.Bottom));
        Mark = Mark.Offset(delta);
        Refresh();
    }
    internal void SetAppearance(double size, Color color)
    {
        Mark = Mark with { Size = size, Color = color };
        syncing = true;
        sizePicker.Text = size.ToString(CultureInfo.CurrentCulture);
        colorSwatch.Background = new SolidColorBrush(color);
        syncing = false;
        Refresh();
    }
    internal void SetMark(EditMark mark)
    {
        Mark = mark;
        if (fillSwatch != null)
        {
            fillSwatch.Background = mark.Fill is Color fill ? new SolidColorBrush(fill) : Brushes.Transparent;
            fillSwatch.Child = mark.Fill == null ? new System.Windows.Shapes.Line
            {
                X1 = 0, Y1 = 16, X2 = 16, Y2 = 0, Stroke = Brushes.Firebrick, StrokeThickness = 1.5
            } : null;
        }
        if (noOutline != null)
        {
            noOutline.IsEnabled = mark.Fill != null || !string.IsNullOrWhiteSpace(mark.Text);
            noOutline.IsChecked = mark.NoOutline && noOutline.IsEnabled;
        }
        if (circleToggle != null && Math.Abs(Math.Abs(mark.End.X - mark.Start.X) - Math.Abs(mark.End.Y - mark.Start.Y)) >= .01)
            circleToggle.IsChecked = false;
        SetAppearance(mark.Size, mark.Color);
    }
    private void ChangeFormat(Action action)
    {
        var original = Mark;
        action();
        if (Mark != original) EditCompleted?.Invoke(original, Mark);
    }
    internal void SetFill(Color? fill)
    {
        if (Mark.CanFill && Mark.Fill != fill)
            ChangeFormat(() => SetMark(Mark with { Fill = fill, NoOutline = Mark.NoOutline && (fill != null || !string.IsNullOrWhiteSpace(Mark.Text)) }));
    }
    private void Refresh()
    {
        var rotation = Mark.RotationAroundCenter();
        Rect bounds = new(Mark.Start, Mark.End);
        Point center = Mark.Center;
        Rect selected = rotation.TransformBounds(bounds);
        if (move != null)
        {
            Place(start, Mark.Start); Place(end, Mark.End); Place(move, center);
        }
        if (rotate != null)
        {
            for (int i = 0; i < resizeHandles.Count; i++)
            {
                var (x, y) = Sides[i];
                Place(resizeHandles[i], rotation.Transform(center + new Vector(x * bounds.Width, y * bounds.Height) * .5));
                int direction = (i + (int)Math.Round(Mark.Rotation / 45) % 4 + 4) % 4;
                resizeHandles[i].Cursor = direction switch
                {
                    0 => Cursors.SizeNWSE, 1 => Cursors.SizeNS, 2 => Cursors.SizeNESW, _ => Cursors.SizeWE
                };
            }
            if (adjust != null)
                Place(adjust, rotation.Transform(new Point(bounds.Left + (.15 + Mark.Adjustment * .7) * bounds.Width, bounds.Top + bounds.Height * .22)));
            Point[] edges = [new(center.X, bounds.Top), new(bounds.Right, center.Y),
                new(bounds.Left, center.Y), new(center.X, bounds.Bottom)];
            foreach (Point edge in edges)
            {
                rotationAnchor = rotation.Transform(edge);
                Vector outward = rotationAnchor - center;
                if (outward.Length < .01) continue;
                outward.Normalize();
                Point candidate = rotationAnchor + outward * (25 * unit + Mark.Size / 2);
                rotationHandle = Clamp(candidate);
                if (candidate.X >= 12 * unit && candidate.X <= Width - 12 * unit &&
                    candidate.Y >= 12 * unit && candidate.Y <= Height - 12 * unit) break;
            }
            Place(rotate, rotationHandle);
            selected.Union(rotationHandle);
        }
        selected.Inflate(12 * unit, 12 * unit);
        palette.PlacementRectangle = selected;
        if (DrawInSurface && Parent is EditSurface surface) surface.InvalidateVisual();
        RepositionPalette();
        UpdateArrowPreview();
        InvalidateVisual();
    }
    private void UpdateArrowPreview()
    {
        arrowPreview?.InvalidateVisual();
    }
    private void Place(Thumb thumb, Point point) { SetLeft(thumb, point.X - thumb.Width / 2); SetTop(thumb, point.Y - thumb.Height / 2); }
    // 本体への操作は親のキャンバスに任せ、子の操作点だけがマウスを受け取る。
    protected override HitTestResult? HitTestCore(PointHitTestParameters hitTestParameters) => null;
    protected override void OnRender(DrawingContext context)
    {
        base.OnRender(context);
        if (!DrawInSurface) EditDrawing.DrawMark(context, Mark);
        if (rotate != null)
        {
            var frame = new Pen(new SolidColorBrush(Color.FromRgb(102, 120, 136)), unit);
            context.PushTransform(Mark.RotationAroundCenter());
            context.DrawRectangle(null, frame, new Rect(Mark.Start, Mark.End));
            context.Pop();
            context.DrawLine(frame, rotationAnchor, rotationHandle);
        }
    }
}
