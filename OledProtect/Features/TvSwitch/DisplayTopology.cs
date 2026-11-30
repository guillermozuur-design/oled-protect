using OledProtect.Native;
using Serilog;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace OledProtect.Features.TvSwitch
{
    /// <summary>
    /// <see cref="IDisplayTopology"/> on the Windows display configuration (CCD) API. Reading uses
    /// QueryDisplayConfig; switching hands Windows only the set of screens (SDC_TOPOLOGY_SUPPLIED), so it looks up
    /// and restores the layout it remembers for exactly that set. Modes go through the classic GDI calls.
    /// </summary>
    [ExcludeFromCodeCoverage]
    public sealed class DisplayTopology : IDisplayTopology
    {
        public IReadOnlyList<DisplayTarget> GetTargets()
        {
            var paths = Query(QDC_ALL_PATHS);
            if (paths is null) return [];

            var targets = new List<DisplayTarget>();
            var seen = new HashSet<(uint, int, uint)>();
            foreach (var path in paths.Where(p => p.targetInfo.targetAvailable != 0))
            {
                var key = (path.targetInfo.adapterId.LowPart, path.targetInfo.adapterId.HighPart, path.targetInfo.id);
                if (!seen.Add(key)) continue;

                var name = TargetName(path);
                if (name is null || string.IsNullOrEmpty(name.Value.monitorDevicePath)) continue;

                bool active = paths.Any(p => SameTarget(p, path) && (p.flags & DISPLAYCONFIG_PATH_ACTIVE) != 0);
                string friendly = string.IsNullOrWhiteSpace(name.Value.monitorFriendlyDeviceName) ? "Scherm" : name.Value.monitorFriendlyDeviceName.Trim();
                targets.Add(new DisplayTarget(name.Value.monitorDevicePath, friendly, active, ConnectorName(path.targetInfo.outputTechnology)));
            }

            return targets;
        }

        public bool ActivateOnly(IReadOnlyList<string> devicePaths)
        {
            if (devicePaths.Count == 0) return false;

            var paths = Query(QDC_ALL_PATHS);
            if (paths is null) return false;

            // One candidate path per (screen, source); the planner gives every screen its own source.
            var options = new List<(TvSwitchPlanner.PathOption Option, DISPLAYCONFIG_PATH_INFO Path)>();
            foreach (var path in paths.Where(p => p.targetInfo.targetAvailable != 0))
            {
                var name = TargetName(path);
                if (name is null || !devicePaths.Contains(name.Value.monitorDevicePath, StringComparer.OrdinalIgnoreCase)) continue;
                var adapter = $"{path.sourceInfo.adapterId.HighPart:X8}{path.sourceInfo.adapterId.LowPart:X8}";
                var option = new TvSwitchPlanner.PathOption(name.Value.monitorDevicePath, adapter, path.sourceInfo.id, (path.flags & DISPLAYCONFIG_PATH_ACTIVE) != 0);
                options.Add((option, path));
            }

            var chosen = TvSwitchPlanner.ChoosePaths(options.Select(o => o.Option).ToList(), devicePaths);
            if (chosen is null)
            {
                Log.Warning("TV switch: no usable display path for {Screens}.", string.Join(", ", devicePaths));
                return false;
            }

            var supplied = chosen.Select(c =>
            {
                var path = options.First(o => ReferenceEquals(o.Option, c)).Path;
                path.flags = DISPLAYCONFIG_PATH_ACTIVE;
                path.sourceInfo.modeInfoIdx = DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
                path.targetInfo.modeInfoIdx = DISPLAYCONFIG_PATH_MODE_IDX_INVALID;
                return path;
            }).ToArray();

            // First choice: Windows looks the set of screens up in its database and restores that layout.
            int result = SetDisplayConfig((uint)supplied.Length, supplied, 0, null,
                SDC_APPLY | SDC_TOPOLOGY_SUPPLIED | SDC_ALLOW_PATH_ORDER_CHANGES);
            if (result == 0) return true;
            Log.Warning("TV switch: SetDisplayConfig with the supplied topology failed ({Code}); letting Windows pick the modes.", result);

            // Never seen this set before: the same paths, with Windows free to choose the modes.
            result = SetDisplayConfig((uint)supplied.Length, supplied, 0, null,
                SDC_APPLY | SDC_USE_SUPPLIED_DISPLAY_CONFIG | SDC_ALLOW_CHANGES | SDC_SAVE_TO_DATABASE);
            if (result == 0) return true;
            Log.Warning("TV switch: SetDisplayConfig with the supplied paths failed too ({Code}).", result);
            return false;
        }

        public bool ExtendAll()
        {
            int result = SetDisplayConfig(0, null, 0, null, SDC_APPLY | SDC_TOPOLOGY_EXTEND);
            if (result != 0) Log.Warning("TV switch: extending the desktop to every screen failed ({Code}).", result);
            return result == 0;
        }

        public bool SetMode(string devicePath, TvMode mode, bool keep)
        {
            var gdiName = SourceNameOf(devicePath);
            if (gdiName is null)
            {
                Log.Warning("TV switch: {Screen} is not on; cannot set {Mode}.", devicePath, mode);
                return false;
            }

            if (!GetModes(devicePath).Contains(mode))
            {
                Log.Information("TV switch: {Screen} does not offer {Mode}.", devicePath, mode);
                return false;
            }

            // Start from the current settings so colour depth and position stay as they are.
            var dm = NewDevMode();
            if (!EnumDisplaySettings(gdiName, ENUM_CURRENT_SETTINGS, ref dm)) return false;
            dm.dmPelsWidth = (uint)mode.Width;
            dm.dmPelsHeight = (uint)mode.Height;
            dm.dmDisplayFrequency = (uint)mode.Hz;
            dm.dmFields = DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY;

            int test = ChangeDisplaySettingsEx(gdiName, ref dm, nint.Zero, CDS_TEST, nint.Zero);
            if (test != DISP_CHANGE_SUCCESSFUL)
            {
                Log.Information("TV switch: Windows refused {Mode} on {Screen} in the test ({Code}).", mode, devicePath, test);
                return false;
            }

            // 0 changes the mode for now only; CDS_UPDATEREGISTRY also stores it for this set of screens.
            int result = ChangeDisplaySettingsEx(gdiName, ref dm, nint.Zero, keep ? CDS_UPDATEREGISTRY : 0, nint.Zero);
            if (result != DISP_CHANGE_SUCCESSFUL)
            {
                Log.Warning("TV switch: setting {Mode} on {Screen} failed ({Code}).", mode, devicePath, result);
                return false;
            }
            return true;
        }

        public TvMode? GetCurrentMode(string devicePath)
        {
            var gdiName = SourceNameOf(devicePath);
            if (gdiName is null) return null;
            var dm = NewDevMode();
            return EnumDisplaySettings(gdiName, ENUM_CURRENT_SETTINGS, ref dm) ? ToMode(dm) : null;
        }

        public IReadOnlyList<TvMode> GetModes(string devicePath)
        {
            var gdiName = SourceNameOf(devicePath);
            if (gdiName is null) return [];

            var modes = new List<TvMode>();
            var dm = NewDevMode();
            for (int i = 0; EnumDisplaySettings(gdiName, i, ref dm); i++)
            {
                var mode = ToMode(dm);
                if (!modes.Contains(mode)) modes.Add(mode);
                dm = NewDevMode();
            }
            return modes;
        }

        private static TvMode ToMode(DEVMODE dm) => new((int)dm.dmPelsWidth, (int)dm.dmPelsHeight, (int)dm.dmDisplayFrequency);

        private static DEVMODE NewDevMode() => new() { dmSize = (ushort)Marshal.SizeOf<DEVMODE>() };

        /// <summary>The GDI name (e.g. \\.\DISPLAY3) of the desktop slot an active screen is on; null when it is off.</summary>
        private static string? SourceNameOf(string devicePath)
        {
            var paths = Query(QDC_ONLY_ACTIVE_PATHS);
            if (paths is null) return null;

            foreach (var path in paths)
            {
                var name = TargetName(path);
                if (name is null || !string.Equals(name.Value.monitorDevicePath, devicePath, StringComparison.OrdinalIgnoreCase)) continue;

                var source = new NativeMethods.DISPLAYCONFIG_SOURCE_DEVICE_NAME
                {
                    header = Header<NativeMethods.DISPLAYCONFIG_SOURCE_DEVICE_NAME>(
                        NativeMethods.DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME, path.sourceInfo.adapterId, path.sourceInfo.id),
                };
                if (NativeMethods.DisplayConfigGetDeviceInfo(ref source) == 0 && !string.IsNullOrEmpty(source.viewGdiDeviceName))
                    return source.viewGdiDeviceName;
            }
            return null;
        }

        private static NativeMethods.DISPLAYCONFIG_TARGET_DEVICE_NAME? TargetName(DISPLAYCONFIG_PATH_INFO path)
        {
            var packet = new NativeMethods.DISPLAYCONFIG_TARGET_DEVICE_NAME
            {
                header = Header<NativeMethods.DISPLAYCONFIG_TARGET_DEVICE_NAME>(
                    NativeMethods.DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME, path.targetInfo.adapterId, path.targetInfo.id),
            };
            return NativeMethods.DisplayConfigGetDeviceInfo(ref packet) == 0 ? packet : null;
        }

        private static NativeMethods.DISPLAYCONFIG_DEVICE_INFO_HEADER Header<TPacket>(uint kind, NativeMethods.LUID adapter, uint id) =>
            new() { type = kind, size = (uint)Marshal.SizeOf<TPacket>(), adapterId = adapter, id = id };

        private static bool SameTarget(DISPLAYCONFIG_PATH_INFO a, DISPLAYCONFIG_PATH_INFO b) =>
            a.targetInfo.id == b.targetInfo.id &&
            a.targetInfo.adapterId.LowPart == b.targetInfo.adapterId.LowPart &&
            a.targetInfo.adapterId.HighPart == b.targetInfo.adapterId.HighPart;

        /// <summary>The paths of the current configuration; null when it cannot be read.</summary>
        private static DISPLAYCONFIG_PATH_INFO[]? Query(uint flags)
        {
            // The configuration can change between asking for the sizes and reading it; then just ask again.
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (GetDisplayConfigBufferSizes(flags, out uint pathCount, out uint modeCount) != 0) return null;
                var paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
                var modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
                int result = QueryDisplayConfig(flags, ref pathCount, paths, ref modeCount, modes, nint.Zero);
                if (result == 0) return paths.Take((int)pathCount).ToArray();
                if (result != ERROR_INSUFFICIENT_BUFFER)
                {
                    Log.Warning("TV switch: reading the display configuration failed ({Code}).", result);
                    return null;
                }
            }
            return null;
        }

        private static string ConnectorName(uint outputTechnology) => outputTechnology switch
        {
            0 => "VGA",
            4 => "DVI",
            5 => "HDMI",
            10 => "DisplayPort",
            11 => "DisplayPort (intern)",
            15 => "Miracast",
            18 => "USB-C",
            0x80000000 => "Intern",
            _ => "",
        };

        // ---- Win32 ----
        private const uint QDC_ALL_PATHS = 0x1, QDC_ONLY_ACTIVE_PATHS = 0x2;
        private const uint SDC_TOPOLOGY_EXTEND = 0x4, SDC_TOPOLOGY_SUPPLIED = 0x10, SDC_USE_SUPPLIED_DISPLAY_CONFIG = 0x20,
                           SDC_APPLY = 0x80, SDC_SAVE_TO_DATABASE = 0x200, SDC_ALLOW_CHANGES = 0x400, SDC_ALLOW_PATH_ORDER_CHANGES = 0x2000;
        private const uint DISPLAYCONFIG_PATH_ACTIVE = 0x1;
        private const uint DISPLAYCONFIG_PATH_MODE_IDX_INVALID = 0xFFFFFFFF;
        private const int ERROR_INSUFFICIENT_BUFFER = 122;
        private const int ENUM_CURRENT_SETTINGS = -1;
        private const uint DM_PELSWIDTH = 0x80000, DM_PELSHEIGHT = 0x100000, DM_DISPLAYFREQUENCY = 0x400000;
        private const uint CDS_UPDATEREGISTRY = 0x1, CDS_TEST = 0x2;
        private const int DISP_CHANGE_SUCCESSFUL = 0;

        // DISPLAYCONFIG_PATH_INFO in full (72 bytes): SetDisplayConfig needs every field, not just the ids.
        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_SOURCE_INFO
        {
            public NativeMethods.LUID adapterId;
            public uint id;
            public uint modeInfoIdx;
            public uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_RATIONAL
        {
            public uint Numerator;
            public uint Denominator;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_TARGET_INFO
        {
            public NativeMethods.LUID adapterId;
            public uint id;
            public uint modeInfoIdx;
            public uint outputTechnology;
            public uint rotation;
            public uint scaling;
            public DISPLAYCONFIG_RATIONAL refreshRate;
            public uint scanLineOrdering;
            public int targetAvailable;
            public uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_INFO
        {
            public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo;
            public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo;
            public uint flags;
        }

        // Only needed as a buffer of the right size (64 bytes).
        [StructLayout(LayoutKind.Sequential, Size = 64)]
        private struct DISPLAYCONFIG_MODE_INFO
        {
            public uint infoType;
        }

        // DEVMODEW with the display branch of its union (220 bytes).
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DEVMODE
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
            public ushort dmSpecVersion;
            public ushort dmDriverVersion;
            public ushort dmSize;
            public ushort dmDriverExtra;
            public uint dmFields;
            public int dmPositionX;
            public int dmPositionY;
            public uint dmDisplayOrientation;
            public uint dmDisplayFixedOutput;
            public short dmColor;
            public short dmDuplex;
            public short dmYResolution;
            public short dmTTOption;
            public short dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
            public ushort dmLogPixels;
            public uint dmBitsPerPel;
            public uint dmPelsWidth;
            public uint dmPelsHeight;
            public uint dmDisplayFlags;
            public uint dmDisplayFrequency;
            public uint dmICMMethod;
            public uint dmICMIntent;
            public uint dmMediaType;
            public uint dmDitherType;
            public uint dmReserved1;
            public uint dmReserved2;
            public uint dmPanningWidth;
            public uint dmPanningHeight;
        }

        [DllImport("user32.dll")]
        private static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPathArrayElements, out uint numModeInfoArrayElements);

        [DllImport("user32.dll")]
        private static extern int QueryDisplayConfig(uint flags, ref uint numPathArrayElements, [Out] DISPLAYCONFIG_PATH_INFO[] pathArray,
            ref uint numModeInfoArrayElements, [Out] DISPLAYCONFIG_MODE_INFO[] modeInfoArray, nint currentTopologyId);

        [DllImport("user32.dll")]
        private static extern int SetDisplayConfig(uint numPathArrayElements, [In] DISPLAYCONFIG_PATH_INFO[]? pathArray,
            uint numModeInfoArrayElements, [In] DISPLAYCONFIG_MODE_INFO[]? modeInfoArray, uint flags);

        [DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumDisplaySettings(string deviceName, int modeNum, ref DEVMODE devMode);

        [DllImport("user32.dll", EntryPoint = "ChangeDisplaySettingsExW", CharSet = CharSet.Unicode)]
        private static extern int ChangeDisplaySettingsEx(string deviceName, ref DEVMODE devMode, nint hwnd, uint flags, nint lParam);
    }
}
