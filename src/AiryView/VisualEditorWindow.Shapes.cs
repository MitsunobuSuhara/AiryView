using System.Windows.Automation;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace AiryView;

internal sealed partial class VisualEditorWindow
{
    private EditMark? copiedShape;
    private Point? bodyStart;
    private bool movingBody, copyOnDrag;
    private TextBox? labelInput;
    private EditMark? labelOriginal;

    private void RecordShapeEdit(EditMark before, EditMark after)
    {
        if (model == null || before == after) return;
        // 挿入、書式変更、ドラッグをそれぞれ一度の「元に戻す」で取り消せるようにする。
        if (editingIndex < 0)
        {
            model.Add(before);
            editingIndex = model.Frame.Marks.Length - 1;
        }
        else model.Replace(editingIndex, before);
        if (copyOnDrag && movingBody)
        {
            after = after.Duplicate();
            shapeEditor?.SetMark(after);
            model.Add(after); editingIndex = model.Frame.Marks.Length - 1;
        }
        else model.Replace(editingIndex, after);
        surface.EditingMarkIndex = editingIndex;
        UpdatePreviewOrder();
        UpdateShapeHint(after);
        UpdateSurface(); surface.Focus();
    }

    private void SelectAndMove(int index, Point point, int clicks, ModifierKeys modifiers)
    {
        if (model == null) return;
        var mark = model.Frame.Marks[index];
        BeginShape(mark, index);
        if (clicks == 2 && mark.CanFill) { EditLabel(); return; }
        copyOnDrag = modifiers.HasFlag(ModifierKeys.Control);
        if (copyOnDrag && model.Frame.Marks.Length >= 500) throw new IOException("1ページの書き込みは500個までです。");
        if (surface.CaptureMouse()) bodyStart = point;
    }

    private void MoveBody(Point point)
    {
        if (bodyStart is not Point start || shapeEditor == null) return;
        if (!movingBody)
        {
            if ((point - start).Length * zoom < 3) return;
            movingBody = true;
            if (copyOnDrag) { surface.EditingMarkIndex = -1; UpdatePreviewOrder(); }
            shapeEditor.BeginMove(start);
            surface.Cursor = Cursors.SizeAll;
        }
        shapeEditor.MoveTowards(point);
    }

    private void EndBodyMove(bool cancel)
    {
        bodyStart = null;
        if (movingBody) shapeEditor?.FinishMove(cancel);
        movingBody = copyOnDrag = false;
        surface.EditingMarkIndex = editingIndex;
        UpdatePreviewOrder();
        surface.PendingMark = null; surface.Cursor = Cursors.Arrow;
        if (surface.IsMouseCaptured) surface.ReleaseMouseCapture();
        surface.InvalidateVisual();
    }

    private void UpdatePreviewOrder()
    {
        // 選択中も後から挿入した図形の下で描き、操作点だけ手前に出す。
        surface.PreviewShape = surface.EditingMarkIndex >= 0 ? shapeEditor : null;
        if (shapeEditor != null) shapeEditor.DrawInSurface = surface.PreviewShape != null;
        surface.InvalidateVisual(); shapeEditor?.InvalidateVisual();
    }

