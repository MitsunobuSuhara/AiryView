using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace AiryView;

// タブのドラッグによる並べ替え。
public partial class MainWindow
{
    private const double TabScrollEdge = 28, TabScrollStep = 14;
    private readonly DispatcherTimer tabDragTimer = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(30) };
    private TabItem? pressedTab;
    private Point tabPressPoint;
    private double tabGrabX;
    private Thickness tabPadding;
    private bool draggingTab;

    private void InitializeTabDrag()
    {
        Tabs.PreviewMouseLeftButtonDown += (_, e) =>
        {
            EndTabDrag();
            pressedTab = FindPressedTab(e.OriginalSource as DependencyObject);
            // タブ列のスクロールで基準がずれないよう、開始位置はウィンドウで測る。
            tabPressPoint = e.GetPosition(this);
            if (pressedTab != null) tabGrabX = e.GetPosition(pressedTab).X;
        };
        Tabs.PreviewMouseMove += (_, e) =>
        {
            if (pressedTab == null) return;
            if (e.LeftButton != MouseButtonState.Pressed) { EndTabDrag(); return; }
            if (!draggingTab)
            {
                if (Math.Abs(e.GetPosition(this).X - tabPressPoint.X) < SystemParameters.MinimumHorizontalDragDistance) return;
                // タブの外へ出ても続けられるよう、並べ替えで動かないタブ列側で捕捉する。
                if (!Tabs.CaptureMouse()) { EndTabDrag(); return; }
                draggingTab = true;
                LiftTab(pressedTab);
                tabDragTimer.Start();
            }
            MoveDraggedTab(e.GetPosition(Tabs).X);
            e.Handled = true;
        };
        Tabs.PreviewMouseLeftButtonUp += (_, e) => { if (draggingTab) e.Handled = true; EndTabDrag(); };
        Tabs.LostMouseCapture += (_, e) => { if (draggingTab && e.OriginalSource == Tabs) EndTabDrag(); };
        tabDragTimer.Tick += (_, _) => ScrollTabsWhileDragging();
    }

    private static TabItem? FindPressedTab(DependencyObject? source)
    {
        for (; source != null; source = source is Visual ? VisualTreeHelper.GetParent(source) : LogicalTreeHelper.GetParent(source))
        {
            // 閉じる×は従来どおりクリックだけに使う。
            if (source is ButtonBase) return null;
            if (source is TabItem tab) return tab;
        }
        return null;
    }

    private void EndTabDrag()
    {
        tabDragTimer.Stop();
        var tab = pressedTab;
        bool dragged = draggingTab;
        pressedTab = null;
        draggingTab = false;
        if (!dragged || tab == null) return;
        if (Tabs.IsMouseCaptured) Tabs.ReleaseMouseCapture();
        DropTab(tab);
    }

    // つかんだタブを強調色の枠と影で浮かせ、マウスに付いて動く状態にする。
    private void LiftTab(TabItem tab)
    {
        Tabs.Cursor = Cursors.SizeWE;
        Panel.SetZIndex(tab, 100);
        tabPadding = tab.Padding;
        if (tab.Template.FindName("Chrome", tab) is Border chrome)
        {
            chrome.SetResourceReference(Border.BorderBrushProperty, "AiryAccent");
            chrome.SetResourceReference(Border.BackgroundProperty, "AiryTabActiveBackground");
            chrome.BorderThickness = new Thickness(2);
            // 枠を太くした分だけ余白を減らし、タブの幅を変えない。
            tab.Padding = new Thickness(tabPadding.Left - 1, tabPadding.Top - 1, tabPadding.Right - 1, tabPadding.Bottom - 1);
        }
        tab.Effect = new DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Direction = 270, Opacity = 0.55 };
        tab.RenderTransform = new TranslateTransform();
        Tabs.UpdateLayout();
    }

    private void DropTab(TabItem tab)
    {
        double offset = (tab.RenderTransform as TranslateTransform)?.X ?? 0;
        Tabs.ClearValue(CursorProperty);
        if (tab.Template.FindName("Chrome", tab) is Border chrome)
        {
            chrome.ClearValue(Border.BorderBrushProperty);
            chrome.ClearValue(Border.BackgroundProperty);
            chrome.ClearValue(Border.BorderThicknessProperty);
        }
        tab.Padding = tabPadding;
        tab.ClearValue(EffectProperty);
        tab.ClearValue(Panel.ZIndexProperty);
        tab.ClearValue(RenderTransformProperty);
        if (!Tabs.Items.Contains(tab)) return;
        Tabs.UpdateLayout();
        // 端で離したタブが半分隠れたままにならないようにする。
        tab.BringIntoView();
        SlideTab(tab, offset);
    }

    // ずれた位置から本来の位置へ短く滑らせる。Windowsで動きを減らす設定なら直接移す。
    private static void SlideTab(TabItem tab, double from)
    {
        if (Math.Abs(from) < 1 || !SystemParameters.ClientAreaAnimation) return;
        var transform = new TranslateTransform();
        tab.RenderTransform = transform;
        transform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(130))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop
        });
    }

    private void MoveDraggedTab(double pointerX)
    {
        if (pressedTab is not { } tab) return;
        if (!Tabs.Items.Contains(tab)) { EndTabDrag(); return; }
        var last = (TabItem)Tabs.Items[^1];
        double end = TabLeft(last) + last.ActualWidth;
        double left = Math.Clamp(pointerX - tabGrabX, 0, Math.Max(0, end - tab.ActualWidth));
        DragTabTo(tab, left);
        if (tab.RenderTransform is TranslateTransform transform) transform.X = left - TabLeft(tab);
    }

    private void ScrollTabsWhileDragging()
    {
        if (pressedTab == null || !draggingTab) return;
        double x = Mouse.GetPosition(TabsScroller).X;
        double step = x < TabScrollEdge ? -TabScrollStep : x > TabsScroller.ViewportWidth - TabScrollEdge ? TabScrollStep : 0;
        if (step == 0) return;
        TabsScroller.ScrollToHorizontalOffset(TabsScroller.HorizontalOffset + step);
        TabsScroller.UpdateLayout();
        MoveDraggedTab(Mouse.GetPosition(Tabs).X);
    }

    // leftは動かしているタブの左端。タブの端が隣の中央を越えた分だけ入れ替える。
    internal void DragTabTo(TabItem tab, double left)
    {
        while (Tabs.Items.IndexOf(tab) is var index and >= 0)
        {
            if (index + 1 < Tabs.Items.Count && left + tab.ActualWidth > TabCenter(index + 1)) SwapNeighbor(index + 1, index);
            else if (index > 0 && left < TabCenter(index - 1)) SwapNeighbor(index - 1, index);
            else return;
        }
    }

    private double TabCenter(int index)
    {
        var tab = (TabItem)Tabs.Items[index];
        return TabLeft(tab) + tab.ActualWidth / 2;
    }

    // 動かしている途中の見た目ではなく、並び順で決まる位置を返す。
    private double TabLeft(TabItem tab) =>
        LayoutInformation.GetLayoutSlot(tab).X + ((UIElement)VisualTreeHelper.GetParent(tab)).TranslatePoint(new Point(), Tabs).X;

    // つかんだタブではなく隣を移し、選択・本文の編集位置・表示中のページを保つ。
    private void SwapNeighbor(int from, int to)
    {
        var neighbor = (TabItem)Tabs.Items[from];
        double before = TabLeft(neighbor);
        bool wasOpening = opening;
        opening = true;
        try { Tabs.Items.RemoveAt(from); Tabs.Items.Insert(to, neighbor); }
        finally { opening = wasOpening; }
        Tabs.UpdateLayout();
        SlideTab(neighbor, before - TabLeft(neighbor));
    }
}
