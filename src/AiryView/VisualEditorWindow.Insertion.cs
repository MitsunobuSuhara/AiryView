using System.Windows.Input;

namespace AiryView;

// 接続先は重なり順やページ内の配列番号が変わっても追跡できるよう、図形ごとのIDで記録する。
internal readonly record struct ShapeAnchor(Guid Id, int Side)
{
    internal Point Position(EditMark mark) => Points(mark)[Side];

    internal static Point[] Points(EditMark mark)
    {
        var rect = new Rect(mark.Start, mark.End);
        var center = mark.Center;
        // 三角形や平行四辺形では外接枠の中央と実際の輪郭が離れる。中心線と塗りの交点を使う。
        if (rect.Width > .1 && rect.Height > .1 && mark.Kind is not ("rectangle" or "ellipse" or "roundRect" or "verticalText"))
        {
            var shape = ShapeCatalog.Create(mark.Kind, rect, mark.Adjustment);
            Rect Strip(Rect strip) => Geometry.Combine(shape, new RectangleGeometry(strip), GeometryCombineMode.Intersect, null, .01, ToleranceType.Absolute).Bounds;
            var across = Strip(new Rect(rect.Left, center.Y - .02, rect.Width, .04));
            var down = Strip(new Rect(center.X - .02, rect.Top, .04, rect.Height));
            if (!across.IsEmpty) { rect.X = across.Left; rect.Width = across.Width; }
            if (!down.IsEmpty) { rect.Y = down.Top; rect.Height = down.Height; }
        }
        var rotation = mark.RotationAroundCenter();
        Point[] points = [new(center.X, rect.Top), new(rect.Right, center.Y), new(center.X, rect.Bottom), new(rect.Left, center.Y)];
        return Array.ConvertAll(points, rotation.Transform);
    }
}

internal sealed partial class VisualEditorWindow
{
    private const string SelectionHint = "選択と移動　追加した図形は輪郭をドラッグ。文字はクリックしてから枠線をドラッグします。";
    private readonly Button selectButton;
    private readonly ShapeGallery gallery;
    private ShapePreset? insertion;
    private bool selectMode;
    private bool AddingVertices => insertion?.Kind is "curve" or "freeform";

    private void SetShapeTool(ShapePreset? preset, bool select)
    {
        CommitEdits(); CancelCrop();
        LeaveHighlight();
        insertion = preset; selectMode = select;
        surface.Cursor = preset == null ? Cursors.Arrow : Cursors.Cross;
        UpdateToolButtons();
        status.Text = preset switch
        {
            null when select => SelectionHint,
            null => "用紙をドラッグして追加",
            { Kind: "curve" or "freeform" } => preset.Name + "　クリックで点を追加 · ダブルクリックまたは Enter で終了 · Esc で取消",
            { Kind: "scribble" } => "フリーハンド　ドラッグで描く · Esc で取消",
            { Kind: "arrow" } => "矢印　起点を押す → 先端の位置で離す · Shift で角度を固定 · Esc で取消",
            _ => preset.Name + "　クリックで挿入 · ドラッグで大きさを指定 · Shift で比率を固定 · Ctrl で中心から描画 · Esc で取消"
        };
        surface.Focus();
    }

    private void StartInsert(Point point, int clicks)
    {
        if (AddingVertices)
        {
            bool close = freehandPoints.Count >= 3 && (point - freehandPoints[0]).Length * zoom < 6;
            if (close) freehandPoints.Add(freehandPoints[0]);
            else AddFreehandPoint(point);
            if (close || clicks >= 2) FinishVertices();
            else PreviewInsert(point);
            return;
        }
        drag = point;
        if (insertion?.Kind == "scribble") AddFreehandPoint(point);
        surface.CaptureMouse();
    }

    private void FinishVertices()
    {
        if (insertion != null && freehandPoints.Count >= 2)
            InsertMark(PointMark(insertion.Kind, freehandPoints.ToArray()));
    }

