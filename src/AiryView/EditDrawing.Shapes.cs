using System.Globalization;

namespace AiryView;

internal static partial class EditDrawing
{
    private static Pen StrokePen(double size) => new(Brushes.Black, size)
        { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };

    private static Geometry Figure(EditMark mark)
    {
        var bounds = new Rect(mark.Start, mark.End);
        if (bounds.Width < .001 || bounds.Height < .001) return Geometry.Empty;
        var figure = ShapeCatalog.Create(mark.Kind == "verticalText" ? "rectangle" : mark.Kind, bounds, mark.Adjustment);
        if (mark.Rotation != 0) figure.Transform = mark.RotationAroundCenter();
        return figure;
    }

    private static Geometry Connector(EditMark mark, Pen pen)
    {
        bool elbow = mark.Kind.StartsWith("elbow", StringComparison.Ordinal);
        bool smooth = mark.Kind.StartsWith("curved", StringComparison.Ordinal);
        bool both = mark.Kind is "doubleArrow" or "elbowBoth" or "curvedBoth";
        bool arrow = both || mark.Kind is "elbowArrow" or "curvedArrow";
        var start = mark.Start; var end = mark.End;
        Vector delta = end - start;
        if (delta.Length < .01) return Geometry.Empty;
        bool bent = (elbow || smooth) && Math.Abs(delta.X) > .01 && Math.Abs(delta.Y) > .01;
        bool vertical = Math.Abs(delta.Y) > Math.Abs(delta.X);
        Vector direction = !bent ? delta / delta.Length : vertical ? new Vector(0, Math.Sign(delta.Y)) : new Vector(Math.Sign(delta.X), 0);
        double length = Math.Min(bent ? Math.Max(Math.Abs(delta.X), Math.Abs(delta.Y)) * .48 : delta.Length / (both ? 2 : 1), Math.Max(6, mark.Size * 4));
        var heads = new StreamGeometry();
        using (var dc = heads.Open())
        {
            Point Tip(Point point, Vector axis)
            {
                Point back = point - axis * length;
                Vector side = new(-axis.Y * length * .45, axis.X * length * .45);
                dc.BeginFigure(point, true, true);
                dc.LineTo(back + side, true, false); dc.LineTo(back - side, true, false);
                return back;
            }
            if (arrow) { end = Tip(end, direction); pen.EndLineCap = PenLineCap.Flat; }
            if (both) { start = Tip(start, -direction); pen.StartLineCap = PenLineCap.Flat; }
        }
        var line = new StreamGeometry();
        using (var dc = line.Open())
        {
            dc.BeginFigure(start, false, false);
            Point p = vertical ? new(start.X, mark.Center.Y) : new(mark.Center.X, start.Y);
            Point q = vertical ? new(end.X, mark.Center.Y) : new(mark.Center.X, end.Y);
            if (bent && smooth) dc.BezierTo(p, q, end, true, true);
            else
            {
                if (bent) { dc.LineTo(p, true, false); dc.LineTo(q, true, false); }
                dc.LineTo(end, true, false);
            }
        }
        var shaft = line.GetWidenedPathGeometry(pen);
        return arrow ? Geometry.Combine(shaft, heads, GeometryCombineMode.Union, null) : shaft;
    }

    internal static Rect LabelBounds(EditMark mark)
    {
        var box = new Rect(mark.Start, mark.End);
        if (mark.Kind.StartsWith("wedge", StringComparison.Ordinal) || mark.Kind == "cloudCallout") box.Height *= .72;
        double inset = Math.Min(Math.Min(box.Width, box.Height) * .08, mark.LabelSize * .45);
        box.Inflate(-inset, -inset);
        return box;
    }

    private static Geometry LabelGeometry(EditMark mark)
    {
        Rect box = LabelBounds(mark);
        if (box.Width < 1 || box.Height < 1) return Geometry.Empty;
        var typeface = EditorFonts.Typeface(mark.FontId, mark.Bold);
        Geometry geometry;
        if (mark.Kind == "verticalText")
        {
            var columns = new GeometryGroup { FillRule = FillRule.Nonzero };
            double x = box.Right - mark.LabelSize, y = box.Top;
            var elements = StringInfo.GetTextElementEnumerator(mark.Text.Replace("\r", ""));
            while (elements.MoveNext())
            {
                string ch = elements.GetTextElement();
                if (ch == "\n" || y + mark.LabelSize > box.Bottom)
                {
                    x -= mark.LabelSize * 1.2; y = box.Top;
                    if (ch == "\n") continue;
                }
                if (x < box.Left) break;
                var glyph = new FormattedText(ch, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, mark.LabelSize, Brushes.Black, 1);
                columns.Children.Add(glyph.BuildGeometry(new Point(x + (mark.LabelSize - glyph.Width) / 2, y)));
                y += mark.LabelSize * 1.12;
            }
            geometry = columns;
        }
        else
        {
            var text = new FormattedText(mark.Text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, mark.LabelSize, Brushes.Black, 1)
            {
                TextAlignment = TextAlignment.Center, MaxTextWidth = box.Width, MaxTextHeight = box.Height,
                Trimming = TextTrimming.None
            };
            geometry = text.BuildGeometry(new Point(box.Left, box.Top + (box.Height - text.Height) / 2));
        }
        var result = Geometry.Combine(geometry, new RectangleGeometry(box), GeometryCombineMode.Intersect, null, .02, ToleranceType.Absolute);
        result.Transform = mark.RotationAroundCenter();
        return result;
    }

    private static IEnumerable<(Geometry Geometry, Color Color)> Layers(EditMark mark)
    {
        if (mark.Kind == "text")
        {
            foreach (var text in TextShapes(mark)) yield return text;
            yield break;
        }
        if (!mark.CanRotate) { yield return (ShapeGeometry(mark), Ink(mark)); yield break; }

        Geometry figure = Figure(mark);
        if (mark.CanFill && mark.Fill is Color fill) yield return (figure, fill);
        if (!mark.NoOutline || (mark.Fill == null && string.IsNullOrEmpty(mark.Text)))
            yield return (figure.GetWidenedPathGeometry(StrokePen(mark.Size), .02, ToleranceType.Absolute), Ink(mark));
        if (mark.CanFill && !string.IsNullOrWhiteSpace(mark.Text))
        {
            Color bg = mark.Fill ?? Colors.White;
            var ink = bg.R * .299 + bg.G * .587 + bg.B * .114 < 150 ? Colors.White : Colors.Black;
            yield return (LabelGeometry(mark), ink);
        }
    }

    internal static IEnumerable<PdfDrawingShape> PdfLayers(EditMark mark, double width, double height)
    {
        foreach (var (geometry, color) in Layers(mark))
        {
            var clipped = Clip(geometry, width, height);
            if (color.A != 0 && clipped.Figures.Count > 0) yield return new(clipped, color);
        }
    }

    internal static bool Hit(EditMark mark, Point point, double zoom)
    {
        if (mark.Kind.StartsWith("highlight", StringComparison.Ordinal)) return ShapeGeometry(mark).FillContains(point);
        if (mark.CanRotate)
        {
            var figure = Figure(mark);
            return (mark.Fill.HasValue && figure.FillContains(point))
                || (mark.Text.Length > 0 && LabelBounds(mark).Contains(mark.RotationAroundCenter(-1).Transform(point)))
                || figure.StrokeContains(StrokePen(Math.Max(mark.Size, 6 / zoom)), point);
        }
        var line = ShapeGeometry(mark);
        return line.FillContains(point) || line.StrokeContains(StrokePen(10 / zoom), point);
    }
}
