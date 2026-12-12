using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace AiryView;

// 自動試験でカーソル位置だけ変わり、WPFの位置が更新されないデスクトップに対応する。
// 他のウィンドウに入力を送らず、テスト中のつまみが保持しているキャプチャも解放しない。
internal static class TestMouse
{
    [DllImport("user32.dll")] private static extern IntPtr GetCapture();
    [DllImport("user32.dll")] private static extern IntPtr SetCapture(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr data);

    internal static void NotifyPosition(Visual element)
    {
        if (PresentationSource.FromVisual(element) is not HwndSource source) return;
        var cursor = System.Windows.Forms.Cursor.Position;
        Vector client = new Point(cursor.X, cursor.Y) - source.RootVisual.PointToScreen(new Point());
        bool take = GetCapture() == IntPtr.Zero;
        if (take) SetCapture(source.Handle);
        if (GetCapture() != source.Handle) return;
        try
        {
            void Move(int x) => SendMessage(source.Handle, 0x0200, IntPtr.Zero, new IntPtr(((int)client.Y << 16) | (x & 0xffff)));
            Move((int)client.X - 2); Move((int)client.X);
        }
        finally { if (take && GetCapture() == source.Handle) ReleaseCapture(); }
    }
}