    private void FinishInsertion()
    {
        if (AddingVertices) FinishVertices();
        if (insertion != null) SetShapeTool(null, true);
    }

    private void PreviewInsert(Point point)
    {
        if (insertion == null) return;
        if (AddingVertices)
        {
            if (freehandPoints.Count == 0) return;
            surface.PendingMark = PointMark(insertion.Kind, [.. freehandPoints, point]);
        }
        else if (drag is Point start)
        {
            if (insertion.Kind == "scribble")
            {
                AddFreehandPoint(point);
                surface.PendingMark = PointMark(insertion.Kind, freehandPoints.ToArray());
            }
            else
            {
                var (a, b) = InsertBounds(insertion, start, point, Keyboard.Modifiers, false);
                if (insertion.Kind == "text") surface.PendingTextBox = new Rect(a, b);
                else surface.PendingMark = ConnectLine(NewShape(insertion, a, b), true);
            }
        }
        else if (insertion.Group == "線" && insertion.Kind != "scribble")
            Connect(NewShape(insertion, point, point), true, true);
        surface.InvalidateVisual();
    }

    private EditMark ConnectLine(EditMark mark, bool preview)
    {
        if (!mark.IsLinkLine) return mark;
        var attached = Connect(Connect(mark, true, false), false, preview);
        return (attached.Start - attached.End).Length < .01 ? mark : attached;
    }

    private EditMark Connect(EditMark line, bool first, bool showPoints)
    {
        if (showPoints) surface.ConnectionPoints = [];
        line = first ? line with { StartLink = null } : line with { EndLink = null };
        if (model == null || !line.IsLinkLine) return line;
        Point point = first ? line.Start : line.End;
        for (int i = model.Frame.Marks.Length - 1; i >= 0; i--)
        {
            var target = model.Frame.Marks[i];
            if (!target.CanFill) continue;
            var box = new Rect(target.Start, target.End); box.Inflate(10 / zoom, 10 / zoom);
            if (!box.Contains(target.RotationAroundCenter(-1).Transform(point))) continue;
            var points = ShapeAnchor.Points(target);
            if (showPoints) surface.ConnectionPoints = points;
            int side = Enumerable.Range(0, points.Length).MinBy(j => (points[j] - point).LengthSquared);
            if ((points[side] - point).Length * zoom <= 10)
            {
                var anchor = new ShapeAnchor(target.FigureId, side);
                return first ? line with { Start = points[side], StartLink = anchor } : line with { End = points[side], EndLink = anchor };
            }
            if (EditDrawing.Hit(target, point, zoom)) break;
        }
        return line;
    }

    private (Point, Point) InsertBounds(ShapePreset preset, Point start, Point end, ModifierKeys keys, bool useDefault)
    {
        double w = surface.Width, h = surface.Height;
        bool line = preset.Group == "線";
        if (useDefault)
        {
            double side = Math.Min(104 / zoom, Math.Min(w, h) * .6);
            Vector size = preset.Kind switch
            {
                "text" => new(Math.Min(w, side * 1.8), side * .62),
                "verticalText" => new(side * .62, Math.Min(h, side * 1.6)),
                "line" or "arrow" or "doubleArrow" => new(side, 0),
                _ when line || preset.Group is "ブロック矢印" or "吹き出し" or "フローチャート" || preset.Kind is "rectangle" or "roundRect" => new(side, side * .68),
                _ => new(side, side)
            };
            start = new(Math.Clamp(start.X - size.X / 2, 0, w - size.X), Math.Clamp(start.Y - size.Y / 2, 0, h - size.Y));
            return (start, start + size);
        }

        Vector delta = end - start;
        bool center = keys.HasFlag(ModifierKeys.Control);
        bool constrain = keys.HasFlag(ModifierKeys.Shift);
        if (line && constrain)
        {
            double angle = Math.Round(Math.Atan2(delta.Y, delta.X) * 4 / Math.PI) * Math.PI / 4;
            delta = delta.Length * new Vector(Math.Cos(angle), Math.Sin(angle));
        }
        else if (!line)
        {
            double min = 4 / zoom;
            double dx = Math.Max(Math.Abs(delta.X), min), dy = Math.Max(Math.Abs(delta.Y), min);
            if (constrain) dx = dy = Math.Max(dx, dy);
            delta = new(Math.CopySign(dx, delta.X), Math.CopySign(dy, delta.Y));
        }
        double roomX = center ? Math.Min(start.X, w - start.X) : delta.X < 0 ? start.X : w - start.X;
        double roomY = center ? Math.Min(start.Y, h - start.Y) : delta.Y < 0 ? start.Y : h - start.Y;
        if (constrain)
        {
            double sx = Math.Abs(delta.X) < 1e-9 ? 1 : roomX / Math.Abs(delta.X);
            double sy = Math.Abs(delta.Y) < 1e-9 ? 1 : roomY / Math.Abs(delta.Y);
            delta *= Math.Min(1, Math.Min(sx, sy));
        }
        else delta = new(Math.Clamp(delta.X, -roomX, roomX), Math.Clamp(delta.Y, -roomY, roomY));
        return (center ? start - delta : start, start + delta);
    }

