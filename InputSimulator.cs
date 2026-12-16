using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace HaloShift
{
    public static class InputSimulator
    {
        private static readonly int InputSize = Marshal.SizeOf(typeof(INPUT));

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint Type;
            public InputUnion U;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            [FieldOffset(0)]
            public MOUSEINPUT mi;
            [FieldOffset(0)]
            public KEYBDINPUT ki;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int nIndex);

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        private const int SM_XVIRTUALSCREEN = 76;
        private const int SM_YVIRTUALSCREEN = 77;
        private const int SM_CXVIRTUALSCREEN = 78;
        private const int SM_CYVIRTUALSCREEN = 79;

        private const uint INPUT_MOUSE = 0;
        private const uint INPUT_KEYBOARD = 1;

        private const uint MOUSEEVENTF_MOVE = 0x0001;
        private const uint MOUSEEVENTF_ABSOLUTE = 0x8000;
        private const uint MOUSEEVENTF_VIRTUALDESK = 0x4000;

        // Sideways hop injected before every click so Remote Play registers a
        // real position change (see DispatchButton). Tune up if clicks stall.
        private const int WigglePixels = 1;
        private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        private const uint MOUSEEVENTF_LEFTUP = 0x0004;
        private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
        private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
        private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
        private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
        private const uint MOUSEEVENTF_WHEEL = 0x0800;

        private const uint KEYEVENTF_KEYDOWN = 0x0000;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;

        private static void DispatchInputs(INPUT[] inputs)
        {
            if (inputs == null || inputs.Length == 0)
                return;

            SendInput((uint)inputs.Length, inputs, InputSize);
        }

        /// <summary>
        /// Builds an absolute-position MOVE input for the given virtual-desktop
        /// pixel coordinates, normalized to 0..65535 (per SendInput docs).
        /// </summary>
        private static INPUT AbsoluteMoveInput(int pixelX, int pixelY)
        {
            int vx = GetSystemMetrics(SM_XVIRTUALSCREEN);
            int vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
            int vw = GetSystemMetrics(SM_CXVIRTUALSCREEN);
            int vh = GetSystemMetrics(SM_CYVIRTUALSCREEN);

            int absX = (int)(((long)(pixelX - vx) * 65535) / (vw - 1));
            int absY = (int)(((long)(pixelY - vy) * 65535) / (vh - 1));

            return new INPUT
            {
                Type = INPUT_MOUSE,
                U = new InputUnion
                {
                    mi = new MOUSEINPUT
                    {
                        dx = absX,
                        dy = absY,
                        mouseData = 0,
                        dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK,
                        time = 0,
                        dwExtraInfo = IntPtr.Zero
                    }
                }
            };
        }

        /// <summary>
        /// Builds a button input that also carries the current cursor position as
        /// absolute coordinates. Apps reading position from the raw-input stream
        /// (Steam Big Picture, Remote Play) associate a click with the position
        /// in the event itself, so a bare button event can land at a stale
        /// position. The coordinates are normalized to the virtual desktop.
        /// </summary>
        private static INPUT ButtonInput(uint flags, uint mouseData = 0)
        {
            int absX = 0;
            int absY = 0;

            if (GetCursorPos(out POINT pos))
            {
                int vx = GetSystemMetrics(SM_XVIRTUALSCREEN);
                int vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
                int vw = GetSystemMetrics(SM_CXVIRTUALSCREEN);
                int vh = GetSystemMetrics(SM_CYVIRTUALSCREEN);

                absX = (int)(((long)(pos.X - vx) * 65535) / (vw - 1));
                absY = (int)(((long)(pos.Y - vy) * 65535) / (vh - 1));
            }

            return new INPUT
            {
                Type = INPUT_MOUSE,
                U = new InputUnion
                {
                    mi = new MOUSEINPUT
                    {
                        dx = absX,
                        dy = absY,
                        mouseData = mouseData,
                        dwFlags = flags | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK,
                        time = 0,
                        dwExtraInfo = IntPtr.Zero
                    }
                }
            };
        }

        /// <summary>
        /// Dispatches a button action in the same SendInput batch as a 1px
        /// "wiggle" (move out, move back) ending at the current position.
        /// Downstream consumers (Steam Remote Play / Big Picture) sync their
        /// cursor position from real move events and dedupe no-op moves, so a
        /// bare move to the current position can leave the click resolving to
        /// a stale spot; the tiny forced displacement makes the position stick.
        /// </summary>
        private static void DispatchButton(params uint[] flagSequence)
        {
            if (!GetCursorPos(out POINT pos))
                return;

            int vx = GetSystemMetrics(SM_XVIRTUALSCREEN);
            int vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
            int vw = GetSystemMetrics(SM_CXVIRTUALSCREEN);
            int vh = GetSystemMetrics(SM_CYVIRTUALSCREEN);

            int wiggleX = pos.X + (pos.X < vx + vw - WigglePixels ? WigglePixels : -WigglePixels);

            var inputs = new List<INPUT>(flagSequence.Length + 3)
            {
                AbsoluteMoveInput(wiggleX, pos.Y),
                AbsoluteMoveInput(pos.X, pos.Y),
                AbsoluteMoveInput(pos.X, pos.Y)
            };
            foreach (var flags in flagSequence)
                inputs.Add(ButtonInput(flags));

            DispatchInputs(inputs.ToArray());
        }

        public static bool TryGetCursorPos(out int x, out int y)
        {
            if (GetCursorPos(out POINT pos))
            {
                x = pos.X;
                y = pos.Y;
                return true;
            }
            x = 0;
            y = 0;
            return false;
        }

        /// <summary>Moves the cursor to an absolute virtual-desktop pixel position.</summary>
        public static void MoveMouseToAbsolute(int pixelX, int pixelY)
        {
            DispatchInputs(new[] { AbsoluteMoveInput(pixelX, pixelY) });
        }

        /// <summary>
        /// Moves the cursor by a relative delta, but injects the result as an
        /// absolute position. Steam Remote Play only tracks absolute cursor
        /// moves, so relative-only events leave the streamed cursor frozen.
        /// </summary>
        public static void MoveMouse(int deltaX, int deltaY)
        {
            if (!GetCursorPos(out POINT pos))
                return;

            int vx = GetSystemMetrics(SM_XVIRTUALSCREEN);
            int vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
            int vw = GetSystemMetrics(SM_CXVIRTUALSCREEN);
            int vh = GetSystemMetrics(SM_CYVIRTUALSCREEN);

            int newX = Math.Clamp(pos.X + deltaX, vx, vx + vw - 1);
            int newY = Math.Clamp(pos.Y + deltaY, vy, vy + vh - 1);

            DispatchInputs(new[] { AbsoluteMoveInput(newX, newY) });
        }

        public static void LeftMouseButtonDown() => DispatchButton(MOUSEEVENTF_LEFTDOWN);

        public static void LeftMouseButtonUp() => DispatchButton(MOUSEEVENTF_LEFTUP);

        public static void RightMouseButtonDown() => DispatchButton(MOUSEEVENTF_RIGHTDOWN);

        public static void RightMouseButtonUp() => DispatchButton(MOUSEEVENTF_RIGHTUP);

        public static void MiddleClick() => DispatchButton(MOUSEEVENTF_MIDDLEDOWN, MOUSEEVENTF_MIDDLEUP);

        public static void MouseWheel(int delta)
        {
            if (!GetCursorPos(out POINT pos))
                return;

            DispatchInputs(new[]
            {
                AbsoluteMoveInput(pos.X, pos.Y),
                ButtonInput(MOUSEEVENTF_WHEEL, (uint)delta)
            });
        }

        public static void SendKey(byte keyCode, bool keyDown)
        {
            uint flags = keyDown ? KEYEVENTF_KEYDOWN : KEYEVENTF_KEYUP;
            if (keyCode == VirtualKey.LWin)
            {
                flags |= KEYEVENTF_EXTENDEDKEY;
            }

            var input = new INPUT
            {
                Type = INPUT_KEYBOARD,
                U = new InputUnion
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = keyCode,
                        wScan = 0,
                        dwFlags = flags,
                        time = 0,
                        dwExtraInfo = IntPtr.Zero
                    }
                }
            };

            DispatchInputs(new[] { input });
        }

        public static void PressKey(byte keyCode, int holdMilliseconds = 10)
        {
            SendKey(keyCode, true);
            if (holdMilliseconds > 0)
                System.Threading.Thread.Sleep(holdMilliseconds);
            SendKey(keyCode, false);
        }

        /// <summary>
        /// Sends a key combination (modifier(s) + key) with proper timing.
        /// </summary>
        public static void SendKeyCombo(byte key, params byte[] modifiers)
        {
            foreach (var mod in modifiers)
                SendKey(mod, true);
            System.Threading.Thread.Sleep(10);

            SendKey(key, true);
            System.Threading.Thread.Sleep(50);
            SendKey(key, false);

            System.Threading.Thread.Sleep(10);
            for (int i = modifiers.Length - 1; i >= 0; i--)
                SendKey(modifiers[i], false);
        }

    }
}
