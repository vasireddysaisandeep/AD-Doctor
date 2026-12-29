using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace ADDoctor
{
    /// <summary>Keeps a window's opening size inside the screen it opens on.</summary>
    static class WindowFit
    {
        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        struct MONITORINFO { public int Size; public RECT Monitor, Work; public int Flags; }

        [DllImport("user32.dll")]
        static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

        [DllImport("user32.dll")]
        static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

        const int MONITOR_DEFAULTTONEAREST = 2;

        /// <summary>
        /// Call from SourceInitialized (the window has its place but isn't shown yet). When the screen, at its display
        /// scaling, is smaller than the window's size, the window opens maximized; restoring it gives a size that fits.
        /// </summary>
        public static void Apply(Window w)
        {
            HwndSource source = PresentationSource.FromVisual(w) as HwndSource;
            if (source == null || source.CompositionTarget == null) return;
            MONITORINFO mi = new MONITORINFO();
            mi.Size = Marshal.SizeOf(typeof(MONITORINFO));
            if (!GetMonitorInfo(MonitorFromWindow(source.Handle, MONITOR_DEFAULTTONEAREST), ref mi)) return;

            // pixels -> WPF units (1920x1080 at 150% is only 1280x720)
            Matrix m = source.CompositionTarget.TransformFromDevice;
            Rect work = new Rect(m.Transform(new Point(mi.Work.Left, mi.Work.Top)), m.Transform(new Point(mi.Work.Right, mi.Work.Bottom)));
            if (work.IsEmpty || (w.Width <= work.Width && w.Height <= work.Height)) return;

            w.MinWidth = Math.Min(w.MinWidth, work.Width);
            w.MinHeight = Math.Min(w.MinHeight, work.Height);
            w.Width = Math.Max(w.MinWidth, Math.Min(w.Width, work.Width * 0.92));
            w.Height = Math.Max(w.MinHeight, Math.Min(w.Height, work.Height * 0.92));
            w.Left = work.Left + (work.Width - w.Width) / 2;
            w.Top = work.Top + (work.Height - w.Height) / 2;
            w.WindowState = WindowState.Maximized;
        }
    }
}