    private double TextSize => double.TryParse(fontSize.Text, out var n) && n is > 0 and <= 1000 ? n : 16;
    private string FontId => (font.SelectedItem as EditorFont)?.Id ?? "MS Gothic";
    private EditMark NewText(Point point) => new("text", point, point, "", EditorInkColors.At(color.SelectedIndex), TextSize, FontId, bold.IsChecked == true);
    private EditMark NewShape(ShapePreset preset, Point a, Point b)
    {
        if (preset.Group != "線") { var bounds = new Rect(a, b); a = bounds.TopLeft; b = bounds.BottomRight; }
        bool vertical = preset.Kind == "verticalText";
        double weight = double.TryParse(stroke.Text, out var n) && n is > 0 and <= 1000 ? n : 2;
        return new(preset.Kind, a, b, "", EditorInkColors.At(color.SelectedIndex), weight, FontId, bold.IsChecked == true,
            LabelSize: TextSize, NoOutline: vertical);
    }

    private EditMark PointMark(string kind, Point[] points)
    {
        var box = Rect.Empty;
        foreach (var p in points) box.Union(p);
        box.Width = Math.Max(.1, box.Width); box.Height = Math.Max(.1, box.Height);
        return NewShape(insertion!, box.TopLeft, box.BottomRight) with { Kind = kind, StrokePoints = points };
    }

    private void CompleteInsert(Point start, Point end, ModifierKeys keys)
    {
        if (insertion is not { } preset) return;
        if (preset.Kind == "scribble")
        {
            AddFreehandPoint(end);
            if (freehandPoints.Count >= 2) InsertMark(PointMark(preset.Kind, freehandPoints.ToArray()));
            else CancelDrag();
            return;
        }
        var (a, b) = InsertBounds(preset, start, end, keys, (end - start).Length * zoom < 3);
        if ((b - a).Length < .01 || (preset.Group != "線" && (Math.Abs(a.X - b.X) < .01 || Math.Abs(a.Y - b.Y) < .01)))
        { CancelDrag(); return; }
        if (preset.Kind == "text")
        {
            SetShapeTool(null, true);
            BeginText(a, create: true);
            textEditor?.SetBoxFromDrag(a, b); textEditor?.Input.Focus();
            ShapeNames.Remember(preset.Kind);
            return;
        }
        var mark = NewShape(preset, a, b);
        if (preset.Kind == "verticalText")
        {
            SetShapeTool(null, true); BeginShape(mark); EditLabel();
        }
        else InsertMark(ConnectLine(mark, false));
    }

    private void InsertMark(EditMark mark)
    {
        if (model == null) return;
        SetShapeTool(null, true);
        model.Add(mark); UpdateSurface();
        ShapeNames.Remember(mark.Kind);
        BeginShape(mark, model.Frame.Marks.Length - 1);
    }
}
