using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;

namespace Shot;

// 抓指定进程窗口：先置前，再从屏幕 DC 做 BitBlt。WPF 走 D3D，PrintWindow 会得到全黑。
internal static class Program
{
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(IntPtr hdcDest, int x, int y, int w, int h, IntPtr hdcSrc, int sx, int sy, int rop);
    [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr h, ref POINT pt);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    private static void Main(string[] args)
    {
        SetProcessDPIAware(); // 关键：否则 rect 是逻辑坐标，与物理像素屏幕 DC 错位
        if (args.Length < 2) { Console.WriteLine("usage: shot <pid> <out.png> [seconds]"); return; }
        int pid = int.Parse(args[0]);
        string outPath = args[1];
        int wait = args.Length > 2 ? int.Parse(args[2]) : 0;
        if (wait > 0) Thread.Sleep(wait * 1000);

        var p = Process.GetProcessById(pid);
        IntPtr h = p.MainWindowHandle;
        for (int i = 0; i < 30 && h == IntPtr.Zero; i++) { Thread.Sleep(500); p.Refresh(); h = p.MainWindowHandle; }
        if (h == IntPtr.Zero) { Console.WriteLine("no window"); return; }

        if (IsIconic(h)) ShowWindow(h, 9);      // SW_RESTORE
        // 移到左上角可见区域，避免被其他窗口遮挡
        SetWindowPos(h, IntPtr.Zero, 40, 40, 0, 0, 0x0001 | 0x0004 | 0x0010); // NOSIZE|NOZORDER|NOACTIVATE
        ShowWindow(h, 5);                        // SW_SHOW
        SetForegroundWindow(h);
        Thread.Sleep(1500);                      // 等重绘

        GetWindowRect(h, out var r);
        int w = r.Right - r.Left, ht = r.Bottom - r.Top;
        if (w <= 0 || ht <= 0) { Console.WriteLine("bad rect"); return; }

        using var bmp = new Bitmap(w, ht, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            IntPtr dst = g.GetHdc();
            IntPtr src = GetDC(IntPtr.Zero);
            BitBlt(dst, 0, 0, w, ht, src, r.Left, r.Top, 0x00CC0020); // SRCCOPY
            ReleaseDC(IntPtr.Zero, src);
            g.ReleaseHdc(dst);
        }
        // 诊断：若整图单色，说明没抓到内容
        var c1 = bmp.GetPixel(w / 2, ht / 2);
        var c2 = bmp.GetPixel(w / 4, ht / 3);
        Console.WriteLine($"rect=({r.Left},{r.Top},{r.Right},{r.Bottom}) center={c1} corner={c2}");
        bmp.Save(outPath, ImageFormat.Png);
        Console.WriteLine($"saved {outPath} {w}x{ht}");
    }
}
