using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace AiryView;

// タブのドラッグによる並べ替え。
public partial class MainWindow
{
    private const double TabScrollEdge = 28, TabScrollStep = 14;
    private readonly DispatcherTimer tabDragTimer = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(30) };
    private TabItem? pressedTab;
    private Point tabPressPoint;
    private bool draggingTab;

    private void InitializeTabDrag()
    {
        Tabs.PreviewMouseLeftButtonDown += (_, e) =>
        {
            EndTabDrag();
            pressedTab = FindPressedTab(e.OriginalSource as DependencyObject);
            // タブ列のスクロールで基準がずれないよう、開始位置はウィンドウで測る。
            tabPressPoint = e.GetPosition(this);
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
                pressedTab.Opacity = 0.7;
                tabDragTimer.Start();
            }
            DragTabTo(pressedTab, e.GetPosition(Tabs).X);
            e.Handled = true;
        };
        Tabs.PreviewMouseLeftButtonUp += (_, e) => 
        {
            var moved = draggingTab ? pressedTab : null;
            EndTabDrag();
            if (moved == null) return;
            // 端で離したタブが半分隠れたままにならないようにする。
            moved.BringIntoView();
            e.Handled = true;
        };
        Tabs.LostMouseCapture += (_, e) => { if (draggingTab && e.OriginalSource == Tabs) EndTabDrag(); };
        tabDragTimer.Tick += (_, _) => ScrollTabsWhileDragging();
    }

    private static TabItem? FindPressedTab(DependencyObject? source)
    {
        for (; source != null; source = source is Visual ? VisualTreeHelper.GetParent(source) : LogicalTreeHelper.GetParent(source))
        {
            // 閉じる×は従来どおりクリックだけに使う。
            if (source is System.Windows.Controls.Primitives.ButtonBase) return null;
            if (source is TabItem tab) return tab;
        }
        return null;
    }

    private void EndTabDrag()
    {
        tabDragTimer.Stop();
        if (pressedTab != null) pressedTab.ClearValue(OpacityProperty);
        pressedTab = null;
        bool release = draggingTab;
        draggingTab = false;
        if (release && Tabs.IsMouseCaptured) Tabs.ReleaseMouseCapture();
    }

    private void ScrollTabsWhileDragging()
    {
        if (pressedTab == null || !draggingTab) return;
        double x = Mouse.GetPosition(TabsScroller).X;
        double step = x < TabScrollEdge ? -TabScrollStep : x > TabsScroller.ViewportWidth - TabScrollEdge ? TabScrollStep : 0;
        if (step == 0) return;
        TabsScroller.ScrollToHorizontalOffset(TabsScroller.HorizontalOffset + step);
        TabsScroller.UpdateLayout();
        DragTabTo(pressedTab, Mouse.GetPosition(Tabs).X);
    }

    // xはタブ列の左端からの位置。隣のタブの中央を越えた分だけ入れ替える。
    internal void DragTabTo(TabItem tab, double x)
    {
        while (Tabs.Items.IndexOf(tab) is var index and >= 0)
        {
            if (index + 1 < Tabs.Items.Count && x > TabCenter(index + 1)) SwapNeighbor(index + 1, index);
            else if (index > 0 && x < TabCenter(index - 1)) SwapNeighbor(index - 1, index);
            else return;
        }
    }

    private double TabCenter(int index)
    {
        var tab = (TabItem)Tabs.Items[index];
        return tab.TranslatePoint(new Point(tab.ActualWidth / 2, 0), Tabs).X;
    }

    // つかんだタブではなく隣を移し、選択・本文の編集位置・表示中のページを保つ。
    private void SwapNeighbor(int from, int to)
    {
        object neighbor = Tabs.Items[from];
        bool wasOpening = opening;
        opening = true;
        try { Tabs.Items.RemoveAt(from); Tabs.Items.Insert(to, neighbor); }
        finally { opening = wasOpening; }
        Tabs.UpdateLayout();
    }
}
