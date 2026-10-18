using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace HaloShift
{
    /// <summary>
    /// Manages Windows display topology: enumerates monitors, remembers the
    /// original layout, and disables/restores displays based on controller state.
    /// </summary>
    public class DisplayManager : IDisposable
    {
        private bool _disposed;
        private List<MonitorSnapshot>? _originalTopology;

        public bool IsControllerTopologyApplied { get; private set; }

        /// <summary>
        /// Returns the currently active monitors with their names and hardware IDs.
        /// </summary>
        public static List<MonitorInfo> GetActiveMonitors()
        {
            var monitors = new List<MonitorInfo>();

            for (uint adapterIndex = 0; ; adapterIndex++)
            {
                var adapter = new DISPLAY_DEVICE();
                adapter.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE));

                if (!EnumDisplayDevices(null, adapterIndex, ref adapter, 0))
                    break;

                if ((adapter.StateFlags & DISPLAY_DEVICE_ACTIVE) == 0)
                    continue;

                var currentMode = new DEVMODE();
                currentMode.dmSize = (short)Marshal.SizeOf(typeof(DEVMODE));
                if (!EnumDisplaySettingsEx(adapter.DeviceName, ENUM_CURRENT_SETTINGS, ref currentMode, 0))
                    continue;

                string friendlyName = string.Empty;
                string hardwareId = string.Empty;
                string modelCode = string.Empty;

                // Enumerate monitors attached to this adapter to get the hardware ID.
                for (uint monitorIndex = 0; ; monitorIndex++)
                {
                    var monitor = new DISPLAY_DEVICE();
                    monitor.cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE));

                    if (!EnumDisplayDevices(adapter.DeviceName, monitorIndex, ref monitor, 0))
                        break;

                    if ((monitor.StateFlags & DISPLAY_DEVICE_ACTIVE) == 0)
                        continue;

                    hardwareId = ParseHardwareId(monitor.DeviceID);
                    modelCode = ParseModelCode(monitor.DeviceID);
                    if (string.IsNullOrWhiteSpace(friendlyName))
                        friendlyName = monitor.DeviceString;
                    break;
                }

                monitors.Add(new MonitorInfo
                {
                    DisplayDeviceName = adapter.DeviceName,
                    FriendlyName = friendlyName,
                    HardwareId = hardwareId,
                    ModelCode = modelCode,
                    IsPrimary = (adapter.StateFlags & DISPLAY_DEVICE_PRIMARY_DEVICE) != 0
                }.WithMode(currentMode));
            }

            // Show the primary monitor first, then sort by GDI device name so the
            // numbering in the UI is stable and intuitive.
            return monitors
                .OrderByDescending(m => m.IsPrimary)
                .ThenBy(m => m.DisplayDeviceName, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>
        /// Captures the current display topology so it can be restored later.
        /// </summary>
        public void CaptureCurrentTopology()
        {
            _originalTopology = GetActiveMonitors()
                .Select(m => new MonitorSnapshot
                {
                    DisplayDeviceName = m.DisplayDeviceName,
                    Mode = m.GetMode()
                })
                .ToList();
        }

        /// <summary>
        /// Applies the configured monitor topology for "controller connected" state.
        /// Monitors marked <see cref="MonitorSetting.EnabledWhenControllerConnected"/> = false
        /// are disabled; all others keep their current settings.
        /// </summary>
        public void ApplyControllerConnectedTopology(List<MonitorSetting> settings)
        {
            var activeMonitors = GetActiveMonitors();
            if (!activeMonitors.Any())
                return;

            // Safety check: at least one currently active monitor must remain enabled.
            var enabledNames = new HashSet<string>(
                settings.Where(s => s.EnabledWhenControllerConnected).Select(s => s.DisplayDeviceName),
                StringComparer.OrdinalIgnoreCase);
            bool anyStayEnabled = activeMonitors.Any(m => enabledNames.Contains(m.DisplayDeviceName));
            if (!anyStayEnabled)
                return;

            if (!IsControllerTopologyApplied)
            {
                // Snapshot the layout as it was before we touched it.
                _originalTopology = activeMonitors
                    .Select(m => new MonitorSnapshot
                    {
                        DisplayDeviceName = m.DisplayDeviceName,
                        Mode = m.GetMode()
                    })
                    .ToList();
            }

            ApplyTopology(activeMonitors, settings);
            IsControllerTopologyApplied = true;
        }

        /// <summary>
        /// Restores the display topology captured before controller connected.
        /// </summary>
        public void RestoreOriginalTopology()
        {
            if (_originalTopology == null || !IsControllerTopologyApplied)
                return;

            ApplySnapshot(_originalTopology);
            IsControllerTopologyApplied = false;
        }

        /// <summary>
        /// Restores the original topology if the app is exiting while the controller
        /// topology is still applied.
        /// </summary>
        public void EnsureOriginalTopologyOnExit()
        {
            if (_originalTopology != null && IsControllerTopologyApplied)
                ApplySnapshot(_originalTopology);
        }

        private static void ApplyTopology(List<MonitorInfo> activeMonitors, List<MonitorSetting> settings)
        {
            // Determine which displays should remain enabled.
            var enabledNames = new HashSet<string>(
                settings
                    .Where(s => s.EnabledWhenControllerConnected)
                    .Select(s => s.DisplayDeviceName),
                StringComparer.OrdinalIgnoreCase);

            foreach (var monitor in activeMonitors)
            {
                bool keepEnabled = enabledNames.Contains(monitor.DisplayDeviceName);
                var mode = monitor.GetMode();

                if (!keepEnabled)
                {
                    mode.dmPelsWidth = 0;
                    mode.dmPelsHeight = 0;
                    mode.dmPositionX = 0;
                    mode.dmPositionY = 0;
                    mode.dmFields = DM_POSITION | DM_PELSWIDTH | DM_PELSHEIGHT;
                }

                ChangeDisplaySettingsEx(
                    monitor.DisplayDeviceName,
                    ref mode,
                    IntPtr.Zero,
                    CDS_UPDATEREGISTRY | CDS_NORESET,
                    IntPtr.Zero);
            }

            // Apply the batch of changes.
            ChangeDisplaySettingsEx(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);
        }

        private static void ApplySnapshot(List<MonitorSnapshot> snapshot)
        {
            foreach (var item in snapshot)
            {
                var mode = item.Mode;
                ChangeDisplaySettingsEx(
                    item.DisplayDeviceName,
                    ref mode,
                    IntPtr.Zero,
                    CDS_UPDATEREGISTRY | CDS_NORESET,
                    IntPtr.Zero);
            }

            ChangeDisplaySettingsEx(null, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero);
        }

        private static string ParseHardwareId(string deviceId)
        {
            if (string.IsNullOrEmpty(deviceId))
                return string.Empty;

            // DeviceID looks like: MONITOR\BNQ7F1C\{4d36e96e-e325-11ce-bfc1-08002be10318}\0001
            var parts = deviceId.Split('\\');
            if (parts.Length >= 2)
                return $"MONITOR\\{parts[1]}";

            return deviceId;
        }

        private static string ParseModelCode(string deviceId)
        {
            if (string.IsNullOrEmpty(deviceId))
                return string.Empty;

            var parts = deviceId.Split('\\');
            return parts.Length >= 2 ? parts[1] : deviceId;
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            EnsureOriginalTopologyOnExit();
            _disposed = true;
        }

        #region Win32 Interop

        private const uint CDS_UPDATEREGISTRY = 0x00000001;
        private const uint CDS_NORESET = 0x10000000;
        private const uint CDS_SET_PRIMARY = 0x00000010;
        private const int ENUM_CURRENT_SETTINGS = -1;

        private const uint DISPLAY_DEVICE_ACTIVE = 0x00000001;
        private const uint DISPLAY_DEVICE_PRIMARY_DEVICE = 0x00000004;

        private const int DM_POSITION = 0x00000020;
        private const int DM_PELSWIDTH = 0x00080000;
        private const int DM_PELSHEIGHT = 0x00100000;

        [DllImport("user32.dll", CharSet = CharSet.Ansi)]
        private static extern bool EnumDisplayDevices(
            string? lpDevice,
            uint iDevNum,
            ref DISPLAY_DEVICE lpDisplayDevice,
            uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Ansi)]
        private static extern bool EnumDisplaySettingsEx(
            string lpszDeviceName,
            int iModeNum,
            ref DEVMODE lpDevMode,
            uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Ansi)]
        private static extern int ChangeDisplaySettingsEx(
            string? lpszDeviceName,
            IntPtr lpDevMode,
            IntPtr hwnd,
            uint dwflags,
            IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Ansi)]
        private static extern int ChangeDisplaySettingsEx(
            string lpszDeviceName,
            ref DEVMODE lpDevMode,
            IntPtr hwnd,
            uint dwflags,
            IntPtr lParam);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
        private struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceKey;
        }

        private class MonitorSnapshot
        {
            public string DisplayDeviceName { get; set; } = string.Empty;
            public DEVMODE Mode { get; set; }
        }

        #endregion
    }

    /// <summary>
    /// Public information about a monitor/display, suitable for binding in the UI.
    /// </summary>
    public class MonitorInfo
    {
        private DEVMODE _mode;

        public string DisplayDeviceName { get; set; } = string.Empty;
        public string FriendlyName { get; set; } = string.Empty;
        public string HardwareId { get; set; } = string.Empty;
        public string ModelCode { get; set; } = string.Empty;
        public bool IsPrimary { get; set; }

        internal DEVMODE GetMode() => _mode;
        internal void SetMode(DEVMODE mode) => _mode = mode;

        internal MonitorInfo WithMode(DEVMODE mode)
        {
            SetMode(mode);
            return this;
        }
    }

    public class MonitorSetting
    {
        public string DisplayDeviceName { get; set; } = string.Empty;
        public string FriendlyName { get; set; } = string.Empty;
        public string HardwareId { get; set; } = string.Empty;
        public string ModelCode { get; set; } = string.Empty;
        public bool EnabledWhenControllerConnected { get; set; } = true;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    internal struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmDeviceName;
        public short dmSpecVersion;
        public short dmDriverVersion;
        public short dmSize;
        public short dmDriverExtra;
        public int dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public int dmDisplayOrientation;
        public int dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel;
        public int dmPelsWidth;
        public int dmPelsHeight;
        public int dmDisplayFlags;
        public int dmDisplayFrequency;
        public int dmICMMethod;
        public int dmICMIntent;
        public int dmMediaType;
        public int dmDitherType;
        public int dmReserved1;
        public int dmReserved2;
        public int dmPanningWidth;
        public int dmPanningHeight;
    }
}