    private void EditLabel()
    {
        if (labelInput != null || shapeEditor?.Mark is not { CanFill: true } mark) return;
        labelOriginal = mark;
        var area = EditDrawing.LabelBounds(mark);
        double w = Math.Min(surface.Width, Math.Max(68 / zoom, area.Width));
        double h = Math.Min(surface.Height, Math.Max(mark.LabelSize * 1.5, area.Height));
        labelInput = new TextBox
        {
            Text = mark.Text, FontSize = mark.LabelSize, FontFamily = EditorFonts.Family(mark.FontId),
            FontWeight = mark.Bold ? FontWeights.Bold : FontWeights.Normal,
            Width = w, Height = h, Margin = default, Padding = default, MinHeight = 0, MinWidth = 0,
            TextAlignment = TextAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MaxLength = 4096, BorderBrush = Brushes.DodgerBlue,
            RenderTransformOrigin = new(.5, .5), RenderTransform = new RotateTransform(mark.Rotation)
        };
        AutomationProperties.SetName(labelInput, "図形内の文字");
        var center = mark.RotationAroundCenter().Transform(area.TopLeft + new Vector(area.Width, area.Height) * .5);
        Canvas.SetLeft(labelInput, Math.Clamp(center.X - w / 2, 0, surface.Width - w));
        Canvas.SetTop(labelInput, Math.Clamp(center.Y - h / 2, 0, surface.Height - h));
        shapeEditor.ShowPalette(false);
        shapeEditor.IsHitTestVisible = false;
        surface.Children.Add(labelInput);
        labelInput.Focus(); labelInput.SelectAll();
        status.Text = "図形内の文字を入力 · Ctrl+Enter で確定 · Esc で取消" +
            (mark.Kind == "verticalText" ? " · 確定すると縦書きになります" : "");
    }

    private void UpdateLabelFormat()
    {
        if (shapeEditor?.Mark is not { CanFill: true } mark) return;
        shapeEditor.SetMark(mark with { LabelSize = TextSize, FontId = FontId, Bold = bold.IsChecked == true });
        if (labelInput == null) return;
        labelInput.FontFamily = EditorFonts.Family(FontId);
        labelInput.FontSize = TextSize;
        labelInput.FontWeight = bold.IsChecked == true ? FontWeights.Bold : FontWeights.Normal;
    }

    private void FinishLabel(bool accept)
    {
        if (labelInput == null || shapeEditor == null) return;
        string value = labelInput.Text.Replace("\r\n", "\n");
        surface.Children.Remove(labelInput); labelInput = null;
        shapeEditor.IsHitTestVisible = true;
        if (labelOriginal is { } before)
        {
            labelOriginal = null;
            if (editingIndex < 0 && before.Kind == "verticalText")
            {
                if (!accept || string.IsNullOrWhiteSpace(value)) { CancelEdits(); surface.Focus(); return; }
                var added = shapeEditor.Mark with { Text = value };
                CancelEdits(); InsertMark(added);
                return;
            }
            shapeEditor.SetMark(accept ? shapeEditor.Mark with { Text = value } : before);
            if (accept) RecordShapeEdit(before, shapeEditor.Mark);
            else SyncInlineFormatting();
        }
        shapeEditor.ShowPalette(true); surface.Focus();
        status.Text = "ダブルクリックで文字を編集 · Ctrl+D で複製 · Delete で削除";
    }

    private void PasteShape(EditMark original)
    {
        if (model == null) return;
        SetShapeTool(null, true);
        Rect bounds = original.RotationAroundCenter().TransformBounds(new Rect(original.Start, original.End));
        double step = 14 / zoom;
        static double Offset(double start, double end, double span, double step)
        {
            if (end - start > span) return span / 2 - (start + end) / 2;
            return Math.Clamp(end + step <= span ? step : -step, -start, span - end);
        }
        var mark = original.Duplicate().Offset(new Vector(Offset(bounds.Left, bounds.Right, surface.Width, step),
            Offset(bounds.Top, bounds.Bottom, surface.Height, step)));
        model.Add(mark); UpdateSurface();
        BeginShape(mark, model.Frame.Marks.Length - 1);
    }

    private void ReorderShape(int target)
    {
        if (model == null || shapeEditor == null) return;
        int from = editingIndex >= 0 ? editingIndex : model.Frame.Marks.Length;
        CommitEdits();
        model.Reorder(from, Math.Clamp(target, 0, model.Frame.Marks.Length - 1));
        UpdateSurface();
    }

