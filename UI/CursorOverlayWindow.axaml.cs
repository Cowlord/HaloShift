using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using System;
using System.Runtime.InteropServices;

namespace HaloShift
{
    /// <summary>
    /// Software cursor drawn as a normal composited window. Steam Remote Play
    /// doesn't capture the hardware cursor and only renders a cursor for
    /// client-sent input, so host-injected moves leave the streamed cursor
    /// frozen. This overlay is part of the captured framebuffer, so it shows
    /// up on the TV while Mouse mode is active.
    /// </summary>
    public partial class CursorOverlayWindow : Window
    {
        private const int GwlExstyle = -20;
        private const int WsExToolwindow = 0x00000080;
        private const int WsExAppwindow = 0x00040000;
        private const int WsExNoactivate = 0x08000000;
        private const int WsExTransparent = 0x00000020;

        private const uint SwpNosize = 0x0001;
        private const uint SwpNozorder = 0x0004;
        private const uint SwpNoactivate = 0x0010;
        private const uint SwpFramechanged = 0x0020;
        private const uint SwpShowwindow = 0x0040;
        private static readonly IntPtr HwndTopmost = new IntPtr(-1);

        private const int GwlpWndproc = -4;
        private const int WmNchittest = 0x0084;
        private static readonly IntPtr HtTransparent = new IntPtr(-1);

        private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        private static WndProcDelegate? _subclassProc;
        private IntPtr _prevWndProc = IntPtr.Zero;

        private readonly DispatcherTimer _followTimer;
        private IntPtr _hwnd = IntPtr.Zero;
        private int _lastX = int.MinValue;
        private int _lastY = int.MinValue;

        public CursorOverlayWindow()
        {
            InitializeComponent();
            IsVisible = false;

            _followTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(8)
            };
            _followTimer.Tick += (_, __) => FollowCursor();

            Opened += (_, __) =>
            {
                if (TryGetPlatformHandle() is { } handle)
                    _hwnd = handle.Handle;
                AssertWindowStyles();
                SubclassForClickThrough();
            };

            // Prevent window from ever actually closing
            Closing += (sender, e) => e.Cancel = true;
        }

        public void ShowCursor()
        {
            _lastX = int.MinValue;
            _lastY = int.MinValue;
            FollowCursor();

            if (!IsVisible)
                IsVisible = true;

            _followTimer.Start();
        }

        public void HideCursor()
        {
            _followTimer.Stop();
            IsVisible = false;
        }

        private void FollowCursor()
        {
            if (!GetCursorPos(out POINT pos))
                return;

            if (_hwnd == IntPtr.Zero && TryGetPlatformHandle() is { } handle)
                _hwnd = handle.Handle;

            if (_hwnd == IntPtr.Zero)
                return;

            // Avalonia rebuilds the window's extended styles when it repositions
            // the window, which can silently clear WS_EX_TRANSPARENT and make the
            // overlay swallow the clicks it sits under. Re-assert every tick.
            AssertWindowStyles();

            if (pos.X == _lastX && pos.Y == _lastY)
                return;

            _lastX = pos.X;
            _lastY = pos.Y;

            // Cursor position is the arrow hotspot (top-left of the window).
            // Move via SetWindowPos to keep exact physical-pixel placement.
            SetWindowPos(
                _hwnd,
                HwndTopmost,
                pos.X,
                pos.Y,
                0,
                0,
                SwpNosize | SwpNoactivate | SwpShowwindow);
        }

        private void AssertWindowStyles()
        {
            var exStyle = (int)GetWindowLong(_hwnd, GwlExstyle);
            int desired = (exStyle & ~WsExAppwindow) | WsExToolwindow | WsExNoactivate | WsExTransparent;
            if (exStyle == desired)
                return;

            SetWindowLong(_hwnd, GwlExstyle, (IntPtr)desired);
            SetWindowPos(
                _hwnd,
                IntPtr.Zero,
                0,
                0,
                0,
                0,
                SwpNosize | SwpNozorder | SwpNoactivate | SwpFramechanged);
        }

        /// <summary>
        /// Subclasses the window proc to answer WM_NCHITTEST with HTTRANSPARENT.
        /// Even if Avalonia rebuilds the extended styles and drops
        /// WS_EX_TRANSPARENT, hit-testing still reports "not here" and clicks
        /// pass straight through to whatever is underneath.
        /// </summary>
        private void SubclassForClickThrough()
        {
            if (_hwnd == IntPtr.Zero || _prevWndProc != IntPtr.Zero)
                return;

            _subclassProc ??= CursorWndProc;
            _prevWndProc = SetWindowLongPtr(_hwnd, GwlpWndproc,
                Marshal.GetFunctionPointerForDelegate(_subclassProc));
            _sharedPrevWndProc = _prevWndProc;
        }

        private static IntPtr CursorWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            if (msg == WmNchittest)
                return HtTransparent;

            return CallWindowProc(_sharedPrevWndProc, hWnd, msg, wParam, lParam);
        }

        private static IntPtr _sharedPrevWndProc = IntPtr.Zero;

        private static IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong)
            => IntPtr.Size == 8
                ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong)
                : new IntPtr(SetWindowLong32(hWnd, nIndex, dwNewLong.ToInt32()));

        private static IntPtr GetWindowLong(IntPtr hWnd, int nIndex)
            => IntPtr.Size == 8
                ? GetWindowLongPtr64(hWnd, nIndex)
                : new IntPtr(GetWindowLong32(hWnd, nIndex));

        private static IntPtr SetWindowLong(IntPtr hWnd, int nIndex, IntPtr dwNewLong)
            => IntPtr.Size == 8
                ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong)
                : new IntPtr(SetWindowLong32(hWnd, nIndex, dwNewLong.ToInt32()));

        [DllImport("user32.dll", EntryPoint = "GetWindowLong", SetLastError = true)]
        private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr", SetLastError = true)]
        private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLong", SetLastError = true)]
        private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr", SetLastError = true)]
        private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr CallWindowProc(IntPtr lpPrevWndFunc, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(
            IntPtr hWnd,
            IntPtr hWndInsertAfter,
            int x,
            int y,
            int cx,
            int cy,
            uint uFlags);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        private void InitializeComponent()
        {
            AvaloniaXamlLoader.Load(this);
        }
    }
}