    private bool ShapeKey(Key key, ModifierKeys keys, IInputElement? focus)
    {
        if (labelInput != null)
        {
            if (key == Key.Escape || key == Key.Enter && keys.HasFlag(ModifierKeys.Control))
            { FinishLabel(key != Key.Escape); return true; }
            return false;
        }
        if (focus is TextBoxBase || busy || model == null) return false;
        if (bodyStart.HasValue)
        {
            if (key == Key.Escape) EndBodyMove(true);
            return true;
        }
        if (insertion != null && key == Key.Escape) { SetShapeTool(null, true); return true; }
        if (AddingVertices && key == Key.Enter) { FinishVertices(); return true; }
        if (AddingVertices && key == Key.Back && freehandPoints.Count > 0)
        {
            freehandPoints.RemoveAt(freehandPoints.Count - 1);
            surface.PendingMark = null; surface.InvalidateVisual(); return true;
        }
        if (textEditor != null || cropMode || drag.HasValue || (focus != surface && focus != shapeEditor)) return false;
        if (keys == ModifierKeys.Control && key == Key.V && copiedShape != null) { PasteShape(copiedShape); return true; }
        if (shapeEditor is not { } editor) return false;
        if (keys == ModifierKeys.Control)
        {
            switch (key)
            {
                case Key.D: PasteShape(editor.Mark); return true;
                case Key.C: copiedShape = editor.Mark; return true;
                case Key.X: copiedShape = editor.Mark; editor.DeleteSelected(); return true;
            }
        }
        if (key == Key.F2 && editor.Mark.CanFill) { EditLabel(); return true; }
        if (keys != ModifierKeys.None && keys != ModifierKeys.Shift) return false;
        Vector delta = key switch
        {
            Key.Left => new(-1, 0), Key.Right => new(1, 0),
            Key.Up => new(0, -1), Key.Down => new(0, 1), _ => default
        };
        if (delta.LengthSquared == 0) return false;
        var before = editor.Mark;
        editor.MoveBy(delta * (keys == ModifierKeys.Shift ? 10 : 1));
        RecordShapeEdit(before, editor.Mark);
        return true;
    }

    private void OpenShapeMenu(object sender, MouseButtonEventArgs e)
    {
        if (model == null || busy || cropMode || labelInput != null || textEditor != null || bodyStart.HasValue) return;
        if (insertion != null) { SetShapeTool(null, true); e.Handled = true; return; }
        Point point = Position(e);
        CommitEdits();
        int hit = HitShape(point);
        if (HitText(point) > hit || hit < 0 && copiedShape == null) return;
        var menu = new ContextMenu { PlacementTarget = surface, Placement = PlacementMode.MousePoint };
        void Command(string name, string shortcut, Action execute)
        {
            var item = new MenuItem { Header = name, InputGestureText = shortcut };
            item.Click += (_, _) => { try { execute(); } catch (Exception ex) { ShowError(ex); } };
            menu.Items.Add(item);
        }
        if (hit >= 0)
        {
            var shape = model.Frame.Marks[hit]; BeginShape(shape, hit);
            shapeEditor!.ShowPalette(false);
            if (shape.CanFill) Command("テキストの編集", "F2", EditLabel);
            Command("切り取り", "Ctrl+X", () => { copiedShape = shape; DeleteSelectedObject(); });
            Command("コピー", "Ctrl+C", () => copiedShape = shape);
            Command("複製", "Ctrl+D", () => PasteShape(shape));
            Command("削除", "Delete", () => DeleteSelectedObject());
            if (model.Frame.Marks.Length > 1)
            {
                menu.Items.Add(new Separator());
                if (hit < model.Frame.Marks.Length - 1)
                {
                    Command("最前面へ移動", "", () => ReorderShape(model.Frame.Marks.Length - 1));
                    Command("前面へ移動", "", () => ReorderShape(hit + 1));
                }
                if (hit > 0)
                {
                    Command("背面へ移動", "", () => ReorderShape(hit - 1));
                    Command("最背面へ移動", "", () => ReorderShape(0));
                }
            }
        }
        if (copiedShape is { } copy) Command("貼り付け", "Ctrl+V", () => PasteShape(copy));
        menu.Closed += (_, _) => { if (labelInput == null) { shapeEditor?.ShowPalette(true); surface.Focus(); } };
        menu.IsOpen = true; e.Handled = true;
    }
}
