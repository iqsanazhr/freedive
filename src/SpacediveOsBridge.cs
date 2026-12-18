using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Data.OleDb;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;
using Windows.Devices.Radios;
using Windows.Foundation;
using Windows.Media.Control;

namespace Spacedive
{
    internal static partial class SpacediveUiaProgram
    {
        internal static JsonObj BridgeMakeOk(string id) { return MakeOk(id); }
        internal static JsonObj BridgeMakeError(string id, string error) { return MakeError(id, error); }
        internal static string BridgeGetString(Dictionary<string, object> d, string key, string fb) { return GetString(d, key, fb); }
        internal static double BridgeGetDouble(Dictionary<string, object> d, string key, double fb) { return GetDouble(d, key, fb); }
        internal static int BridgeGetInt(Dictionary<string, object> d, string key, int fb) { return GetInt(d, key, fb); }
        internal static bool BridgeGetBool(Dictionary<string, object> d, string key, bool fb) { return GetBool(d, key, fb); }
        internal static bool BridgeHasNumber(Dictionary<string, object> d, string key) { return HasNumber(d, key); }
        internal static long BridgeNowMs() { return NowMs(); }
        internal static long BridgeUiGen() { return Interlocked.Read(ref UiGeneration); }
        internal static NativeUiaCom.IUIAutomation BridgeGetNativeUia() { return GetNativeUia(); }
        internal static IntPtr BridgeGetRealForegroundWindow() { return GetRealForegroundWindow(); }
        internal static string BridgeGetWindowTitle(IntPtr hwnd) { return GetWindowTitle(hwnd); }
        internal static string BridgeGetWindowClass(IntPtr hwnd) { return GetWindowClass(hwnd); }
        internal static bool BridgeIsWindowCloaked(IntPtr hwnd) { return IsWindowCloaked(hwnd); }
        internal static bool BridgeIsSpacediveWindow(IntPtr hwnd) { return IsSpacediveWindow(hwnd); }
        internal static bool BridgeIsIgnoredShellWindow(IntPtr hwnd, string title, string cls) { return IsIgnoredShellWindow(hwnd, title, cls); }
        internal static bool BridgeIsProcessHighIntegrity(uint pid) { return IsProcessHighIntegrity(pid); }
        internal static string BridgeResolveWindowProcessBaseName(IntPtr hwnd, ref uint pid) { return ResolveWindowProcessBaseName(hwnd, ref pid); }
        internal static string BridgeGetProcessExePath(uint pid) { return GetProcessExePath(pid); }
        internal static string BridgeGetProcessBaseName(uint pid) { return GetProcessBaseName(pid); }
        internal static void BridgeForceForegroundWindow(IntPtr hwnd) { ForceForegroundWindow(hwnd); }
        internal static IntPtr BridgeFindExistingMatchingWindow(string q, out string title) { return FindExistingMatchingWindow(q, out title); }
        internal static bool BridgeContainsWordIgnoreCase(string hay, string needle) { return ContainsWordIgnoreCase(hay, needle); }
        internal static string BridgeFindExecutableInPath(string exe) { return FindExecutableInPath(exe); }
        internal static string BridgeLookupRegistryAppPaths(string q) { return LookupRegistryAppPaths(q); }
        internal static string BridgeLookupStartMenuShortcut(string q) { return LookupStartMenuShortcut(q); }
        internal static string BridgeResolveExistingDirectoryOnly(string q) { return ResolveExistingDirectoryOnly(q); }
        internal static bool BridgeTryGetKnownProcessStems(string q, out string[] stems) { return KnownProcessStems.TryGetValue(q, out stems); }
        internal static bool BridgeGetJsonBoolField(JsonObj obj, string key) { return GetJsonBoolField(obj, key); }
        internal static bool BridgeHasJsonField(JsonObj obj, string key) { return HasJsonField(obj, key); }
        internal static JsonObj BridgeHandleInspectToolbar(string id, Dictionary<string, object> req) { return HandleInspectToolbar(id, req); }
        internal static JsonObj BridgeHandleReadTooltips(string id, Dictionary<string, object> req) { return HandleReadTooltips(id, req); }
    }

    internal static partial class SpacediveOsBridge
    {
        // ==================================================================
        // 0. Native COM & Win32 Interop Declarations (Windows 11 Build 26300)
        // ==================================================================

        [StructLayout(LayoutKind.Sequential)]
        internal struct OsRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public int cbSize;
            public OsRect rcMonitor;
            public OsRect rcWork;
            public uint dwFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SYSTEM_POWER_STATUS
        {
            public byte ACLineStatus;
            public byte BatteryFlag;
            public byte BatteryLifePercent;
            public byte SystemStatusFlag;
            public int BatteryLifeTime;
            public int BatteryFullLifeTime;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPERTYKEY
        {
            public Guid fmtid;
            public uint pid;

            public PROPERTYKEY(Guid g, uint p)
            {
                fmtid = g;
                pid = p;
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WIN32_FIND_DATAW
        {
            public uint dwFileAttributes;
            public uint ftCreationTimeLow;
            public uint ftCreationTimeHigh;
            public uint ftLastAccessTimeLow;
            public uint ftLastAccessTimeHigh;
            public uint ftLastWriteTimeLow;
            public uint ftLastWriteTimeHigh;
            public uint nFileSizeHigh;
            public uint nFileSizeLow;
            public uint dwReserved0;
            public uint dwReserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string cFileName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)]
            public string cAlternateFileName;
        }

        // 40-byte x64 INPUT structure for VK_MEDIA_* fallback
        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT64
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT64
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct INPUT_UNION64
        {
            [FieldOffset(0)]
            public MOUSEINPUT64 mi;
            [FieldOffset(0)]
            public KEYBDINPUT64 ki;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT64
        {
            public uint type;
            public INPUT_UNION64 u;
        }

        private delegate bool OsEnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int QueryServiceDelegate(IntPtr thisPtr, ref Guid guidService, ref Guid riid, out IntPtr ppvObject);

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate int GetWindowDelegate(IntPtr thisPtr, out IntPtr phwnd);

        // CoreAudio COM Interfaces (18-slot IAudioEndpointVolume + 4-slot ISimpleAudioVolume)
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class OsMMDeviceEnumeratorComObject { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IOsMMDeviceEnumerator
        {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, uint dwStateMask, out IntPtr ppDevices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IOsMMDevice ppEndpoint);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IOsMMDevice
        {
            [PreserveSig] int Activate(ref Guid iid, uint dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
            [PreserveSig] int OpenPropertyStore(uint stgmAccess, out IntPtr ppProperties);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string ppstrId);
            [PreserveSig] int GetState(out uint pdwState);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr pNotify);
            [PreserveSig] int UnregisterControlChangeNotify(IntPtr pNotify);
            [PreserveSig] int GetChannelCount(out uint pnChannelCount);
            [PreserveSig] int SetMasterVolumeLevel(float fLevelDB, IntPtr pguidEventContext);
            [PreserveSig] int SetMasterVolumeLevelScalar(float fLevel, IntPtr pguidEventContext);
            [PreserveSig] int GetMasterVolumeLevel(out float pfLevelDB);
            [PreserveSig] int GetMasterVolumeLevelScalar(out float pfLevel);
            [PreserveSig] int SetChannelVolumeLevel(uint nChannel, float fLevelDB, IntPtr ctx);
            [PreserveSig] int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, IntPtr ctx);
            [PreserveSig] int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
            [PreserveSig] int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, IntPtr ctx);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
            [PreserveSig] int GetVolumeStepInfo(out uint pnStep, out uint pnStepCount);
            [PreserveSig] int VolumeStepUp(IntPtr pguidEventContext);
            [PreserveSig] int VolumeStepDown(IntPtr pguidEventContext);
            [PreserveSig] int QueryHardwareSupport(out uint pdwHardwareSupportMask);
            [PreserveSig] int GetVolumeRange(out float pfMinDB, out float pfMaxDB, out float pfIncDB);
        }

        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IOsAudioSessionManager2
        {
            [PreserveSig] int GetAudioSessionControl(IntPtr AudioSessionGuid, uint StreamFlags, out IntPtr SessionControl);
            [PreserveSig] int GetSimpleAudioVolume(IntPtr AudioSessionGuid, uint StreamFlags, out IntPtr AudioVolume);
            [PreserveSig] int GetSessionEnumerator(out IOsAudioSessionEnumerator SessionEnum);
        }

        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IOsAudioSessionEnumerator
        {
            [PreserveSig] int GetCount(out int SessionCount);
            [PreserveSig] int GetSession(int SessionCount, [MarshalAs(UnmanagedType.IUnknown)] out object Session);
        }

        [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IOsAudioSessionControl2
        {
            [PreserveSig] int GetState(out int pRetVal);
            [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string Value, IntPtr EventContext);
            [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string Value, IntPtr EventContext);
            [PreserveSig] int GetGroupingParam(out Guid pRetVal);
            [PreserveSig] int SetGroupingParam(ref Guid Override, IntPtr EventContext);
            [PreserveSig] int RegisterAudioSessionNotification(IntPtr NewNotifications);
            [PreserveSig] int UnregisterAudioSessionNotification(IntPtr NewNotifications);
            [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
            [PreserveSig] int GetProcessId(out uint pRetVal);
            [PreserveSig] int IsSystemSoundsSession();
            [PreserveSig] int SetDuckingPreference([MarshalAs(UnmanagedType.Bool)] bool optOut);
        }

        [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISimpleAudioVolume
        {
            [PreserveSig] int SetMasterVolume(float fLevel, IntPtr EventContext);
            [PreserveSig] int GetMasterVolume(out float pfLevel);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, IntPtr EventContext);
            [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
        }

        // Public COM IVirtualDesktopManager
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("A5CD92FF-29BE-454C-8D04-D82879FB3F1B")]
        private interface IVirtualDesktopManager
        {
            [PreserveSig] int IsWindowOnCurrentVirtualDesktop(IntPtr topLevelWindow, [MarshalAs(UnmanagedType.Bool)] out bool onCurrentDesktop);
            [PreserveSig] int GetWindowDesktopId(IntPtr topLevelWindow, out Guid desktopId);
            [PreserveSig] int MoveWindowToDesktop(IntPtr topLevelWindow, [In] ref Guid desktopId);
        }

        // Shell IShellItem / IShellItem2 (Full 18-slot vtable!) / IEnumShellItems / IApplicationActivationManager
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
        private interface IShellItem
        {
            [PreserveSig] int BindToHandler(IntPtr pbc, [In] ref Guid bhid, [In] ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IEnumShellItems ppv);
            [PreserveSig] int GetParent(out IShellItem ppsi);
            [PreserveSig] int GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
            [PreserveSig] int GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
            [PreserveSig] int Compare(IShellItem psi, uint hint, out int piOrder);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("7e9fb0d3-919f-4307-ab2e-9b1860310c93")]
        private interface IShellItem2
        {
            // Inherited IShellItem slots 0..4
            [PreserveSig] int BindToHandler(IntPtr pbc, [In] ref Guid bhid, [In] ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
            [PreserveSig] int GetParent(out IShellItem ppsi);
            [PreserveSig] int GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
            [PreserveSig] int GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
            [PreserveSig] int Compare(IShellItem psi, uint hint, out int piOrder);
            // IShellItem2 own slots 5..17
            [PreserveSig] int GetPropertyStore(int flags, [In] ref Guid riid, out IntPtr ppv);
            [PreserveSig] int GetPropertyStoreWithCreateObject(int flags, [MarshalAs(UnmanagedType.IUnknown)] object punkCreateObject, [In] ref Guid riid, out IntPtr ppv);
            [PreserveSig] int GetPropertyStoreForKeys(IntPtr rgKeys, uint cKeys, int flags, [In] ref Guid riid, out IntPtr ppv);
            [PreserveSig] int GetPropertyDescriptionList([In] ref PROPERTYKEY keyType, [In] ref Guid riid, out IntPtr ppv);
            [PreserveSig] int Update(IntPtr pbc);
            [PreserveSig] int GetProperty([In] ref PROPERTYKEY key, IntPtr ppropvar);
            [PreserveSig] int GetCLSID([In] ref PROPERTYKEY key, out Guid pclsid);
            [PreserveSig] int GetFileTime([In] ref PROPERTYKEY key, out System.Runtime.InteropServices.ComTypes.FILETIME pft);
            [PreserveSig] int GetInt32([In] ref PROPERTYKEY key, out int pi);
            [PreserveSig] int GetString([In] ref PROPERTYKEY key, [MarshalAs(UnmanagedType.LPWStr)] out string ppsz);
            [PreserveSig] int GetUInt32([In] ref PROPERTYKEY key, out uint pui);
            [PreserveSig] int GetUInt64([In] ref PROPERTYKEY key, out ulong pull);
            [PreserveSig] int GetBool([In] ref PROPERTYKEY key, [MarshalAs(UnmanagedType.Bool)] out bool pf);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("70629033-e363-4a28-a567-0db78006e6d7")]
        private interface IEnumShellItems
        {
            [PreserveSig] int Next(uint celt, [MarshalAs(UnmanagedType.Interface)] out IShellItem rgelt, out uint pceltFetched);
            [PreserveSig] int Skip(uint celt);
            [PreserveSig] int Reset();
            [PreserveSig] int Clone(out IEnumShellItems ppenum);
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("2e941141-7f97-4756-ba1d-9decde894a3d")]
        private interface IApplicationActivationManager
        {
            [PreserveSig] int ActivateApplication([In, MarshalAs(UnmanagedType.LPWStr)] string appUserModelId, [In, MarshalAs(UnmanagedType.LPWStr)] string arguments, uint options, out uint processId);
            [PreserveSig] int ActivateForFile([In, MarshalAs(UnmanagedType.LPWStr)] string appUserModelId, IntPtr itemArray, [In, MarshalAs(UnmanagedType.LPWStr)] string verb, out uint processId);
            [PreserveSig] int ActivateForProtocol([In, MarshalAs(UnmanagedType.LPWStr)] string appUserModelId, IntPtr itemArray, out uint processId);
        }

        // Win32 P/Invokes
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(OsEnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool EnumChildWindows(IntPtr hWndParent, OsEnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowExW(IntPtr hWndParent, IntPtr hWndChildAfter, string lpszClass, string lpszWindow);

        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsZoomed(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsHungAppWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int GetWindowLongW(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out OsRect lpRect);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        private static extern IntPtr BeginDeferWindowPos(int nNumWindows);

        [DllImport("user32.dll")]
        private static extern IntPtr DeferWindowPos(IntPtr hWinPosInfo, IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        private static extern bool EndDeferWindowPos(IntPtr hWinPosInfo);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool PostMessageW(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SendMessageTimeoutW(IntPtr hWnd, uint Msg, IntPtr wParam, string lParam, uint fuFlags, uint uTimeout, out UIntPtr lpdwResult);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, [In] INPUT64[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern uint GetClipboardSequenceNumber();

        [DllImport("user32.dll")]
        private static extern bool IsClipboardFormatAvailable(uint format);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint RegisterClipboardFormatW(string lpszFormat);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool OpenClipboard(IntPtr hWndNewOwner);

        [DllImport("user32.dll")]
        private static extern bool CloseClipboard();

        [DllImport("user32.dll")]
        private static extern IntPtr GetClipboardData(uint uFormat);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GlobalLock(IntPtr hMem);

        [DllImport("kernel32.dll")]
        private static extern bool GlobalUnlock(IntPtr hMem);

        [DllImport("kernel32.dll")]
        private static extern UIntPtr GlobalSize(IntPtr hMem);

        [DllImport("kernel32.dll")]
        private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr FindFirstFileExW(string lpFileName, int fInfoLevelId, out WIN32_FIND_DATAW lpFindFileData, int fSearchOp, IntPtr lpSearchFilter, int dwAdditionalFlags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool FindNextFileW(IntPtr hFindFile, out WIN32_FIND_DATAW lpFindFileData);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool FindClose(IntPtr hFindFile);

        [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
        private static extern int DwmGetWindowAttributeRect(IntPtr hwnd, int dwAttribute, out OsRect pvAttribute, int cbAttribute);

        [DllImport("shell32.dll")]
        private static extern int SHGetKnownFolderItem([In] ref Guid rfid, uint dwFlags, IntPtr hToken, [In] ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItem ppv);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHParseDisplayName(string pszName, IntPtr pbc, out IntPtr ppidl, uint sfgaoIn, out uint psfgaoOut);

        [DllImport("shell32.dll")]
        private static extern int SHOpenFolderAndSelectItems(IntPtr pidlFolder, uint cidl, [In, MarshalAs(UnmanagedType.LPArray)] IntPtr[] apidl, uint dwFlags);

        [DllImport("shell32.dll")]
        private static extern IntPtr ILFindLastID(IntPtr pidl);

        [DllImport("shell32.dll")]
        private static extern void ILFree(IntPtr pidl);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern uint DragQueryFileW(IntPtr hDrop, uint iFile, StringBuilder lpszFile, uint cch);

        [DllImport("oleacc.dll")]
        private static extern int AccessibleObjectFromWindow(IntPtr hwnd, uint dwId, [In] ref Guid riid, [MarshalAs(UnmanagedType.IDispatch)] out object ppvObject);

        [DllImport("oleaut32.dll", PreserveSig = true)]
        private static extern int GetActiveObject([In] ref Guid rclsid, IntPtr pvReserved, [MarshalAs(UnmanagedType.IUnknown)] out object ppunk);

        // Constants
        private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
        private const int GWL_STYLE = -16;
        private const int GWL_EXSTYLE = -20;
        private const uint WS_VISIBLE = 0x10000000u;
        private const uint WS_MINIMIZEBOX = 0x00020000u;
        private const uint WS_EX_TOPMOST = 0x00000008u;
        private const uint WS_EX_TOOLWINDOW = 0x00000080u;
        private const uint WS_EX_APPWINDOW = 0x00040000u;
        private const uint WS_EX_NOACTIVATE = 0x08000000u;
        private const uint GW_OWNER = 4;

        private const int SW_MAXIMIZE = 3;
        private const int SW_SHOWNOACTIVATE = 4;
        private const int SW_MINIMIZE = 6;
        private const int SW_SHOWMINNOACTIVE = 7;
        private const int SW_RESTORE = 9;

        private const uint SWP_NOSIZE = 0x0001u;
        private const uint SWP_NOMOVE = 0x0002u;
        private const uint SWP_NOZORDER = 0x0004u;
        private const uint SWP_NOACTIVATE = 0x0010u;

        private const uint WM_CLOSE = 0x0010u;
        private const uint WM_SETTINGCHANGE = 0x001Au;
        private const uint SMTO_ABORTIFHUNG = 0x0002u;
        private const uint MONITOR_DEFAULTTONEAREST = 2u;

        private const uint INPUT_KEYBOARD = 1u;
        private const uint KEYEVENTF_EXTENDEDKEY = 0x0001u;
        private const uint KEYEVENTF_KEYUP = 0x0002u;
        private const ushort VK_MEDIA_NEXT_TRACK = 0xB0;
        private const ushort VK_MEDIA_PREV_TRACK = 0xB1;
        private const ushort VK_MEDIA_STOP = 0xB2;
        private const ushort VK_MEDIA_PLAY_PAUSE = 0xB3;
        private const ushort VK_LWIN = 0x5B;
        private const ushort VK_LCONTROL = 0xA2;
        private const ushort VK_LEFT = 0x25;
        private const ushort VK_RIGHT = 0x27;
        private const ushort VK_D = 0x44;
        private const ushort VK_F4 = 0x73;
        private static readonly IntPtr SPACEDIVE_INPUT_TAG = new IntPtr(0x05C7D1FE);

        private const uint CF_BITMAP = 2u;
        private const uint CF_DIB = 8u;
        private const uint CF_UNICODETEXT = 13u;
        private const uint CF_HDROP = 15u;

        private const uint SIGDN_NORMALDISPLAY = 0x00000000u;
        private const uint SIGDN_PARENTRELATIVEPARSING = 0x80018001u;
        private const uint OBJID_NATIVEOM = 0xFFFFFFF0u;

        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);
        private static readonly IntPtr HWND_BROADCAST = new IntPtr(0xFFFF);
        private static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);

        private static readonly Guid CLSID_ShellWindows = new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39");
        private static readonly Guid IID_IServiceProvider = new Guid("6D5140C1-7436-11CE-8034-00AA006009FA");
        private static readonly Guid SID_STopLevelBrowser = new Guid("4C96BE40-915C-11CF-99D3-00AA004AE837");
        private static readonly Guid IID_IShellBrowser = new Guid("000214E2-0000-0000-C000-000000000046");
        private static readonly Guid CLSID_VirtualDesktopManager = new Guid("AA509086-5CA9-4C25-8F95-589D3C07B48A");
        private static readonly Guid FOLDERID_AppsFolder = new Guid("1e87508d-89c2-42f0-8a7e-645a0f50ca58");
        private static readonly Guid BHID_EnumItems = new Guid("94f60519-2850-4924-aa5a-d15e84868039");
        private static readonly Guid IID_IShellItem = new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe");
        private static readonly Guid IID_IEnumShellItems = new Guid("70629033-e363-4a28-a567-0db78006e6d7");
        private static readonly Guid CLSID_ApplicationActivationManager = new Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C");
        private static readonly Guid IID_IDispatch = new Guid("00020400-0000-0000-C000-000000000046");
        private static readonly Guid CLSID_PowerPointApp = new Guid("91493441-5A91-11CF-8700-00AA0060263B");

        private static readonly PROPERTYKEY PKEY_AppUserModel_ID =
            new PROPERTYKEY(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5);
        private static readonly PROPERTYKEY PKEY_AppUserModel_HostEnvironment =
            new PROPERTYKEY(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 14);

        // ==================================================================
        // 0b. WinRT Zero-SDK WaitWinRt<T>, ComScope (LCID 1033) & STA Worker
        // ==================================================================

        internal static T WaitWinRt<T>(IAsyncOperation<T> op, int timeoutMs)
        {
            if (op == null) return default(T);
            IAsyncInfo info = (IAsyncInfo)op;
            if (info.Status == AsyncStatus.Completed)
                return op.GetResults();

            using (var ev = new ManualResetEventSlim(false))
            {
                ManualResetEventSlim evLocal = ev;
                op.Completed = delegate(IAsyncOperation<T> a, AsyncStatus s)
                {
                    try { evLocal.Set(); } catch { }
                };
                if (info.Status != AsyncStatus.Started)
                    ev.Set();
                if (!ev.Wait(timeoutMs))
                {
                    try { info.Cancel(); } catch { }
                    throw new TimeoutException("winrt_timeout");
                }
            }
            if (info.Status == AsyncStatus.Error)
                throw info.ErrorCode;
            return op.GetResults();
        }

        internal sealed class ComScope : IDisposable
        {
            private static readonly CultureInfo EnUs = new CultureInfo(1033);
            private readonly List<object> _rcws = new List<object>(32);

            public object Track(object obj)
            {
                if (obj != null && Marshal.IsComObject(obj))
                {
                    for (int i = _rcws.Count - 1; i >= 0; i--)
                    {
                        if (object.ReferenceEquals(_rcws[i], obj))
                            return obj;
                    }
                    _rcws.Add(obj);
                }
                return obj;
            }

            public object Get(object target, string member, params object[] args)
            {
                if (target == null) return null;
                object res = target.GetType().InvokeMember(
                    member,
                    BindingFlags.GetProperty | BindingFlags.InvokeMethod,
                    null,
                    target,
                    (args != null && args.Length > 0) ? args : null,
                    EnUs);
                return Track(res);
            }

            public object Call(object target, string member, params object[] args)
            {
                if (target == null) return null;
                object res = target.GetType().InvokeMember(
                    member,
                    BindingFlags.InvokeMethod | BindingFlags.GetProperty,
                    null,
                    target,
                    (args != null && args.Length > 0) ? args : null,
                    EnUs);
                return Track(res);
            }

            public void Set(object target, string member, object val)
            {
                if (target == null) return;
                target.GetType().InvokeMember(
                    member,
                    BindingFlags.SetProperty,
                    null,
                    target,
                    new object[] { val },
                    EnUs);
            }

            public object InvokeOut(object target, string member, object[] args, ParameterModifier[] modifiers)
            {
                if (target == null) return null;
                object res = target.GetType().InvokeMember(
                    member,
                    BindingFlags.InvokeMethod,
                    null,
                    target,
                    args,
                    modifiers,
                    EnUs,
                    null);
                return Track(res);
            }

            public void Dispose()
            {
                for (int i = _rcws.Count - 1; i >= 0; i--)
                {
                    object o = _rcws[i];
                    if (o != null && Marshal.IsComObject(o))
                    {
                        try { Marshal.FinalReleaseComObject(o); } catch { }
                    }
                }
                _rcws.Clear();
            }
        }

        private static void SafeReleaseCom(object obj)
        {
            if (obj != null && Marshal.IsComObject(obj))
            {
                try { Marshal.FinalReleaseComObject(obj); } catch { }
            }
        }

        // Dedicated Bounded STA Worker for IShellWindows (0x8001010D on MTA!)
        private sealed class StaWorkItem
        {
            public Func<object> Action;
            public object Result;
            public Exception Error;
            public readonly ManualResetEvent Done = new ManualResetEvent(false);
            private int _refCount = 2;

            public void ReleaseDone()
            {
                if (Interlocked.Decrement(ref _refCount) == 0)
                {
                    try { Done.Close(); } catch { }
                }
            }
        }

        private const int MaxLiveStaWorkers = 2;
        private static readonly object StaLock = new object();
        private static readonly Queue<StaWorkItem> StaQueue = new Queue<StaWorkItem>();
        private static readonly AutoResetEvent StaSignal = new AutoResetEvent(false);
        private static Thread CurrentStaThread;
        private static int ActiveStaThreadCount = 0;

        private static void EnsureStaWorkerLocked()
        {
            if (CurrentStaThread != null && CurrentStaThread.IsAlive) return;
            if (Interlocked.CompareExchange(ref ActiveStaThreadCount, 0, 0) >= MaxLiveStaWorkers)
                return;
            var t = new Thread(StaWorkerLoop);
            t.Name = "SpacediveOsStaWorker";
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            CurrentStaThread = t;
        }

        private static void StaWorkerLoop()
        {
            Interlocked.Increment(ref ActiveStaThreadCount);
            Thread me = Thread.CurrentThread;
            try
            {
                while (true)
                {
                    StaWorkItem item = null;
                    lock (StaLock)
                    {
                        if (CurrentStaThread != me) return;
                        if (StaQueue.Count > 0)
                            item = StaQueue.Dequeue();
                    }
                    if (item == null)
                    {
                        StaSignal.WaitOne(); // 0.0% idle CPU when asleep!
                        continue;
                    }
                    try
                    {
                        item.Result = item.Action();
                    }
                    catch (Exception ex)
                    {
                        item.Error = ex;
                    }
                    finally
                    {
                        try { item.Done.Set(); } catch { }
                        item.ReleaseDone();
                    }
                }
            }
            finally
            {
                Interlocked.Decrement(ref ActiveStaThreadCount);
            }
        }

        private static bool RunOnStaWorker<T>(Func<T> fn, int timeoutMs, out T result, out string error)
        {
            result = default(T);
            error = null;
            var item = new StaWorkItem();
            item.Action = delegate() { return (object)fn(); };
            lock (StaLock)
            {
                EnsureStaWorkerLocked();
                if (CurrentStaThread == null)
                {
                    item.ReleaseDone();
                    item.ReleaseDone();
                    error = "sta_worker_saturated";
                    return false;
                }
                StaQueue.Enqueue(item);
            }
            StaSignal.Set();

            try
            {
                if (!item.Done.WaitOne(timeoutMs))
                {
                    lock (StaLock)
                    {
                        CurrentStaThread = null;
                        EnsureStaWorkerLocked();
                    }
                    error = "sta_timeout";
                    return false;
                }
                if (item.Error != null)
                {
                    error = item.Error.GetType().Name + ": " + item.Error.Message;
                    return false;
                }
                if (item.Result is T)
                {
                    result = (T)item.Result;
                }
                return true;
            }
            finally
            {
                item.ReleaseDone();
            }
        }

        private static int _warmupStarted = 0;

        internal static void StartBackgroundWarmup()
        {
            if (Interlocked.Exchange(ref _warmupStarted, 1) != 0)
                return;

            lock (StaLock)
            {
                EnsureStaWorkerLocked();
            }

            // Load persisted ~/.spacedive/apps_catalog.json synchronously (<1.2 ms) if available, then scan asynchronously
            TryLoadAppsCatalogFromDisk();
            TriggerAsyncAppsCatalogRefresh(true);

            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                try { EnsureGsmtcManager(900); } catch { }
                try { ReadBrightnessCached(true); } catch { }
                try { ReadRadiosCached(true); } catch { }
                try { EnsureOleDbConnection(); } catch { }
                try { TriggerAsyncDDriveIndexIfDue(); } catch { }
            });
        }

        // ==================================================================
        // Top-Level Dispatcher for op="os"
        // ==================================================================

        internal static JsonObj HandleOs(string id, Dictionary<string, object> req)
        {
            long t0 = SpacediveUiaProgram.BridgeNowMs();
            string domain = SpacediveUiaProgram.BridgeGetString(req, "domain", "").Trim().ToLowerInvariant();
            string action = SpacediveUiaProgram.BridgeGetString(req, "action", "").Trim().ToLowerInvariant();
            string target = SpacediveUiaProgram.BridgeGetString(req, "target", "");
            if (string.IsNullOrEmpty(target)) target = SpacediveUiaProgram.BridgeGetString(req, "query", "");
            if (string.IsNullOrEmpty(target)) target = SpacediveUiaProgram.BridgeGetString(req, "app", "");
            if (string.IsNullOrEmpty(target)) target = SpacediveUiaProgram.BridgeGetString(req, "uri", "");
            if (string.IsNullOrEmpty(target)) target = SpacediveUiaProgram.BridgeGetString(req, "path", "");
            if (string.IsNullOrEmpty(target)) target = SpacediveUiaProgram.BridgeGetString(req, "text", "");

            string target2 = SpacediveUiaProgram.BridgeGetString(req, "target2", "");
            if (string.IsNullOrEmpty(target2)) target2 = SpacediveUiaProgram.BridgeGetString(req, "sheet", "");
            if (string.IsNullOrEmpty(target2)) target2 = SpacediveUiaProgram.BridgeGetString(req, "ext", "");
            if (string.IsNullOrEmpty(target2)) target2 = SpacediveUiaProgram.BridgeGetString(req, "scope", "");

            string value = SpacediveUiaProgram.BridgeGetString(req, "value", "");
            if (string.IsNullOrEmpty(value)) value = SpacediveUiaProgram.BridgeGetString(req, "formula", "");
            if (string.IsNullOrEmpty(value)) value = SpacediveUiaProgram.BridgeGetString(req, "slot", "");

            double amount = SpacediveUiaProgram.BridgeGetDouble(req, "amount", -1.0);
            if (amount < 0.0 && SpacediveUiaProgram.BridgeHasNumber(req, "level"))
                amount = SpacediveUiaProgram.BridgeGetDouble(req, "level", -1.0);
            if (amount < 0.0 && SpacediveUiaProgram.BridgeHasNumber(req, "ratio"))
                amount = SpacediveUiaProgram.BridgeGetDouble(req, "ratio", -1.0);

            int limit = SpacediveUiaProgram.BridgeGetInt(req, "limit", 15);
            if (limit < 1) limit = 1;
            if (limit > 100) limit = 100;

            string mode = SpacediveUiaProgram.BridgeGetString(req, "mode", "").Trim().ToLowerInvariant();
            bool confirmed = SpacediveUiaProgram.BridgeGetBool(req, "confirmed", false) ||
                             SpacediveUiaProgram.BridgeGetBool(req, "force", false);

            if (string.IsNullOrEmpty(domain))
                domain = "context";

            JsonObj res;
            switch (domain)
            {
                case "context":
                    res = HandleContextDomain(id, string.IsNullOrEmpty(action) ? "snapshot" : action, limit);
                    break;
                case "media":
                    res = HandleMediaDomain(id, string.IsNullOrEmpty(action) ? "status" : action, target);
                    break;
                case "system":
                    res = HandleSystemDomain(id, string.IsNullOrEmpty(action) ? "status" : action, target, value, amount, mode, confirmed);
                    break;
                case "files":
                case "file":
                    res = HandleFilesDomain(id, string.IsNullOrEmpty(action) ? "explorer_selected" : action, target, target2, limit, mode);
                    break;
                case "window":
                case "windows":
                    res = HandleWindowDomain(id, string.IsNullOrEmpty(action) ? "list" : action, target, target2, value, amount, limit, mode);
                    break;
                case "app":
                case "apps":
                    res = HandleAppDomain(id, string.IsNullOrEmpty(action) ? "catalog" : action, target, target2, value, limit, mode);
                    break;
                case "office":
                    res = HandleOfficeDomain(id, string.IsNullOrEmpty(action) ? "status" : action, target, target2, value, limit, mode);
                    break;
                case "canvas":
                case "toolbar":
                case "menu":
                    res = HandleCanvasToolbarBridgeDomain(id, domain, string.IsNullOrEmpty(action) ? "inspect_toolbar" : action, req, target, target2, value, amount, limit);
                    break;
                default:
                    return SpacediveUiaProgram.BridgeMakeError(id, "unknown_os_domain: " + domain);
            }

            long elapsed = SpacediveUiaProgram.BridgeNowMs() - t0;
            if (res != null && !SpacediveUiaProgram.BridgeHasJsonField(res, "elapsed_ms"))
            {
                res.Add("elapsed_ms", (int)elapsed);
            }
            return res;
        }

        private static JsonObj HandleCanvasToolbarBridgeDomain(
            string id,
            string domain,
            string action,
            Dictionary<string, object> rawReq,
            string target,
            string target2,
            string value,
            double amount,
            int limit)
        {
            var subReq = new Dictionary<string, object>(StringComparer.Ordinal);
            if (rawReq != null)
            {
                foreach (KeyValuePair<string, object> kv in rawReq)
                {
                    subReq[kv.Key] = kv.Value;
                }
            }

            if (action == "inspect_toolbar" || action == "inspect_menu" || action == "status")
            {
                if (!subReq.ContainsKey("region") && !string.IsNullOrEmpty(target))
                    subReq["region"] = target;
                if (!subReq.ContainsKey("app") && !string.IsNullOrEmpty(target2))
                    subReq["app"] = target2;
                if (!subReq.ContainsKey("max_items") && rawReq != null && rawReq.ContainsKey("limit"))
                    subReq["max_items"] = limit;

                JsonObj tb = SpacediveUiaProgram.BridgeHandleInspectToolbar(id, subReq);
                if (tb != null)
                {
                    if (!SpacediveUiaProgram.BridgeHasJsonField(tb, "domain"))
                        tb.Add("domain", domain);
                    if (!SpacediveUiaProgram.BridgeHasJsonField(tb, "action"))
                        tb.Add("action", action);
                }
                return tb;
            }

            if (action == "read_tooltips" || action == "hover_probe" || action == "tooltips")
            {
                string coords = !string.IsNullOrEmpty(value) ? value : target;
                if ((!subReq.ContainsKey("x") || !subReq.ContainsKey("y")) && !string.IsNullOrEmpty(coords))
                {
                    string[] parts = coords.Split(new char[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 2)
                    {
                        double px, py;
                        if (double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out px) &&
                            double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out py))
                        {
                            subReq["x"] = px;
                            subReq["y"] = py;
                        }
                    }
                }
                if (!subReq.ContainsKey("radius_px") && amount >= 32.0)
                    subReq["radius_px"] = (int)Math.Round(amount);

                JsonObj tt = SpacediveUiaProgram.BridgeHandleReadTooltips(id, subReq);
                if (tt != null)
                {
                    if (!SpacediveUiaProgram.BridgeHasJsonField(tt, "domain"))
                        tt.Add("domain", domain);
                    if (!SpacediveUiaProgram.BridgeHasJsonField(tt, "action"))
                        tt.Add("action", action);
                }
                return tt;
            }

            return SpacediveUiaProgram.BridgeMakeError(id, "unknown_canvas_uia_action: " + action);
        }

        // ==================================================================
        // DOMAIN 1: media (WinRT GSMTC Singleton + Idempotent Transport)
        // ==================================================================

        private static readonly object GsmtcLock = new object();
        private static GlobalSystemMediaTransportControlsSessionManager _gsmtcMgr;

        private sealed class MediaMetaCache
        {
            public string Aumid;
            public int PlaybackStatusCode;
            public long CachedAtMs;
            public string Title;
            public string Artist;
            public string Album;
        }

        private static MediaMetaCache _lastMediaMeta;

        private static GlobalSystemMediaTransportControlsSessionManager EnsureGsmtcManager(int timeoutMs)
        {
            GlobalSystemMediaTransportControlsSessionManager existing = _gsmtcMgr;
            if (existing != null) return existing;

            lock (GsmtcLock)
            {
                if (_gsmtcMgr != null) return _gsmtcMgr;
                try
                {
                    _gsmtcMgr = WaitWinRt(GlobalSystemMediaTransportControlsSessionManager.RequestAsync(), timeoutMs);
                }
                catch
                {
                    _gsmtcMgr = null;
                }
                return _gsmtcMgr;
            }
        }

        private static string FriendlyAppFromAumid(string aumid)
        {
            if (string.IsNullOrEmpty(aumid)) return "";
            if (aumid.IndexOf("Spotify", StringComparison.OrdinalIgnoreCase) >= 0) return "Spotify";
            if (aumid.IndexOf("msedge", StringComparison.OrdinalIgnoreCase) >= 0) return "Microsoft Edge";
            if (aumid.IndexOf("chrome", StringComparison.OrdinalIgnoreCase) >= 0) return "Google Chrome";
            if (aumid.IndexOf("ZuneMusic", StringComparison.OrdinalIgnoreCase) >= 0) return "Media Player";
            if (aumid.IndexOf("vlc", StringComparison.OrdinalIgnoreCase) >= 0) return "VLC";
            if (aumid.IndexOf("firefox", StringComparison.OrdinalIgnoreCase) >= 0) return "Firefox";
            int bang = aumid.IndexOf('!');
            if (bang > 0)
            {
                string prefix = aumid.Substring(0, bang);
                int under = prefix.IndexOf('_');
                if (under > 0) prefix = prefix.Substring(0, under);
                int dot = prefix.LastIndexOf('.');
                if (dot >= 0 && dot + 1 < prefix.Length) return prefix.Substring(dot + 1);
                return prefix;
            }
            return Path.GetFileNameWithoutExtension(aumid) ?? aumid;
        }

        private static bool MatchesMediaTarget(string aumid, string rawTarget)
        {
            if (string.IsNullOrEmpty(rawTarget)) return true;
            if (string.IsNullOrEmpty(aumid)) return false;
            string q = rawTarget.Trim();
            if (aumid.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            string friendly = FriendlyAppFromAumid(aumid);
            if (friendly.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (string.Equals(q, "edge", StringComparison.OrdinalIgnoreCase) &&
                aumid.IndexOf("msedge", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            if ((string.Equals(q, "music", StringComparison.OrdinalIgnoreCase) || string.Equals(q, "media player", StringComparison.OrdinalIgnoreCase)) &&
                aumid.IndexOf("ZuneMusic", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            return false;
        }

        private static void SendMediaVk(ushort vk)
        {
            INPUT64[] inputs = new INPUT64[2];
            inputs[0].type = INPUT_KEYBOARD;
            inputs[0].u.ki.wVk = vk;
            inputs[1].type = INPUT_KEYBOARD;
            inputs[1].u.ki.wVk = vk;
            inputs[1].u.ki.dwFlags = KEYEVENTF_KEYUP;
            SendInput(2, inputs, Marshal.SizeOf(typeof(INPUT64)));
        }

        private static JsonObj ReadFastMediaSnapshotForContext()
        {
            var obj = new JsonObj();
            GlobalSystemMediaTransportControlsSessionManager mgr = _gsmtcMgr;
            if (mgr == null)
            {
                return obj.Add("has_session", false).Add("app", "").Add("status", "None").Add("is_playing", false).Add("title", "").Add("artist", "");
            }

            try
            {
                GlobalSystemMediaTransportControlsSession cur = mgr.GetCurrentSession();
                if (cur == null)
                {
                    return obj.Add("has_session", false).Add("app", "").Add("status", "None").Add("is_playing", false).Add("title", "").Add("artist", "");
                }

                string aumid = cur.SourceAppUserModelId ?? "";
                GlobalSystemMediaTransportControlsSessionPlaybackInfo pb = cur.GetPlaybackInfo();
                GlobalSystemMediaTransportControlsSessionPlaybackStatus st = pb != null
                    ? pb.PlaybackStatus
                    : GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed;
                int stCode = (int)st;
                long now = SpacediveUiaProgram.BridgeNowMs();

                string title = "";
                string artist = "";
                string album = "";
                MediaMetaCache cached = _lastMediaMeta;
                if (cached != null && cached.Aumid == aumid && cached.PlaybackStatusCode == stCode && (now - cached.CachedAtMs) < 1500)
                {
                    title = cached.Title;
                    artist = cached.Artist;
                    album = cached.Album;
                }
                else
                {
                    try
                    {
                        var props = WaitWinRt(cur.TryGetMediaPropertiesAsync(), 120);
                        if (props != null)
                        {
                            title = props.Title ?? "";
                            artist = props.Artist ?? "";
                            album = props.AlbumTitle ?? "";
                        }
                        var nextCache = new MediaMetaCache();
                        nextCache.Aumid = aumid;
                        nextCache.PlaybackStatusCode = stCode;
                        nextCache.CachedAtMs = now;
                        nextCache.Title = title;
                        nextCache.Artist = artist;
                        nextCache.Album = album;
                        _lastMediaMeta = nextCache;
                    }
                    catch { }
                }

                return obj
                    .Add("has_session", true)
                    .Add("app", FriendlyAppFromAumid(aumid))
                    .Add("aumid", aumid)
                    .Add("status", st.ToString())
                    .Add("is_playing", st == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                    .Add("title", title)
                    .Add("artist", artist)
                    .Add("album", album);
            }
            catch
            {
                return obj.Add("has_session", false).Add("app", "").Add("status", "None").Add("is_playing", false).Add("title", "").Add("artist", "");
            }
        }

        private static JsonObj HandleMediaDomain(string id, string action, string target)
        {
            if (action == "now_playing" || action == "info") action = "status";
            if (action == "resume") action = "play";
            if (action == "play_pause" || action == "playpause") action = "toggle";
            if (action == "skip_next" || action == "forward") action = "next";
            if (action == "previous" || action == "skip_prev" || action == "back") action = "prev";

            GlobalSystemMediaTransportControlsSessionManager mgr = EnsureGsmtcManager(700);
            IReadOnlyList<GlobalSystemMediaTransportControlsSession> sessions = null;
            GlobalSystemMediaTransportControlsSession current = null;

            if (mgr != null)
            {
                try
                {
                    sessions = mgr.GetSessions();
                    current = mgr.GetCurrentSession();
                }
                catch
                {
                    _gsmtcMgr = null;
                    mgr = EnsureGsmtcManager(700);
                    if (mgr != null)
                    {
                        try { sessions = mgr.GetSessions(); current = mgr.GetCurrentSession(); } catch { }
                    }
                }
            }

            int sessionCount = (sessions != null) ? sessions.Count : 0;
            GlobalSystemMediaTransportControlsSession chosen = null;

            if (!string.IsNullOrEmpty(target))
            {
                if (current != null && MatchesMediaTarget(current.SourceAppUserModelId, target))
                {
                    chosen = current;
                }
                else if (sessions != null)
                {
                    for (int i = 0; i < sessions.Count; i++)
                    {
                        var s = sessions[i];
                        if (s != null && MatchesMediaTarget(s.SourceAppUserModelId, target))
                        {
                            chosen = s;
                            var pb = s.GetPlaybackInfo();
                            if (pb != null && pb.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                                break;
                        }
                    }
                }
                if (chosen == null && action != "status")
                {
                    return SpacediveUiaProgram.BridgeMakeError(id, "media_target_session_not_found");
                }
            }
            else
            {
                chosen = current;
                if (chosen == null && sessions != null && sessions.Count > 0)
                    chosen = sessions[0];
            }

            // VK_MEDIA_* fallback ONLY when 0 GSMTC sessions exist and no explicit app target was requested
            if (chosen == null && sessionCount == 0 && string.IsNullOrEmpty(target) && action != "status")
            {
                ushort vk = 0;
                if (action == "play" || action == "pause" || action == "toggle") vk = VK_MEDIA_PLAY_PAUSE;
                else if (action == "next") vk = VK_MEDIA_NEXT_TRACK;
                else if (action == "prev") vk = VK_MEDIA_PREV_TRACK;
                else if (action == "stop") vk = VK_MEDIA_STOP;
                else return SpacediveUiaProgram.BridgeMakeError(id, "unknown_media_action: " + action);

                SendMediaVk(vk);
                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "media")
                    .Add("action", action)
                    .Add("changed", true)
                    .Add("has_session", false)
                    .Add("session_count", 0)
                    .Add("fallback", "vk_media");
            }

            bool changed = false;
            if (chosen != null && action != "status")
            {
                var pbBefore = chosen.GetPlaybackInfo();
                var stBefore = (pbBefore != null)
                    ? pbBefore.PlaybackStatus
                    : GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed;

                try
                {
                    if (action == "play")
                    {
                        if (stBefore == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                        {
                            changed = false; // Idempotent 0.01ms fast-return
                        }
                        else
                        {
                            changed = WaitWinRt(chosen.TryPlayAsync(), 500);
                            if (!changed) changed = WaitWinRt(chosen.TryTogglePlayPauseAsync(), 500);
                        }
                    }
                    else if (action == "pause")
                    {
                        if (stBefore == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused ||
                            stBefore == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped)
                        {
                            changed = false; // Idempotent 0.01ms fast-return
                        }
                        else
                        {
                            changed = WaitWinRt(chosen.TryPauseAsync(), 500);
                            if (!changed) changed = WaitWinRt(chosen.TryTogglePlayPauseAsync(), 500);
                        }
                    }
                    else if (action == "toggle")
                    {
                        changed = WaitWinRt(chosen.TryTogglePlayPauseAsync(), 500);
                        if (!changed)
                        {
                            if (stBefore == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                                changed = WaitWinRt(chosen.TryPauseAsync(), 500);
                            else
                                changed = WaitWinRt(chosen.TryPlayAsync(), 500);
                        }
                    }
                    else if (action == "next")
                    {
                        changed = WaitWinRt(chosen.TrySkipNextAsync(), 500);
                    }
                    else if (action == "prev")
                    {
                        changed = WaitWinRt(chosen.TrySkipPreviousAsync(), 500);
                    }
                    else if (action == "stop")
                    {
                        changed = WaitWinRt(chosen.TryStopAsync(), 500);
                    }
                    else
                    {
                        return SpacediveUiaProgram.BridgeMakeError(id, "unknown_media_action: " + action);
                    }
                    _lastMediaMeta = null;
                }
                catch (Exception ex)
                {
                    return SpacediveUiaProgram.BridgeMakeError(id, "media_control_failed: " + ex.Message);
                }
            }
            else if (action != "status")
            {
                return SpacediveUiaProgram.BridgeMakeError(id, "no_active_media_session");
            }

            var outObj = SpacediveUiaProgram.BridgeMakeOk(id)
                .Add("domain", "media")
                .Add("action", action)
                .Add("changed", changed)
                .Add("has_session", chosen != null)
                .Add("session_count", sessionCount);

            if (chosen != null)
            {
                string aumid = chosen.SourceAppUserModelId ?? "";
                var pb = chosen.GetPlaybackInfo();
                var st = (pb != null) ? pb.PlaybackStatus : GlobalSystemMediaTransportControlsSessionPlaybackStatus.Closed;
                string title = "";
                string artist = "";
                string album = "";
                double posS = 0.0;
                double durS = 0.0;

                try
                {
                    var props = WaitWinRt(chosen.TryGetMediaPropertiesAsync(), 350);
                    if (props != null)
                    {
                        title = props.Title ?? "";
                        artist = props.Artist ?? "";
                        album = props.AlbumTitle ?? "";
                    }
                }
                catch { }

                try
                {
                    var tl = chosen.GetTimelineProperties();
                    if (tl != null)
                    {
                        posS = Math.Max(0.0, tl.Position.TotalSeconds);
                        durS = Math.Max(0.0, tl.EndTime.TotalSeconds);
                    }
                }
                catch { }

                outObj
                    .Add("app", FriendlyAppFromAumid(aumid))
                    .Add("aumid", aumid)
                    .Add("status", st.ToString())
                    .Add("is_playing", st == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                    .Add("title", title)
                    .Add("artist", artist)
                    .Add("album", album)
                    .Add("position_s", Math.Round(posS, 1))
                    .Add("duration_s", Math.Round(durS, 1));
            }
            else
            {
                outObj
                    .Add("app", "")
                    .Add("aumid", "")
                    .Add("status", "None")
                    .Add("is_playing", false)
                    .Add("title", "")
                    .Add("artist", "")
                    .Add("album", "")
                    .Add("position_s", 0.0)
                    .Add("duration_s", 0.0);
            }

            var sessList = new List<object>();
            if (sessions != null)
            {
                for (int i = 0; i < sessions.Count; i++)
                {
                    var s = sessions[i];
                    if (s == null) continue;
                    string sa = s.SourceAppUserModelId ?? "";
                    var spb = s.GetPlaybackInfo();
                    string sst = (spb != null) ? spb.PlaybackStatus.ToString() : "Closed";
                    sessList.Add(new JsonObj()
                        .Add("app", FriendlyAppFromAumid(sa))
                        .Add("aumid", sa)
                        .Add("status", sst));
                }
            }
            outObj.Add("sessions", sessList);
            return outObj;
        }

        // ==================================================================
        // DOMAIN 2: system (CoreAudio 18-Slot + Per-App + WMI OLED + Theme + 44 ms-settings:)
        // ==================================================================

        private static readonly object AudioLock = new object();
        private static IOsMMDeviceEnumerator _mmEnumerator;

        private static int _cachedBrightness = -1;
        private static long _cachedBrightnessMs = 0;
        private static string _cachedWifiState = "Unknown";
        private static string _cachedBluetoothState = "Unknown";
        private static List<object> _cachedRadiosList = new List<object>();
        private static long _cachedRadiosMs = 0;

        private static readonly Dictionary<string, string> SettingsCanonicalRoutes = InitSettingsCanonicalRoutes();

        private static Dictionary<string, string> InitSettingsCanonicalRoutes()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            // 1. Connectivity (9 canonical Build 26300 routes)
            AddSettingAliases(d, "ms-settings:bluetooth", "bluetooth", "bt");
            AddSettingAliases(d, "ms-settings:connecteddevices", "devices", "connecteddevices", "perangkat", "bluetooth-devices");
            AddSettingAliases(d, "ms-settings:network-wifi", "wifi", "wi-fi", "network-wifi", "wlan");
            AddSettingAliases(d, "ms-settings:network-status", "network", "network-status", "jaringan", "internet");
            AddSettingAliases(d, "ms-settings:network-ethernet", "ethernet", "network-ethernet", "lan");
            AddSettingAliases(d, "ms-settings:network-vpn", "vpn", "network-vpn");
            AddSettingAliases(d, "ms-settings:network-mobilehotspot", "hotspot", "mobilehotspot", "network-mobilehotspot", "tethering");
            AddSettingAliases(d, "ms-settings:network-airplanemode", "airplane", "airplanemode", "network-airplanemode", "mode pesawat", "pesawat");
            AddSettingAliases(d, "ms-settings:network-proxy", "proxy", "network-proxy");

            // 2. Audio & Display (8 canonical Build 26300 routes)
            AddSettingAliases(d, "ms-settings:sound", "sound", "suara", "audio");
            AddSettingAliases(d, "ms-settings:sound-devices", "sound-devices", "perangkat audio", "audio devices");
            AddSettingAliases(d, "ms-settings:apps-volume", "apps-volume", "volume mixer", "volume-mixer", "mixer", "mixer aplikasi");
            AddSettingAliases(d, "ms-settings:display", "display", "layar", "tampilan", "screen", "monitor");
            AddSettingAliases(d, "ms-settings:nightlight", "nightlight", "night light", "night-light", "cahaya malam", "mode malam");
            AddSettingAliases(d, "ms-settings:display-hdr", "hdr", "display-hdr");
            AddSettingAliases(d, "ms-settings:display-advanced", "refresh-rate", "display-advanced", "120hz", "layar lanjutan");
            AddSettingAliases(d, "ms-settings:display-advancedgraphics", "graphics", "display-advancedgraphics", "gpu", "grafis");

            // 3. Power, Storage & System (10 canonical Build 26300 routes)
            AddSettingAliases(d, "ms-settings:batterysaver", "battery", "baterai", "batterysaver", "hemat baterai", "energy saver");
            AddSettingAliases(d, "ms-settings:batterysaver-usagedetails", "battery-usage", "batterysaver-usagedetails", "penggunaan baterai");
            AddSettingAliases(d, "ms-settings:powersleep", "power", "powersleep", "daya", "sleep", "tidur");
            AddSettingAliases(d, "ms-settings:storagesense", "storage", "storagesense", "penyimpanan");
            AddSettingAliases(d, "ms-settings:disksandvolumes", "disks", "disk", "disksandvolumes", "partisi", "volumes");
            AddSettingAliases(d, "ms-settings:notifications", "notifications", "notifikasi");
            AddSettingAliases(d, "ms-settings:quiethours", "focus", "quiethours", "fokus", "dnd", "do not disturb", "jangan ganggu");
            AddSettingAliases(d, "ms-settings:multitasking", "multitasking", "snap", "belah layar");
            AddSettingAliases(d, "ms-settings:clipboard", "clipboard", "papan klip");
            AddSettingAliases(d, "ms-settings:about", "about", "spesifikasi", "tentang pc", "tentang", "system");

            // 4. Personalization & Apps (9 canonical Build 26300 routes)
            AddSettingAliases(d, "ms-settings:personalization", "personalization", "personalisasi");
            AddSettingAliases(d, "ms-settings:personalization-background", "wallpaper", "background", "personalization-background", "latar belakang");
            AddSettingAliases(d, "ms-settings:colors", "colors", "warna", "tema gelap", "dark mode");
            AddSettingAliases(d, "ms-settings:themes", "themes", "tema");
            AddSettingAliases(d, "ms-settings:taskbar", "taskbar", "bilah tugas");
            AddSettingAliases(d, "ms-settings:lockscreen", "lockscreen", "lock screen", "layar kunci");
            AddSettingAliases(d, "ms-settings:installed-apps", "installed-apps", "apps", "aplikasi terinstal", "uninstall", "aplikasi");
            AddSettingAliases(d, "ms-settings:defaultapps", "default-apps", "defaultapps", "aplikasi default");
            AddSettingAliases(d, "ms-settings:startupapps", "startup", "startupapps", "aplikasi awal");

            // 5. Update, Security, Input & Privacy (8 canonical Build 26300 routes)
            AddSettingAliases(d, "ms-settings:windowsupdate", "update", "windowsupdate", "windows update", "pembaruan");
            AddSettingAliases(d, "ms-settings:windowsdefender", "security", "windowsdefender", "defender", "keamanan");
            AddSettingAliases(d, "ms-settings:dateandtime", "date-time", "dateandtime", "tanggal", "jam", "waktu");
            AddSettingAliases(d, "ms-settings:regionlanguage", "language", "regionlanguage", "bahasa", "region");
            AddSettingAliases(d, "ms-settings:devices-touchpad", "touchpad", "devices-touchpad", "trackpad");
            AddSettingAliases(d, "ms-settings:privacy-microphone", "mic-privacy", "privacy-microphone", "microphone", "mikrofon", "izin mikrofon");
            AddSettingAliases(d, "ms-settings:privacy-webcam", "camera-privacy", "privacy-webcam", "camera", "webcam", "kamera", "izin kamera");
            AddSettingAliases(d, "ms-settings:developers", "developers", "developer", "mode pengembang");

            return d;
        }

        private static void AddSettingAliases(Dictionary<string, string> d, string canonicalUri, params string[] aliases)
        {
            string slug = canonicalUri.Substring("ms-settings:".Length);
            d[slug] = canonicalUri;
            d[canonicalUri] = canonicalUri;
            for (int i = 0; i < aliases.Length; i++)
            {
                d[aliases[i]] = canonicalUri;
            }
        }

        internal static string ResolveSettingsUri(string rawTarget)
        {
            if (string.IsNullOrEmpty(rawTarget))
                return "ms-settings:";
            string q = rawTarget.Trim().Trim('"');
            if (q.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase))
                q = q.Substring("ms-settings:".Length).Trim();
            if (string.IsNullOrEmpty(q))
                return "ms-settings:";

            string exact;
            if (SettingsCanonicalRoutes.TryGetValue(q, out exact))
                return exact;

            string normalized = q.Replace('_', '-');
            if (SettingsCanonicalRoutes.TryGetValue(normalized, out exact))
                return exact;

            // Allow raw safe Build 26300 ms-settings slug if alphanumeric/hyphen
            bool validSlug = true;
            for (int i = 0; i < normalized.Length; i++)
            {
                char c = normalized[i];
                if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-'))
                {
                    validSlug = false;
                    break;
                }
            }
            if (validSlug)
                return "ms-settings:" + normalized.ToLowerInvariant();
            return null;
        }

        private static IOsMMDevice GetDefaultRenderEndpoint()
        {
            lock (AudioLock)
            {
                if (_mmEnumerator == null)
                {
                    try
                    {
                        _mmEnumerator = (IOsMMDeviceEnumerator)(new OsMMDeviceEnumeratorComObject());
                    }
                    catch
                    {
                        _mmEnumerator = null;
                        return null;
                    }
                }
                IOsMMDevice dev;
                int hr = _mmEnumerator.GetDefaultAudioEndpoint(0 /*eRender*/, 1 /*eMultimedia*/, out dev);
                if (hr != 0 || dev == null)
                {
                    hr = _mmEnumerator.GetDefaultAudioEndpoint(0 /*eRender*/, 0 /*eConsole*/, out dev);
                    if (hr != 0) return null;
                }
                return dev;
            }
        }

        private static bool TryReadMasterAudio(out int volumePct, out bool muted)
        {
            volumePct = 0;
            muted = false;
            IOsMMDevice dev = GetDefaultRenderEndpoint();
            if (dev == null) return false;
            object epObj = null;
            try
            {
                Guid iid = typeof(IAudioEndpointVolume).GUID;
                if (dev.Activate(ref iid, 23u /*CLSCTX_ALL*/, IntPtr.Zero, out epObj) != 0 || epObj == null)
                    return false;
                var ep = (IAudioEndpointVolume)epObj;
                float level = 0f;
                bool m = false;
                ep.GetMasterVolumeLevelScalar(out level);
                ep.GetMute(out m);
                volumePct = Math.Max(0, Math.Min(100, (int)Math.Round(level * 100.0)));
                muted = m;
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                SafeReleaseCom(epObj);
                SafeReleaseCom(dev);
            }
        }

        private static bool TrySetMasterAudio(int? newVolumePct, bool? newMuted, out int prevVol, out int finalVol, out bool finalMuted)
        {
            prevVol = 0;
            finalVol = 0;
            finalMuted = false;
            IOsMMDevice dev = GetDefaultRenderEndpoint();
            if (dev == null) return false;
            object epObj = null;
            try
            {
                Guid iid = typeof(IAudioEndpointVolume).GUID;
                if (dev.Activate(ref iid, 23u, IntPtr.Zero, out epObj) != 0 || epObj == null)
                    return false;
                var ep = (IAudioEndpointVolume)epObj;
                float curScalar = 0f;
                bool curMute = false;
                ep.GetMasterVolumeLevelScalar(out curScalar);
                ep.GetMute(out curMute);
                prevVol = Math.Max(0, Math.Min(100, (int)Math.Round(curScalar * 100.0)));

                if (newVolumePct.HasValue)
                {
                    int clamped = Math.Max(0, Math.Min(100, newVolumePct.Value));
                    ep.SetMasterVolumeLevelScalar(clamped / 100.0f, IntPtr.Zero);
                    if (clamped > 0 && curMute && !newMuted.HasValue)
                    {
                        ep.SetMute(false, IntPtr.Zero);
                        curMute = false;
                    }
                    finalVol = clamped;
                }
                else
                {
                    finalVol = prevVol;
                }

                if (newMuted.HasValue)
                {
                    ep.SetMute(newMuted.Value, IntPtr.Zero);
                    finalMuted = newMuted.Value;
                }
                else
                {
                    finalMuted = curMute;
                }
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                SafeReleaseCom(epObj);
                SafeReleaseCom(dev);
            }
        }

        private static bool MatchesAudioAppTarget(string exeBase, string displayName, string rawTarget)
        {
            if (string.IsNullOrEmpty(rawTarget)) return false;
            string q = rawTarget.Trim();
            if (!string.IsNullOrEmpty(exeBase) &&
                (string.Equals(exeBase, q, StringComparison.OrdinalIgnoreCase) ||
                 exeBase.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0))
                return true;
            if (!string.IsNullOrEmpty(displayName) &&
                displayName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)
                return true;

            string[] mapped;
            if (SpacediveUiaProgram.BridgeTryGetKnownProcessStems(q, out mapped) && mapped != null)
            {
                for (int i = 0; i < mapped.Length; i++)
                {
                    if (!string.IsNullOrEmpty(exeBase) &&
                        string.Equals(exeBase, mapped[i], StringComparison.OrdinalIgnoreCase))
                        return true;
                }
            }
            return false;
        }

        private static List<object> InspectOrMutatePerAppAudioSessions(string filterTarget, int? setVolPct, string muteAction, out int matchedCount, out string matchedAppName, out int resultVol, out bool resultMute)
        {
            matchedCount = 0;
            matchedAppName = "";
            resultVol = 0;
            resultMute = false;
            var list = new List<object>();

            IOsMMDevice dev = GetDefaultRenderEndpoint();
            if (dev == null) return list;
            object mgrObj = null;
            IOsAudioSessionEnumerator sessEnum = null;
            try
            {
                Guid iidMgr = typeof(IOsAudioSessionManager2).GUID;
                if (dev.Activate(ref iidMgr, 23u, IntPtr.Zero, out mgrObj) != 0 || mgrObj == null)
                    return list;
                var mgr = (IOsAudioSessionManager2)mgrObj;
                if (mgr.GetSessionEnumerator(out sessEnum) != 0 || sessEnum == null)
                    return list;

                int count = 0;
                sessEnum.GetCount(out count);
                for (int i = 0; i < count; i++)
                {
                    object ctrlObj = null;
                    try
                    {
                        if (sessEnum.GetSession(i, out ctrlObj) != 0 || ctrlObj == null)
                            continue;
                        var ctrl2 = ctrlObj as IOsAudioSessionControl2;
                        var sav = ctrlObj as ISimpleAudioVolume;
                        if (ctrl2 == null || sav == null)
                            continue;

                        int state = 0;
                        ctrl2.GetState(out state);
                        if (state == 2 /*AudioSessionStateExpired*/)
                            continue;

                        uint pid = 0;
                        ctrl2.GetProcessId(out pid);
                        string disp = null;
                        ctrl2.GetDisplayName(out disp);
                        bool isSys = (ctrl2.IsSystemSoundsSession() == 0);

                        string exeBase = "";
                        if (pid != 0)
                        {
                            exeBase = SpacediveUiaProgram.BridgeGetProcessBaseName(pid);
                        }
                        if (string.IsNullOrEmpty(exeBase))
                        {
                            exeBase = isSys ? "SystemSounds" : (disp ?? "Unknown");
                        }
                        string label = !string.IsNullOrEmpty(disp) ? disp : exeBase;

                        float sVol = 1.0f;
                        bool sMute = false;
                        sav.GetMasterVolume(out sVol);
                        sav.GetMute(out sMute);
                        int curPct = Math.Max(0, Math.Min(100, (int)Math.Round(sVol * 100.0)));

                        if (!string.IsNullOrEmpty(filterTarget) && MatchesAudioAppTarget(exeBase, label, filterTarget))
                        {
                            matchedCount++;
                            if (string.IsNullOrEmpty(matchedAppName)) matchedAppName = exeBase;

                            if (setVolPct.HasValue)
                            {
                                int nextPct = Math.Max(0, Math.Min(100, setVolPct.Value));
                                sav.SetMasterVolume(nextPct / 100.0f, IntPtr.Zero);
                                if (nextPct > 0 && sMute && string.IsNullOrEmpty(muteAction))
                                {
                                    sav.SetMute(false, IntPtr.Zero);
                                    sMute = false;
                                }
                                curPct = nextPct;
                            }
                            if (!string.IsNullOrEmpty(muteAction))
                            {
                                bool nextMute = muteAction == "on" ? true : (muteAction == "off" ? false : !sMute);
                                sav.SetMute(nextMute, IntPtr.Zero);
                                sMute = nextMute;
                            }
                            resultVol = curPct;
                            resultMute = sMute;
                        }

                        list.Add(new JsonObj()
                            .Add("app", exeBase)
                            .Add("display_name", label ?? "")
                            .Add("pid", (int)pid)
                            .Add("volume", curPct)
                            .Add("muted", sMute)
                            .Add("active", state == 1));
                    }
                    finally
                    {
                        SafeReleaseCom(ctrlObj);
                    }
                }
            }
            catch { }
            finally
            {
                SafeReleaseCom(sessEnum);
                SafeReleaseCom(mgrObj);
                SafeReleaseCom(dev);
            }
            return list;
        }

        private static int ReadBrightnessCached(bool forceRefresh)
        {
            long now = SpacediveUiaProgram.BridgeNowMs();
            int cached = _cachedBrightness;
            if (!forceRefresh && cached >= 0 && (now - _cachedBrightnessMs) < 3000)
                return cached;

            try
            {
                using (var searcher = new ManagementObjectSearcher(@"root\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness"))
                using (ManagementObjectCollection results = searcher.Get())
                {
                    foreach (ManagementObject mo in results)
                    {
                        using (mo)
                        {
                            object val = mo["CurrentBrightness"];
                            if (val != null)
                            {
                                int b = Convert.ToInt32(val, CultureInfo.InvariantCulture);
                                _cachedBrightness = Math.Max(0, Math.Min(100, b));
                                _cachedBrightnessMs = now;
                                return _cachedBrightness;
                            }
                        }
                    }
                }
            }
            catch { }
            return _cachedBrightness >= 0 ? _cachedBrightness : 50;
        }

        private static bool WriteBrightnessWmi(int targetPct, out int prevPct, out string err)
        {
            err = null;
            prevPct = ReadBrightnessCached(false);
            int clamped = Math.Max(0, Math.Min(100, targetPct));
            try
            {
                // CRITICAL: Always bind WmiSetBrightness parameters BY NAME (MOF positional order is (Timeout, Brightness)!)
                using (var mc = new ManagementClass(@"root\WMI", "WmiMonitorBrightnessMethods", null))
                using (ManagementBaseObject inParams = mc.GetMethodParameters("WmiSetBrightness"))
                {
                    inParams["Timeout"] = (uint)1;
                    inParams["Brightness"] = (byte)clamped;
                    bool invoked = false;
                    foreach (ManagementObject mo in mc.GetInstances())
                    {
                        using (mo)
                        {
                            mo.InvokeMethod("WmiSetBrightness", inParams, null);
                            invoked = true;
                        }
                    }
                    if (!invoked)
                    {
                        err = "brightness_panel_not_found";
                        return false;
                    }
                }
                _cachedBrightness = clamped;
                _cachedBrightnessMs = SpacediveUiaProgram.BridgeNowMs();
                return true;
            }
            catch (Exception ex)
            {
                err = "brightness_wmi_error: " + ex.Message;
                return false;
            }
        }

        private static void ReadPersonalizeTheme(out string themeName, out int appsLight, out int sysLight)
        {
            appsLight = 1;
            sysLight = 1;
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", false))
                {
                    if (k != null)
                    {
                        object av = k.GetValue("AppsUseLightTheme");
                        object sv = k.GetValue("SystemUsesLightTheme");
                        if (av != null) appsLight = Convert.ToInt32(av, CultureInfo.InvariantCulture);
                        if (sv != null) sysLight = Convert.ToInt32(sv, CultureInfo.InvariantCulture);
                    }
                }
            }
            catch { }
            themeName = (appsLight == 0) ? "dark" : "light";
        }

        private static bool WritePersonalizeTheme(string targetMode, out string prevTheme, out string finalTheme)
        {
            int appsLight, sysLight;
            ReadPersonalizeTheme(out prevTheme, out appsLight, out sysLight);
            string next = (targetMode ?? "").Trim().ToLowerInvariant();
            if (next == "toggle" || string.IsNullOrEmpty(next))
                next = (prevTheme == "dark") ? "light" : "dark";
            else if (next == "gelap")
                next = "dark";
            else if (next == "terang")
                next = "light";

            if (next != "dark" && next != "light")
            {
                finalTheme = prevTheme;
                return false;
            }

            int dwordVal = (next == "light") ? 1 : 0;
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", true))
                {
                    if (k == null)
                    {
                        finalTheme = prevTheme;
                        return false;
                    }
                    k.SetValue("AppsUseLightTheme", dwordVal, RegistryValueKind.DWord);
                    k.SetValue("SystemUsesLightTheme", dwordVal, RegistryValueKind.DWord);
                }
                UIntPtr res;
                SendMessageTimeoutW(HWND_BROADCAST, WM_SETTINGCHANGE, IntPtr.Zero, "ImmersiveColorSet", SMTO_ABORTIFHUNG, 100, out res);
                finalTheme = next;
                return true;
            }
            catch
            {
                finalTheme = prevTheme;
                return false;
            }
        }

        private static void ReadPowerStatusFast(out int batteryPct, out bool pluggedIn, out bool energySaver)
        {
            batteryPct = 100;
            pluggedIn = true;
            energySaver = false;
            SYSTEM_POWER_STATUS sps;
            if (GetSystemPowerStatus(out sps))
            {
                batteryPct = (sps.BatteryLifePercent <= 100) ? (int)sps.BatteryLifePercent : 100;
                pluggedIn = (sps.ACLineStatus == 1);
                energySaver = ((sps.SystemStatusFlag & 1) != 0);
            }
        }

        private static void ReadRadiosCached(bool forceRefresh)
        {
            long now = SpacediveUiaProgram.BridgeNowMs();
            if (!forceRefresh && _cachedRadiosMs > 0 && (now - _cachedRadiosMs) < 3000)
                return;

            try
            {
                IReadOnlyList<Radio> radios = WaitWinRt(Radio.GetRadiosAsync(), 600);
                var list = new List<object>();
                string wifi = "Unknown";
                string bt = "Unknown";
                if (radios != null)
                {
                    for (int i = 0; i < radios.Count; i++)
                    {
                        Radio r = radios[i];
                        if (r == null) continue;
                        string kind = r.Kind.ToString();
                        string st = r.State.ToString();
                        if (r.Kind == RadioKind.WiFi) wifi = st;
                        else if (r.Kind == RadioKind.Bluetooth) bt = st;
                        list.Add(new JsonObj()
                            .Add("name", r.Name ?? kind)
                            .Add("kind", kind)
                            .Add("state", st));
                    }
                }
                _cachedWifiState = wifi;
                _cachedBluetoothState = bt;
                _cachedRadiosList = list;
                _cachedRadiosMs = now;
            }
            catch { }
        }

        private static int ComputeTargetLevel(int currentLevel, string value, double amount, int defaultStep, out bool hasMutation)
        {
            hasMutation = false;
            string v = (value ?? "").Trim();
            if (!string.IsNullOrEmpty(v))
            {
                if (v.StartsWith("+", StringComparison.Ordinal) || v.StartsWith("-", StringComparison.Ordinal))
                {
                    double delta;
                    if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out delta))
                    {
                        hasMutation = true;
                        return Math.Max(0, Math.Min(100, currentLevel + (int)Math.Round(delta)));
                    }
                }
                if (string.Equals(v, "up", StringComparison.OrdinalIgnoreCase) || string.Equals(v, "naik", StringComparison.OrdinalIgnoreCase))
                {
                    int step = (amount > 0 && amount <= 100) ? (int)Math.Round(amount) : defaultStep;
                    hasMutation = true;
                    return Math.Max(0, Math.Min(100, currentLevel + step));
                }
                if (string.Equals(v, "down", StringComparison.OrdinalIgnoreCase) || string.Equals(v, "turun", StringComparison.OrdinalIgnoreCase))
                {
                    int step = (amount > 0 && amount <= 100) ? (int)Math.Round(amount) : defaultStep;
                    hasMutation = true;
                    return Math.Max(0, Math.Min(100, currentLevel - step));
                }
                double parsedVal;
                if (double.TryParse(v.TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out parsedVal))
                {
                    hasMutation = true;
                    return Math.Max(0, Math.Min(100, (int)Math.Round(parsedVal)));
                }
            }
            if (amount >= 0.0)
            {
                hasMutation = true;
                return Math.Max(0, Math.Min(100, (int)Math.Round(amount)));
            }
            return currentLevel;
        }

        private static JsonObj HandleSystemDomain(string id, string action, string target, string value, double amount, string mode, bool confirmed)
        {
            bool isDryRun = (mode == "dry-run" || mode == "guide");

            if (action == "status")
            {
                int vol;
                bool muted;
                TryReadMasterAudio(out vol, out muted);

                int dummyCount, dummyVol;
                string dummyApp;
                bool dummyMute;
                List<object> sessions = InspectOrMutatePerAppAudioSessions(null, null, null, out dummyCount, out dummyApp, out dummyVol, out dummyMute);

                int brightness = ReadBrightnessCached(false);
                string theme;
                int appsLight, sysLight;
                ReadPersonalizeTheme(out theme, out appsLight, out sysLight);
                int batPct;
                bool plugged, saver;
                ReadPowerStatusFast(out batPct, out plugged, out saver);
                ReadRadiosCached(false);

                var stObj = SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "system")
                    .Add("action", "status")
                    .Add("volume", vol)
                    .Add("muted", muted)
                    .Add("app_sessions", sessions)
                    .Add("brightness", brightness)
                    .Add("theme", theme)
                    .Add("apps_light_theme", appsLight == 1)
                    .Add("system_light_theme", sysLight == 1)
                    .Add("battery_percent", batPct)
                    .Add("battery", batPct)
                    .Add("plugged_in", plugged)
                    .Add("energy_saver", saver)
                    .Add("wifi_state", _cachedWifiState)
                    .Add("bluetooth_state", _cachedBluetoothState)
                    .Add("radios", _cachedRadiosList)
                    .Add("settings_routes_count", 44);

                if (!string.IsNullOrEmpty(target))
                {
                    stObj.Add("resolved_settings_uri", ResolveSettingsUri(target) ?? "");
                }
                return stObj;
            }

            if (action == "volume")
            {
                bool isMaster = string.IsNullOrEmpty(target) ||
                                string.Equals(target, "master", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(target, "system", StringComparison.OrdinalIgnoreCase);

                if (isMaster)
                {
                    int curVol;
                    bool curMute;
                    if (!TryReadMasterAudio(out curVol, out curMute))
                        return SpacediveUiaProgram.BridgeMakeError(id, "audio_endpoint_unavailable");

                    bool hasMut;
                    int nextVol = ComputeTargetLevel(curVol, value, amount, 10, out hasMut);
                    if (!hasMut || isDryRun)
                    {
                        return SpacediveUiaProgram.BridgeMakeOk(id)
                            .Add("domain", "system")
                            .Add("action", "volume")
                            .Add("target", "master")
                            .Add("volume", nextVol)
                            .Add("prev_volume", curVol)
                            .Add("muted", curMute)
                            .Add("level", nextVol)
                            .Add("dry_run", isDryRun);
                    }

                    int prevV, finalV;
                    bool finalM;
                    if (!TrySetMasterAudio(nextVol, null, out prevV, out finalV, out finalM))
                        return SpacediveUiaProgram.BridgeMakeError(id, "audio_set_volume_failed");

                    return SpacediveUiaProgram.BridgeMakeOk(id)
                        .Add("domain", "system")
                        .Add("action", "volume")
                        .Add("target", "master")
                        .Add("volume", finalV)
                        .Add("prev_volume", prevV)
                        .Add("muted", finalM)
                        .Add("level", finalV);
                }
                else
                {
                    int matchCount, curAppVol;
                    string matchApp;
                    bool curAppMute;
                    InspectOrMutatePerAppAudioSessions(target, null, null, out matchCount, out matchApp, out curAppVol, out curAppMute);
                    if (matchCount == 0)
                        return SpacediveUiaProgram.BridgeMakeError(id, "audio_session_not_found: " + target);

                    bool hasMut;
                    int nextVol = ComputeTargetLevel(curAppVol, value, amount, 10, out hasMut);
                    if (hasMut && !isDryRun)
                    {
                        InspectOrMutatePerAppAudioSessions(target, nextVol, null, out matchCount, out matchApp, out curAppVol, out curAppMute);
                    }
                    return SpacediveUiaProgram.BridgeMakeOk(id)
                        .Add("domain", "system")
                        .Add("action", "volume")
                        .Add("target", target)
                        .Add("app", matchApp)
                        .Add("matched_sessions", matchCount)
                        .Add("volume", curAppVol)
                        .Add("muted", curAppMute)
                        .Add("level", curAppVol)
                        .Add("dry_run", isDryRun);
                }
            }

            if (action == "mute" || action == "unmute")
            {
                string mMode = "toggle";
                if (action == "unmute") mMode = "off";
                else if (!string.IsNullOrEmpty(value))
                {
                    string vl = value.Trim().ToLowerInvariant();
                    if (vl == "on" || vl == "true" || vl == "1" || vl == "mute") mMode = "on";
                    else if (vl == "off" || vl == "false" || vl == "0" || vl == "unmute") mMode = "off";
                }

                bool isMaster = string.IsNullOrEmpty(target) ||
                                string.Equals(target, "master", StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(target, "system", StringComparison.OrdinalIgnoreCase);

                if (isMaster)
                {
                    int curVol;
                    bool curMute;
                    if (!TryReadMasterAudio(out curVol, out curMute))
                        return SpacediveUiaProgram.BridgeMakeError(id, "audio_endpoint_unavailable");

                    bool nextMute = (mMode == "on") ? true : ((mMode == "off") ? false : !curMute);
                    if (!isDryRun)
                    {
                        int prevV, finalV;
                        TrySetMasterAudio(null, nextMute, out prevV, out finalV, out nextMute);
                    }
                    return SpacediveUiaProgram.BridgeMakeOk(id)
                        .Add("domain", "system")
                        .Add("action", "mute")
                        .Add("target", "master")
                        .Add("muted", nextMute)
                        .Add("volume", curVol)
                        .Add("level", nextMute ? 0 : curVol)
                        .Add("dry_run", isDryRun);
                }
                else
                {
                    int matchCount, appVol;
                    string matchApp;
                    bool appMute;
                    InspectOrMutatePerAppAudioSessions(target, null, isDryRun ? null : mMode, out matchCount, out matchApp, out appVol, out appMute);
                    if (matchCount == 0)
                        return SpacediveUiaProgram.BridgeMakeError(id, "audio_session_not_found: " + target);

                    return SpacediveUiaProgram.BridgeMakeOk(id)
                        .Add("domain", "system")
                        .Add("action", "mute")
                        .Add("target", target)
                        .Add("app", matchApp)
                        .Add("matched_sessions", matchCount)
                        .Add("muted", appMute)
                        .Add("volume", appVol)
                        .Add("level", appMute ? 0 : appVol)
                        .Add("dry_run", isDryRun);
                }
            }

            if (action == "brightness")
            {
                int curB = ReadBrightnessCached(false);
                bool hasMut;
                int nextB = ComputeTargetLevel(curB, value, amount, 15, out hasMut);
                if (!hasMut || isDryRun)
                {
                    return SpacediveUiaProgram.BridgeMakeOk(id)
                        .Add("domain", "system")
                        .Add("action", "brightness")
                        .Add("brightness", nextB)
                        .Add("prev_brightness", curB)
                        .Add("level", nextB)
                        .Add("dry_run", isDryRun);
                }

                int prevB;
                string bErr;
                if (!WriteBrightnessWmi(nextB, out prevB, out bErr))
                    return SpacediveUiaProgram.BridgeMakeError(id, bErr ?? "brightness_failed");

                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "system")
                    .Add("action", "brightness")
                    .Add("brightness", nextB)
                    .Add("prev_brightness", prevB)
                    .Add("level", nextB);
            }

            if (action == "theme")
            {
                string curTheme;
                int al, sl;
                ReadPersonalizeTheme(out curTheme, out al, out sl);
                string reqMode = !string.IsNullOrEmpty(value) ? value : target;
                if (string.IsNullOrEmpty(reqMode) || reqMode == "status" || isDryRun)
                {
                    return SpacediveUiaProgram.BridgeMakeOk(id)
                        .Add("domain", "system")
                        .Add("action", "theme")
                        .Add("theme", curTheme)
                        .Add("prev_theme", curTheme)
                        .Add("changed", false)
                        .Add("dry_run", isDryRun);
                }

                string prevT, finalT;
                if (!WritePersonalizeTheme(reqMode, out prevT, out finalT))
                    return SpacediveUiaProgram.BridgeMakeError(id, "theme_update_failed");

                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "system")
                    .Add("action", "theme")
                    .Add("theme", finalT)
                    .Add("prev_theme", prevT)
                    .Add("changed", !string.Equals(prevT, finalT, StringComparison.Ordinal));
            }

            if (action == "settings" || action == "open_settings")
            {
                string slugQuery = !string.IsNullOrEmpty(target) ? target : value;
                string uri = ResolveSettingsUri(slugQuery);
                if (string.IsNullOrEmpty(uri))
                    return SpacediveUiaProgram.BridgeMakeError(id, "invalid_settings_route");

                // SafetyGate check for airplane mode if someone passes value="on"
                if (uri == "ms-settings:network-airplanemode" && !confirmed && value == "toggle")
                {
                    return SpacediveUiaProgram.BridgeMakeError(id, "safety_confirm_required: airplane_mode");
                }

                if (isDryRun || string.Equals(value, "resolve_only", StringComparison.OrdinalIgnoreCase))
                {
                    return SpacediveUiaProgram.BridgeMakeOk(id)
                        .Add("domain", "system")
                        .Add("action", "settings")
                        .Add("slug", slugQuery ?? "")
                        .Add("uri", uri)
                        .Add("opened", false);
                }

                string launchErr;
                IntPtr focusedHwnd;
                if (!DispatchAllowedUri(uri, mode, out launchErr, out focusedHwnd))
                    return SpacediveUiaProgram.BridgeMakeError(id, launchErr ?? "settings_open_failed");

                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "system")
                    .Add("action", "settings")
                    .Add("slug", slugQuery ?? "")
                    .Add("uri", uri)
                    .Add("opened", true);
            }

            return SpacediveUiaProgram.BridgeMakeError(id, "unknown_system_action: " + action);
        }

        // ==================================================================
        // DOMAIN 3: files (STA Tabbed Win11 Explorer + <30ms Parallel Hybrid Search)
        // ==================================================================

        private sealed class ExplorerSnapshot
        {
            public bool Open;
            public IntPtr CabinetHwnd;
            public IntPtr ActiveTabHwnd;
            public string ActiveFolder;
            public List<object> SelectedFiles;
            public List<object> Tabs;
            public long UiGen;
            public long TimestampMs;
        }

        private static ExplorerSnapshot _cachedExplorerSnap;

        private static IntPtr GetShellTabHwndOnSta(object shellWindowItem)
        {
            if (shellWindowItem == null) return IntPtr.Zero;
            IntPtr iunk = Marshal.GetIUnknownForObject(shellWindowItem);
            try
            {
                Guid iidSp = IID_IServiceProvider;
                IntPtr pSp;
                if (Marshal.QueryInterface(iunk, ref iidSp, out pSp) != 0 || pSp == IntPtr.Zero)
                    return IntPtr.Zero;
                try
                {
                    IntPtr vtblSp = Marshal.ReadIntPtr(pSp);
                    var qs = (QueryServiceDelegate)Marshal.GetDelegateForFunctionPointer(
                        Marshal.ReadIntPtr(vtblSp, 3 * IntPtr.Size),
                        typeof(QueryServiceDelegate));
                    Guid sid = SID_STopLevelBrowser;
                    Guid iidSb = IID_IShellBrowser;
                    IntPtr pSb;
                    if (qs(pSp, ref sid, ref iidSb, out pSb) != 0 || pSb == IntPtr.Zero)
                        return IntPtr.Zero;
                    try
                    {
                        IntPtr vtblSb = Marshal.ReadIntPtr(pSb);
                        var gw = (GetWindowDelegate)Marshal.GetDelegateForFunctionPointer(
                            Marshal.ReadIntPtr(vtblSb, 3 * IntPtr.Size),
                            typeof(GetWindowDelegate));
                        IntPtr hwnd;
                        return (gw(pSb, out hwnd) == 0) ? hwnd : IntPtr.Zero;
                    }
                    finally
                    {
                        Marshal.Release(pSb);
                    }
                }
                finally
                {
                    Marshal.Release(pSp);
                }
            }
            catch
            {
                return IntPtr.Zero;
            }
            finally
            {
                Marshal.Release(iunk);
            }
        }

        private static IntPtr GetActiveTabChildHwnd(IntPtr cabinetHwnd)
        {
            if (cabinetHwnd == IntPtr.Zero) return IntPtr.Zero;
            IntPtr first = IntPtr.Zero;
            IntPtr child = IntPtr.Zero;
            while ((child = FindWindowExW(cabinetHwnd, child, "ShellTabWindowClass", null)) != IntPtr.Zero)
            {
                if (first == IntPtr.Zero) first = child;
                if ((GetWindowLongW(child, GWL_STYLE) & WS_VISIBLE) != 0)
                    return child; // Topmost Z-order WS_VISIBLE tab in Win11 Tabbed Explorer
            }
            return first;
        }

        private static List<IntPtr> FindVisibleExplorerCabinets()
        {
            var cabinets = new List<IntPtr>(4);
            IntPtr fg = SpacediveUiaProgram.BridgeGetRealForegroundWindow();
            if (fg != IntPtr.Zero && IsWindowVisible(fg) && !SpacediveUiaProgram.BridgeIsWindowCloaked(fg))
            {
                string fgCls = SpacediveUiaProgram.BridgeGetWindowClass(fg);
                if (fgCls == "CabinetWClass" || fgCls == "ExploreWClass")
                    cabinets.Add(fg);
            }

            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (!IsWindowVisible(hWnd)) return true;
                if (!IsIconic(hWnd) && SpacediveUiaProgram.BridgeIsWindowCloaked(hWnd)) return true;
                string cls = SpacediveUiaProgram.BridgeGetWindowClass(hWnd);
                if (cls == "CabinetWClass" || cls == "ExploreWClass")
                {
                    if (!cabinets.Contains(hWnd))
                        cabinets.Add(hWnd);
                }
                return true;
            }, IntPtr.Zero);

            return cabinets;
        }

        private static string ExtractShellItemFolderPath(ComScope scope, object shellWinItem)
        {
            try
            {
                string locUrl = Convert.ToString(scope.Get(shellWinItem, "LocationURL"), CultureInfo.InvariantCulture);
                if (!string.IsNullOrEmpty(locUrl) && locUrl.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
                {
                    Uri u;
                    if (Uri.TryCreate(locUrl, UriKind.Absolute, out u) && u.IsFile)
                    {
                        return u.LocalPath.TrimEnd('\\');
                    }
                }
            }
            catch { }

            try
            {
                object doc = scope.Get(shellWinItem, "Document");
                if (doc != null)
                {
                    object folder = scope.Get(doc, "Folder");
                    if (folder != null)
                    {
                        object self = scope.Get(folder, "Self");
                        if (self != null)
                        {
                            string p = Convert.ToString(scope.Get(self, "Path"), CultureInfo.InvariantCulture);
                            if (!string.IsNullOrEmpty(p))
                                return p.TrimEnd('\\');
                        }
                    }
                }
            }
            catch { }
            return "";
        }

        private static ExplorerSnapshot QueryActiveExplorerSnapshot(int maxSelected, bool includeAllTabs)
        {
            // Fast <0.005 ms Win32 gate: skip STA & IShellWindows completely when no visible CabinetWClass exists!
            List<IntPtr> cabinets = FindVisibleExplorerCabinets();
            if (cabinets.Count == 0)
            {
                var empty = new ExplorerSnapshot();
                empty.Open = false;
                empty.ActiveFolder = "";
                empty.SelectedFiles = new List<object>(0);
                empty.Tabs = new List<object>(0);
                empty.UiGen = SpacediveUiaProgram.BridgeUiGen();
                empty.TimestampMs = SpacediveUiaProgram.BridgeNowMs();
                return empty;
            }

            IntPtr primaryCab = cabinets[0];
            IntPtr activeTabChild = GetActiveTabChildHwnd(primaryCab);
            long curGen = SpacediveUiaProgram.BridgeUiGen();
            long now = SpacediveUiaProgram.BridgeNowMs();

            ExplorerSnapshot cached = _cachedExplorerSnap;
            if (!includeAllTabs && cached != null && cached.Open &&
                cached.CabinetHwnd == primaryCab &&
                cached.ActiveTabHwnd == activeTabChild &&
                (cached.UiGen == curGen || (now - cached.TimestampMs) < 600))
            {
                return cached;
            }

            ExplorerSnapshot snapResult;
            string staErr;
            bool ok = RunOnStaWorker(delegate()
            {
                var snap = new ExplorerSnapshot();
                snap.Open = true;
                snap.CabinetHwnd = primaryCab;
                snap.ActiveTabHwnd = activeTabChild;
                snap.ActiveFolder = "";
                snap.SelectedFiles = new List<object>();
                snap.Tabs = new List<object>();
                snap.UiGen = curGen;
                snap.TimestampMs = now;

                using (var scope = new ComScope())
                {
                    Type swType = Type.GetTypeFromCLSID(CLSID_ShellWindows, false);
                    if (swType == null) return snap;
                    object shellWindows = scope.Track(Activator.CreateInstance(swType));
                    if (shellWindows == null) return snap;

                    int count = Convert.ToInt32(scope.Get(shellWindows, "Count"), CultureInfo.InvariantCulture);
                    object matchedActiveItem = null;
                    object fallbackCabItem = null;

                    for (int i = 0; i < count; i++)
                    {
                        object item = null;
                        try { item = scope.Call(shellWindows, "Item", i); } catch { item = null; }
                        if (item == null) continue;

                        IntPtr itemHwnd = IntPtr.Zero;
                        try { itemHwnd = new IntPtr(Convert.ToInt64(scope.Get(item, "HWND"), CultureInfo.InvariantCulture)); }
                        catch { continue; }

                        if (!cabinets.Contains(itemHwnd))
                            continue;

                        IntPtr tabHwnd = GetShellTabHwndOnSta(item);
                        bool isPrimaryActive = (itemHwnd == primaryCab) && (activeTabChild == IntPtr.Zero || tabHwnd == activeTabChild);

                        if (itemHwnd == primaryCab && fallbackCabItem == null)
                            fallbackCabItem = item;
                        if (isPrimaryActive && matchedActiveItem == null)
                            matchedActiveItem = item;

                        if (includeAllTabs)
                        {
                            string fPath = ExtractShellItemFolderPath(scope, item);
                            snap.Tabs.Add(new JsonObj()
                                .Add("hwnd", (long)itemHwnd)
                                .Add("tab_hwnd", (long)tabHwnd)
                                .Add("folder", fPath)
                                .Add("active", isPrimaryActive));
                        }
                    }

                    object targetItem = matchedActiveItem ?? fallbackCabItem;
                    if (targetItem != null)
                    {
                        snap.ActiveFolder = ExtractShellItemFolderPath(scope, targetItem);
                        try
                        {
                            object doc = scope.Get(targetItem, "Document");
                            if (doc != null)
                            {
                                object selItems = scope.Call(doc, "SelectedItems");
                                if (selItems != null)
                                {
                                    int selCount = Convert.ToInt32(scope.Get(selItems, "Count"), CultureInfo.InvariantCulture);
                                    int cap = Math.Min(selCount, Math.Max(1, maxSelected));
                                    for (int k = 0; k < cap; k++)
                                    {
                                        object si = scope.Call(selItems, "Item", k);
                                        if (si == null) continue;
                                        string sp = Convert.ToString(scope.Get(si, "Path"), CultureInfo.InvariantCulture);
                                        if (!string.IsNullOrEmpty(sp))
                                            snap.SelectedFiles.Add(sp);
                                    }
                                }
                            }
                        }
                        catch { }
                    }
                }
                return snap;
            }, 450, out snapResult, out staErr);

            if (ok && snapResult != null)
            {
                _cachedExplorerSnap = snapResult;
                return snapResult;
            }

            var fallback = new ExplorerSnapshot();
            fallback.Open = true;
            fallback.CabinetHwnd = primaryCab;
            fallback.ActiveTabHwnd = activeTabChild;
            fallback.ActiveFolder = "";
            fallback.SelectedFiles = new List<object>(0);
            fallback.Tabs = new List<object>(0);
            return fallback;
        }

        private static JsonObj HandleExplorerSelect(string id, string rawPath, string mode)
        {
            if (string.IsNullOrEmpty(rawPath))
                return SpacediveUiaProgram.BridgeMakeError(id, "missing_target_path");

            string clean = Environment.ExpandEnvironmentVariables(rawPath.Trim().Trim('"'));
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (clean.StartsWith(@"~\", StringComparison.Ordinal) || clean.StartsWith("~/", StringComparison.Ordinal))
                clean = Path.Combine(home, clean.Substring(2));

            if (clean.StartsWith(@"\\", StringComparison.Ordinal) || clean.StartsWith("//", StringComparison.Ordinal))
                return SpacediveUiaProgram.BridgeMakeError(id, "unc_path_refused");

            string fullPath;
            try { fullPath = Path.GetFullPath(clean); }
            catch { return SpacediveUiaProgram.BridgeMakeError(id, "invalid_path"); }

            bool isFile = File.Exists(fullPath);
            bool isDir = !isFile && Directory.Exists(fullPath);
            if (!isFile && !isDir)
                return SpacediveUiaProgram.BridgeMakeError(id, "file_not_found");

            if (mode == "dry-run" || mode == "guide")
            {
                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "files")
                    .Add("action", "explorer_select")
                    .Add("path", fullPath)
                    .Add("dry_run", true);
            }

            string folderDir = (isFile ? (Path.GetDirectoryName(fullPath) ?? fullPath) : fullPath).TrimEnd('\\');
            string leafName = isFile ? Path.GetFileName(fullPath) : null;

            // Step 1: Sub-6ms IShellWindows open-tab reuse (prevents duplicate Explorer window when minimized!)
            long reusedHwnd = 0;
            string staErr;
            bool reused = false;
            RunOnStaWorker(delegate()
            {
                using (var scope = new ComScope())
                {
                    Type swType = Type.GetTypeFromCLSID(CLSID_ShellWindows, false);
                    if (swType == null) return false;
                    object shellWindows = scope.Track(Activator.CreateInstance(swType));
                    if (shellWindows == null) return false;

                    int count = Convert.ToInt32(scope.Get(shellWindows, "Count"), CultureInfo.InvariantCulture);
                    for (int i = 0; i < count; i++)
                    {
                        object item = null;
                        try { item = scope.Call(shellWindows, "Item", i); } catch { item = null; }
                        if (item == null) continue;

                        IntPtr cabHwnd = IntPtr.Zero;
                        try { cabHwnd = new IntPtr(Convert.ToInt64(scope.Get(item, "HWND"), CultureInfo.InvariantCulture)); }
                        catch { continue; }
                        if (cabHwnd == IntPtr.Zero || !IsWindowVisible(cabHwnd))
                            continue;

                        string itemFolder = ExtractShellItemFolderPath(scope, item);
                        if (!string.Equals(itemFolder, folderDir, StringComparison.OrdinalIgnoreCase))
                            continue;

                        if (IsIconic(cabHwnd))
                            ShowWindow(cabHwnd, SW_RESTORE);
                        if (mode != "background")
                            SpacediveUiaProgram.BridgeForceForegroundWindow(cabHwnd);

                        if (!string.IsNullOrEmpty(leafName))
                        {
                            object doc = scope.Get(item, "Document");
                            if (doc != null)
                            {
                                object folder = scope.Get(doc, "Folder");
                                if (folder != null)
                                {
                                    object parsed = scope.Call(folder, "ParseName", leafName);
                                    if (parsed != null)
                                    {
                                        // 0x1D = SVSI_SELECT(1) | SVSI_DESELECTOTHERS(4) | SVSI_ENSUREVISIBLE(8) | SVSI_FOCUSED(16)
                                        scope.Call(doc, "SelectItem", parsed, 0x1D);
                                    }
                                }
                            }
                        }
                        reusedHwnd = (long)cabHwnd;
                        reused = true;
                        return true;
                    }
                }
                return false;
            }, 600, out reused, out staErr);

            if (reused)
            {
                _cachedExplorerSnap = null;
                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "files")
                    .Add("action", "explorer_select")
                    .Add("path", fullPath)
                    .Add("folder", folderDir)
                    .Add("file", leafName ?? "")
                    .Add("reused_tab", true)
                    .Add("hwnd", reusedHwnd);
            }

            // Step 2: Native shell32 SHOpenFolderAndSelectItems fallback
            IntPtr pidlFolder = IntPtr.Zero;
            IntPtr pidlTarget = IntPtr.Zero;
            try
            {
                uint attrs;
                if (isFile)
                {
                    if (SHParseDisplayName(folderDir, IntPtr.Zero, out pidlFolder, 0, out attrs) != 0 || pidlFolder == IntPtr.Zero)
                        return SpacediveUiaProgram.BridgeMakeError(id, "shparse_folder_failed");
                    if (SHParseDisplayName(fullPath, IntPtr.Zero, out pidlTarget, 0, out attrs) != 0 || pidlTarget == IntPtr.Zero)
                        return SpacediveUiaProgram.BridgeMakeError(id, "shparse_file_failed");
                    IntPtr childPidl = ILFindLastID(pidlTarget);
                    int hr = SHOpenFolderAndSelectItems(pidlFolder, 1u, new IntPtr[] { childPidl }, 0u);
                    if (hr != 0)
                        return SpacediveUiaProgram.BridgeMakeError(id, "shopen_select_failed");
                }
                else
                {
                    if (SHParseDisplayName(fullPath, IntPtr.Zero, out pidlFolder, 0, out attrs) != 0 || pidlFolder == IntPtr.Zero)
                        return SpacediveUiaProgram.BridgeMakeError(id, "shparse_folder_failed");
                    int hr = SHOpenFolderAndSelectItems(pidlFolder, 0u, null, 0u);
                    if (hr != 0)
                        return SpacediveUiaProgram.BridgeMakeError(id, "shopen_folder_failed");
                }
            }
            finally
            {
                if (pidlTarget != IntPtr.Zero) ILFree(pidlTarget);
                if (pidlFolder != IntPtr.Zero) ILFree(pidlFolder);
            }

            _cachedExplorerSnap = null;
            return SpacediveUiaProgram.BridgeMakeOk(id)
                .Add("domain", "files")
                .Add("action", "explorer_select")
                .Add("path", fullPath)
                .Add("folder", folderDir)
                .Add("file", leafName ?? "")
                .Add("reused_tab", false)
                .Add("hwnd", 0L);
        }

        // <30ms Parallel Hybrid File Search (SystemIndex OLEDB + D:\ RAM/Fast Scan)
        private sealed class FileSearchHit
        {
            public string FullPath;
            public string Name;
            public string Ext;
            public bool IsDir;
            public long Size;
            public DateTime ModifiedUtc;
            public string Source;
            public int Score;
        }

        private static readonly object OleDbLock = new object();
        private static OleDbConnection _searchConn;

        private static readonly HashSet<string> SkippedSearchDirs = InitSkippedSearchDirs();
        private static List<FileSearchHit> _dDriveRamIndex;
        private static long _dDriveIndexTimestampMs = 0;
        private static int _dDriveIndexingInFlight = 0;

        private static HashSet<string> InitSkippedSearchDirs()
        {
            var s = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string[] skip = new string[]
            {
                "node_modules", ".git", ".hg", ".svn", ".dart_tool", ".gradle", ".idea", ".vs",
                "obj", "vendor", "__pycache__", ".venv", "venv", ".tox", ".mypy_cache", ".pytest_cache",
                ".next", ".nuxt", "target", "Packages", "VMware", "ollama_models", ".GTAV",
                "WindowsApps", "$RECYCLE.BIN", "System Volume Information", "AppData", "Temp", "tmp",
                "Cache", "Code Cache", "GPUCache"
            };
            for (int i = 0; i < skip.Length; i++) s.Add(skip[i]);
            return s;
        }

        private static OleDbConnection EnsureOleDbConnection()
        {
            lock (OleDbLock)
            {
                try
                {
                    if (_searchConn != null && _searchConn.State == ConnectionState.Open)
                        return _searchConn;
                    if (_searchConn != null)
                    {
                        try { _searchConn.Dispose(); } catch { }
                        _searchConn = null;
                    }
                    var conn = new OleDbConnection("Provider=Search.CollatorDSO;Extended Properties=\"Application=Windows\";");
                    conn.Open();
                    _searchConn = conn;
                    return _searchConn;
                }
                catch
                {
                    _searchConn = null;
                    return null;
                }
            }
        }

        private static DateTime FileTimeToUtc(uint high, uint low)
        {
            long ft = ((long)high << 32) | (uint)low;
            if (ft <= 0) return DateTime.MinValue;
            try { return DateTime.FromFileTimeUtc(ft); }
            catch { return DateTime.MinValue; }
        }

        private static void TriggerAsyncDDriveIndexIfDue()
        {
            long now = SpacediveUiaProgram.BridgeNowMs();
            if (_dDriveRamIndex != null && (now - _dDriveIndexTimestampMs) < 90000)
                return;
            if (!Directory.Exists(@"D:\"))
                return;
            if (Interlocked.CompareExchange(ref _dDriveIndexingInFlight, 1, 0) != 0)
                return;

            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                try
                {
                    var items = new List<FileSearchHit>(16384);
                    ScanDirectoryBounded(@"D:\", 0, 4, 42000, null, null, null, items);
                    Interlocked.Exchange(ref _dDriveRamIndex, items);
                    _dDriveIndexTimestampMs = SpacediveUiaProgram.BridgeNowMs();
                }
                catch { }
                finally
                {
                    Interlocked.Exchange(ref _dDriveIndexingInFlight, 0);
                }
            });
        }

        private static void ScanDirectoryBounded(
            string dir,
            int depth,
            int maxDepth,
            int maxEntries,
            Stopwatch budgetSw,
            int? budgetMs,
            string needleLower,
            List<FileSearchHit> sink)
        {
            if (depth > maxDepth || sink.Count >= maxEntries) return;
            if (budgetSw != null && budgetMs.HasValue && budgetSw.ElapsedMilliseconds >= budgetMs.Value)
                return;

            string pattern = dir.EndsWith(@"\", StringComparison.Ordinal) ? (dir + "*") : (dir + @"\*");
            WIN32_FIND_DATAW fd;
            // FindExInfoBasic = 1, FindExSearchNameMatch = 0, FIND_FIRST_EX_LARGE_FETCH = 2
            IntPtr hFind = FindFirstFileExW(pattern, 1, out fd, 0, IntPtr.Zero, 2);
            if (hFind == IntPtr.Zero || hFind == INVALID_HANDLE_VALUE)
                return;

            var subDirs = (depth < maxDepth) ? new List<KeyValuePair<long, string>>() : null;
            try
            {
                do
                {
                    string name = fd.cFileName;
                    if (string.IsNullOrEmpty(name) || name == "." || name == "..")
                        continue;

                    uint attr = fd.dwFileAttributes;
                    if ((attr & 0x0400u /*FILE_ATTRIBUTE_REPARSE_POINT*/) != 0)
                        continue;

                    bool isDir = ((attr & 0x0010u /*FILE_ATTRIBUTE_DIRECTORY*/) != 0);
                    if (isDir && SkippedSearchDirs.Contains(name))
                        continue;

                    string full = dir.EndsWith(@"\", StringComparison.Ordinal) ? (dir + name) : (dir + @"\" + name);
                    long ftTicks = ((long)fd.ftLastWriteTimeHigh << 32) | (uint)fd.ftLastWriteTimeLow;

                    if (needleLower == null || name.IndexOf(needleLower, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        var hit = new FileSearchHit();
                        hit.FullPath = full;
                        hit.Name = name;
                        hit.Ext = isDir ? "" : (Path.GetExtension(name) ?? "");
                        hit.IsDir = isDir;
                        hit.Size = isDir ? 0L : (((long)fd.nFileSizeHigh << 32) | (uint)fd.nFileSizeLow);
                        hit.ModifiedUtc = FileTimeToUtc(fd.ftLastWriteTimeHigh, fd.ftLastWriteTimeLow);
                        hit.Source = "win32_scan";
                        sink.Add(hit);
                        if (sink.Count >= maxEntries)
                            return;
                    }

                    if (isDir && subDirs != null)
                    {
                        subDirs.Add(new KeyValuePair<long, string>(ftTicks, full));
                    }
                }
                while (FindNextFileW(hFind, out fd));
            }
            finally
            {
                FindClose(hFind);
            }

            if (subDirs != null && subDirs.Count > 0)
            {
                if (depth == 0)
                {
                    // Sort top-level D:\ folders by Most Recently Modified first!
                    subDirs.Sort(delegate(KeyValuePair<long, string> a, KeyValuePair<long, string> b)
                    {
                        return b.Key.CompareTo(a.Key);
                    });
                }
                for (int i = 0; i < subDirs.Count; i++)
                {
                    if (sink.Count >= maxEntries) break;
                    if (budgetSw != null && budgetMs.HasValue && budgetSw.ElapsedMilliseconds >= budgetMs.Value)
                        break;
                    ScanDirectoryBounded(subDirs[i].Value, depth + 1, maxDepth, maxEntries, budgetSw, budgetMs, needleLower, sink);
                }
            }
        }

        private static List<FileSearchHit> QueryWindowsSearchIndex(string cleanToken, string extFilter, string scopeFolder)
        {
            var hits = new List<FileSearchHit>();
            if (string.IsNullOrEmpty(cleanToken) && string.IsNullOrEmpty(extFilter))
                return hits;

            lock (OleDbLock)
            {
                OleDbConnection conn = EnsureOleDbConnection();
                if (conn == null) return hits;

                string userRoot = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).Replace('\\', '/');
                string scopeUri = !string.IsNullOrEmpty(scopeFolder)
                    ? scopeFolder.Replace('\\', '/')
                    : userRoot;

                var sql = new StringBuilder(320);
                sql.Append("SELECT TOP 35 System.ItemPathDisplay, System.ItemNameDisplay, System.ItemType, System.Size, System.DateModified FROM SystemIndex WHERE SCOPE='file:");
                sql.Append(scopeUri.Replace("'", ""));
                sql.Append("' AND NOT SCOPE='file:");
                sql.Append(userRoot.Replace("'", ""));
                sql.Append("/AppData'");

                if (!string.IsNullOrEmpty(cleanToken))
                {
                    sql.Append(" AND CONTAINS(System.FileName, '\"");
                    sql.Append(cleanToken);
                    sql.Append("*\"')");
                }
                if (!string.IsNullOrEmpty(extFilter))
                {
                    sql.Append(" AND System.FileExtension = '");
                    sql.Append(extFilter);
                    sql.Append("'");
                }

                try
                {
                    using (var cmd = new OleDbCommand(sql.ToString(), conn))
                    {
                        cmd.CommandTimeout = 1;
                        using (OleDbDataReader rdr = cmd.ExecuteReader())
                        {
                            while (rdr != null && rdr.Read())
                            {
                                string path = rdr.IsDBNull(0) ? "" : Convert.ToString(rdr.GetValue(0), CultureInfo.InvariantCulture);
                                if (string.IsNullOrEmpty(path)) continue;
                                string name = Path.GetFileName(path);
                                if (string.IsNullOrEmpty(name))
                                    name = rdr.IsDBNull(1) ? path : Convert.ToString(rdr.GetValue(1), CultureInfo.InvariantCulture);
                                string itemType = rdr.IsDBNull(2) ? "" : Convert.ToString(rdr.GetValue(2), CultureInfo.InvariantCulture);
                                long sz = 0;
                                if (!rdr.IsDBNull(3))
                                {
                                    try { sz = Convert.ToInt64(rdr.GetValue(3), CultureInfo.InvariantCulture); } catch { }
                                }
                                DateTime dt = DateTime.MinValue;
                                if (!rdr.IsDBNull(4))
                                {
                                    try { dt = Convert.ToDateTime(rdr.GetValue(4), CultureInfo.InvariantCulture).ToUniversalTime(); } catch { }
                                }
                                bool isDir = string.Equals(itemType, "Directory", StringComparison.OrdinalIgnoreCase) || Directory.Exists(path);
                                var h = new FileSearchHit();
                                h.FullPath = path;
                                h.Name = name;
                                h.Ext = isDir ? "" : (Path.GetExtension(path) ?? "");
                                h.IsDir = isDir;
                                h.Size = sz;
                                h.ModifiedUtc = dt;
                                h.Source = "system_index";
                                hits.Add(h);
                            }
                        }
                    }
                }
                catch
                {
                    try { _searchConn.Dispose(); } catch { }
                    _searchConn = null;
                }
            }
            return hits;
        }

        private static string SanitizeSearchToken(string raw, out string detectedExt)
        {
            detectedExt = null;
            if (string.IsNullOrEmpty(raw)) return "";
            string s = raw.Trim();
            if (s.StartsWith("*.", StringComparison.Ordinal) && s.Length > 2)
            {
                string candExt = s.Substring(1);
                if (Regex.IsMatch(candExt, @"^\.[A-Za-z0-9]{1,10}$"))
                {
                    detectedExt = candExt.ToLowerInvariant();
                    return "";
                }
            }

            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') ||
                    c == '_' || c == '-' || c == '.' || c == ' ')
                {
                    sb.Append(c);
                }
            }
            return sb.ToString().Trim();
        }

        private static int ScoreFileHit(FileSearchHit h, string tokenLower)
        {
            if (string.IsNullOrEmpty(tokenLower)) return 50;
            string stem = Path.GetFileNameWithoutExtension(h.Name) ?? h.Name;
            if (string.Equals(h.Name, tokenLower, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(stem, tokenLower, StringComparison.OrdinalIgnoreCase))
                return 100;
            if (h.Name.StartsWith(tokenLower, StringComparison.OrdinalIgnoreCase))
                return 90;
            if (h.Name.IndexOf(tokenLower, StringComparison.OrdinalIgnoreCase) >= 0)
                return 78;
            return 60;
        }

        private static JsonObj HandleFileSearch(string id, string rawQuery, string rawScopeOrExt, int limit)
        {
            string extFromQuery;
            string cleanQuery = SanitizeSearchToken(rawQuery, out extFromQuery);
            string extFilter = extFromQuery;
            string explicitScopeDir = null;

            if (!string.IsNullOrEmpty(rawScopeOrExt))
            {
                string s2 = rawScopeOrExt.Trim().Trim('"');
                if (s2.StartsWith("*.", StringComparison.Ordinal)) s2 = s2.Substring(1);
                if (Regex.IsMatch(s2, @"^\.[A-Za-z0-9]{1,10}$"))
                {
                    extFilter = s2.ToLowerInvariant();
                }
                else
                {
                    string resolvedDir = SpacediveUiaProgram.BridgeResolveExistingDirectoryOnly(s2);
                    if (!string.IsNullOrEmpty(resolvedDir))
                        explicitScopeDir = resolvedDir;
                }
            }

            if (string.IsNullOrEmpty(cleanQuery) && string.IsNullOrEmpty(extFilter))
                return SpacediveUiaProgram.BridgeMakeError(id, "empty_search_query");

            string primaryToken = cleanQuery;
            int spaceIdx = cleanQuery.IndexOf(' ');
            if (spaceIdx > 0) primaryToken = cleanQuery.Substring(0, spaceIdx);
            string needleLower = cleanQuery.ToLowerInvariant();

            List<FileSearchHit> indexHits = null;
            using (var indexDone = new ManualResetEvent(false))
            {
                ManualResetEvent evLocal = indexDone;
                bool skipSystemIndex = !string.IsNullOrEmpty(explicitScopeDir) &&
                                       explicitScopeDir.StartsWith(@"D:\", StringComparison.OrdinalIgnoreCase);
                if (!skipSystemIndex)
                {
                    ThreadPool.QueueUserWorkItem(delegate(object st)
                    {
                        try { indexHits = QueryWindowsSearchIndex(primaryToken, extFilter, explicitScopeDir); }
                        catch { }
                        finally { try { evLocal.Set(); } catch { } }
                    });
                }
                else
                {
                    indexDone.Set();
                }

                // Parallel Branch B: D:\ RAM index + immediate 18ms bounded live folder scan
                var scanHits = new List<FileSearchHit>(64);
                var sw = Stopwatch.StartNew();

                if (!string.IsNullOrEmpty(explicitScopeDir))
                {
                    ScanDirectoryBounded(explicitScopeDir, 0, 4, 250, sw, 22, string.IsNullOrEmpty(needleLower) ? null : needleLower, scanHits);
                }
                else
                {
                    // Check active Explorer folder first if visible
                    ExplorerSnapshot exSnap = _cachedExplorerSnap;
                    if (exSnap != null && exSnap.Open && !string.IsNullOrEmpty(exSnap.ActiveFolder) && Directory.Exists(exSnap.ActiveFolder))
                    {
                        ScanDirectoryBounded(exSnap.ActiveFolder, 0, 2, 80, sw, 6, string.IsNullOrEmpty(needleLower) ? null : needleLower, scanHits);
                    }

                    List<FileSearchHit> ramSnap = _dDriveRamIndex;
                    if (ramSnap != null && ramSnap.Count > 0)
                    {
                        for (int i = 0; i < ramSnap.Count; i++)
                        {
                            FileSearchHit item = ramSnap[i];
                            if (!string.IsNullOrEmpty(needleLower) &&
                                item.Name.IndexOf(needleLower, StringComparison.OrdinalIgnoreCase) < 0)
                                continue;
                            if (!string.IsNullOrEmpty(extFilter) &&
                                !string.Equals(item.Ext, extFilter, StringComparison.OrdinalIgnoreCase))
                                continue;
                            scanHits.Add(item);
                            if (scanHits.Count >= 200) break;
                        }
                        TriggerAsyncDDriveIndexIfDue();
                    }
                    else if (Directory.Exists(@"D:\"))
                    {
                        ScanDirectoryBounded(@"D:\", 0, 3, 180, sw, 19, string.IsNullOrEmpty(needleLower) ? null : needleLower, scanHits);
                        TriggerAsyncDDriveIndexIfDue();
                    }
                }

                // Wait up to 28ms warm (or 260ms if first cold OLEDB query)
                indexDone.WaitOne(_searchConn != null ? 28 : 260);

                var merged = new Dictionary<string, FileSearchHit>(StringComparer.OrdinalIgnoreCase);
                List<FileSearchHit> idxSnap = indexHits;
                if (idxSnap != null)
                {
                    for (int i = 0; i < idxSnap.Count; i++)
                    {
                        FileSearchHit h = idxSnap[i];
                        if (!string.IsNullOrEmpty(needleLower) && h.Name.IndexOf(needleLower, StringComparison.OrdinalIgnoreCase) < 0)
                            continue;
                        if (!string.IsNullOrEmpty(extFilter) && !string.Equals(h.Ext, extFilter, StringComparison.OrdinalIgnoreCase))
                            continue;
                        h.Score = ScoreFileHit(h, needleLower);
                        merged[h.FullPath] = h;
                    }
                }
                for (int i = 0; i < scanHits.Count; i++)
                {
                    FileSearchHit h = scanHits[i];
                    if (!string.IsNullOrEmpty(extFilter) && !string.Equals(h.Ext, extFilter, StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (!merged.ContainsKey(h.FullPath))
                    {
                        h.Score = ScoreFileHit(h, needleLower);
                        merged[h.FullPath] = h;
                    }
                }

                var finalList = new List<FileSearchHit>(merged.Values);
                finalList.Sort(delegate(FileSearchHit a, FileSearchHit b)
                {
                    int c = b.Score.CompareTo(a.Score);
                    if (c != 0) return c;
                    return b.ModifiedUtc.CompareTo(a.ModifiedUtc);
                });

                int cap = Math.Min(limit, finalList.Count);
                var jsonFiles = new List<object>(cap);
                for (int i = 0; i < cap; i++)
                {
                    FileSearchHit h = finalList[i];
                    string iso = (h.ModifiedUtc > DateTime.MinValue)
                        ? h.ModifiedUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)
                        : "";
                    jsonFiles.Add(new JsonObj()
                        .Add("path", h.FullPath)
                        .Add("name", h.Name)
                        .Add("ext", h.Ext)
                        .Add("is_dir", h.IsDir)
                        .Add("size", h.Size)
                        .Add("modified_utc", iso)
                        .Add("source", h.Source));
                }

                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "files")
                    .Add("action", "search")
                    .Add("query", rawQuery ?? "")
                    .Add("scope", explicitScopeDir ?? "hybrid_c_users_and_d")
                    .Add("ext", extFilter ?? "")
                    .Add("count", jsonFiles.Count)
                    .Add("files", jsonFiles);
            }
        }

        private static JsonObj HandleFilesDomain(string id, string action, string target, string target2, int limit, string mode)
        {
            if (action == "status" || action == "explorer_selected" || action == "selected" || action == "active_folder")
            {
                ExplorerSnapshot snap = QueryActiveExplorerSnapshot(limit, true);
                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "files")
                    .Add("action", "explorer_selected")
                    .Add("open", snap.Open)
                    .Add("has_explorer", snap.Open)
                    .Add("hwnd", (long)snap.CabinetHwnd)
                    .Add("active_folder", snap.ActiveFolder ?? "")
                    .Add("folder", snap.ActiveFolder ?? "")
                    .Add("selected_files", snap.SelectedFiles)
                    .Add("selected_count", snap.SelectedFiles.Count)
                    .Add("tabs", snap.Tabs);
            }

            if (action == "explorer_select" || action == "select" || action == "reveal")
            {
                return HandleExplorerSelect(id, target, mode);
            }

            if (action == "search" || action == "find")
            {
                return HandleFileSearch(id, target, target2, limit);
            }

            return SpacediveUiaProgram.BridgeMakeError(id, "unknown_files_action: " + action);
        }

        // ==================================================================
        // DOMAIN 4: window (DWM 0px Snap/Split, Pin, Focus Mode & Virtual Desktops)
        // ==================================================================

        private static readonly object VdmLock = new object();
        private static IVirtualDesktopManager _vdm;
        private static bool _vdmAttempted = false;

        private static readonly object FocusModeLock = new object();
        private static readonly List<IntPtr> LastFocusMinimizedHwnds = new List<IntPtr>();

        private static IVirtualDesktopManager GetVirtualDesktopManager()
        {
            if (_vdm != null) return _vdm;
            if (_vdmAttempted) return null;
            lock (VdmLock)
            {
                if (_vdm != null || _vdmAttempted) return _vdm;
                _vdmAttempted = true;
                try
                {
                    Type t = Type.GetTypeFromCLSID(CLSID_VirtualDesktopManager, false);
                    if (t != null)
                        _vdm = Activator.CreateInstance(t) as IVirtualDesktopManager;
                }
                catch
                {
                    _vdm = null;
                }
                return _vdm;
            }
        }

        private static List<Guid> _cachedVdeskIds;
        private static Guid _cachedCurVdeskId = Guid.Empty;
        private static long _cachedVdeskMs = 0;

        private static List<object> _cachedWinList;
        private static long _cachedWinListGen = -1;
        private static long _cachedWinListMs = 0;
        private static int _cachedWinListMax = 0;
        private static int _cachedWinDeskCount = 1;
        private static int _cachedWinCurDeskIdx = 1;

        private static List<Guid> ReadVirtualDesktopIds(out Guid currentDesktopId)
        {
            return ReadVirtualDesktopIds(out currentDesktopId, false);
        }

        private static List<Guid> ReadVirtualDesktopIds(out Guid currentDesktopId, bool forceFresh)
        {
            long now = SpacediveUiaProgram.BridgeNowMs();
            List<Guid> prev = _cachedVdeskIds;
            if (!forceFresh && prev != null && (now - _cachedVdeskMs) < 1500)
            {
                currentDesktopId = _cachedCurVdeskId;
                return prev;
            }

            currentDesktopId = Guid.Empty;
            var list = new List<Guid>(4);
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops", false))
                {
                    if (k != null)
                    {
                        byte[] rawAll = k.GetValue("VirtualDesktopIDs") as byte[];
                        if (rawAll != null && rawAll.Length >= 16)
                        {
                            int n = rawAll.Length / 16;
                            byte[] buf = new byte[16];
                            for (int i = 0; i < n; i++)
                            {
                                Buffer.BlockCopy(rawAll, i * 16, buf, 0, 16);
                                list.Add(new Guid(buf));
                            }
                        }
                        byte[] rawCur = k.GetValue("CurrentVirtualDesktop") as byte[];
                        if (rawCur != null && rawCur.Length == 16)
                        {
                            currentDesktopId = new Guid(rawCur);
                        }
                    }
                }
            }
            catch { }
            _cachedVdeskIds = list;
            _cachedCurVdeskId = currentDesktopId;
            _cachedVdeskMs = now;
            return list;
        }

        private static string ReadVirtualDesktopName(Guid deskId, int index1Based)
        {
            string fallback = "Desktop " + index1Based.ToString(CultureInfo.InvariantCulture);
            if (deskId == Guid.Empty) return fallback;
            try
            {
                string sub = @"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops\Desktops\" + deskId.ToString("B");
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(sub, false))
                {
                    if (k != null)
                    {
                        string nm = k.GetValue("Name") as string;
                        if (!string.IsNullOrEmpty(nm) && !string.IsNullOrEmpty(nm.Trim()))
                            return nm.Trim();
                    }
                }
            }
            catch { }
            return fallback;
        }

        private static int FindVirtualDesktopIndex(List<Guid> ids, Guid curId)
        {
            if (ids != null && curId != Guid.Empty)
            {
                for (int i = 0; i < ids.Count; i++)
                {
                    if (ids[i] == curId) return i + 1;
                }
            }
            return 1;
        }

        private static List<object> BuildVirtualDesktopList(List<Guid> ids, Guid curId)
        {
            var items = new List<object>();
            int count = (ids != null && ids.Count > 0) ? ids.Count : 1;
            int curIdx = FindVirtualDesktopIndex(ids, curId);
            for (int i = 0; i < count; i++)
            {
                Guid g = (ids != null && i < ids.Count) ? ids[i] : Guid.Empty;
                int idx = i + 1;
                string nm = ReadVirtualDesktopName(g, idx);
                var d = new JsonObj()
                    .Add("index", idx)
                    .Add("name", nm)
                    .Add("active", idx == curIdx);
                if (g != Guid.Empty) d.Add("id", g.ToString("D"));
                items.Add(d);
            }
            return items;
        }

        private static void SendWinCtrlChord(ushort vk, bool extended)
        {
            INPUT64[] down = new INPUT64[3];
            down[0].type = INPUT_KEYBOARD;
            down[0].u.ki.wVk = VK_LWIN;
            down[0].u.ki.dwFlags = KEYEVENTF_EXTENDEDKEY;
            down[0].u.ki.dwExtraInfo = SPACEDIVE_INPUT_TAG;

            down[1].type = INPUT_KEYBOARD;
            down[1].u.ki.wVk = VK_LCONTROL;
            down[1].u.ki.dwFlags = 0u;
            down[1].u.ki.dwExtraInfo = SPACEDIVE_INPUT_TAG;

            down[2].type = INPUT_KEYBOARD;
            down[2].u.ki.wVk = vk;
            down[2].u.ki.dwFlags = extended ? KEYEVENTF_EXTENDEDKEY : 0u;
            down[2].u.ki.dwExtraInfo = SPACEDIVE_INPUT_TAG;

            int cb = Marshal.SizeOf(typeof(INPUT64));
            SendInput(3, down, cb);
            Thread.Sleep(14);

            INPUT64[] up = new INPUT64[3];
            up[0].type = INPUT_KEYBOARD;
            up[0].u.ki.wVk = vk;
            up[0].u.ki.dwFlags = (extended ? KEYEVENTF_EXTENDEDKEY : 0u) | KEYEVENTF_KEYUP;
            up[0].u.ki.dwExtraInfo = SPACEDIVE_INPUT_TAG;

            up[1].type = INPUT_KEYBOARD;
            up[1].u.ki.wVk = VK_LCONTROL;
            up[1].u.ki.dwFlags = KEYEVENTF_KEYUP;
            up[1].u.ki.dwExtraInfo = SPACEDIVE_INPUT_TAG;

            up[2].type = INPUT_KEYBOARD;
            up[2].u.ki.wVk = VK_LWIN;
            up[2].u.ki.dwFlags = KEYEVENTF_EXTENDEDKEY | KEYEVENTF_KEYUP;
            up[2].u.ki.dwExtraInfo = SPACEDIVE_INPUT_TAG;

            SendInput(3, up, cb);
        }

        private static bool TryParseDesktopDestination(string raw, List<Guid> ids, int curIdx, int count, out int targetIdx, out string specialOp)
        {
            targetIdx = curIdx;
            specialOp = "";
            string s = (raw ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(s) || s == "status" || s == "list" || s == "info")
            {
                specialOp = "status";
                return true;
            }
            if (s == "new" || s == "create" || s == "add" || s == "baru" || s == "buat")
            {
                specialOp = "new";
                return true;
            }
            if (s == "close" || s == "remove" || s == "delete" || s == "tutup")
            {
                specialOp = "close";
                return true;
            }
            if (s == "next" || s == "right" || s == "kanan" || s == "selanjutnya" || s == "berikutnya" || s == "+1")
            {
                targetIdx = curIdx + 1;
                return true;
            }
            if (s == "prev" || s == "previous" || s == "left" || s == "kiri" || s == "sebelumnya" || s == "-1")
            {
                targetIdx = Math.Max(1, curIdx - 1);
                return true;
            }
            if (s.StartsWith("desktop ")) s = s.Substring(8).Trim();
            else if (s.StartsWith("desktop")) s = s.Substring(7).Trim();

            int parsedNum;
            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedNum) && parsedNum >= 1 && parsedNum <= 16)
            {
                targetIdx = parsedNum;
                return true;
            }
            // Match custom desktop name (case-insensitive substring)
            if (ids != null)
            {
                for (int i = 0; i < ids.Count; i++)
                {
                    string nm = ReadVirtualDesktopName(ids[i], i + 1);
                    if (nm.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        targetIdx = i + 1;
                        return true;
                    }
                }
            }
            return false;
        }

        private static JsonObj HandleVirtualDesktopAction(string id, string action, string target, string value, double amount, bool isDryRun)
        {
            Guid curId;
            List<Guid> ids = ReadVirtualDesktopIds(out curId, true);
            int count = Math.Max(1, ids.Count);
            int curIdx = FindVirtualDesktopIndex(ids, curId);

            string spec = (value ?? "").Trim();
            string winTarget = (target ?? "").Trim();

            // Support numeric `amount` (e.g. amount=2) when `value` is omitted
            if (string.IsNullOrEmpty(spec) && amount >= 1.0 && amount <= 16.0)
            {
                spec = ((int)Math.Round(amount)).ToString(CultureInfo.InvariantCulture);
            }

            // If caller passed desktop target in `target` (e.g. target="2" or target="next") with empty `value` and not move_to_desktop
            if (string.IsNullOrEmpty(spec) && !string.IsNullOrEmpty(winTarget) && action != "move_to_desktop")
            {
                int probeIdx;
                string probeOp;
                if (TryParseDesktopDestination(winTarget, ids, curIdx, count, out probeIdx, out probeOp))
                {
                    spec = winTarget;
                    winTarget = "";
                }
            }

            int targetIdx;
            string specialOp;
            if (!TryParseDesktopDestination(spec, ids, curIdx, count, out targetIdx, out specialOp))
            {
                return SpacediveUiaProgram.BridgeMakeError(id, "invalid_desktop_target: " + spec);
            }

            // 1. Status / list virtual desktops
            if (specialOp == "status" && string.IsNullOrEmpty(winTarget))
            {
                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "window")
                    .Add("action", "desktop")
                    .Add("op", "status")
                    .Add("current_index", curIdx)
                    .Add("desktop_count", count)
                    .Add("current_name", ReadVirtualDesktopName(curId, curIdx))
                    .Add("desktops", BuildVirtualDesktopList(ids, curId));
            }

            // 2. Move a specific window to another Virtual Desktop via official COM IVirtualDesktopManager
            if (action == "move_to_desktop" || !string.IsNullOrEmpty(winTarget))
            {
                if (specialOp == "status" || specialOp == "close")
                    return SpacediveUiaProgram.BridgeMakeError(id, "invalid_move_desktop_destination");

                string mTitle, mApp, rErr;
                IntPtr hwnd = ResolveTargetWindowForOs(winTarget, IntPtr.Zero, out mTitle, out mApp, out rErr);
                if (hwnd == IntPtr.Zero)
                    return SpacediveUiaProgram.BridgeMakeError(id, rErr ?? "window_not_found");

                string pfErr = CheckWindowMutatePreFlight(hwnd);
                if (pfErr != null)
                    return SpacediveUiaProgram.BridgeMakeError(id, pfErr);

                if (specialOp == "new") targetIdx = count + 1;
                if (targetIdx < 1) targetIdx = 1;

                if (isDryRun)
                {
                    return SpacediveUiaProgram.BridgeMakeOk(id)
                        .Add("domain", "window")
                        .Add("action", "desktop")
                        .Add("op", "move_window")
                        .Add("hwnd", (long)hwnd)
                        .Add("app", mApp)
                        .Add("title", mTitle)
                        .Add("target_desktop_index", targetIdx)
                        .Add("current_index", curIdx)
                        .Add("desktop_count", count)
                        .Add("dry_run", true);
                }

                // Auto-create destination desktop if user moves a window to Desktop N+1 (e.g. Desktop 2 when only 1 exists)
                if (targetIdx == count + 1 && targetIdx <= 12)
                {
                    SendWinCtrlChord(VK_D, false);
                    long deadline = SpacediveUiaProgram.BridgeNowMs() + 400;
                    while (SpacediveUiaProgram.BridgeNowMs() < deadline)
                    {
                        Thread.Sleep(35);
                        ids = ReadVirtualDesktopIds(out curId, true);
                        if (ids.Count >= targetIdx) break;
                    }
                    count = Math.Max(1, ids.Count);
                    curIdx = FindVirtualDesktopIndex(ids, curId);
                }

                if (targetIdx > ids.Count || ids.Count == 0)
                    return SpacediveUiaProgram.BridgeMakeError(id, "desktop_index_out_of_range");

                IVirtualDesktopManager vdm = GetVirtualDesktopManager();
                if (vdm == null)
                    return SpacediveUiaProgram.BridgeMakeError(id, "virtual_desktop_manager_unavailable");

                Guid destGuid = ids[targetIdx - 1];
                int hr = vdm.MoveWindowToDesktop(hwnd, ref destGuid);
                if (hr != 0)
                    return SpacediveUiaProgram.BridgeMakeError(id, "move_window_to_desktop_failed: 0x" + hr.ToString("X8"));

                _cachedWinListGen = -1;
                string destName = ReadVirtualDesktopName(destGuid, targetIdx);
                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "window")
                    .Add("action", "desktop")
                    .Add("op", "move_window")
                    .Add("hwnd", (long)hwnd)
                    .Add("app", mApp)
                    .Add("title", mTitle)
                    .Add("target_desktop_index", targetIdx)
                    .Add("target_desktop_name", destName)
                    .Add("current_index", curIdx)
                    .Add("desktop_count", count)
                    .Add("dry_run", false);
            }

            // 3. Create new desktop (`Win + Ctrl + D`)
            if (specialOp == "new")
            {
                if (isDryRun)
                {
                    return SpacediveUiaProgram.BridgeMakeOk(id)
                        .Add("domain", "window")
                        .Add("action", "desktop")
                        .Add("op", "new")
                        .Add("previous_index", curIdx)
                        .Add("current_index", count + 1)
                        .Add("desktop_count", count + 1)
                        .Add("dry_run", true);
                }
                SendWinCtrlChord(VK_D, false);
                long deadline = SpacediveUiaProgram.BridgeNowMs() + 420;
                while (SpacediveUiaProgram.BridgeNowMs() < deadline)
                {
                    Thread.Sleep(35);
                    ids = ReadVirtualDesktopIds(out curId, true);
                    if (ids.Count > count) break;
                }
                int afterCount = Math.Max(1, ids.Count);
                int afterIdx = FindVirtualDesktopIndex(ids, curId);
                _cachedWinListGen = -1;
                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "window")
                    .Add("action", "desktop")
                    .Add("op", "new")
                    .Add("previous_index", curIdx)
                    .Add("current_index", afterIdx)
                    .Add("desktop_count", afterCount)
                    .Add("current_name", ReadVirtualDesktopName(curId, afterIdx))
                    .Add("desktops", BuildVirtualDesktopList(ids, curId));
            }

            // 4. Close current desktop (`Win + Ctrl + F4`, guarded when count <= 1)
            if (specialOp == "close")
            {
                if (count <= 1)
                    return SpacediveUiaProgram.BridgeMakeError(id, "cannot_close_only_desktop");
                if (isDryRun)
                {
                    return SpacediveUiaProgram.BridgeMakeOk(id)
                        .Add("domain", "window")
                        .Add("action", "desktop")
                        .Add("op", "close")
                        .Add("previous_index", curIdx)
                        .Add("desktop_count", count - 1)
                        .Add("dry_run", true);
                }
                SendWinCtrlChord(VK_F4, false);
                long deadline = SpacediveUiaProgram.BridgeNowMs() + 420;
                while (SpacediveUiaProgram.BridgeNowMs() < deadline)
                {
                    Thread.Sleep(35);
                    ids = ReadVirtualDesktopIds(out curId, true);
                    if (ids.Count < count) break;
                }
                int afterCount = Math.Max(1, ids.Count);
                int afterIdx = FindVirtualDesktopIndex(ids, curId);
                _cachedWinListGen = -1;
                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "window")
                    .Add("action", "desktop")
                    .Add("op", "close")
                    .Add("previous_index", curIdx)
                    .Add("current_index", afterIdx)
                    .Add("desktop_count", afterCount)
                    .Add("current_name", ReadVirtualDesktopName(curId, afterIdx))
                    .Add("desktops", BuildVirtualDesktopList(ids, curId));
            }

            // 5. Switch / Swipe to target Virtual Desktop (`Win + Ctrl + Right/Left`, auto-creates Desktop N+1 if requested!)
            bool autoCreate = (targetIdx == count + 1 && targetIdx <= 12);
            int clampedTarget = autoCreate ? targetIdx : Math.Max(1, Math.Min(count, targetIdx));
            int delta = clampedTarget - curIdx;

            if (isDryRun)
            {
                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "window")
                    .Add("action", "desktop")
                    .Add("op", "switch")
                    .Add("previous_index", curIdx)
                    .Add("current_index", clampedTarget)
                    .Add("desktop_count", autoCreate ? (count + 1) : count)
                    .Add("steps", Math.Abs(delta))
                    .Add("auto_create", autoCreate)
                    .Add("dry_run", true);
            }

            if (delta == 0)
            {
                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "window")
                    .Add("action", "desktop")
                    .Add("op", "switch")
                    .Add("switched", false)
                    .Add("already_on_target", true)
                    .Add("previous_index", curIdx)
                    .Add("current_index", curIdx)
                    .Add("desktop_count", count)
                    .Add("current_name", ReadVirtualDesktopName(curId, curIdx))
                    .Add("desktops", BuildVirtualDesktopList(ids, curId));
            }

            if (autoCreate)
            {
                // Creates Desktop N+1 and slides straight into it!
                SendWinCtrlChord(VK_D, false);
            }
            else
            {
                ushort arrowVk = (delta > 0) ? VK_RIGHT : VK_LEFT;
                int steps = Math.Abs(delta);
                for (int s = 0; s < steps; s++)
                {
                    if (s > 0) Thread.Sleep(95);
                    SendWinCtrlChord(arrowVk, true);
                }
            }

            // Verify registry reflects the switched desktop (fast poll up to 360 ms)
            long swDeadline = SpacediveUiaProgram.BridgeNowMs() + 360;
            int afterIdx2 = curIdx;
            int afterCount2 = count;
            while (SpacediveUiaProgram.BridgeNowMs() < swDeadline)
            {
                Thread.Sleep(30);
                ids = ReadVirtualDesktopIds(out curId, true);
                afterCount2 = Math.Max(1, ids.Count);
                afterIdx2 = FindVirtualDesktopIndex(ids, curId);
                if (afterIdx2 == clampedTarget || (autoCreate && afterCount2 > count))
                    break;
            }
            _cachedWinListGen = -1;

            return SpacediveUiaProgram.BridgeMakeOk(id)
                .Add("domain", "window")
                .Add("action", "desktop")
                .Add("op", "switch")
                .Add("switched", afterIdx2 != curIdx)
                .Add("previous_index", curIdx)
                .Add("current_index", afterIdx2)
                .Add("desktop_count", afterCount2)
                .Add("auto_created", autoCreate && afterCount2 > count)
                .Add("current_name", ReadVirtualDesktopName(curId, afterIdx2))
                .Add("desktops", BuildVirtualDesktopList(ids, curId));
        }

        private static void QueryWindowDesktopInfo(IntPtr hwnd, List<Guid> desktopIds, int fallbackCurIdx, out bool onCurrentDesktop, out int desktopIdx)
        {
            onCurrentDesktop = true;
            desktopIdx = fallbackCurIdx;
            IVirtualDesktopManager vdm = GetVirtualDesktopManager();
            if (vdm == null || hwnd == IntPtr.Zero) return;

            bool onCur;
            if (vdm.IsWindowOnCurrentVirtualDesktop(hwnd, out onCur) == 0)
            {
                onCurrentDesktop = onCur;
            }

            if (desktopIds != null && desktopIds.Count > 0)
            {
                Guid dId;
                if (vdm.GetWindowDesktopId(hwnd, out dId) == 0 && dId != Guid.Empty)
                {
                    for (int i = 0; i < desktopIds.Count; i++)
                    {
                        if (desktopIds[i] == dId)
                        {
                            desktopIdx = i + 1;
                            break;
                        }
                    }
                }
            }
        }

        private static bool GetExtendedFrameOrWindowRect(IntPtr hwnd, out OsRect efb)
        {
            efb = new OsRect();
            if (hwnd == IntPtr.Zero) return false;
            if (!IsIconic(hwnd) && DwmGetWindowAttributeRect(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out efb, Marshal.SizeOf(typeof(OsRect))) == 0)
            {
                if (efb.Right > efb.Left && efb.Bottom > efb.Top)
                    return true;
            }
            return GetWindowRect(hwnd, out efb);
        }

        private static OsRect GetMonitorWorkArea(IntPtr hwnd)
        {
            IntPtr hMon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
            var mi = new MONITORINFO();
            mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
            if (hMon != IntPtr.Zero && GetMonitorInfoW(hMon, ref mi))
                return mi.rcWork;

            var fallback = new OsRect();
            fallback.Left = 0;
            fallback.Top = 0;
            fallback.Right = 1920;
            fallback.Bottom = 1032;
            return fallback;
        }

        private static bool IsExtraShellHelperClass(string cls)
        {
            return cls == "Windows.UI.Core.CoreWindow" ||
                   cls == "DummyDWMListenerWindow" ||
                   cls == "EdgeUiInputTopWndClass" ||
                   cls == "ThumbnailDeviceHelperWnd" ||
                   cls == "XamlExplorerHostIslandWindow";
        }

        private static List<object> CollectTopLevelUserWindows(int maxCount, out int desktopCount, out int currentDesktopIndex)
        {
            long gen = SpacediveUiaProgram.BridgeUiGen();
            long now = SpacediveUiaProgram.BridgeNowMs();
            List<object> cached = _cachedWinList;
            if (cached != null && _cachedWinListGen == gen && (now - _cachedWinListMs) < 400 && _cachedWinListMax >= maxCount)
            {
                desktopCount = _cachedWinDeskCount;
                currentDesktopIndex = _cachedWinCurDeskIdx;
                if (cached.Count <= maxCount) return cached;
                var sliced = new List<object>(maxCount);
                for (int i = 0; i < maxCount; i++) sliced.Add(cached[i]);
                return sliced;
            }

            Guid curDeskId;
            List<Guid> deskIds = ReadVirtualDesktopIds(out curDeskId);
            desktopCount = Math.Max(1, deskIds.Count);
            currentDesktopIndex = 1;
            if (curDeskId != Guid.Empty)
            {
                for (int i = 0; i < deskIds.Count; i++)
                {
                    if (deskIds[i] == curDeskId) { currentDesktopIndex = i + 1; break; }
                }
            }

            IntPtr fg = SpacediveUiaProgram.BridgeGetRealForegroundWindow();
            var list = new List<object>();
            int curIdxCopy = currentDesktopIndex;

            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (list.Count >= maxCount) return false;
                if (!IsWindowVisible(hWnd)) return true;
                bool iconic = IsIconic(hWnd);
                if (!iconic && SpacediveUiaProgram.BridgeIsWindowCloaked(hWnd))
                    return true;
                if (SpacediveUiaProgram.BridgeIsSpacediveWindow(hWnd))
                    return true;

                string title = SpacediveUiaProgram.BridgeGetWindowTitle(hWnd);
                if (string.IsNullOrEmpty(title)) return true;
                string cls = SpacediveUiaProgram.BridgeGetWindowClass(hWnd);
                if (SpacediveUiaProgram.BridgeIsIgnoredShellWindow(hWnd, title, cls) || IsExtraShellHelperClass(cls))
                    return true;

                uint pid;
                GetWindowThreadProcessId(hWnd, out pid);
                string app = SpacediveUiaProgram.BridgeResolveWindowProcessBaseName(hWnd, ref pid);
                if (string.Equals(app, "explorer", StringComparison.OrdinalIgnoreCase) &&
                    cls != "CabinetWClass" && cls != "ExploreWClass")
                    return true;

                OsRect r;
                GetExtendedFrameOrWindowRect(hWnd, out r);
                int rw = Math.Max(0, r.Right - r.Left);
                int rh = Math.Max(0, r.Bottom - r.Top);
                if (!iconic && (rw < 32 || rh < 24))
                    return true;

                int exStyle = GetWindowLongW(hWnd, GWL_EXSTYLE);
                bool topmost = ((uint)exStyle & WS_EX_TOPMOST) != 0;
                bool zoomed = IsZoomed(hWnd);
                bool highIl = SpacediveUiaProgram.BridgeIsProcessHighIntegrity(pid);
                bool onCurDesk;
                int deskIdx;
                QueryWindowDesktopInfo(hWnd, deskIds, curIdxCopy, out onCurDesk, out deskIdx);

                list.Add(new JsonObj()
                    .Add("hwnd", (long)hWnd)
                    .Add("app", app)
                    .Add("pid", (int)pid)
                    .Add("title", title)
                    .Add("class_name", cls)
                    .Add("rect", new List<object>(4) { r.Left, r.Top, rw, rh })
                    .Add("minimized", iconic)
                    .Add("maximized", zoomed)
                    .Add("topmost", topmost)
                    .Add("high_il", highIl)
                    .Add("on_current_desktop", onCurDesk)
                    .Add("desktop_index", deskIdx)
                    .Add("is_foreground", hWnd == fg));
                return true;
            }, IntPtr.Zero);

            _cachedWinList = list;
            _cachedWinListGen = gen;
            _cachedWinListMs = now;
            _cachedWinListMax = maxCount;
            _cachedWinDeskCount = desktopCount;
            _cachedWinCurDeskIdx = currentDesktopIndex;
            return list;
        }

        private static IntPtr ResolveTargetWindowForOs(string rawTarget, IntPtr excludeHwnd, out string matchedTitle, out string matchedApp, out string error)
        {
            matchedTitle = "";
            matchedApp = "";
            error = null;

            string q = (rawTarget ?? "").Trim().Trim('"');
            if (string.IsNullOrEmpty(q) ||
                string.Equals(q, "foreground", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(q, "active", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(q, "current", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(q, "fg", StringComparison.OrdinalIgnoreCase))
            {
                if (excludeHwnd == IntPtr.Zero)
                {
                    IntPtr fg = SpacediveUiaProgram.BridgeGetRealForegroundWindow();
                    if (fg == IntPtr.Zero || !IsWindow(fg))
                    {
                        error = "window_not_found";
                        return IntPtr.Zero;
                    }
                    uint fpid = 0;
                    matchedApp = SpacediveUiaProgram.BridgeResolveWindowProcessBaseName(fg, ref fpid);
                    matchedTitle = SpacediveUiaProgram.BridgeGetWindowTitle(fg);
                    return fg;
                }
            }

            // Explicit numeric or hex HWND
            if (!string.IsNullOrEmpty(q))
            {
                long rawH = 0;
                bool parsedH = false;
                if (q.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                    parsedH = long.TryParse(q.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rawH);
                else
                    parsedH = long.TryParse(q, NumberStyles.Integer, CultureInfo.InvariantCulture, out rawH);

                if (parsedH && rawH > 0)
                {
                    IntPtr cand = new IntPtr(rawH);
                    if (cand != excludeHwnd && IsWindow(cand) && !SpacediveUiaProgram.BridgeIsSpacediveWindow(cand))
                    {
                        uint cpid = 0;
                        matchedApp = SpacediveUiaProgram.BridgeResolveWindowProcessBaseName(cand, ref cpid);
                        matchedTitle = SpacediveUiaProgram.BridgeGetWindowTitle(cand);
                        return cand;
                    }
                }
            }

            if (q.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                q = q.Substring(0, q.Length - 4);

            string[] mappedStems = null;
            bool hasMapped = !string.IsNullOrEmpty(q) && SpacediveUiaProgram.BridgeTryGetKnownProcessStems(q, out mappedStems);
            IVirtualDesktopManager vdm = GetVirtualDesktopManager();

            IntPtr bestHwnd = IntPtr.Zero;
            string bestTitle = "";
            string bestApp = "";
            int bestScore = -1;

            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (hWnd == excludeHwnd || !IsWindowVisible(hWnd))
                    return true;
                bool iconic = IsIconic(hWnd);
                if (!iconic && SpacediveUiaProgram.BridgeIsWindowCloaked(hWnd))
                    return true;
                if (SpacediveUiaProgram.BridgeIsSpacediveWindow(hWnd))
                    return true;

                string title = SpacediveUiaProgram.BridgeGetWindowTitle(hWnd);
                if (string.IsNullOrEmpty(title)) return true;
                string cls = SpacediveUiaProgram.BridgeGetWindowClass(hWnd);
                if (SpacediveUiaProgram.BridgeIsIgnoredShellWindow(hWnd, title, cls) || IsExtraShellHelperClass(cls))
                    return true;

                uint pid;
                GetWindowThreadProcessId(hWnd, out pid);
                string proc = SpacediveUiaProgram.BridgeResolveWindowProcessBaseName(hWnd, ref pid);
                if (string.Equals(proc, "explorer", StringComparison.OrdinalIgnoreCase) &&
                    cls != "CabinetWClass" && cls != "ExploreWClass")
                    return true;

                int score = 0;
                if (string.IsNullOrEmpty(q))
                {
                    score = 50; // Next top-most window on current desktop when target2 omitted in split
                }
                else if (hasMapped && mappedStems != null)
                {
                    for (int i = 0; i < mappedStems.Length; i++)
                    {
                        if (string.Equals(proc, mappedStems[i], StringComparison.OrdinalIgnoreCase))
                        {
                            score = 100;
                            break;
                        }
                    }
                    if (score == 0 && (string.Equals(title, q, StringComparison.OrdinalIgnoreCase) || SpacediveUiaProgram.BridgeContainsWordIgnoreCase(title, q)))
                        score = 92;
                }
                else
                {
                    if (string.Equals(proc, q, StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(title, q, StringComparison.OrdinalIgnoreCase))
                        score = 100;
                    else if (q.Length >= 3 && SpacediveUiaProgram.BridgeContainsWordIgnoreCase(proc, q))
                        score = 90;
                    else if (q.Length >= 3 && SpacediveUiaProgram.BridgeContainsWordIgnoreCase(title, q))
                        score = 82;
                    else if (q.Length >= 3 && (proc.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || title.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0))
                        score = 70;
                }

                if (score > 0)
                {
                    if (!iconic) score += 25;
                    if (vdm != null)
                    {
                        bool onCur;
                        if (vdm.IsWindowOnCurrentVirtualDesktop(hWnd, out onCur) == 0 && onCur)
                            score += 30;
                    }
                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestHwnd = hWnd;
                        bestTitle = title;
                        bestApp = proc;
                        if (!string.IsNullOrEmpty(q) && bestScore >= 155)
                            return false;
                        if (string.IsNullOrEmpty(q) && !iconic && bestScore >= 105)
                            return false;
                    }
                }
                return true;
            }, IntPtr.Zero);

            if (bestHwnd == IntPtr.Zero)
            {
                error = "window_not_found";
                return IntPtr.Zero;
            }
            matchedTitle = bestTitle;
            matchedApp = bestApp;
            return bestHwnd;
        }

        private static string CheckWindowMutatePreFlight(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return "window_not_found";
            if (SpacediveUiaProgram.BridgeIsSpacediveWindow(hwnd)) return "cannot_mutate_spacedive_window";
            if (IsHungAppWindow(hwnd)) return "window_hung";
            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            if (SpacediveUiaProgram.BridgeIsProcessHighIntegrity(pid)) return "uipi_elevated_window";
            return null;
        }

        private static string NormalizeSnapSlot(string rawSlot)
        {
            if (string.IsNullOrEmpty(rawSlot)) return null;
            string s = rawSlot.Trim().ToLowerInvariant().Replace('_', '-').Replace(' ', '-');
            if (s == "left" || s == "kiri") return "left";
            if (s == "right" || s == "kanan") return "right";
            if (s == "top" || s == "up" || s == "atas") return "top";
            if (s == "bottom" || s == "down" || s == "bawah") return "bottom";
            if (s == "top-left" || s == "topleft" || s == "kiri-atas" || s == "atas-kiri") return "top-left";
            if (s == "top-right" || s == "topright" || s == "kanan-atas" || s == "atas-kanan") return "top-right";
            if (s == "bottom-left" || s == "bottomleft" || s == "kiri-bawah" || s == "bawah-kiri") return "bottom-left";
            if (s == "bottom-right" || s == "bottomright" || s == "kanan-bawah" || s == "bawah-kanan") return "bottom-right";
            if (s == "center" || s == "tengah") return "center";
            if (s == "maximize" || s == "max" || s == "penuh" || s == "fullscreen") return "maximize";
            if (s == "minimize" || s == "min") return "minimize";
            if (s == "restore" || s == "normal") return "restore";
            return null;
        }

        private static void MeasureDwmBorderDeltas(IntPtr hwnd, out int dL, out int dT, out int dR, out int dB)
        {
            dL = 0; dT = 0; dR = 0; dB = 0;
            OsRect wr;
            OsRect efb;
            if (GetWindowRect(hwnd, out wr) &&
                DwmGetWindowAttributeRect(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out efb, Marshal.SizeOf(typeof(OsRect))) == 0)
            {
                dL = efb.Left - wr.Left;
                dT = efb.Top - wr.Top;
                dR = wr.Right - efb.Right;
                dB = wr.Bottom - efb.Bottom;
            }
        }

        private static void ApplyResidualEfbCorrection(IntPtr hwnd, OsRect targetVis, int initialX, int initialY, int initialCX, int initialCY, out OsRect finalEfb)
        {
            finalEfb = targetVis;
            OsRect efb;
            if (DwmGetWindowAttributeRect(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out efb, Marshal.SizeOf(typeof(OsRect))) != 0)
            {
                GetWindowRect(hwnd, out finalEfb);
                return;
            }

            int errL = efb.Left - targetVis.Left;
            int errT = efb.Top - targetVis.Top;
            int errR = efb.Right - targetVis.Right;
            int errB = efb.Bottom - targetVis.Bottom;

            if (errL != 0 || errT != 0 || errR != 0 || errB != 0)
            {
                int corrX = initialX - errL;
                int corrY = initialY - errT;
                int corrCX = initialCX - errL - errR;
                int corrCY = initialCY - errT - errB;
                if (corrCX > 64 && corrCY > 48)
                {
                    SetWindowPos(hwnd, IntPtr.Zero, corrX, corrY, corrCX, corrCY, SWP_NOZORDER | SWP_NOACTIVATE);
                }
                if (DwmGetWindowAttributeRect(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out finalEfb, Marshal.SizeOf(typeof(OsRect))) != 0)
                    finalEfb = efb;
            }
            else
            {
                finalEfb = efb;
            }
        }

        private static JsonObj HandleWindowDomain(string id, string action, string target, string target2, string value, double amount, int limit, string mode)
        {
            bool isDryRun = (mode == "dry-run" || mode == "guide");

            if (action == "list" || action == "status")
            {
                int deskCount, curDeskIdx;
                List<object> wins = CollectTopLevelUserWindows(limit, out deskCount, out curDeskIdx);
                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "window")
                    .Add("action", "list")
                    .Add("count", wins.Count)
                    .Add("desktop_count", deskCount)
                    .Add("current_desktop_index", curDeskIdx)
                    .Add("windows", wins);
            }

            if (action == "snap")
            {
                string slot = NormalizeSnapSlot(value);
                string winTarget = target;
                if (slot == null && !string.IsNullOrEmpty(target2))
                {
                    slot = NormalizeSnapSlot(target2);
                }
                if (slot == null && !string.IsNullOrEmpty(target))
                {
                    string maybeSlot = NormalizeSnapSlot(target);
                    if (maybeSlot != null)
                    {
                        slot = maybeSlot;
                        winTarget = "";
                    }
                }
                if (slot == null)
                    return SpacediveUiaProgram.BridgeMakeError(id, "invalid_snap_slot");

                string mTitle, mApp, rErr;
                IntPtr hwnd = ResolveTargetWindowForOs(winTarget, IntPtr.Zero, out mTitle, out mApp, out rErr);
                if (hwnd == IntPtr.Zero)
                    return SpacediveUiaProgram.BridgeMakeError(id, rErr ?? "window_not_found");

                string pfErr = CheckWindowMutatePreFlight(hwnd);
                if (pfErr != null)
                    return SpacediveUiaProgram.BridgeMakeError(id, pfErr);

                if (slot == "maximize" || slot == "minimize" || slot == "restore")
                {
                    if (!isDryRun)
                    {
                        int cmd = (slot == "maximize") ? SW_MAXIMIZE : ((slot == "minimize") ? SW_MINIMIZE : SW_RESTORE);
                        ShowWindow(hwnd, cmd);
                    }
                    OsRect curEfb;
                    GetExtendedFrameOrWindowRect(hwnd, out curEfb);
                    var rList = new List<object>(4) { curEfb.Left, curEfb.Top, Math.Max(0, curEfb.Right - curEfb.Left), Math.Max(0, curEfb.Bottom - curEfb.Top) };
                    return SpacediveUiaProgram.BridgeMakeOk(id)
                        .Add("domain", "window")
                        .Add("action", "snap")
                        .Add("slot", slot)
                        .Add("hwnd", (long)hwnd)
                        .Add("app", mApp)
                        .Add("title", mTitle)
                        .Add("rect", rList)
                        .Add("actual_efb", rList)
                        .Add("dry_run", isDryRun);
                }

                OsRect work = GetMonitorWorkArea(hwnd);
                int W = work.Right - work.Left;
                int H = work.Bottom - work.Top;
                double splitRatio = (amount >= 0.2 && amount <= 0.8) ? amount : ((amount >= 20.0 && amount <= 80.0) ? (amount / 100.0) : 0.5);
                int midX = work.Left + (int)Math.Round(W * splitRatio);
                int midY = work.Top + H / 2;

                var T = new OsRect();
                if (slot == "left") { T.Left = work.Left; T.Top = work.Top; T.Right = midX; T.Bottom = work.Bottom; }
                else if (slot == "right") { T.Left = midX; T.Top = work.Top; T.Right = work.Right; T.Bottom = work.Bottom; }
                else if (slot == "top") { T.Left = work.Left; T.Top = work.Top; T.Right = work.Right; T.Bottom = midY; }
                else if (slot == "bottom") { T.Left = work.Left; T.Top = midY; T.Right = work.Right; T.Bottom = work.Bottom; }
                else if (slot == "top-left") { T.Left = work.Left; T.Top = work.Top; T.Right = work.Left + W / 2; T.Bottom = midY; }
                else if (slot == "top-right") { T.Left = work.Left + W / 2; T.Top = work.Top; T.Right = work.Right; T.Bottom = midY; }
                else if (slot == "bottom-left") { T.Left = work.Left; T.Top = midY; T.Right = work.Left + W / 2; T.Bottom = work.Bottom; }
                else if (slot == "bottom-right") { T.Left = work.Left + W / 2; T.Top = midY; T.Right = work.Right; T.Bottom = work.Bottom; }
                else // center
                {
                    double cr = (amount >= 0.2 && amount <= 0.98) ? amount : 0.75;
                    int cW = (int)Math.Round(W * cr);
                    int cH = (int)Math.Round(H * cr);
                    T.Left = work.Left + (W - cW) / 2;
                    T.Top = work.Top + (H - cH) / 2;
                    T.Right = T.Left + cW;
                    T.Bottom = T.Top + cH;
                }

                if (isDryRun)
                {
                    var tList = new List<object>(4) { T.Left, T.Top, T.Right - T.Left, T.Bottom - T.Top };
                    return SpacediveUiaProgram.BridgeMakeOk(id)
                        .Add("domain", "window")
                        .Add("action", "snap")
                        .Add("slot", slot)
                        .Add("hwnd", (long)hwnd)
                        .Add("app", mApp)
                        .Add("title", mTitle)
                        .Add("target_rect", tList)
                        .Add("actual_efb", tList)
                        .Add("rect", tList)
                        .Add("dry_run", true);
                }

                // MANDATORY RESTORE-BEFORE-MEASURE LAW (#57): maximized borders are (13,13,13,13) vs restored (11,0,11,11)!
                if (IsIconic(hwnd) || IsZoomed(hwnd))
                {
                    ShowWindow(hwnd, SW_RESTORE);
                }

                int dL, dT, dR, dB;
                MeasureDwmBorderDeltas(hwnd, out dL, out dT, out dR, out dB);

                int X = T.Left - dL;
                int Y = T.Top - dT;
                int CX = (T.Right - T.Left) + dL + dR;
                int CY = (T.Bottom - T.Top) + dT + dB;

                SetWindowPos(hwnd, IntPtr.Zero, X, Y, CX, CY, SWP_NOZORDER | SWP_NOACTIVATE);

                OsRect finalEfb;
                ApplyResidualEfbCorrection(hwnd, T, X, Y, CX, CY, out finalEfb);

                int seamErr = Math.Abs(finalEfb.Left - T.Left) + Math.Abs(finalEfb.Top - T.Top) +
                              Math.Abs(finalEfb.Right - T.Right) + Math.Abs(finalEfb.Bottom - T.Bottom);
                var targetArr = new List<object>(4) { T.Left, T.Top, T.Right - T.Left, T.Bottom - T.Top };
                var actualArr = new List<object>(4) { finalEfb.Left, finalEfb.Top, finalEfb.Right - finalEfb.Left, finalEfb.Bottom - finalEfb.Top };

                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "window")
                    .Add("action", "snap")
                    .Add("slot", slot)
                    .Add("hwnd", (long)hwnd)
                    .Add("app", mApp)
                    .Add("title", mTitle)
                    .Add("target_rect", targetArr)
                    .Add("actual_efb", actualArr)
                    .Add("rect", actualArr)
                    .Add("border_delta", new List<object>(4) { dL, dT, dR, dB })
                    .Add("seam_error_px", seamErr);
            }

            if (action == "split")
            {
                string titleA, appA, errA;
                IntPtr hwndA = ResolveTargetWindowForOs(target, IntPtr.Zero, out titleA, out appA, out errA);
                if (hwndA == IntPtr.Zero)
                    return SpacediveUiaProgram.BridgeMakeError(id, errA ?? "window_a_not_found");

                string titleB, appB, errB;
                IntPtr hwndB = ResolveTargetWindowForOs(target2, hwndA, out titleB, out appB, out errB);
                if (hwndB == IntPtr.Zero)
                    return SpacediveUiaProgram.BridgeMakeError(id, errB ?? "window_b_not_found");

                string pfA = CheckWindowMutatePreFlight(hwndA);
                if (pfA != null) return SpacediveUiaProgram.BridgeMakeError(id, "window_a_" + pfA);
                string pfB = CheckWindowMutatePreFlight(hwndB);
                if (pfB != null) return SpacediveUiaProgram.BridgeMakeError(id, "window_b_" + pfB);

                double ratio = (amount >= 0.2 && amount <= 0.8) ? amount : ((amount >= 20.0 && amount <= 80.0) ? (amount / 100.0) : 0.5);
                OsRect work = GetMonitorWorkArea(hwndA);
                int W = work.Right - work.Left;
                int splitX = work.Left + (int)Math.Round(W * ratio);

                var TA = new OsRect { Left = work.Left, Top = work.Top, Right = splitX, Bottom = work.Bottom };
                var TB = new OsRect { Left = splitX, Top = work.Top, Right = work.Right, Bottom = work.Bottom };

                if (isDryRun)
                {
                    return SpacediveUiaProgram.BridgeMakeOk(id)
                        .Add("domain", "window")
                        .Add("action", "split")
                        .Add("hwnd_a", (long)hwndA)
                        .Add("app_a", appA)
                        .Add("title_a", titleA)
                        .Add("efb_a", new List<object>(4) { TA.Left, TA.Top, TA.Right - TA.Left, TA.Bottom - TA.Top })
                        .Add("hwnd_b", (long)hwndB)
                        .Add("app_b", appB)
                        .Add("title_b", titleB)
                        .Add("efb_b", new List<object>(4) { TB.Left, TB.Top, TB.Right - TB.Left, TB.Bottom - TB.Top })
                        .Add("ratio", ratio)
                        .Add("seam_gap_px", 0)
                        .Add("dry_run", true);
                }

                if (IsIconic(hwndA) || IsZoomed(hwndA)) ShowWindow(hwndA, SW_RESTORE);
                if (IsIconic(hwndB) || IsZoomed(hwndB)) ShowWindow(hwndB, SW_RESTORE);

                int dLA, dTA, dRA, dBA;
                MeasureDwmBorderDeltas(hwndA, out dLA, out dTA, out dRA, out dBA);
                int dLB, dTB, dRB, dBB;
                MeasureDwmBorderDeltas(hwndB, out dLB, out dTB, out dRB, out dBB);

                int XA = TA.Left - dLA, YA = TA.Top - dTA, CXA = (TA.Right - TA.Left) + dLA + dRA, CYA = (TA.Bottom - TA.Top) + dTA + dBA;
                int XB = TB.Left - dLB, YB = TB.Top - dTB, CXB = (TB.Right - TB.Left) + dLB + dRB, CYB = (TB.Bottom - TB.Top) + dTB + dBB;

                IntPtr hdwp = BeginDeferWindowPos(2);
                if (hdwp != IntPtr.Zero)
                    hdwp = DeferWindowPos(hdwp, hwndA, IntPtr.Zero, XA, YA, CXA, CYA, SWP_NOZORDER | SWP_NOACTIVATE);
                if (hdwp != IntPtr.Zero)
                    hdwp = DeferWindowPos(hdwp, hwndB, IntPtr.Zero, XB, YB, CXB, CYB, SWP_NOZORDER | SWP_NOACTIVATE);
                if (hdwp != IntPtr.Zero)
                    EndDeferWindowPos(hdwp);
                else
                {
                    SetWindowPos(hwndA, IntPtr.Zero, XA, YA, CXA, CYA, SWP_NOZORDER | SWP_NOACTIVATE);
                    SetWindowPos(hwndB, IntPtr.Zero, XB, YB, CXB, CYB, SWP_NOZORDER | SWP_NOACTIVATE);
                }

                OsRect finalA;
                ApplyResidualEfbCorrection(hwndA, TA, XA, YA, CXA, CYA, out finalA);
                if (finalA.Right > splitX && finalA.Right < work.Right - 200)
                {
                    TB.Left = finalA.Right;
                    XB = TB.Left - dLB;
                    CXB = (TB.Right - TB.Left) + dLB + dRB;
                }
                OsRect finalB;
                ApplyResidualEfbCorrection(hwndB, TB, XB, YB, CXB, CYB, out finalB);

                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "window")
                    .Add("action", "split")
                    .Add("hwnd_a", (long)hwndA)
                    .Add("app_a", appA)
                    .Add("title_a", titleA)
                    .Add("efb_a", new List<object>(4) { finalA.Left, finalA.Top, finalA.Right - finalA.Left, finalA.Bottom - finalA.Top })
                    .Add("hwnd_b", (long)hwndB)
                    .Add("app_b", appB)
                    .Add("title_b", titleB)
                    .Add("efb_b", new List<object>(4) { finalB.Left, finalB.Top, finalB.Right - finalB.Left, finalB.Bottom - finalB.Top })
                    .Add("ratio", ratio)
                    .Add("seam_gap_px", finalB.Left - finalA.Right);
            }

            if (action == "pin" || action == "topmost")
            {
                string mTitle, mApp, rErr;
                IntPtr hwnd = ResolveTargetWindowForOs(target, IntPtr.Zero, out mTitle, out mApp, out rErr);
                if (hwnd == IntPtr.Zero)
                    return SpacediveUiaProgram.BridgeMakeError(id, rErr ?? "window_not_found");

                string pfErr = CheckWindowMutatePreFlight(hwnd);
                if (pfErr != null)
                    return SpacediveUiaProgram.BridgeMakeError(id, pfErr);

                bool curTop = ((uint)GetWindowLongW(hwnd, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0;
                string vl = (value ?? "").Trim().ToLowerInvariant();
                bool nextTop = (vl == "on" || vl == "true" || vl == "1") ? true : ((vl == "off" || vl == "false" || vl == "0") ? false : !curTop);

                if (!isDryRun)
                {
                    SetWindowPos(hwnd, nextTop ? HWND_TOPMOST : HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                }

                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "window")
                    .Add("action", "pin")
                    .Add("hwnd", (long)hwnd)
                    .Add("app", mApp)
                    .Add("title", mTitle)
                    .Add("pinned", nextTop)
                    .Add("topmost", nextTop)
                    .Add("dry_run", isDryRun);
            }

            if (action == "focus_mode" || action == "minimize_others" || action == "restore_others")
            {
                string vl = (value ?? "").Trim().ToLowerInvariant();
                bool doRestore;
                lock (FocusModeLock)
                {
                    if (action == "restore_others" || vl == "restore" || vl == "off" || vl == "false")
                        doRestore = true;
                    else if (action == "minimize_others" || vl == "on" || vl == "true")
                        doRestore = false;
                    else
                        doRestore = (LastFocusMinimizedHwnds.Count > 0);
                }

                if (doRestore)
                {
                    int restored = 0;
                    lock (FocusModeLock)
                    {
                        if (!isDryRun)
                        {
                            for (int i = LastFocusMinimizedHwnds.Count - 1; i >= 0; i--)
                            {
                                IntPtr h = LastFocusMinimizedHwnds[i];
                                if (h != IntPtr.Zero && IsWindow(h) && IsIconic(h))
                                {
                                    ShowWindow(h, SW_SHOWNOACTIVATE);
                                    restored++;
                                }
                            }
                            LastFocusMinimizedHwnds.Clear();
                        }
                        else
                        {
                            restored = LastFocusMinimizedHwnds.Count;
                        }
                    }
                    return SpacediveUiaProgram.BridgeMakeOk(id)
                        .Add("domain", "window")
                        .Add("action", "focus_mode")
                        .Add("focus_mode", "restored")
                        .Add("restored_count", restored)
                        .Add("minimized_count", 0)
                        .Add("dry_run", isDryRun);
                }
                else
                {
                    string keepTitle, keepApp, rErr;
                    IntPtr keepHwnd = ResolveTargetWindowForOs(target, IntPtr.Zero, out keepTitle, out keepApp, out rErr);
                    if (keepHwnd == IntPtr.Zero)
                        return SpacediveUiaProgram.BridgeMakeError(id, rErr ?? "window_not_found");

                    var keepSet = new HashSet<IntPtr>();
                    IntPtr cur = keepHwnd;
                    for (int depth = 0; depth < 8 && cur != IntPtr.Zero; depth++)
                    {
                        keepSet.Add(cur);
                        cur = GetWindow(cur, GW_OWNER);
                    }

                    IVirtualDesktopManager vdm = GetVirtualDesktopManager();
                    var toMin = new List<IntPtr>();

                    EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
                    {
                        if (keepSet.Contains(hWnd)) return true;
                        if (!IsWindowVisible(hWnd) || IsIconic(hWnd)) return true;
                        if (SpacediveUiaProgram.BridgeIsWindowCloaked(hWnd)) return true;
                        if (SpacediveUiaProgram.BridgeIsSpacediveWindow(hWnd)) return true;

                        string title = SpacediveUiaProgram.BridgeGetWindowTitle(hWnd);
                        if (string.IsNullOrEmpty(title)) return true;
                        string cls = SpacediveUiaProgram.BridgeGetWindowClass(hWnd);
                        if (SpacediveUiaProgram.BridgeIsIgnoredShellWindow(hWnd, title, cls) || IsExtraShellHelperClass(cls))
                            return true;

                        uint pid;
                        GetWindowThreadProcessId(hWnd, out pid);
                        string proc = SpacediveUiaProgram.BridgeResolveWindowProcessBaseName(hWnd, ref pid);
                        if (string.Equals(proc, "explorer", StringComparison.OrdinalIgnoreCase) &&
                            cls != "CabinetWClass" && cls != "ExploreWClass")
                            return true;

                        if (vdm != null)
                        {
                            bool onCur;
                            if (vdm.IsWindowOnCurrentVirtualDesktop(hWnd, out onCur) == 0 && !onCur)
                                return true;
                        }

                        uint style = (uint)GetWindowLongW(hWnd, GWL_STYLE);
                        uint exStyle = (uint)GetWindowLongW(hWnd, GWL_EXSTYLE);
                        if ((exStyle & WS_EX_NOACTIVATE) != 0 || (exStyle & WS_EX_TOPMOST) != 0)
                            return true;

                        IntPtr owner = GetWindow(hWnd, GW_OWNER);
                        // Raymond Chen Taskbar-Minimizable Invariant (#57 — prevents stranding Qt/MuMu tool windows!)
                        bool canMinimize = (((exStyle & WS_EX_APPWINDOW) != 0) || (owner == IntPtr.Zero && (exStyle & WS_EX_TOOLWINDOW) == 0)) &&
                                           ((style & WS_MINIMIZEBOX) != 0);
                        if (!canMinimize) return true;

                        if (IsHungAppWindow(hWnd) || SpacediveUiaProgram.BridgeIsProcessHighIntegrity(pid))
                            return true;

                        toMin.Add(hWnd);
                        return true;
                    }, IntPtr.Zero);

                    if (!isDryRun)
                    {
                        lock (FocusModeLock)
                        {
                            LastFocusMinimizedHwnds.Clear();
                            for (int i = 0; i < toMin.Count && i < 64; i++)
                            {
                                if (ShowWindow(toMin[i], SW_SHOWMINNOACTIVE))
                                    LastFocusMinimizedHwnds.Add(toMin[i]);
                            }
                        }
                    }

                    return SpacediveUiaProgram.BridgeMakeOk(id)
                        .Add("domain", "window")
                        .Add("action", "focus_mode")
                        .Add("focus_mode", "on")
                        .Add("keep_hwnd", (long)keepHwnd)
                        .Add("keep_title", keepTitle)
                        .Add("minimized_count", toMin.Count)
                        .Add("restored_count", 0)
                        .Add("dry_run", isDryRun);
                }
            }

            if (action == "desktop" || action == "virtual_desktop" || action == "switch_desktop" || action == "desktop_switch" || action == "move_to_desktop")
            {
                return HandleVirtualDesktopAction(id, action, target, value, amount, isDryRun);
            }

            if (action == "close")
            {
                string mTitle, mApp, rErr;
                IntPtr hwnd = ResolveTargetWindowForOs(target, IntPtr.Zero, out mTitle, out mApp, out rErr);
                if (hwnd == IntPtr.Zero)
                    return SpacediveUiaProgram.BridgeMakeError(id, rErr ?? "window_not_found");

                string pfErr = CheckWindowMutatePreFlight(hwnd);
                if (pfErr != null)
                    return SpacediveUiaProgram.BridgeMakeError(id, pfErr);

                bool posted = false;
                if (!isDryRun)
                {
                    posted = PostMessageW(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                }

                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "window")
                    .Add("action", "close")
                    .Add("hwnd", (long)hwnd)
                    .Add("app", mApp)
                    .Add("title", mTitle)
                    .Add("closed", !isDryRun && posted)
                    .Add("dry_run", isDryRun);
            }

            return SpacediveUiaProgram.BridgeMakeError(id, "unknown_window_action: " + action);
        }

        // ==================================================================
        // DOMAIN 5: app & Hardened AppsFolder Catalog + URI Deep-Link Engine
        // ==================================================================

        internal sealed class AppsFolderEntry
        {
            public string Name;
            public string Aumid;
            public uint HostEnv;
            public bool IsPackaged;
        }

        private static List<AppsFolderEntry> _appsCatalog;
        private static long _appsCatalogUpdatedMs = 0;
        private static int _appsCatalogRefreshing = 0;
        private static readonly ManualResetEventSlim CatalogInitialReady = new ManualResetEventSlim(false);

        private static readonly Regex BlockedCatalogDisplayRegex = new Regex(
            @"\b(uninstall|command prompt|powershell|git bash|git cmd|registry editor|task manager|task scheduler|computer management|event viewer|component services|services|windows defender firewall|recovery drive|disk cleanup|defragment|iscsi|odbc|documentation|release notes|what is new|readme|faq|website|on the web|run)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly HashSet<string> BlockedCatalogExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".chm", ".txt", ".htm", ".html", ".url", ".msc", ".bat", ".cmd", ".ps1", ".vbs", ".js", ".reg", ".msi", ".pdf", ".hlp"
        };

        private static readonly HashSet<string> BlockedCatalogBinaries = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "cmd.exe", "powershell.exe", "powershell_ise.exe", "pwsh.exe", "regedit.exe", "msconfig.exe",
            "taskmgr.exe", "mmc.exe", "uninstall.exe", "wscript.exe", "cscript.exe", "mshta.exe", "rundll32.exe", "msdt.exe"
        };

        private static string GetAppsCatalogCachePath()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(Path.Combine(home, ".spacedive"), "apps_catalog.json");
        }

        private static bool IsCatalogEntrySanitized(string name, string aumid)
        {
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(aumid))
                return false;

            string al = aumid.Trim();
            if (al.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                al.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                al.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase) ||
                al.StartsWith("steam://", StringComparison.OrdinalIgnoreCase) ||
                al.StartsWith("googleplaygames://", StringComparison.OrdinalIgnoreCase) ||
                al.StartsWith(@"\\", StringComparison.Ordinal) ||
                al.StartsWith("//", StringComparison.Ordinal))
                return false;

            try
            {
                string extA = Path.GetExtension(al);
                if (!string.IsNullOrEmpty(extA) && BlockedCatalogExtensions.Contains(extA))
                    return false;
                string extN = Path.GetExtension(name);
                if (!string.IsNullOrEmpty(extN) && BlockedCatalogExtensions.Contains(extN))
                    return false;

                string leaf = Path.GetFileName(al) ?? "";
                if (!string.IsNullOrEmpty(leaf))
                {
                    if (BlockedCatalogBinaries.Contains(leaf))
                        return false;
                    if (leaf.StartsWith("unins", StringComparison.OrdinalIgnoreCase) && leaf.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        return false;
                }
            }
            catch { }

            if (name.IndexOf("(administrator)", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            if (BlockedCatalogDisplayRegex.IsMatch(name))
                return false;

            return true;
        }

        private static void TryLoadAppsCatalogFromDisk()
        {
            try
            {
                string path = GetAppsCatalogCachePath();
                if (!File.Exists(path)) return;
                string raw = File.ReadAllText(path, Encoding.UTF8);
                Dictionary<string, object> root = MiniJson.ParseObject(raw);
                if (root == null) return;
                object appsObj;
                if (!root.TryGetValue("apps", out appsObj)) return;
                var arr = appsObj as List<object>;
                if (arr == null || arr.Count == 0) return;

                var list = new List<AppsFolderEntry>(arr.Count);
                for (int i = 0; i < arr.Count; i++)
                {
                    var d = arr[i] as Dictionary<string, object>;
                    if (d == null) continue;
                    string nm = SpacediveUiaProgram.BridgeGetString(d, "name", "");
                    string au = SpacediveUiaProgram.BridgeGetString(d, "aumid", "");
                    if (!IsCatalogEntrySanitized(nm, au)) continue;
                    uint he = (uint)Math.Max(0, SpacediveUiaProgram.BridgeGetInt(d, "host_env", 0));
                    bool pkg = SpacediveUiaProgram.BridgeGetBool(d, "packaged", he > 0 || au.IndexOf('!') > 0);
                    var e = new AppsFolderEntry();
                    e.Name = nm;
                    e.Aumid = au;
                    e.HostEnv = he;
                    e.IsPackaged = pkg;
                    list.Add(e);
                }

                if (list.Count > 0)
                {
                    Interlocked.Exchange(ref _appsCatalog, list);
                    _appsCatalogUpdatedMs = SpacediveUiaProgram.BridgeNowMs();
                    CatalogInitialReady.Set();
                }
            }
            catch { }
        }

        private static void SaveAppsCatalogToDisk(List<AppsFolderEntry> entries)
        {
            if (entries == null || entries.Count == 0) return;
            try
            {
                string path = GetAppsCatalogCachePath();
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                var arr = new List<object>(entries.Count);
                for (int i = 0; i < entries.Count; i++)
                {
                    AppsFolderEntry e = entries[i];
                    arr.Add(new JsonObj()
                        .Add("name", e.Name)
                        .Add("aumid", e.Aumid)
                        .Add("host_env", (int)e.HostEnv)
                        .Add("packaged", e.IsPackaged));
                }

                var doc = new JsonObj()
                    .Add("updated_utc", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture))
                    .Add("count", entries.Count)
                    .Add("apps", arr);

                string tmp = path + "." + Process.GetCurrentProcess().Id.ToString(CultureInfo.InvariantCulture) + ".tmp";
                File.WriteAllText(tmp, MiniJson.Serialize(doc), new UTF8Encoding(false));
                File.Copy(tmp, path, true);
                try { File.Delete(tmp); } catch { }
            }
            catch { }
        }

        private static List<AppsFolderEntry> ScanShellAppsFolderNative()
        {
            var list = new List<AppsFolderEntry>(256);
            var seenAumids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            Guid fid = FOLDERID_AppsFolder;
            Guid iidSi = IID_IShellItem;
            IShellItem folderItem = null;
            IEnumShellItems enumItems = null;

            try
            {
                if (SHGetKnownFolderItem(ref fid, 0u, IntPtr.Zero, ref iidSi, out folderItem) != 0 || folderItem == null)
                    return list;

                Guid bhid = BHID_EnumItems;
                Guid iidEnum = IID_IEnumShellItems;
                if (folderItem.BindToHandler(IntPtr.Zero, ref bhid, ref iidEnum, out enumItems) != 0 || enumItems == null)
                    return list;

                while (true)
                {
                    IShellItem item = null;
                    uint fetched = 0;
                    int hr = enumItems.Next(1u, out item, out fetched);
                    if (hr != 0 || fetched == 0 || item == null)
                    {
                        SafeReleaseCom(item);
                        break;
                    }

                    try
                    {
                        string dispName = null;
                        item.GetDisplayName(SIGDN_NORMALDISPLAY, out dispName);

                        string aumid = null;
                        uint hostEnv = 0;
                        var item2 = item as IShellItem2;
                        if (item2 != null)
                        {
                            PROPERTYKEY pkId = PKEY_AppUserModel_ID;
                            item2.GetString(ref pkId, out aumid);
                            PROPERTYKEY pkHost = PKEY_AppUserModel_HostEnvironment;
                            item2.GetUInt32(ref pkHost, out hostEnv);
                        }
                        if (string.IsNullOrEmpty(aumid))
                        {
                            item.GetDisplayName(SIGDN_PARENTRELATIVEPARSING, out aumid);
                        }

                        dispName = (dispName ?? "").Trim();
                        aumid = (aumid ?? "").Trim();
                        if (!IsCatalogEntrySanitized(dispName, aumid))
                            continue;
                        if (!seenAumids.Add(aumid))
                            continue;

                        var entry = new AppsFolderEntry();
                        entry.Name = dispName;
                        entry.Aumid = aumid;
                        entry.HostEnv = hostEnv;
                        entry.IsPackaged = (hostEnv > 0) || (aumid.IndexOf('!') > 0);
                        list.Add(entry);
                    }
                    finally
                    {
                        SafeReleaseCom(item);
                    }
                }
            }
            catch { }
            finally
            {
                SafeReleaseCom(enumItems);
                SafeReleaseCom(folderItem);
            }

            list.Sort(delegate(AppsFolderEntry a, AppsFolderEntry b)
            {
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }

        private static void TriggerAsyncAppsCatalogRefresh(bool force)
        {
            long now = SpacediveUiaProgram.BridgeNowMs();
            if (!force && _appsCatalog != null && (now - _appsCatalogUpdatedMs) < 300000)
                return;
            if (Interlocked.CompareExchange(ref _appsCatalogRefreshing, 1, 0) != 0)
                return;

            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                try
                {
                    List<AppsFolderEntry> fresh = ScanShellAppsFolderNative();
                    if (fresh != null && fresh.Count > 0)
                    {
                        Interlocked.Exchange(ref _appsCatalog, fresh);
                        _appsCatalogUpdatedMs = SpacediveUiaProgram.BridgeNowMs();
                        SaveAppsCatalogToDisk(fresh);
                    }
                }
                catch { }
                finally
                {
                    CatalogInitialReady.Set();
                    Interlocked.Exchange(ref _appsCatalogRefreshing, 0);
                }
            });
        }

        private static List<AppsFolderEntry> EnsureAppsCatalogLoaded()
        {
            List<AppsFolderEntry> cur = _appsCatalog;
            if (cur != null && cur.Count > 0)
            {
                TriggerAsyncAppsCatalogRefresh(false);
                return cur;
            }

            TryLoadAppsCatalogFromDisk();
            cur = _appsCatalog;
            if (cur != null && cur.Count > 0)
            {
                TriggerAsyncAppsCatalogRefresh(false);
                return cur;
            }

            TriggerAsyncAppsCatalogRefresh(true);
            CatalogInitialReady.Wait(1800);
            return _appsCatalog ?? new List<AppsFolderEntry>(0);
        }

        private static int ScoreAppsFolderEntry(AppsFolderEntry e, string query)
        {
            if (e == null || string.IsNullOrEmpty(query)) return 0;
            if (string.Equals(e.Name, query, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(e.Aumid, query, StringComparison.OrdinalIgnoreCase))
            {
                int bonus = 0;
                if (e.IsPackaged &&
                    (e.Aumid.StartsWith("Microsoft.Windows.", StringComparison.OrdinalIgnoreCase) ||
                     e.Aumid.StartsWith("Microsoft.Zune", StringComparison.OrdinalIgnoreCase) ||
                     e.Aumid.StartsWith("Microsoft.Bing", StringComparison.OrdinalIgnoreCase) ||
                     e.Aumid.StartsWith("Microsoft.ScreenSketch", StringComparison.OrdinalIgnoreCase) ||
                     e.Aumid.StartsWith("Microsoft.WindowsCalculator", StringComparison.OrdinalIgnoreCase)))
                {
                    bonus = 3; // Prefer official inbox Windows apps on exact display-name ties ("Photos", "Media Player")
                }
                return 100 + bonus;
            }

            if (e.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase))
            {
                if (e.Name.Length > query.Length && !char.IsLetterOrDigit(e.Name[query.Length]))
                    return 90; // PrefixWord ("Sticky Notes (new)" = 90 vs "Sticky Notes" = 100)
                return 86;
            }

            if (query.Length >= 2 && SpacediveUiaProgram.BridgeContainsWordIgnoreCase(e.Name, query))
            {
                return 82;
            }

            if (query.Length >= 3 && e.Aumid.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return 75;
            }

            if (query.Length >= 4 && e.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return 65;
            }

            return 0;
        }

        internal static AppsFolderEntry LookupBestAppsFolderEntry(string rawQuery)
        {
            if (string.IsNullOrEmpty(rawQuery)) return null;
            string q = rawQuery.Trim().Trim('"');
            if (string.IsNullOrEmpty(q)) return null;
            if (q.IndexOf('\\') >= 0 || q.IndexOf('/') >= 0 || q.IndexOf(':') >= 0)
                return null;
            if (q.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                q = q.Substring(0, q.Length - 4);

            List<AppsFolderEntry> catalog = EnsureAppsCatalogLoaded();
            AppsFolderEntry best = null;
            int bestScore = 0;

            for (int i = 0; i < catalog.Count; i++)
            {
                AppsFolderEntry e = catalog[i];
                int sc = ScoreAppsFolderEntry(e, q);
                if (sc <= 0) continue;
                if (sc > bestScore || (sc == bestScore && best != null && e.Name.Length < best.Name.Length))
                {
                    bestScore = sc;
                    best = e;
                }
            }
            return best;
        }

        internal static bool ActivateAppsFolderEntry(AppsFolderEntry entry, string mode, out uint pid, out string error)
        {
            pid = 0;
            error = null;
            if (entry == null || string.IsNullOrEmpty(entry.Aumid))
            {
                error = "invalid_aumid";
                return false;
            }
            return ActivateAppsFolderAumid(entry.Aumid, entry.IsPackaged, entry.Name, mode, out pid, out error);
        }

        internal static bool ActivateAppsFolderAumid(string aumid, bool isPackaged, string friendlyName, string mode, out uint pid, out string error)
        {
            pid = 0;
            error = null;
            if (string.IsNullOrEmpty(aumid) || !IsCatalogEntrySanitized(friendlyName ?? aumid, aumid))
            {
                error = "aumid_blocked";
                return false;
            }

            if (isPackaged || aumid.IndexOf('!') > 0)
            {
                object aamObj = null;
                try
                {
                    Type t = Type.GetTypeFromCLSID(CLSID_ApplicationActivationManager, false);
                    if (t != null)
                    {
                        aamObj = Activator.CreateInstance(t);
                        var aam = aamObj as IApplicationActivationManager;
                        if (aam != null)
                        {
                            uint activatedPid;
                            int hr = aam.ActivateApplication(aumid, null, 0u /*ActivateOptions.None*/, out activatedPid);
                            if (hr == 0)
                            {
                                pid = activatedPid;
                                if (mode != "background")
                                    TryFocusAppAfterActivation(friendlyName ?? FriendlyAppFromAumid(aumid));
                                return true;
                            }
                        }
                    }
                }
                catch { }
                finally
                {
                    SafeReleaseCom(aamObj);
                }
            }

            // Non-packaged Win32 AppsFolder item (or fallback): launch via explorer.exe "shell:AppsFolder\<aumid>"
            try
            {
                string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                string explorerExe = Path.Combine(winDir, "explorer.exe");
                if (!File.Exists(explorerExe)) explorerExe = "explorer.exe";

                var psi = new ProcessStartInfo(explorerExe, "\"shell:AppsFolder\\" + aumid + "\"");
                psi.UseShellExecute = false;
                using (Process p = Process.Start(psi)) { }

                if (mode != "background")
                    TryFocusAppAfterActivation(friendlyName ?? FriendlyAppFromAumid(aumid));
                return true;
            }
            catch (Exception ex)
            {
                error = "appsfolder_launch_failed: " + ex.Message;
                return false;
            }
        }

        private static void TryFocusAppAfterActivation(string appHint)
        {
            if (string.IsNullOrEmpty(appHint)) return;
            string t;
            IntPtr h = SpacediveUiaProgram.BridgeFindExistingMatchingWindow(appHint, out t);
            if (h != IntPtr.Zero && GetForegroundWindow() != h)
            {
                SpacediveUiaProgram.BridgeForceForegroundWindow(h);
                if (GetForegroundWindow() == h) return;
            }
            Thread.Sleep(90);
            h = SpacediveUiaProgram.BridgeFindExistingMatchingWindow(appHint, out t);
            if (h != IntPtr.Zero)
            {
                SpacediveUiaProgram.BridgeForceForegroundWindow(h);
            }
        }

        // Hardened Default-Deny URI Allowlist & Anti-Injection Engine (#58 / #60)
        private static readonly HashSet<string> AllowedUriSchemes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "http", "https", "microsoft-edge", "bingmaps",
            "spotify", "vscode", "antigravity-ide", "antigravity", "cursor", "windsurf",
            "ms-todo", "tradingview", "figma",
            "ms-settings", "calculator", "ms-calculator", "ms-clock",
            "ms-screenclip", "ms-screensketch", "msnweather", "bingweather",
            "ms-photos", "ms-media-player", "ms-windows-store", "microsoft.windows.camera", "ms-phone",
            "mailto", "ms-outlook", "whatsapp", "tg", "discord", "msteams"
        };

        private static readonly Regex SpotifyUriRegex = new Regex(
            @"^spotify:(search:[A-Za-z0-9%._+\-:]+|(track|album|artist|playlist|episode|show):[A-Za-z0-9]+(\?context=spotify:[A-Za-z0-9:]+)?|collection(:(tracks|albums|artists|playlists|podcasts))?|home)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly RegexMsClockRegexWrapper MsClockWrapper = new RegexMsClockRegexWrapper();

        private sealed class RegexMsClockRegexWrapper
        {
            public readonly Regex Clock = new Regex(@"^ms-clock:(focus|timer|alarm|stopwatch)?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
            public readonly Regex Todo = new Regex(@"^ms-todo:(//)?(myday|important|planned|tasks)?/?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
            public readonly Regex EmptyUtil = new Regex(@"^[A-Za-z0-9.\-]+:(//)?/?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
            public readonly Regex WhatsApp = new Regex(@"^whatsapp:(//(send\?[A-Za-z0-9=&%._+\-]+)?)?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
            public readonly Regex Telegram = new Regex(@"^tg:(//((resolve|msg|join)\?[A-Za-z0-9=&%._+\-]+)?)?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
            public readonly Regex Discord = new Regex(@"^discord:(//(\-/channels/(@me|[0-9]+)(/[0-9]+){0,2})?)?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
            public readonly Regex SafeAppUri = new Regex(@"^[A-Za-z0-9.\-]+:(//([A-Za-z0-9\-._/?=&%:+@]*)?)?$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        }

        private static bool HasDangerousUriInjectionTokens(string text, int colonIdx)
        {
            if (string.IsNullOrEmpty(text) || text.Length > 2048)
                return true;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c <= 0x20 || c == '"' || c == '\'' || c == '`' || c == '<' || c == '>' ||
                    c == '\\' || c == '|' || c == '^' || c == '{' || c == '}')
                {
                    return true;
                }
            }

            string afterScheme = text.Substring(colonIdx + 1);
            if (afterScheme.IndexOf("--", StringComparison.Ordinal) >= 0)
                return true;

            string low = text.ToLowerInvariant();
            if (low.IndexOf("%00", StringComparison.Ordinal) >= 0 ||
                low.IndexOf("%0a", StringComparison.Ordinal) >= 0 ||
                low.IndexOf("%0d", StringComparison.Ordinal) >= 0 ||
                low.IndexOf("%22", StringComparison.Ordinal) >= 0 ||
                low.IndexOf("%5c", StringComparison.Ordinal) >= 0)
            {
                return true;
            }

            return false;
        }

        private static bool IsFixedLocalPathExisting(string localPath)
        {
            if (string.IsNullOrEmpty(localPath) || localPath.Length < 3)
                return false;
            if (localPath.StartsWith(@"\\", StringComparison.Ordinal) || localPath.StartsWith("//", StringComparison.Ordinal))
                return false;
            if (!((localPath[0] >= 'A' && localPath[0] <= 'Z') || (localPath[0] >= 'a' && localPath[0] <= 'z')) || localPath[1] != ':')
                return false;

            try
            {
                string full = Path.GetFullPath(localPath);
                string root = Path.GetPathRoot(full);
                if (string.IsNullOrEmpty(root)) return false;
                var di = new DriveInfo(root);
                if (di.DriveType != DriveType.Fixed)
                    return false;
                return File.Exists(full) || Directory.Exists(full);
            }
            catch
            {
                return false;
            }
        }

        private static bool TryParseIdeFileUri(string uriText, string scheme, out string localPath, out int line, out int col)
        {
            localPath = null;
            line = 0;
            col = 0;

            string prefix = scheme + "://file/";
            if (!uriText.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return false;

            string rest = uriText.Substring(prefix.Length).TrimStart('/');
            if (rest.Length < 3) return false;

            // Strip query/fragment if any -> refuse query strings on IDE file URIs
            if (rest.IndexOf('?') >= 0 || rest.IndexOf('#') >= 0)
                return false;

            string unescaped;
            try { unescaped = Uri.UnescapeDataString(rest); }
            catch { return false; }

            if (unescaped.IndexOf('\0') >= 0 || unescaped.IndexOf("..", StringComparison.Ordinal) >= 0)
                return false;

            // Format: <Drive>:/path/to/file[:line[:col]]
            if (!(((unescaped[0] >= 'A' && unescaped[0] <= 'Z') || (unescaped[0] >= 'a' && unescaped[0] <= 'z')) && unescaped[1] == ':'))
                return false;

            string afterDrive = unescaped.Substring(2);
            string[] colonParts = afterDrive.Split(':');
            if (colonParts.Length > 3) return false;

            if (colonParts.Length >= 2)
            {
                if (!int.TryParse(colonParts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out line) || line < 0)
                    return false;
            }
            if (colonParts.Length == 3)
            {
                if (!int.TryParse(colonParts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out col) || col < 0)
                    return false;
            }

            string candidate = (unescaped[0] + ":" + colonParts[0]).Replace('/', '\\');
            if (!IsFixedLocalPathExisting(candidate))
                return false;

            localPath = Path.GetFullPath(candidate);
            return true;
        }

        internal static string ValidateAndNormalizeUri(string text, out string normalizedUri, out string schemeOut, out string ideLocalPath, out int ideLine, out int ideCol)
        {
            normalizedUri = null;
            schemeOut = null;
            ideLocalPath = null;
            ideLine = 0;
            ideCol = 0;

            if (string.IsNullOrEmpty(text)) return null;
            int colon = text.IndexOf(':');
            if (colon <= 1) return null; // Drive letter like C:\ or no scheme

            for (int i = 0; i < colon; i++)
            {
                char c = text[i];
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
                          (i > 0 && ((c >= '0' && c <= '9') || c == '+' || c == '-' || c == '.'));
                if (!ok) return null;
            }

            string scheme = text.Substring(0, colon).ToLowerInvariant();
            schemeOut = scheme;

            if (scheme.IndexOf("+ssh", StringComparison.Ordinal) >= 0 || !AllowedUriSchemes.Contains(scheme))
            {
                return "open_scheme_refused";
            }

            if (HasDangerousUriInjectionTokens(text, colon))
            {
                return "open_invalid_url";
            }

            if (scheme == "http" || scheme == "https")
            {
                Uri u;
                if (!Uri.TryCreate(text, UriKind.Absolute, out u) || string.IsNullOrEmpty(u.Host) || !string.IsNullOrEmpty(u.UserInfo))
                    return "open_invalid_url";
                normalizedUri = text;
                return "VALID_URI";
            }

            if (scheme == "microsoft-edge")
            {
                string inner = text.Substring(colon + 1);
                if (inner.StartsWith("?url=", StringComparison.OrdinalIgnoreCase))
                    inner = inner.Substring(5);
                if (!inner.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                    !inner.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    return "open_invalid_url";
                Uri innerU;
                if (!Uri.TryCreate(inner, UriKind.Absolute, out innerU) || string.IsNullOrEmpty(innerU.Host))
                    return "open_invalid_url";
                normalizedUri = "microsoft-edge:" + inner;
                return "VALID_URI";
            }

            if (scheme == "bingmaps")
            {
                // Trap #1 Fix: Win11 Build 26300 retired preinstalled Windows Maps leaving dead AppXp9gkwcc... stub
                string rest = text.Substring(colon + 1).TrimStart('/', '?');
                string qParam = "";
                string[] kvParts = rest.Split('&');
                for (int i = 0; i < kvParts.Length; i++)
                {
                    if (kvParts[i].StartsWith("q=", StringComparison.OrdinalIgnoreCase))
                        qParam = kvParts[i].Substring(2);
                    else if (kvParts[i].StartsWith("where=", StringComparison.OrdinalIgnoreCase))
                        qParam = kvParts[i].Substring(6);
                }
                normalizedUri = string.IsNullOrEmpty(qParam)
                    ? "https://www.bing.com/maps"
                    : ("https://www.bing.com/maps?q=" + qParam);
                schemeOut = "https";
                return "VALID_URI";
            }

            if (scheme == "ms-settings")
            {
                if (string.Equals(text, "ms-settings:", StringComparison.OrdinalIgnoreCase))
                {
                    normalizedUri = "ms-settings:";
                    return "VALID_URI";
                }
                string slug = text.Substring(colon + 1);
                for (int i = 0; i < slug.Length; i++)
                {
                    char c = slug[i];
                    bool okSlug = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_';
                    if (!okSlug) return "open_scheme_refused";
                }
                normalizedUri = ResolveSettingsUri(slug) ?? ("ms-settings:" + slug);
                return "VALID_URI";
            }

            if (scheme == "spotify")
            {
                string norm = text;
                if (norm.StartsWith("spotify://", StringComparison.OrdinalIgnoreCase))
                {
                    norm = "spotify:" + norm.Substring("spotify://".Length).Trim('/').Replace('/', ':');
                }
                if (!SpotifyUriRegex.IsMatch(norm))
                    return "open_invalid_url";
                normalizedUri = norm;
                return "VALID_URI";
            }

            if (scheme == "vscode" || scheme == "antigravity-ide" || scheme == "antigravity" || scheme == "cursor" || scheme == "windsurf")
            {
                if (!TryParseIdeFileUri(text, scheme, out ideLocalPath, out ideLine, out ideCol))
                    return "open_invalid_url";
                normalizedUri = text;
                return "VALID_URI";
            }

            if (scheme == "mailto" || scheme == "ms-outlook")
            {
                string unescaped;
                try { unescaped = Uri.UnescapeDataString(text); }
                catch { unescaped = text; }
                if (Regex.IsMatch(unescaped, @"[?&](attach|attachment)\s*=", RegexOptions.IgnoreCase))
                    return "open_invalid_url";
                if (scheme == "mailto")
                {
                    Uri mu;
                    if (!Uri.TryCreate(text, UriKind.Absolute, out mu))
                        return "open_invalid_url";
                }
                else if (!MsClockWrapper.SafeAppUri.IsMatch(text))
                {
                    return "open_invalid_url";
                }
                normalizedUri = text;
                return "VALID_URI";
            }

            if (scheme == "ms-clock")
            {
                if (!MsClockWrapper.Clock.IsMatch(text)) return "open_invalid_url";
                normalizedUri = text;
                return "VALID_URI";
            }

            if (scheme == "ms-todo")
            {
                if (!MsClockWrapper.Todo.IsMatch(text)) return "open_invalid_url";
                normalizedUri = text;
                return "VALID_URI";
            }

            if (scheme == "calculator" || scheme == "ms-calculator" ||
                scheme == "ms-screenclip" || scheme == "ms-screensketch" ||
                scheme == "msnweather" || scheme == "bingweather" ||
                scheme == "ms-photos" || scheme == "ms-media-player" ||
                scheme == "ms-windows-store" || scheme == "microsoft.windows.camera" ||
                scheme == "ms-phone")
            {
                if (!MsClockWrapper.EmptyUtil.IsMatch(text)) return "open_invalid_url";
                normalizedUri = text;
                return "VALID_URI";
            }

            if (scheme == "whatsapp")
            {
                if (!MsClockWrapper.WhatsApp.IsMatch(text)) return "open_invalid_url";
                normalizedUri = text;
                return "VALID_URI";
            }

            if (scheme == "tg")
            {
                if (!MsClockWrapper.Telegram.IsMatch(text)) return "open_invalid_url";
                normalizedUri = text;
                return "VALID_URI";
            }

            if (scheme == "discord")
            {
                if (!MsClockWrapper.Discord.IsMatch(text)) return "open_invalid_url";
                normalizedUri = text;
                return "VALID_URI";
            }

            if (scheme == "tradingview" || scheme == "figma" || scheme == "msteams")
            {
                if (!MsClockWrapper.SafeAppUri.IsMatch(text)) return "open_invalid_url";
                normalizedUri = text;
                return "VALID_URI";
            }

            return "open_scheme_refused";
        }

        internal static string ValidateUriForUiaServer(string text)
        {
            string norm, sch, idePath;
            int line, col;
            return ValidateAndNormalizeUri(text, out norm, out sch, out idePath, out line, out col);
        }

        private static string ResolveIdeExecutable(string ideHint)
        {
            string h = (ideHint ?? "").Trim().ToLowerInvariant();
            string[] exeCandidates;
            if (h.IndexOf("antigravity", StringComparison.Ordinal) >= 0)
                exeCandidates = new string[] { "Antigravity.exe", "Antigravity IDE.exe", "Code.exe" };
            else if (h == "cursor")
                exeCandidates = new string[] { "Cursor.exe", "Code.exe" };
            else if (h == "windsurf")
                exeCandidates = new string[] { "Windsurf.exe", "Code.exe" };
            else
                exeCandidates = new string[] { "Code.exe", "Antigravity.exe", "Cursor.exe" };

            string localProgs = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");
            for (int i = 0; i < exeCandidates.Length; i++)
            {
                string cand = exeCandidates[i];
                string found = SpacediveUiaProgram.BridgeFindExecutableInPath(cand) ??
                               SpacediveUiaProgram.BridgeLookupRegistryAppPaths(cand);
                if (!string.IsNullOrEmpty(found) && File.Exists(found))
                    return found;

                try
                {
                    if (Directory.Exists(localProgs))
                    {
                        string[] subDirs = Directory.GetDirectories(localProgs);
                        for (int d = 0; d < subDirs.Length; d++)
                        {
                            string p = Path.Combine(subDirs[d], cand);
                            if (File.Exists(p)) return p;
                        }
                    }
                }
                catch { }
            }
            return null;
        }

        private static bool LaunchIdeGotoZeroPrompt(string ideHint, string localPath, int line, int col, string mode, out string resolvedExe, out string error)
        {
            error = null;
            resolvedExe = ResolveIdeExecutable(ideHint);
            if (string.IsNullOrEmpty(resolvedExe))
            {
                error = "ide_executable_not_found";
                return false;
            }
            if (!IsFixedLocalPathExisting(localPath))
            {
                error = "ide_target_path_invalid";
                return false;
            }

            string full = Path.GetFullPath(localPath);
            string args;
            if (Directory.Exists(full))
            {
                args = "--reuse-window \"" + full + "\"";
            }
            else
            {
                var gotoSpec = new StringBuilder();
                gotoSpec.Append(full);
                if (line > 0)
                {
                    gotoSpec.Append(':').Append(line.ToString(CultureInfo.InvariantCulture));
                    if (col > 0)
                        gotoSpec.Append(':').Append(col.ToString(CultureInfo.InvariantCulture));
                }
                args = "--reuse-window --goto \"" + gotoSpec.ToString() + "\"";
            }

            try
            {
                var psi = new ProcessStartInfo(resolvedExe, args);
                psi.UseShellExecute = false;
                using (Process p = Process.Start(psi)) { }

                if (mode != "background")
                    TryFocusAppAfterActivation(Path.GetFileNameWithoutExtension(resolvedExe));
                return true;
            }
            catch (Exception ex)
            {
                error = "ide_goto_failed: " + ex.Message;
                return false;
            }
        }

        private static string MapSchemeToWindowFocusHint(string scheme)
        {
            if (string.IsNullOrEmpty(scheme)) return null;
            switch (scheme.ToLowerInvariant())
            {
                case "spotify": return "spotify";
                case "ms-settings": return "settings";
                case "tradingview": return "tradingview";
                case "figma": return "figma";
                case "whatsapp": return "whatsapp";
                case "tg": return "telegram";
                case "discord": return "discord";
                case "msteams": return "teams";
                case "calculator":
                case "ms-calculator": return "calculator";
                case "ms-clock": return "clock";
                case "ms-todo": return "to do";
                case "msnweather":
                case "bingweather": return "weather";
                case "ms-photos": return "photos";
                case "ms-media-player": return "media player";
                case "ms-windows-store": return "microsoft store";
                default: return null;
            }
        }

        internal static bool DispatchAllowedUri(string rawUri, string mode, out string error, out IntPtr focusedHwnd)
        {
            error = null;
            focusedHwnd = IntPtr.Zero;

            string normalized, scheme, idePath;
            int ideLine, ideCol;
            string status = ValidateAndNormalizeUri(rawUri, out normalized, out scheme, out idePath, out ideLine, out ideCol);
            if (status == null)
            {
                error = "open_invalid_url";
                return false;
            }
            if (status != "VALID_URI")
            {
                error = status;
                return false;
            }

            // Trap #2 Fix: Zero-prompt --reuse-window --goto for verified local IDE file URIs
            if (!string.IsNullOrEmpty(idePath))
            {
                string exeUsed;
                return LaunchIdeGotoZeroPrompt(scheme, idePath, ideLine, ideCol, mode, out exeUsed, out error);
            }

            try
            {
                var psi = new ProcessStartInfo(normalized);
                psi.UseShellExecute = true;
                using (Process p = Process.Start(psi)) { }

                // Trap #4 Fix: ForegroundLockTimeout 90ms retry for background URI IPC (e.g. spotify:search:...)
                if (mode != "background" && scheme != "ms-screenclip" && scheme != "ms-screensketch")
                {
                    string focusHint = MapSchemeToWindowFocusHint(scheme);
                    if (!string.IsNullOrEmpty(focusHint))
                    {
                        TryFocusAppAfterActivation(focusHint);
                        string mt;
                        focusedHwnd = SpacediveUiaProgram.BridgeFindExistingMatchingWindow(focusHint, out mt);
                    }
                }
                return true;
            }
            catch
            {
                error = "open_invalid_url";
                return false;
            }
        }

        private static JsonObj HandleAppDomain(string id, string action, string target, string target2, string value, int limit, string mode)
        {
            bool isDryRun = (mode == "dry-run" || mode == "guide");

            if (action == "catalog" || action == "list" || action == "search" || action == "status")
            {
                List<AppsFolderEntry> catalog = EnsureAppsCatalogLoaded();
                string q = (target ?? "").Trim().Trim('"');
                var results = new List<KeyValuePair<int, AppsFolderEntry>>();

                for (int i = 0; i < catalog.Count; i++)
                {
                    AppsFolderEntry e = catalog[i];
                    if (string.IsNullOrEmpty(q))
                    {
                        results.Add(new KeyValuePair<int, AppsFolderEntry>(50, e));
                    }
                    else
                    {
                        int sc = ScoreAppsFolderEntry(e, q);
                        if (sc > 0)
                            results.Add(new KeyValuePair<int, AppsFolderEntry>(sc, e));
                    }
                }

                if (!string.IsNullOrEmpty(q))
                {
                    results.Sort(delegate(KeyValuePair<int, AppsFolderEntry> a, KeyValuePair<int, AppsFolderEntry> b)
                    {
                        int c = b.Key.CompareTo(a.Key);
                        if (c != 0) return c;
                        return a.Value.Name.Length.CompareTo(b.Value.Name.Length);
                    });
                }

                int cap = Math.Min(limit, results.Count);
                var jsonApps = new List<object>(cap);
                for (int i = 0; i < cap; i++)
                {
                    AppsFolderEntry e = results[i].Value;
                    jsonApps.Add(new JsonObj()
                        .Add("name", e.Name)
                        .Add("aumid", e.Aumid)
                        .Add("host_env", (int)e.HostEnv)
                        .Add("packaged", e.IsPackaged)
                        .Add("score", results[i].Key));
                }

                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "app")
                    .Add("action", "catalog")
                    .Add("query", q)
                    .Add("catalog_count", catalog.Count)
                    .Add("count", jsonApps.Count)
                    .Add("cache_path", GetAppsCatalogCachePath())
                    .Add("apps", jsonApps);
            }

            if (action == "open_uri" || action == "uri" || action == "deeplink")
            {
                string rawUri = !string.IsNullOrEmpty(target) ? target : value;
                string norm, sch, idePath;
                int ideLine, ideCol;
                string st = ValidateAndNormalizeUri(rawUri, out norm, out sch, out idePath, out ideLine, out ideCol);
                if (st == null) return SpacediveUiaProgram.BridgeMakeError(id, "open_invalid_url");
                if (st != "VALID_URI") return SpacediveUiaProgram.BridgeMakeError(id, st);

                if (isDryRun)
                {
                    return SpacediveUiaProgram.BridgeMakeOk(id)
                        .Add("domain", "app")
                        .Add("action", "open_uri")
                        .Add("uri", rawUri)
                        .Add("normalized_uri", norm ?? rawUri)
                        .Add("scheme", sch ?? "")
                        .Add("rewritten_ide_goto", !string.IsNullOrEmpty(idePath))
                        .Add("opened", false)
                        .Add("dry_run", true);
                }

                string err;
                IntPtr fHwnd;
                if (!DispatchAllowedUri(rawUri, mode, out err, out fHwnd))
                    return SpacediveUiaProgram.BridgeMakeError(id, err ?? "open_invalid_url");

                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "app")
                    .Add("action", "open_uri")
                    .Add("uri", rawUri)
                    .Add("normalized_uri", norm ?? rawUri)
                    .Add("scheme", sch ?? "")
                    .Add("rewritten_ide_goto", !string.IsNullOrEmpty(idePath))
                    .Add("opened", true)
                    .Add("focused_hwnd", (long)fHwnd);
            }

            if (action == "ide_goto" || action == "goto")
            {
                if (string.IsNullOrEmpty(target))
                    return SpacediveUiaProgram.BridgeMakeError(id, "missing_target_path");

                string cleanPath = Environment.ExpandEnvironmentVariables(target.Trim().Trim('"'));
                int line = 0, col = 0;
                if (!string.IsNullOrEmpty(value))
                {
                    string[] lc = value.Trim().Split(':');
                    if (lc.Length >= 1) int.TryParse(lc[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out line);
                    if (lc.Length >= 2) int.TryParse(lc[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out col);
                }

                if (!IsFixedLocalPathExisting(cleanPath))
                    return SpacediveUiaProgram.BridgeMakeError(id, "ide_target_path_invalid");

                if (isDryRun)
                {
                    return SpacediveUiaProgram.BridgeMakeOk(id)
                        .Add("domain", "app")
                        .Add("action", "ide_goto")
                        .Add("ide", string.IsNullOrEmpty(target2) ? "code" : target2)
                        .Add("path", Path.GetFullPath(cleanPath))
                        .Add("line", line)
                        .Add("col", col)
                        .Add("launched", false)
                        .Add("dry_run", true);
                }

                string exeUsed, err;
                if (!LaunchIdeGotoZeroPrompt(target2, cleanPath, line, col, mode, out exeUsed, out err))
                    return SpacediveUiaProgram.BridgeMakeError(id, err ?? "ide_goto_failed");

                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "app")
                    .Add("action", "ide_goto")
                    .Add("ide", string.IsNullOrEmpty(target2) ? "code" : target2)
                    .Add("exe", exeUsed ?? "")
                    .Add("path", Path.GetFullPath(cleanPath))
                    .Add("line", line)
                    .Add("col", col)
                    .Add("launched", true);
            }

            if (action == "launch" || action == "open" || action == "activate")
            {
                string q = (target ?? "").Trim().Trim('"');
                if (string.IsNullOrEmpty(q))
                    return SpacediveUiaProgram.BridgeMakeError(id, "open_not_found");

                // Allow explicit allowlisted URIs passed to app.launch too
                string uriCheck = ValidateUriForUiaServer(q);
                if (uriCheck != null)
                {
                    return HandleAppDomain(id, "open_uri", q, target2, value, limit, mode);
                }

                if (SpacediveUiaProgram.IsRefusedOpenPath(q))
                    return SpacediveUiaProgram.BridgeMakeError(id, "open_path_refused");

                // Check existing running window first unless caller requested value="new"
                if (!string.Equals(value, "new", StringComparison.OrdinalIgnoreCase))
                {
                    string matchedTitle;
                    IntPtr existingHwnd = SpacediveUiaProgram.BridgeFindExistingMatchingWindow(q, out matchedTitle);
                    if (existingHwnd != IntPtr.Zero)
                    {
                        if (!isDryRun && mode != "background")
                            SpacediveUiaProgram.BridgeForceForegroundWindow(existingHwnd);
                        return SpacediveUiaProgram.BridgeMakeOk(id)
                            .Add("domain", "app")
                            .Add("action", "launch")
                            .Add("query", q)
                            .Add("resolved", matchedTitle)
                            .Add("switched", true)
                            .Add("hwnd", (long)existingHwnd)
                            .Add("dry_run", isDryRun);
                    }
                }

                // Prefer AppsFolder catalog entry (covers MSIX/UWP/Store/PWA + Win32!)
                AppsFolderEntry entry = LookupBestAppsFolderEntry(q);
                if (entry != null)
                {
                    if (isDryRun)
                    {
                        return SpacediveUiaProgram.BridgeMakeOk(id)
                            .Add("domain", "app")
                            .Add("action", "launch")
                            .Add("query", q)
                            .Add("name", entry.Name)
                            .Add("aumid", entry.Aumid)
                            .Add("packaged", entry.IsPackaged)
                            .Add("switched", false)
                            .Add("dry_run", true);
                    }

                    uint pid;
                    string actErr;
                    if (!ActivateAppsFolderEntry(entry, mode, out pid, out actErr))
                        return SpacediveUiaProgram.BridgeMakeError(id, actErr ?? "open_not_found");

                    return SpacediveUiaProgram.BridgeMakeOk(id)
                        .Add("domain", "app")
                        .Add("action", "launch")
                        .Add("query", q)
                        .Add("name", entry.Name)
                        .Add("aumid", entry.Aumid)
                        .Add("resolved", "shell:AppsFolder\\" + entry.Aumid)
                        .Add("packaged", entry.IsPackaged)
                        .Add("switched", false)
                        .Add("pid", (int)pid);
                }

                // Classic ResolveAppTarget fallback
                string classic = SpacediveUiaProgram.ResolveAppTarget(q);
                if (string.IsNullOrEmpty(classic))
                    return SpacediveUiaProgram.BridgeMakeError(id, "open_not_found");

                if (!isDryRun)
                {
                    try
                    {
                        var psi = new ProcessStartInfo(classic);
                        psi.UseShellExecute = true;
                        using (Process p = Process.Start(psi)) { }
                    }
                    catch
                    {
                        return SpacediveUiaProgram.BridgeMakeError(id, "open_not_found");
                    }
                }

                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "app")
                    .Add("action", "launch")
                    .Add("query", q)
                    .Add("resolved", classic)
                    .Add("switched", false)
                    .Add("dry_run", isDryRun);
            }

            return SpacediveUiaProgram.BridgeMakeError(id, "unknown_app_action: " + action);
        }

        // ==================================================================
        // DOMAIN 6: office (Zero-PIA OBJID_NATIVEOM + ComScope + 192 DPI Rect + UndoRing)
        // ZERO macros, ZERO Save/Close/Open, ZERO DDE/UNC/SSRF!
        // ==================================================================

        private sealed class VisibleOfficeWin
        {
            public string Kind; // "excel" | "word" | "powerpoint"
            public IntPtr TopHwnd;
            public string Title;
        }

        private sealed class OfficeUndoEntry
        {
            public string Kind;
            public string DocName;
            public string SheetName;
            public int SlideIndex;
            public int ShapeIndex;
            public string RangeAddress;
            public object PrevFormulaOrValue;
            public bool WasFormula;
            public int WordStart;
            public int WordEnd;
            public string PrevText;
        }

        private static readonly object OfficeUndoLock = new object();
        private static readonly List<OfficeUndoEntry> OfficeUndoRing = new List<OfficeUndoEntry>(16);

        private static string _cachedOfficeSummary = "";
        private static IntPtr _cachedOfficeHwnd = IntPtr.Zero;
        private static long _cachedOfficeGen = -1;
        private static long _cachedOfficeMs = 0;

        private static readonly Regex BlockedExcelFormulaFunctions = new Regex(
            @"\b(WEBSERVICE|FILTERXML|RTD|CALL|REGISTER|REGISTER\.ID|EXEC|FOPEN|FWRITE|FREAD|FCLOSE|SQL\.REQUEST|CUBESET|CUBEVALUE|CUBEMEMBER|PY|HYPERLINK|INFO|CELL|INDIRECT)\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex ValidA1RangeRegex = new Regex(
            @"^\$?[A-Za-z]{1,3}\$?[0-9]{1,7}(:\$?[A-Za-z]{1,3}\$?[0-9]{1,7})?$",
            RegexOptions.Compiled);

        private static void PushOfficeUndo(OfficeUndoEntry entry)
        {
            if (entry == null) return;
            lock (OfficeUndoLock)
            {
                if (OfficeUndoRing.Count >= 16)
                    OfficeUndoRing.RemoveAt(0);
                OfficeUndoRing.Add(entry);
            }
        }

        private static int GetOfficeUndoDepth()
        {
            lock (OfficeUndoLock)
            {
                return OfficeUndoRing.Count;
            }
        }

        internal static bool ValidateExcelFormula(string formula, out string blockReason)
        {
            blockReason = null;
            if (string.IsNullOrEmpty(formula) || formula[0] != '=')
            {
                blockReason = "not_a_formula";
                return false;
            }
            if (formula.Length > 1024)
            {
                blockReason = "formula_too_long";
                return false;
            }

            // Hard block DDE ('|'), UNC ('\\', '//'), external workbook refs ('[', ']'), URLs, and control chars
            if (formula.IndexOf('|') >= 0 ||
                formula.IndexOf(@"\\", StringComparison.Ordinal) >= 0 ||
                formula.IndexOf("//", StringComparison.Ordinal) >= 0 ||
                formula.IndexOf('[') >= 0 ||
                formula.IndexOf(']') >= 0 ||
                formula.IndexOf("http:", StringComparison.OrdinalIgnoreCase) >= 0 ||
                formula.IndexOf("https:", StringComparison.OrdinalIgnoreCase) >= 0 ||
                formula.IndexOf("file:", StringComparison.OrdinalIgnoreCase) >= 0 ||
                formula.IndexOf("ftp:", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                blockReason = "office_formula_blocked_dde_or_external";
                return false;
            }

            for (int i = 0; i < formula.Length; i++)
            {
                if (formula[i] < 0x20)
                {
                    blockReason = "office_formula_blocked_control_char";
                    return false;
                }
            }

            if (BlockedExcelFormulaFunctions.IsMatch(formula))
            {
                blockReason = "office_formula_blocked_function";
                return false;
            }

            // Require at least one function call or cell/math expression
            int parenDepth = 0;
            bool inQuotes = false;
            for (int i = 1; i < formula.Length; i++)
            {
                char c = formula[i];
                if (c == '"')
                {
                    inQuotes = !inQuotes;
                    continue;
                }
                if (!inQuotes)
                {
                    if (c == '(') parenDepth++;
                    else if (c == ')')
                    {
                        parenDepth--;
                        if (parenDepth < 0)
                        {
                            blockReason = "unbalanced_parentheses";
                            return false;
                        }
                    }
                }
            }
            if (inQuotes || parenDepth != 0)
            {
                blockReason = "unbalanced_formula_syntax";
                return false;
            }

            return true;
        }

        private static List<VisibleOfficeWin> FindVisibleOfficeWindowsFast(string filterKind)
        {
            var list = new List<VisibleOfficeWin>(4);
            IntPtr fg = SpacediveUiaProgram.BridgeGetRealForegroundWindow();

            Action<IntPtr> checkHwnd = delegate(IntPtr h)
            {
                if (h == IntPtr.Zero || !IsWindowVisible(h)) return;
                if (!IsIconic(h) && SpacediveUiaProgram.BridgeIsWindowCloaked(h)) return;
                string cls = SpacediveUiaProgram.BridgeGetWindowClass(h);
                string kind = null;
                if (cls == "XLMAIN") kind = "excel";
                else if (cls == "OpusApp") kind = "word";
                else if (cls == "PPTFrameClass") kind = "powerpoint";
                if (kind == null) return;
                if (!string.IsNullOrEmpty(filterKind) && !string.Equals(kind, filterKind, StringComparison.OrdinalIgnoreCase))
                    return;

                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i].TopHwnd == h) return;
                }
                var w = new VisibleOfficeWin();
                w.Kind = kind;
                w.TopHwnd = h;
                w.Title = SpacediveUiaProgram.BridgeGetWindowTitle(h);
                list.Add(w);
            };

            if (fg != IntPtr.Zero) checkHwnd(fg);
            EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                checkHwnd(hWnd);
                return true;
            }, IntPtr.Zero);

            return list;
        }

        private static IntPtr FindDescendantByClass(IntPtr parentHwnd, string targetClass)
        {
            IntPtr found = IntPtr.Zero;
            EnumChildWindows(parentHwnd, delegate(IntPtr child, IntPtr lParam)
            {
                string cls = SpacediveUiaProgram.BridgeGetWindowClass(child);
                if (string.Equals(cls, targetClass, StringComparison.Ordinal))
                {
                    found = child;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        private static object BindNativeObjectModel(ComScope scope, IntPtr childHwnd)
        {
            if (childHwnd == IntPtr.Zero) return null;
            Guid iid = IID_IDispatch;
            object disp;
            int hr = AccessibleObjectFromWindow(childHwnd, OBJID_NATIVEOM, ref iid, out disp);
            if (hr == 0 && disp != null)
            {
                return scope.Track(disp);
            }
            return null;
        }

        private static bool IsOfficeBusyComException(Exception ex)
        {
            COMException cex = ex as COMException;
            if (cex == null && ex is TargetInvocationException)
                cex = ex.InnerException as COMException;
            if (cex == null) return false;
            int hr = cex.ErrorCode;
            // 0x800AC472 = VBA_E_IGNORE (Excel F2 cell-edit mode / modal), 0x80010001 = RPC_E_CALL_REJECTED
            return hr == unchecked((int)0x800AC472) || hr == unchecked((int)0x80010001);
        }

        private static uint GetWindowDpiSafe(IntPtr hwnd)
        {
            if (hwnd != IntPtr.Zero)
            {
                try
                {
                    uint dpi = GetDpiForWindow(hwnd);
                    if (dpi >= 72 && dpi <= 576) return dpi;
                }
                catch { }
            }
            return 192u;
        }

        private static JsonObj MakeRectPhysJson(int x, int y, int w, int h, IntPtr clampHwnd)
        {
            int cw = Math.Max(16, w);
            int ch = Math.Max(16, h);
            int cx = x;
            int cy = y;

            if (clampHwnd != IntPtr.Zero)
            {
                OsRect wr;
                if (GetWindowRect(clampHwnd, out wr) && wr.Right > wr.Left && wr.Bottom > wr.Top)
                {
                    if (cx < wr.Left) cx = wr.Left;
                    if (cy < wr.Top) cy = wr.Top;
                    if (cx + cw > wr.Right) cw = Math.Max(16, wr.Right - cx);
                    if (cy + ch > wr.Bottom) ch = Math.Max(16, wr.Bottom - cy);
                }
            }

            return new JsonObj()
                .Add("x", cx)
                .Add("y", cy)
                .Add("w", cw)
                .Add("h", ch)
                .Add("cx", cx + cw / 2)
                .Add("cy", cy + ch / 2);
        }

        private static JsonObj ComputeExcelRangeScreenRect(ComScope scope, object excelWin, object rangeObj, IntPtr excel7Hwnd)
        {
            try
            {
                uint dpi = GetWindowDpiSafe(excel7Hwnd);
                double zoom = 100.0;
                try { zoom = Convert.ToDouble(scope.Get(excelWin, "Zoom"), CultureInfo.InvariantCulture); } catch { }
                if (zoom <= 10.0) zoom = 100.0;

                double ptToPx = (dpi / 72.0) * (zoom / 100.0);
                object activePane = scope.Get(excelWin, "ActivePane");
                object visRange = scope.Get(activePane, "VisibleRange");
                int originX = Convert.ToInt32(scope.Call(activePane, "PointsToScreenPixelsX", 0), CultureInfo.InvariantCulture);
                int originY = Convert.ToInt32(scope.Call(activePane, "PointsToScreenPixelsY", 0), CultureInfo.InvariantCulture);

                double rLeft = Convert.ToDouble(scope.Get(rangeObj, "Left"), CultureInfo.InvariantCulture);
                double rTop = Convert.ToDouble(scope.Get(rangeObj, "Top"), CultureInfo.InvariantCulture);
                double rWidth = Convert.ToDouble(scope.Get(rangeObj, "Width"), CultureInfo.InvariantCulture);
                double rHeight = Convert.ToDouble(scope.Get(rangeObj, "Height"), CultureInfo.InvariantCulture);
                double vLeft = Convert.ToDouble(scope.Get(visRange, "Left"), CultureInfo.InvariantCulture);
                double vTop = Convert.ToDouble(scope.Get(visRange, "Top"), CultureInfo.InvariantCulture);

                int screenX = originX + (int)Math.Round((rLeft - vLeft) * ptToPx);
                int screenY = originY + (int)Math.Round((rTop - vTop) * ptToPx);
                int screenW = Math.Max(16, (int)Math.Round(rWidth * ptToPx));
                int screenH = Math.Max(16, (int)Math.Round(rHeight * ptToPx));
                return MakeRectPhysJson(screenX, screenY, screenW, screenH, excel7Hwnd);
            }
            catch
            {
                OsRect wr;
                if (GetWindowRect(excel7Hwnd, out wr))
                    return MakeRectPhysJson(wr.Left + 40, wr.Top + 40, 120, 36, excel7Hwnd);
                return MakeRectPhysJson(200, 200, 120, 36, IntPtr.Zero);
            }
        }

        private static bool HasNonEmptyExcelValue(object val)
        {
            if (val == null) return false;
            Array arr = val as Array;
            if (arr != null && arr.Rank == 2)
            {
                int r0 = arr.GetLowerBound(0), r1 = arr.GetUpperBound(0);
                int c0 = arr.GetLowerBound(1), c1 = arr.GetUpperBound(1);
                for (int r = r0; r <= r1; r++)
                {
                    for (int c = c0; c <= c1; c++)
                    {
                        object cell = arr.GetValue(r, c);
                        if (cell != null && Convert.ToString(cell, CultureInfo.InvariantCulture).Length > 0)
                            return true;
                    }
                }
                return false;
            }
            return Convert.ToString(val, CultureInfo.InvariantCulture).Length > 0;
        }

        private static List<object> Convert2DComValueToRows(object val, out int rowCount, out int colCount)
        {
            var rows = new List<object>();
            Array arr = val as Array;
            if (arr != null && arr.Rank == 2)
            {
                int r0 = arr.GetLowerBound(0), r1 = arr.GetUpperBound(0);
                int c0 = arr.GetLowerBound(1), c1 = arr.GetUpperBound(1);
                rowCount = Math.Max(0, r1 - r0 + 1);
                colCount = Math.Max(0, c1 - c0 + 1);
                for (int r = r0; r <= r1; r++)
                {
                    var row = new List<object>(colCount);
                    for (int c = c0; c <= c1; c++)
                    {
                        object v = arr.GetValue(r, c);
                        if (v == null || v is bool || v is int || v is long || v is double || v is float || v is string)
                            row.Add(v);
                        else
                            row.Add(Convert.ToString(v, CultureInfo.InvariantCulture));
                    }
                    rows.Add(row);
                }
                return rows;
            }

            rowCount = 1;
            colCount = 1;
            var singleRow = new List<object>(1);
            if (val == null || val is bool || val is int || val is long || val is double || val is float || val is string)
                singleRow.Add(val);
            else
                singleRow.Add(Convert.ToString(val, CultureInfo.InvariantCulture));
            rows.Add(singleRow);
            return rows;
        }

        private static object SliceExcelRangeBounded(ComScope scope, object ws, object rawRange, int maxRows, int maxCols)
        {
            object used = scope.Get(ws, "UsedRange");
            int rStart = Convert.ToInt32(scope.Get(rawRange, "Row"), CultureInfo.InvariantCulture);
            int cStart = Convert.ToInt32(scope.Get(rawRange, "Column"), CultureInfo.InvariantCulture);
            int rCount = Convert.ToInt32(scope.Get(scope.Get(rawRange, "Rows"), "Count"), CultureInfo.InvariantCulture);
            int cCount = Convert.ToInt32(scope.Get(scope.Get(rawRange, "Columns"), "Count"), CultureInfo.InvariantCulture);

            if (used != null && (rCount > maxRows || cCount > maxCols))
            {
                int uRow = Convert.ToInt32(scope.Get(used, "Row"), CultureInfo.InvariantCulture);
                int uCol = Convert.ToInt32(scope.Get(used, "Column"), CultureInfo.InvariantCulture);
                int uRows = Convert.ToInt32(scope.Get(scope.Get(used, "Rows"), "Count"), CultureInfo.InvariantCulture);
                int uCols = Convert.ToInt32(scope.Get(scope.Get(used, "Columns"), "Count"), CultureInfo.InvariantCulture);
                int uEndRow = uRow + Math.Max(1, uRows) - 1;
                int uEndCol = uCol + Math.Max(1, uCols) - 1;

                int rEnd = Math.Min(rStart + rCount - 1, uEndRow);
                int cEnd = Math.Min(cStart + cCount - 1, uEndCol);
                if (rEnd >= rStart) rCount = rEnd - rStart + 1;
                if (cEnd >= cStart) cCount = cEnd - cStart + 1;
            }

            rCount = Math.Max(1, Math.Min(maxRows, rCount));
            cCount = Math.Max(1, Math.Min(maxCols, cCount));

            object cellsProp = scope.Get(ws, "Cells");
            object c1 = scope.Get(cellsProp, "Item", rStart, cStart);
            object c2 = scope.Get(cellsProp, "Item", rStart + rCount - 1, cStart + cCount - 1);
            return scope.Get(ws, "Range", c1, c2);
        }

        private static object BindPowerPointWindowOrApp(ComScope scope, IntPtr pptTopHwnd, out IntPtr childCanvasHwnd, out object pptWinOut)
        {
            pptWinOut = null;
            childCanvasHwnd = FindDescendantByClass(pptTopHwnd, "mdiClass");
            if (childCanvasHwnd == IntPtr.Zero)
                childCanvasHwnd = FindDescendantByClass(pptTopHwnd, "paneClassDC");

            if (childCanvasHwnd != IntPtr.Zero)
            {
                object om = BindNativeObjectModel(scope, childCanvasHwnd);
                if (om != null)
                {
                    try
                    {
                        object app = scope.Get(om, "Application");
                        pptWinOut = om;
                        if (app != null) return app;
                    }
                    catch { }
                }
            }

            // Safe fallback ONLY when visible PPTFrameClass HWND was ALREADY confirmed on screen!
            Guid clsid = CLSID_PowerPointApp;
            object unk;
            if (GetActiveObject(ref clsid, IntPtr.Zero, out unk) == 0 && unk != null)
            {
                scope.Track(unk);
                try
                {
                    object wins = scope.Get(unk, "Windows");
                    int wCount = (wins != null) ? Convert.ToInt32(scope.Get(wins, "Count"), CultureInfo.InvariantCulture) : 0;
                    if (wCount > 0)
                    {
                        pptWinOut = scope.Get(unk, "ActiveWindow");
                        return unk;
                    }
                }
                catch { }
            }
            return null;
        }

        private static JsonObj ReadFastOfficeContextSummary()
        {
            List<VisibleOfficeWin> vis = FindVisibleOfficeWindowsFast(null);
            if (vis.Count == 0)
            {
                return new JsonObj()
                    .Add("open", false)
                    .Add("running", false)
                    .Add("active_app", "")
                    .Add("app", "")
                    .Add("summary", "");
            }

            VisibleOfficeWin top = vis[0];
            long gen = SpacediveUiaProgram.BridgeUiGen();
            long now = SpacediveUiaProgram.BridgeNowMs();

            if (_cachedOfficeHwnd == top.TopHwnd && (_cachedOfficeGen == gen || (now - _cachedOfficeMs) < 800) && !string.IsNullOrEmpty(_cachedOfficeSummary))
            {
                return new JsonObj()
                    .Add("open", true)
                    .Add("running", true)
                    .Add("active_app", top.Kind)
                    .Add("app", top.Kind)
                    .Add("summary", _cachedOfficeSummary);
            }

            string summary = top.Kind + ": " + top.Title;
            try
            {
                using (var scope = new ComScope())
                {
                    if (top.Kind == "excel")
                    {
                        IntPtr ex7 = FindDescendantByClass(top.TopHwnd, "EXCEL7");
                        object exWin = BindNativeObjectModel(scope, ex7);
                        if (exWin != null)
                        {
                            object app = scope.Get(exWin, "Application");
                            object wb = scope.Get(app, "ActiveWorkbook");
                            object ws = scope.Get(exWin, "ActiveSheet");
                            object sel = null;
                            try { sel = scope.Get(exWin, "RangeSelection"); } catch { }
                            if (sel == null) { try { sel = scope.Get(exWin, "ActiveCell"); } catch { } }
                            string wbName = (wb != null) ? Convert.ToString(scope.Get(wb, "Name"), CultureInfo.InvariantCulture) : "";
                            string wsName = (ws != null) ? Convert.ToString(scope.Get(ws, "Name"), CultureInfo.InvariantCulture) : "";
                            string addr = (sel != null) ? Convert.ToString(scope.Get(sel, "Address", false, false), CultureInfo.InvariantCulture) : "";
                            summary = string.Format(CultureInfo.InvariantCulture, "Excel: {0}!{1} [{2}]", wbName, wsName, addr);
                        }
                    }
                    else if (top.Kind == "word")
                    {
                        IntPtr wwg = FindDescendantByClass(top.TopHwnd, "_WwG");
                        object wWin = BindNativeObjectModel(scope, wwg);
                        if (wWin != null)
                        {
                            object doc = scope.Get(wWin, "Document");
                            object sel = scope.Get(wWin, "Selection");
                            string dName = (doc != null) ? Convert.ToString(scope.Get(doc, "Name"), CultureInfo.InvariantCulture) : "";
                            string sTxt = (sel != null) ? (Convert.ToString(scope.Get(sel, "Text"), CultureInfo.InvariantCulture) ?? "").Trim() : "";
                            if (sTxt.Length > 48) sTxt = sTxt.Substring(0, 48) + "...";
                            summary = string.IsNullOrEmpty(sTxt) ? ("Word: " + dName) : ("Word: " + dName + " [" + sTxt + "]");
                        }
                    }
                    else if (top.Kind == "powerpoint")
                    {
                        IntPtr canvas;
                        object pWin;
                        object app = BindPowerPointWindowOrApp(scope, top.TopHwnd, out canvas, out pWin);
                        if (app != null)
                        {
                            object pres = scope.Get(app, "ActivePresentation");
                            string pName = (pres != null) ? Convert.ToString(scope.Get(pres, "Name"), CultureInfo.InvariantCulture) : top.Title;
                            int slideIdx = 1;
                            try
                            {
                                object view = scope.Get(pWin, "View");
                                object slide = scope.Get(view, "Slide");
                                slideIdx = Convert.ToInt32(scope.Get(slide, "SlideIndex"), CultureInfo.InvariantCulture);
                            }
                            catch { }
                            summary = string.Format(CultureInfo.InvariantCulture, "PowerPoint: {0} (Slide {1})", pName, slideIdx);
                        }
                    }
                }
            }
            catch { }

            _cachedOfficeHwnd = top.TopHwnd;
            _cachedOfficeGen = gen;
            _cachedOfficeMs = now;
            _cachedOfficeSummary = summary;

            return new JsonObj()
                .Add("open", true)
                .Add("running", true)
                .Add("active_app", top.Kind)
                .Add("app", top.Kind)
                .Add("summary", summary);
        }

        private static JsonObj HandleOfficeDomain(string id, string action, string target, string target2, string value, int limit, string mode)
        {
            bool isDryRun = (mode == "dry-run" || mode == "guide");
            string filterApp = null;
            if (string.Equals(target2, "excel", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(target2, "word", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(target2, "powerpoint", StringComparison.OrdinalIgnoreCase))
            {
                filterApp = target2.ToLowerInvariant();
            }

            // MANDATORY <0.01ms Visible-HWND Gate (#55 / #60): 0 ROT wakeups when no Office window is visible!
            List<VisibleOfficeWin> visWins = FindVisibleOfficeWindowsFast(filterApp);
            if (visWins.Count == 0)
            {
                if (action == "status")
                {
                    return SpacediveUiaProgram.BridgeMakeOk(id)
                        .Add("domain", "office")
                        .Add("action", "status")
                        .Add("open", false)
                        .Add("running", false)
                        .Add("active_app", "")
                        .Add("summary", "")
                        .Add("undo_available", GetOfficeUndoDepth())
                        .Add("windows", new List<object>(0));
                }
                return SpacediveUiaProgram.BridgeMakeError(id, "office_not_open");
            }

            VisibleOfficeWin activeWin = visWins[0];
            if (action == "status")
            {
                var winJson = new List<object>(visWins.Count);
                for (int i = 0; i < visWins.Count; i++)
                {
                    winJson.Add(new JsonObj()
                        .Add("app", visWins[i].Kind)
                        .Add("hwnd", (long)visWins[i].TopHwnd)
                        .Add("title", visWins[i].Title));
                }
                JsonObj fast = ReadFastOfficeContextSummary();
                string sum = "";
                for (int i = 0; i < fast.Fields.Count; i++)
                {
                    if (fast.Fields[i].Key == "summary") sum = Convert.ToString(fast.Fields[i].Value, CultureInfo.InvariantCulture);
                }
                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "office")
                    .Add("action", "status")
                    .Add("open", true)
                    .Add("running", true)
                    .Add("active_app", activeWin.Kind)
                    .Add("hwnd", (long)activeWin.TopHwnd)
                    .Add("title", activeWin.Title)
                    .Add("summary", sum)
                    .Add("undo_available", GetOfficeUndoDepth())
                    .Add("windows", winJson);
            }

            try
            {
                using (var scope = new ComScope())
                {
                    if (activeWin.Kind == "excel")
                        return ExecuteExcelOfficeOp(id, scope, activeWin, action, target, target2, value, limit, isDryRun);
                    if (activeWin.Kind == "word")
                        return ExecuteWordOfficeOp(id, scope, activeWin, action, target, value, limit, isDryRun);
                    if (activeWin.Kind == "powerpoint")
                        return ExecutePowerPointOfficeOp(id, scope, activeWin, action, target, target2, value, limit, isDryRun);
                }
            }
            catch (Exception ex)
            {
                if (IsOfficeBusyComException(ex))
                    return SpacediveUiaProgram.BridgeMakeError(id, "office_busy_editing");
                Exception inner = (ex is TargetInvocationException && ex.InnerException != null) ? ex.InnerException : ex;
                return SpacediveUiaProgram.BridgeMakeError(id, "office_com_error: " + inner.Message);
            }

            return SpacediveUiaProgram.BridgeMakeError(id, "unknown_office_action: " + action);
        }

        private static JsonObj ExecuteExcelOfficeOp(
            string id,
            ComScope scope,
            VisibleOfficeWin winInfo,
            string action,
            string target,
            string target2,
            string value,
            int limit,
            bool isDryRun)
        {
            IntPtr excel7 = FindDescendantByClass(winInfo.TopHwnd, "EXCEL7");
            object excelWin = BindNativeObjectModel(scope, excel7);
            if (excelWin == null)
                return SpacediveUiaProgram.BridgeMakeError(id, "excel_nativeom_unavailable");

            object app = scope.Get(excelWin, "Application");
            object wb = scope.Get(app, "ActiveWorkbook");
            if (wb == null)
                return SpacediveUiaProgram.BridgeMakeError(id, "excel_no_active_workbook");

            string wbName = Convert.ToString(scope.Get(wb, "Name"), CultureInfo.InvariantCulture) ?? "";
            bool readOnly = Convert.ToBoolean(scope.Get(wb, "ReadOnly"), CultureInfo.InvariantCulture);
            bool saved = Convert.ToBoolean(scope.Get(wb, "Saved"), CultureInfo.InvariantCulture);

            object ws = null;
            if (!string.IsNullOrEmpty(target2) &&
                !string.Equals(target2, "excel", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(target2, "plain", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(target2, "text", StringComparison.OrdinalIgnoreCase))
            {
                object sheets = scope.Get(wb, "Worksheets");
                ws = scope.Get(sheets, "Item", target2);
            }
            else
            {
                ws = scope.Get(excelWin, "ActiveSheet");
            }
            if (ws == null)
                return SpacediveUiaProgram.BridgeMakeError(id, "excel_sheet_not_found");

            string wsName = Convert.ToString(scope.Get(ws, "Name"), CultureInfo.InvariantCulture) ?? "";

            if (action == "undo")
            {
                OfficeUndoEntry undoItem = null;
                lock (OfficeUndoLock)
                {
                    for (int i = OfficeUndoRing.Count - 1; i >= 0; i--)
                    {
                        if (OfficeUndoRing[i].Kind == "excel")
                        {
                            undoItem = OfficeUndoRing[i];
                            OfficeUndoRing.RemoveAt(i);
                            break;
                        }
                    }
                }
                if (undoItem == null)
                    return SpacediveUiaProgram.BridgeMakeError(id, "office_undo_empty");

                object uSheet = string.Equals(undoItem.SheetName, wsName, StringComparison.OrdinalIgnoreCase)
                    ? ws
                    : scope.Get(scope.Get(wb, "Worksheets"), "Item", undoItem.SheetName);
                object uRange = scope.Get(uSheet, "Range", undoItem.RangeAddress);
                if (!isDryRun)
                {
                    if (undoItem.WasFormula)
                        scope.Set(uRange, "Formula", undoItem.PrevFormulaOrValue);
                    else
                        scope.Set(uRange, "Value2", undoItem.PrevFormulaOrValue);
                }
                JsonObj rPhys = ComputeExcelRangeScreenRect(scope, excelWin, uRange, excel7);
                _cachedOfficeSummary = "";
                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "office")
                    .Add("action", "undo")
                    .Add("app", "excel")
                    .Add("name", wbName)
                    .Add("sheet", undoItem.SheetName)
                    .Add("target", undoItem.RangeAddress)
                    .Add("restored", !isDryRun)
                    .Add("undo_depth", GetOfficeUndoDepth())
                    .Add("rect_phys", rPhys);
            }

            string tNorm = (target ?? "").Trim();
            object rawRange = null;
            if (string.IsNullOrEmpty(tNorm) || string.Equals(tNorm, "selection", StringComparison.OrdinalIgnoreCase))
            {
                try { rawRange = scope.Get(excelWin, "RangeSelection"); } catch { }
                if (rawRange == null) rawRange = scope.Get(excelWin, "ActiveCell");
            }
            else if (string.Equals(tNorm, "used_range", StringComparison.OrdinalIgnoreCase) || string.Equals(tNorm, "outline", StringComparison.OrdinalIgnoreCase))
            {
                rawRange = scope.Get(ws, "UsedRange");
            }
            else
            {
                if (!ValidA1RangeRegex.IsMatch(tNorm))
                    return SpacediveUiaProgram.BridgeMakeError(id, "invalid_excel_range_address");
                rawRange = scope.Get(ws, "Range", tNorm);
            }

            if (rawRange == null)
                return SpacediveUiaProgram.BridgeMakeError(id, "excel_range_unavailable");

            if (action == "read")
            {
                int maxRows = (limit > 50) ? Math.Min(200, limit) : 50;
                int maxCols = (limit > 50) ? 52 : 26;
                object sliced = SliceExcelRangeBounded(scope, ws, rawRange, maxRows, maxCols);
                string addr = Convert.ToString(scope.Get(sliced, "Address", false, false), CultureInfo.InvariantCulture) ?? "";
                object activeCell = null;
                try { activeCell = scope.Get(excelWin, "ActiveCell"); } catch { }
                string activeAddr = (activeCell != null)
                    ? (Convert.ToString(scope.Get(activeCell, "Address", false, false), CultureInfo.InvariantCulture) ?? "")
                    : addr;

                object val2 = scope.Get(sliced, "Value2");
                object form = scope.Get(sliced, "Formula");
                int rCount, cCount, fRows, fCols;
                List<object> valRows = Convert2DComValueToRows(val2, out rCount, out cCount);
                List<object> formRows = Convert2DComValueToRows(form, out fRows, out fCols);

                var sheetNames = new List<object>();
                try
                {
                    object sheets = scope.Get(wb, "Worksheets");
                    int sc = Convert.ToInt32(scope.Get(sheets, "Count"), CultureInfo.InvariantCulture);
                    for (int i = 1; i <= sc && i <= 32; i++)
                    {
                        object sh = scope.Get(sheets, "Item", i);
                        sheetNames.Add(Convert.ToString(scope.Get(sh, "Name"), CultureInfo.InvariantCulture) ?? "");
                    }
                }
                catch { }

                JsonObj rPhys = ComputeExcelRangeScreenRect(scope, excelWin, sliced, excel7);
                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "office")
                    .Add("action", "read")
                    .Add("app", "excel")
                    .Add("name", wbName)
                    .Add("read_only", readOnly)
                    .Add("saved", saved)
                    .Add("sheet", wsName)
                    .Add("sheets", sheetNames)
                    .Add("active_cell", activeAddr)
                    .Add("address", addr)
                    .Add("rows", rCount)
                    .Add("cols", cCount)
                    .Add("values", valRows)
                    .Add("formulas", formRows)
                    .Add("rect_phys", rPhys);
            }

            if (action == "write")
            {
                // Cap write range to max 500 cells (<= 500x52)
                object sliced = SliceExcelRangeBounded(scope, ws, rawRange, 100, 26);
                int rCnt = Convert.ToInt32(scope.Get(scope.Get(sliced, "Rows"), "Count"), CultureInfo.InvariantCulture);
                int cCnt = Convert.ToInt32(scope.Get(scope.Get(sliced, "Columns"), "Count"), CultureInfo.InvariantCulture);
                if (rCnt * cCnt > 500)
                    return SpacediveUiaProgram.BridgeMakeError(id, "excel_write_exceeds_500_cell_cap");

                string addr = Convert.ToString(scope.Get(sliced, "Address", false, false), CultureInfo.InvariantCulture) ?? "";
                object prevVal = scope.Get(sliced, "Value2");
                object prevForm = scope.Get(sliced, "Formula");
                bool prevNonEmpty = HasNonEmptyExcelValue(prevVal);

                bool forcePlain = string.Equals(target2, "plain", StringComparison.OrdinalIgnoreCase) ||
                                  string.Equals(target2, "text", StringComparison.OrdinalIgnoreCase);
                string rawVal = value ?? "";
                bool writeAsFormula = false;
                bool escapedPlain = false;
                object typedPayload = rawVal;

                if (!forcePlain && rawVal.StartsWith("=", StringComparison.Ordinal))
                {
                    string blockReason;
                    if (!ValidateExcelFormula(rawVal, out blockReason))
                    {
                        if (blockReason != null && blockReason.StartsWith("office_formula_blocked", StringComparison.Ordinal))
                            return SpacediveUiaProgram.BridgeMakeError(id, blockReason);
                        // Non-formula string starting with '=' (e.g. "== Title =="): escape as plain text
                        typedPayload = "'" + rawVal;
                        escapedPlain = true;
                    }
                    else
                    {
                        writeAsFormula = true;
                        typedPayload = rawVal;
                    }
                }
                else
                {
                    double numVal;
                    if (!string.IsNullOrEmpty(rawVal) &&
                        double.TryParse(rawVal, NumberStyles.Float, CultureInfo.InvariantCulture, out numVal))
                    {
                        typedPayload = numVal;
                    }
                    else if (!string.IsNullOrEmpty(rawVal) &&
                             (rawVal[0] == '=' || rawVal[0] == '+' || rawVal[0] == '-' || rawVal[0] == '@'))
                    {
                        typedPayload = "'" + rawVal;
                        escapedPlain = true;
                    }
                }

                if (!isDryRun)
                {
                    var undo = new OfficeUndoEntry();
                    undo.Kind = "excel";
                    undo.DocName = wbName;
                    undo.SheetName = wsName;
                    undo.RangeAddress = addr;
                    undo.PrevFormulaOrValue = prevForm ?? prevVal;
                    undo.WasFormula = (prevForm != null);
                    PushOfficeUndo(undo);

                    if (writeAsFormula)
                        scope.Set(sliced, "Formula", typedPayload);
                    else
                        scope.Set(sliced, "Value2", typedPayload);

                    try
                    {
                        object activePane = scope.Get(excelWin, "ActivePane");
                        int sl = (int)Math.Round(Convert.ToDouble(scope.Get(sliced, "Left"), CultureInfo.InvariantCulture));
                        int st = (int)Math.Round(Convert.ToDouble(scope.Get(sliced, "Top"), CultureInfo.InvariantCulture));
                        int sw = Math.Max(20, (int)Math.Round(Convert.ToDouble(scope.Get(sliced, "Width"), CultureInfo.InvariantCulture)));
                        int sh = Math.Max(16, (int)Math.Round(Convert.ToDouble(scope.Get(sliced, "Height"), CultureInfo.InvariantCulture)));
                        scope.Call(activePane, "ScrollIntoView", sl, st, sw, sh);
                    }
                    catch { }
                    _cachedOfficeSummary = "";
                }

                JsonObj rPhys = ComputeExcelRangeScreenRect(scope, excelWin, sliced, excel7);
                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "office")
                    .Add("action", "write")
                    .Add("app", "excel")
                    .Add("name", wbName)
                    .Add("sheet", wsName)
                    .Add("target", addr)
                    .Add("address", addr)
                    .Add("written", !isDryRun)
                    .Add("dry_run", isDryRun)
                    .Add("prev_non_empty", prevNonEmpty)
                    .Add("is_formula", writeAsFormula)
                    .Add("escaped_plain", escapedPlain)
                    .Add("undo_depth", GetOfficeUndoDepth())
                    .Add("rect_phys", rPhys);
            }

            return SpacediveUiaProgram.BridgeMakeError(id, "unknown_excel_action: " + action);
        }

        private static JsonObj ComputeWordRangeScreenRect(ComScope scope, object wordWin, object rangeObj, IntPtr wwgHwnd)
        {
            try
            {
                object[] args = new object[] { 0, 0, 0, 0, rangeObj };
                var pmod = new ParameterModifier(5);
                pmod[0] = true;
                pmod[1] = true;
                pmod[2] = true;
                pmod[3] = true;
                pmod[4] = false;
                scope.InvokeOut(wordWin, "GetPoint", args, new ParameterModifier[] { pmod });
                int x = Convert.ToInt32(args[0], CultureInfo.InvariantCulture);
                int y = Convert.ToInt32(args[1], CultureInfo.InvariantCulture);
                int w = Math.Max(24, Convert.ToInt32(args[2], CultureInfo.InvariantCulture));
                int h = Math.Max(20, Convert.ToInt32(args[3], CultureInfo.InvariantCulture));
                return MakeRectPhysJson(x, y, w, h, wwgHwnd);
            }
            catch
            {
                OsRect wr;
                if (GetWindowRect(wwgHwnd, out wr))
                    return MakeRectPhysJson(wr.Left + 60, wr.Top + 60, 160, 28, wwgHwnd);
                return MakeRectPhysJson(240, 240, 160, 28, IntPtr.Zero);
            }
        }

        private static JsonObj ExecuteWordOfficeOp(
            string id,
            ComScope scope,
            VisibleOfficeWin winInfo,
            string action,
            string target,
            string value,
            int limit,
            bool isDryRun)
        {
            IntPtr wwg = FindDescendantByClass(winInfo.TopHwnd, "_WwG");
            object wordWin = BindNativeObjectModel(scope, wwg);
            if (wordWin == null)
                return SpacediveUiaProgram.BridgeMakeError(id, "word_nativeom_unavailable");

            object app = scope.Get(wordWin, "Application");
            object doc = scope.Get(wordWin, "Document");
            if (doc == null)
                return SpacediveUiaProgram.BridgeMakeError(id, "word_no_active_document");

            string docName = Convert.ToString(scope.Get(doc, "Name"), CultureInfo.InvariantCulture) ?? "";
            bool readOnly = Convert.ToBoolean(scope.Get(doc, "ReadOnly"), CultureInfo.InvariantCulture);
            bool saved = Convert.ToBoolean(scope.Get(doc, "Saved"), CultureInfo.InvariantCulture);
            object sel = scope.Get(wordWin, "Selection");
            object selRange = scope.Get(sel, "Range");

            if (action == "undo")
            {
                OfficeUndoEntry undoItem = null;
                lock (OfficeUndoLock)
                {
                    for (int i = OfficeUndoRing.Count - 1; i >= 0; i--)
                    {
                        if (OfficeUndoRing[i].Kind == "word")
                        {
                            undoItem = OfficeUndoRing[i];
                            OfficeUndoRing.RemoveAt(i);
                            break;
                        }
                    }
                }
                if (undoItem == null)
                    return SpacediveUiaProgram.BridgeMakeError(id, "office_undo_empty");

                object uRange = scope.Call(doc, "Range", undoItem.WordStart, undoItem.WordEnd);
                if (!isDryRun)
                {
                    scope.Set(uRange, "Text", undoItem.PrevText ?? "");
                }
                JsonObj rPhys = ComputeWordRangeScreenRect(scope, wordWin, uRange, wwg);
                _cachedOfficeSummary = "";
                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "office")
                    .Add("action", "undo")
                    .Add("app", "word")
                    .Add("name", docName)
                    .Add("restored", !isDryRun)
                    .Add("undo_depth", GetOfficeUndoDepth())
                    .Add("rect_phys", rPhys);
            }

            if (action == "read")
            {
                string selText = (Convert.ToString(scope.Get(sel, "Text"), CultureInfo.InvariantCulture) ?? "");
                if (selText.Length > 4000) selText = selText.Substring(0, 4000);

                int wordCount = 0;
                int paraCount = 0;
                try { wordCount = Convert.ToInt32(scope.Get(scope.Get(doc, "Words"), "Count"), CultureInfo.InvariantCulture); } catch { }
                var outline = new List<object>();
                try
                {
                    object paras = scope.Get(doc, "Paragraphs");
                    paraCount = Convert.ToInt32(scope.Get(paras, "Count"), CultureInfo.InvariantCulture);
                    int cap = Math.Min(paraCount, Math.Min(60, Math.Max(10, limit)));
                    for (int i = 1; i <= cap; i++)
                    {
                        object p = scope.Call(paras, "Item", i);
                        object pr = scope.Get(p, "Range");
                        string pt = (Convert.ToString(scope.Get(pr, "Text"), CultureInfo.InvariantCulture) ?? "").Trim();
                        if (pt.Length > 0)
                        {
                            if (pt.Length > 160) pt = pt.Substring(0, 160) + "...";
                            outline.Add(pt);
                        }
                    }
                }
                catch { }

                JsonObj rPhys = ComputeWordRangeScreenRect(scope, wordWin, selRange, wwg);
                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "office")
                    .Add("action", "read")
                    .Add("app", "word")
                    .Add("name", docName)
                    .Add("read_only", readOnly)
                    .Add("saved", saved)
                    .Add("word_count", wordCount)
                    .Add("paragraph_count", paraCount)
                    .Add("text", selText)
                    .Add("outline", outline)
                    .Add("rect_phys", rPhys);
            }

            if (action == "write")
            {
                int startPos = Convert.ToInt32(scope.Get(selRange, "Start"), CultureInfo.InvariantCulture);
                int endPos = Convert.ToInt32(scope.Get(selRange, "End"), CultureInfo.InvariantCulture);
                string prevTxt = Convert.ToString(scope.Get(selRange, "Text"), CultureInfo.InvariantCulture) ?? "";
                string modeTarget = (target ?? "").Trim().ToLowerInvariant();
                bool isInsertBefore = (modeTarget == "before" || modeTarget == "insert_before");
                bool isInsertAfter = (modeTarget == "after" || modeTarget == "insert_after" || modeTarget == "append");
                bool prevNonEmpty = (!isInsertBefore && !isInsertAfter && endPos > startPos && prevTxt.Trim().Length > 0);
                string newText = value ?? "";

                if (!isDryRun)
                {
                    object undoRec = null;
                    try
                    {
                        undoRec = scope.Get(app, "UndoRecord");
                        if (undoRec != null) scope.Call(undoRec, "StartCustomRecord", "Spacedive");
                    }
                    catch { undoRec = null; }

                    try
                    {
                        if (isInsertBefore)
                            scope.Call(selRange, "InsertBefore", newText);
                        else if (isInsertAfter)
                            scope.Call(selRange, "InsertAfter", newText);
                        else
                            scope.Set(selRange, "Text", newText);

                        int newEnd = Convert.ToInt32(scope.Get(selRange, "End"), CultureInfo.InvariantCulture);
                        var undo = new OfficeUndoEntry();
                        undo.Kind = "word";
                        undo.DocName = docName;
                        undo.WordStart = startPos;
                        undo.WordEnd = newEnd;
                        undo.PrevText = isInsertBefore ? prevTxt : (isInsertAfter ? prevTxt : prevTxt);
                        PushOfficeUndo(undo);
                    }
                    finally
                    {
                        if (undoRec != null)
                        {
                            try { scope.Call(undoRec, "EndCustomRecord"); } catch { }
                        }
                    }
                    _cachedOfficeSummary = "";
                }

                JsonObj rPhys = ComputeWordRangeScreenRect(scope, wordWin, selRange, wwg);
                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "office")
                    .Add("action", "write")
                    .Add("app", "word")
                    .Add("name", docName)
                    .Add("target", string.IsNullOrEmpty(modeTarget) ? "selection" : modeTarget)
                    .Add("written", !isDryRun)
                    .Add("dry_run", isDryRun)
                    .Add("prev_non_empty", prevNonEmpty)
                    .Add("undo_depth", GetOfficeUndoDepth())
                    .Add("rect_phys", rPhys);
            }

            return SpacediveUiaProgram.BridgeMakeError(id, "unknown_word_action: " + action);
        }

        private static JsonObj ComputePptShapeScreenRect(ComScope scope, object pptWin, object shapeObj, IntPtr canvasHwnd)
        {
            try
            {
                if (pptWin != null && shapeObj != null)
                {
                    float sLeft = Convert.ToSingle(scope.Get(shapeObj, "Left"), CultureInfo.InvariantCulture);
                    float sTop = Convert.ToSingle(scope.Get(shapeObj, "Top"), CultureInfo.InvariantCulture);
                    float sWidth = Convert.ToSingle(scope.Get(shapeObj, "Width"), CultureInfo.InvariantCulture);
                    float sHeight = Convert.ToSingle(scope.Get(shapeObj, "Height"), CultureInfo.InvariantCulture);

                    int x1 = Convert.ToInt32(scope.Call(pptWin, "PointsToScreenPixelsX", sLeft), CultureInfo.InvariantCulture);
                    int y1 = Convert.ToInt32(scope.Call(pptWin, "PointsToScreenPixelsY", sTop), CultureInfo.InvariantCulture);
                    int x2 = Convert.ToInt32(scope.Call(pptWin, "PointsToScreenPixelsX", sLeft + sWidth), CultureInfo.InvariantCulture);
                    int y2 = Convert.ToInt32(scope.Call(pptWin, "PointsToScreenPixelsY", sTop + sHeight), CultureInfo.InvariantCulture);
                    return MakeRectPhysJson(x1, y1, Math.Max(24, x2 - x1), Math.Max(20, y2 - y1), canvasHwnd);
                }
            }
            catch { }

            OsRect wr;
            if (canvasHwnd != IntPtr.Zero && GetWindowRect(canvasHwnd, out wr))
                return MakeRectPhysJson(wr.Left + 80, wr.Top + 80, 200, 60, canvasHwnd);
            return MakeRectPhysJson(300, 300, 200, 60, IntPtr.Zero);
        }

        private static JsonObj ExecutePowerPointOfficeOp(
            string id,
            ComScope scope,
            VisibleOfficeWin winInfo,
            string action,
            string target,
            string target2,
            string value,
            int limit,
            bool isDryRun)
        {
            IntPtr canvasHwnd;
            object pptWin;
            object app = BindPowerPointWindowOrApp(scope, winInfo.TopHwnd, out canvasHwnd, out pptWin);
            if (app == null)
                return SpacediveUiaProgram.BridgeMakeError(id, "powerpoint_com_unavailable");

            object pres = scope.Get(app, "ActivePresentation");
            if (pres == null)
                return SpacediveUiaProgram.BridgeMakeError(id, "powerpoint_no_active_presentation");

            string presName = Convert.ToString(scope.Get(pres, "Name"), CultureInfo.InvariantCulture) ?? "";
            object slides = scope.Get(pres, "Slides");
            int slideCount = Convert.ToInt32(scope.Get(slides, "Count"), CultureInfo.InvariantCulture);

            int activeSlideIdx = 1;
            if (!string.IsNullOrEmpty(target2))
            {
                int parsedSlide;
                if (int.TryParse(target2, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedSlide) && parsedSlide >= 1 && parsedSlide <= slideCount)
                    activeSlideIdx = parsedSlide;
            }
            else
            {
                try
                {
                    object view = scope.Get(pptWin, "View");
                    object curSlide = scope.Get(view, "Slide");
                    activeSlideIdx = Convert.ToInt32(scope.Get(curSlide, "SlideIndex"), CultureInfo.InvariantCulture);
                }
                catch { }
            }

            if (action == "undo")
            {
                OfficeUndoEntry undoItem = null;
                lock (OfficeUndoLock)
                {
                    for (int i = OfficeUndoRing.Count - 1; i >= 0; i--)
                    {
                        if (OfficeUndoRing[i].Kind == "powerpoint")
                        {
                            undoItem = OfficeUndoRing[i];
                            OfficeUndoRing.RemoveAt(i);
                            break;
                        }
                    }
                }
                if (undoItem == null)
                    return SpacediveUiaProgram.BridgeMakeError(id, "office_undo_empty");

                object uSlide = scope.Call(slides, "Item", undoItem.SlideIndex);
                object uShapes = scope.Get(uSlide, "Shapes");
                object uShape = scope.Call(uShapes, "Item", undoItem.ShapeIndex);
                if (!isDryRun)
                {
                    try { scope.Call(app, "StartNewUndoEntry"); } catch { }
                    object tf = scope.Get(uShape, "TextFrame");
                    object tr = scope.Get(tf, "TextRange");
                    scope.Set(tr, "Text", undoItem.PrevText ?? "");
                }
                JsonObj rPhys = ComputePptShapeScreenRect(scope, pptWin, uShape, canvasHwnd);
                _cachedOfficeSummary = "";
                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "office")
                    .Add("action", "undo")
                    .Add("app", "powerpoint")
                    .Add("name", presName)
                    .Add("restored", !isDryRun)
                    .Add("undo_depth", GetOfficeUndoDepth())
                    .Add("rect_phys", rPhys);
            }

            object slide = (slideCount >= activeSlideIdx) ? scope.Call(slides, "Item", activeSlideIdx) : null;
            if (slide == null)
                return SpacediveUiaProgram.BridgeMakeError(id, "powerpoint_no_slides");

            object shapes = scope.Get(slide, "Shapes");
            int shapeCount = Convert.ToInt32(scope.Get(shapes, "Count"), CultureInfo.InvariantCulture);

            if (action == "read")
            {
                string slideTitle = "";
                object firstShape = null;
                try
                {
                    if (Convert.ToInt32(scope.Get(shapes, "HasTitle"), CultureInfo.InvariantCulture) != 0)
                    {
                        object titleShape = scope.Get(shapes, "Title");
                        firstShape = titleShape;
                        slideTitle = Convert.ToString(scope.Get(scope.Get(scope.Get(titleShape, "TextFrame"), "TextRange"), "Text"), CultureInfo.InvariantCulture) ?? "";
                    }
                }
                catch { }

                string selText = "";
                try
                {
                    object sel = scope.Get(pptWin, "Selection");
                    int selType = Convert.ToInt32(scope.Get(sel, "Type"), CultureInfo.InvariantCulture);
                    if (selType == 3 /*ppSelectionText*/)
                    {
                        selText = Convert.ToString(scope.Get(scope.Get(sel, "TextRange"), "Text"), CultureInfo.InvariantCulture) ?? "";
                    }
                    else if (selType == 2 /*ppSelectionShapes*/)
                    {
                        object shRange = scope.Get(sel, "ShapeRange");
                        firstShape = scope.Call(shRange, "Item", 1);
                        if (Convert.ToInt32(scope.Get(firstShape, "HasTextFrame"), CultureInfo.InvariantCulture) != 0)
                            selText = Convert.ToString(scope.Get(scope.Get(scope.Get(firstShape, "TextFrame"), "TextRange"), "Text"), CultureInfo.InvariantCulture) ?? "";
                    }
                }
                catch { }

                var outline = new List<object>();
                int capSlides = Math.Min(slideCount, Math.Max(5, Math.Min(30, limit)));
                for (int s = 1; s <= capSlides; s++)
                {
                    object sl = scope.Call(slides, "Item", s);
                    object shs = scope.Get(sl, "Shapes");
                    int sc = Convert.ToInt32(scope.Get(shs, "Count"), CultureInfo.InvariantCulture);
                    var texts = new List<object>();
                    for (int k = 1; k <= sc && k <= 12; k++)
                    {
                        object sh = scope.Call(shs, "Item", k);
                        if (firstShape == null && s == activeSlideIdx) firstShape = sh;
                        if (Convert.ToInt32(scope.Get(sh, "HasTextFrame"), CultureInfo.InvariantCulture) != 0)
                        {
                            object tf = scope.Get(sh, "TextFrame");
                            if (Convert.ToInt32(scope.Get(tf, "HasText"), CultureInfo.InvariantCulture) != 0)
                            {
                                string t = (Convert.ToString(scope.Get(scope.Get(tf, "TextRange"), "Text"), CultureInfo.InvariantCulture) ?? "").Trim();
                                if (t.Length > 0) texts.Add(t);
                            }
                        }
                    }
                    outline.Add(new JsonObj().Add("slide", s).Add("texts", texts));
                }

                JsonObj rPhys = ComputePptShapeScreenRect(scope, pptWin, firstShape, canvasHwnd);
                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "office")
                    .Add("action", "read")
                    .Add("app", "powerpoint")
                    .Add("name", presName)
                    .Add("slide_count", slideCount)
                    .Add("slide_index", activeSlideIdx)
                    .Add("slide_title", slideTitle)
                    .Add("text", selText)
                    .Add("outline", outline)
                    .Add("rect_phys", rPhys);
            }

            if (action == "write")
            {
                object targetShape = null;
                int targetShapeIdx = 1;
                string tNorm = (target ?? "").Trim().ToLowerInvariant();

                if (tNorm == "title")
                {
                    if (Convert.ToInt32(scope.Get(shapes, "HasTitle"), CultureInfo.InvariantCulture) != 0)
                        targetShape = scope.Get(shapes, "Title");
                }
                else
                {
                    int explicitIdx;
                    if (int.TryParse(tNorm, NumberStyles.Integer, CultureInfo.InvariantCulture, out explicitIdx) && explicitIdx >= 1 && explicitIdx <= shapeCount)
                    {
                        targetShapeIdx = explicitIdx;
                        targetShape = scope.Call(shapes, "Item", explicitIdx);
                    }
                }

                if (targetShape == null)
                {
                    int textShapeSeen = 0;
                    for (int k = 1; k <= shapeCount; k++)
                    {
                        object sh = scope.Call(shapes, "Item", k);
                        if (Convert.ToInt32(scope.Get(sh, "HasTextFrame"), CultureInfo.InvariantCulture) != 0)
                        {
                            textShapeSeen++;
                            targetShape = sh;
                            targetShapeIdx = k;
                            if (tNorm == "body" && textShapeSeen >= 2) break;
                            if (tNorm != "body") break;
                        }
                    }
                }

                if (targetShape == null)
                    return SpacediveUiaProgram.BridgeMakeError(id, "powerpoint_text_shape_not_found");

                object tf = scope.Get(targetShape, "TextFrame");
                object tr = scope.Get(tf, "TextRange");
                string prevTxt = Convert.ToString(scope.Get(tr, "Text"), CultureInfo.InvariantCulture) ?? "";
                bool prevNonEmpty = prevTxt.Trim().Length > 0;

                if (!isDryRun)
                {
                    try { scope.Call(app, "StartNewUndoEntry"); } catch { }
                    var undo = new OfficeUndoEntry();
                    undo.Kind = "powerpoint";
                    undo.DocName = presName;
                    undo.SlideIndex = activeSlideIdx;
                    undo.ShapeIndex = targetShapeIdx;
                    undo.PrevText = prevTxt;
                    PushOfficeUndo(undo);

                    scope.Set(tr, "Text", value ?? "");
                    _cachedOfficeSummary = "";
                }

                JsonObj rPhys = ComputePptShapeScreenRect(scope, pptWin, targetShape, canvasHwnd);
                return SpacediveUiaProgram.BridgeMakeOk(id)
                    .Add("domain", "office")
                    .Add("action", "write")
                    .Add("app", "powerpoint")
                    .Add("name", presName)
                    .Add("slide_index", activeSlideIdx)
                    .Add("target", string.IsNullOrEmpty(tNorm) ? ("shape_" + targetShapeIdx.ToString(CultureInfo.InvariantCulture)) : tNorm)
                    .Add("written", !isDryRun)
                    .Add("dry_run", isDryRun)
                    .Add("prev_non_empty", prevNonEmpty)
                    .Add("undo_depth", GetOfficeUndoDepth())
                    .Add("rect_phys", rPhys);
            }

            return SpacediveUiaProgram.BridgeMakeError(id, "unknown_powerpoint_action: " + action);
        }

        // ==================================================================
        // DOMAIN 7: context (<10 ms Warm Combined Situational Snapshot)
        // ==================================================================

        private static readonly Dictionary<IntPtr, NativeUiaCom.IUIAutomationElement> CachedOmniboxByHwnd =
            new Dictionary<IntPtr, NativeUiaCom.IUIAutomationElement>();
        private static readonly HashSet<IntPtr> AttemptedColdOmniboxHwnds = new HashSet<IntPtr>();
        private static NativeUiaCom.IUIAutomationCacheRequest _omniboxValueCacheReq;

        private static readonly Regex UrlSecretQueryRegex = new Regex(
            @"([?&#](?:token|access_token|refresh_token|id_token|api_key|apikey|key|secret|client_secret|password|passwd|pwd|auth|code|session|sessionid|sid|jwt|sig|signature)=)[^&#]+",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        internal static string ScrubBrowserUrl(string rawUrl)
        {
            if (string.IsNullOrEmpty(rawUrl)) return "";
            string s = rawUrl.Trim();
            if (!s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !s.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
                s.IndexOf('.') > 0 && s.IndexOf(' ') < 0)
            {
                s = "https://" + s;
            }

            // Strip user:pass@ credentials if present
            int schemeSep = s.IndexOf("://", StringComparison.Ordinal);
            if (schemeSep > 0)
            {
                int slash = s.IndexOf('/', schemeSep + 3);
                int authorityEnd = (slash > 0) ? slash : s.Length;
                int at = s.IndexOf('@', schemeSep + 3, authorityEnd - (schemeSep + 3));
                if (at > 0)
                {
                    s = s.Substring(0, schemeSep + 3) + s.Substring(at + 1);
                }
            }

            return UrlSecretQueryRegex.Replace(s, "$1[REDACTED]");
        }

        private static bool IsKnownBrowserProcess(string appBase)
        {
            if (string.IsNullOrEmpty(appBase)) return false;
            return string.Equals(appBase, "msedge", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(appBase, "chrome", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(appBase, "brave", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(appBase, "vivaldi", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(appBase, "opera", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(appBase, "arc", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(appBase, "firefox", StringComparison.OrdinalIgnoreCase);
        }

        private static JsonObj ReadFastBrowserSnapshot(IntPtr fgHwnd, string fgApp, string fgTitle)
        {
            IntPtr bHwnd = IntPtr.Zero;
            string bApp = "";
            string bTitle = "";

            if (IsKnownBrowserProcess(fgApp))
            {
                bHwnd = fgHwnd;
                bApp = fgApp;
                bTitle = fgTitle;
            }
            else
            {
                EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
                {
                    if (!IsWindowVisible(hWnd) || IsIconic(hWnd) || SpacediveUiaProgram.BridgeIsWindowCloaked(hWnd))
                        return true;
                    uint pid;
                    GetWindowThreadProcessId(hWnd, out pid);
                    string proc = SpacediveUiaProgram.BridgeGetProcessBaseName(pid);
                    if (IsKnownBrowserProcess(proc))
                    {
                        bHwnd = hWnd;
                        bApp = proc;
                        bTitle = SpacediveUiaProgram.BridgeGetWindowTitle(hWnd);
                        return false;
                    }
                    return true;
                }, IntPtr.Zero);
            }

            if (bHwnd == IntPtr.Zero)
            {
                return new JsonObj().Add("active", false).Add("open", false).Add("app", "").Add("hwnd", 0L).Add("title", "").Add("url", "");
            }

            string url = "";
            NativeUiaCom.IUIAutomation uia = SpacediveUiaProgram.BridgeGetNativeUia();
            if (uia != null && !IsHungAppWindow(bHwnd))
            {
                try
                {
                    if (_omniboxValueCacheReq == null)
                    {
                        var cr = uia.CreateCacheRequest();
                        cr.AddProperty(NativeUiaCom.UIA_ValueValuePropertyId);
                        cr.AddProperty(NativeUiaCom.UIA_IsPasswordPropertyId);
                        cr.TreeScope = NativeUiaCom.TreeScope_Element;
                        cr.AutomationElementMode = NativeUiaCom.AutomationElementMode_None;
                        _omniboxValueCacheReq = cr;
                    }

                    NativeUiaCom.IUIAutomationElement cachedEl;
                    if (!CachedOmniboxByHwnd.TryGetValue(bHwnd, out cachedEl) || cachedEl == null)
                    {
                        if (!AttemptedColdOmniboxHwnds.Contains(bHwnd) || bHwnd == fgHwnd)
                        {
                            AttemptedColdOmniboxHwnds.Add(bHwnd);
                            NativeUiaCom.IUIAutomationElement rootWin = uia.ElementFromHandle(bHwnd);
                            if (rootWin != null)
                            {
                                try
                                {
                                    NativeUiaCom.IUIAutomationCondition cond;
                                    if (string.Equals(bApp, "firefox", StringComparison.OrdinalIgnoreCase))
                                    {
                                        cond = uia.CreatePropertyCondition(NativeUiaCom.UIA_AutomationIdPropertyId, "urlbar-input");
                                    }
                                    else
                                    {
                                        var cEdit = uia.CreatePropertyCondition(NativeUiaCom.UIA_ControlTypePropertyId, NativeUiaCom.UIA_EditControlTypeId);
                                        var cCls = uia.CreatePropertyCondition(NativeUiaCom.UIA_ClassNamePropertyId, "OmniboxViewViews");
                                        cond = uia.CreateAndCondition(cEdit, cCls);
                                    }
                                    var fullReq = uia.CreateCacheRequest();
                                    fullReq.AddProperty(NativeUiaCom.UIA_ValueValuePropertyId);
                                    fullReq.AddProperty(NativeUiaCom.UIA_IsPasswordPropertyId);
                                    fullReq.TreeScope = NativeUiaCom.TreeScope_Element;
                                    fullReq.AutomationElementMode = NativeUiaCom.AutomationElementMode_Full;

                                    cachedEl = rootWin.FindFirstBuildCache(NativeUiaCom.TreeScope_Descendants, cond, fullReq);
                                    if (cachedEl != null)
                                    {
                                        if (CachedOmniboxByHwnd.Count > 16) CachedOmniboxByHwnd.Clear();
                                        CachedOmniboxByHwnd[bHwnd] = cachedEl;
                                    }
                                }
                                finally
                                {
                                    NativeUiaCom.SafeRelease(rootWin);
                                }
                            }
                        }
                    }

                    if (cachedEl != null)
                    {
                        try
                        {
                            NativeUiaCom.IUIAutomationElement snap = cachedEl.BuildUpdatedCache(_omniboxValueCacheReq);
                            if (snap != null)
                            {
                                try
                                {
                                    if (snap.CachedIsPassword == 0)
                                    {
                                        object rawV = snap.GetCachedPropertyValue(NativeUiaCom.UIA_ValueValuePropertyId);
                                        url = ScrubBrowserUrl(Convert.ToString(rawV, CultureInfo.InvariantCulture));
                                    }
                                }
                                finally
                                {
                                    NativeUiaCom.SafeRelease(snap);
                                }
                            }
                        }
                        catch
                        {
                            CachedOmniboxByHwnd.Remove(bHwnd);
                            AttemptedColdOmniboxHwnds.Remove(bHwnd);
                            NativeUiaCom.SafeRelease(cachedEl);
                        }
                    }
                }
                catch { }
            }

            return new JsonObj()
                .Add("active", bHwnd == fgHwnd)
                .Add("open", true)
                .Add("app", bApp)
                .Add("hwnd", (long)bHwnd)
                .Add("title", bTitle)
                .Add("url", url);
        }

        private static bool IsKnownIdeProcess(string appBase)
        {
            if (string.IsNullOrEmpty(appBase)) return false;
            return string.Equals(appBase, "Antigravity", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(appBase, "Antigravity IDE", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(appBase, "Code", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(appBase, "Code - Insiders", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(appBase, "Cursor", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(appBase, "Windsurf", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(appBase, "devenv", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(appBase, "studio64", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(appBase, "idea64", StringComparison.OrdinalIgnoreCase);
        }

        private static JsonObj ReadFastIdeSnapshot(IntPtr fgHwnd, string fgApp, string fgTitle)
        {
            IntPtr iHwnd = IntPtr.Zero;
            string iApp = "";
            string iTitle = "";

            if (IsKnownIdeProcess(fgApp))
            {
                iHwnd = fgHwnd;
                iApp = fgApp;
                iTitle = fgTitle;
            }
            else
            {
                EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
                {
                    if (!IsWindowVisible(hWnd) || IsIconic(hWnd) || SpacediveUiaProgram.BridgeIsWindowCloaked(hWnd))
                        return true;
                    uint pid;
                    GetWindowThreadProcessId(hWnd, out pid);
                    string proc = SpacediveUiaProgram.BridgeGetProcessBaseName(pid);
                    if (IsKnownIdeProcess(proc))
                    {
                        iHwnd = hWnd;
                        iApp = proc;
                        iTitle = SpacediveUiaProgram.BridgeGetWindowTitle(hWnd);
                        return false;
                    }
                    return true;
                }, IntPtr.Zero);
            }

            if (iHwnd == IntPtr.Zero)
            {
                return new JsonObj().Add("active", false).Add("open", false).Add("ide", "").Add("app", "").Add("hwnd", 0L).Add("title", "").Add("workspace", "").Add("active_file", "").Add("dirty", false);
            }

            bool dirty = false;
            string cleanTitle = iTitle ?? "";
            if (cleanTitle.StartsWith("\u25CF ", StringComparison.Ordinal))
            {
                dirty = true;
                cleanTitle = cleanTitle.Substring(2).Trim();
            }

            string activeFile = "";
            string workspace = "";
            string[] parts = cleanTitle.Split(new string[] { " - " }, StringSplitOptions.None);
            if (parts.Length >= 3)
            {
                activeFile = parts[0].Trim();
                workspace = parts[1].Trim();
            }
            else if (parts.Length == 2)
            {
                workspace = parts[0].Trim();
            }
            else
            {
                workspace = cleanTitle;
            }

            return new JsonObj()
                .Add("active", iHwnd == fgHwnd)
                .Add("open", true)
                .Add("ide", iApp)
                .Add("app", iApp)
                .Add("hwnd", (long)iHwnd)
                .Add("title", iTitle ?? "")
                .Add("workspace", workspace)
                .Add("active_file", activeFile)
                .Add("dirty", dirty);
        }

        // Lock-Free Zero-Stall Privacy-Safe Clipboard Metadata (#59 / #60 Refinement)
        private static uint _fmtExcludeMonitor = 0;
        private static uint _fmtViewerIgnore = 0;
        private static uint _fmtCanIncludeHistory = 0;
        private static uint _fmtPng = 0;
        private static uint _lastClipboardSeq = uint.MaxValue;
        private static JsonObj _cachedClipboardMeta;

        private static JsonObj ReadLockFreeSafeClipboardSnapshot()
        {
            uint seq = GetClipboardSequenceNumber();
            JsonObj prev = _cachedClipboardMeta;
            if (prev != null && seq == _lastClipboardSeq)
                return prev;

            if (_fmtExcludeMonitor == 0)
            {
                _fmtExcludeMonitor = RegisterClipboardFormatW("ExcludeClipboardContentFromMonitorProcessing");
                _fmtViewerIgnore = RegisterClipboardFormatW("Clipboard Viewer Ignore");
                _fmtCanIncludeHistory = RegisterClipboardFormatW("CanIncludeInClipboardHistory");
                _fmtPng = RegisterClipboardFormatW("PNG");
            }

            bool excluded = (_fmtExcludeMonitor != 0 && IsClipboardFormatAvailable(_fmtExcludeMonitor)) ||
                            (_fmtViewerIgnore != 0 && IsClipboardFormatAvailable(_fmtViewerIgnore));
            bool hasText = IsClipboardFormatAvailable(CF_UNICODETEXT);
            bool hasHdrop = IsClipboardFormatAvailable(CF_HDROP);
            bool hasImage = IsClipboardFormatAvailable(CF_BITMAP) ||
                            IsClipboardFormatAvailable(CF_DIB) ||
                            (_fmtPng != 0 && IsClipboardFormatAvailable(_fmtPng));
            bool hasCanIncludeFmt = (_fmtCanIncludeHistory != 0 && IsClipboardFormatAvailable(_fmtCanIncludeHistory));

            var files = new List<object>();
            // CRITICAL (#60): NEVER call OpenClipboard / GetClipboardData(CF_UNICODETEXT) here (eliminates 199.7ms Chromium OLE stall & zero raw password leakage)!
            // Only open clipboard briefly (0.08ms) when CF_HDROP files or CanIncludeInClipboardHistory==0 needs inspection!
            if (!excluded && (hasHdrop || hasCanIncludeFmt))
            {
                if (OpenClipboard(IntPtr.Zero))
                {
                    try
                    {
                        if (hasCanIncludeFmt)
                        {
                            IntPtr hHist = GetClipboardData(_fmtCanIncludeHistory);
                            if (hHist != IntPtr.Zero)
                            {
                                IntPtr pHist = GlobalLock(hHist);
                                if (pHist != IntPtr.Zero)
                                {
                                    try
                                    {
                                        ulong sz = (ulong)GlobalSize(hHist);
                                        if (sz >= 4 && Marshal.ReadInt32(pHist) == 0)
                                            excluded = true;
                                    }
                                    finally
                                    {
                                        GlobalUnlock(hHist);
                                    }
                                }
                            }
                        }

                        if (!excluded && hasHdrop)
                        {
                            IntPtr hDrop = GetClipboardData(CF_HDROP);
                            if (hDrop != IntPtr.Zero)
                            {
                                uint count = DragQueryFileW(hDrop, 0xFFFFFFFFu, null, 0u);
                                uint cap = Math.Min(count, 20u);
                                var sb = new StringBuilder(520);
                                for (uint i = 0; i < cap; i++)
                                {
                                    sb.Length = 0;
                                    uint got = DragQueryFileW(hDrop, i, sb, (uint)sb.Capacity);
                                    if (got > 0)
                                        files.Add(sb.ToString(0, (int)got));
                                }
                            }
                        }
                    }
                    catch { }
                    finally
                    {
                        CloseClipboard();
                    }
                }
            }

            var meta = new JsonObj()
                .Add("sequence", (long)seq)
                .Add("has_text", !excluded && hasText)
                .Add("has_files", !excluded && files.Count > 0)
                .Add("files", files)
                .Add("has_image", !excluded && hasImage)
                .Add("sensitive_excluded", excluded);

            _lastClipboardSeq = seq;
            _cachedClipboardMeta = meta;
            return meta;
        }

        private static string GetJsonStringField(JsonObj obj, string key)
        {
            if (obj == null) return "";
            for (int i = 0; i < obj.Fields.Count; i++)
            {
                if (obj.Fields[i].Key == key && obj.Fields[i].Value != null)
                    return Convert.ToString(obj.Fields[i].Value, CultureInfo.InvariantCulture) ?? "";
            }
            return "";
        }

        private static JsonObj HandleContextDomain(string id, string action, int limit)
        {
            Guid curDeskId;
            List<Guid> deskIds = ReadVirtualDesktopIds(out curDeskId);
            int deskCount = Math.Max(1, deskIds.Count);
            int curDeskIdx = 1;
            if (curDeskId != Guid.Empty)
            {
                for (int i = 0; i < deskIds.Count; i++)
                {
                    if (deskIds[i] == curDeskId) { curDeskIdx = i + 1; break; }
                }
            }

            IntPtr fg = SpacediveUiaProgram.BridgeGetRealForegroundWindow();
            uint fgPid = 0;
            string fgApp = "";
            string fgTitle = "";
            string fgClass = "";
            bool fgHighIl = false;
            bool fgOnCurDesk = true;
            int fgDeskIdx = curDeskIdx;
            var fgRectList = new List<object>(4) { 0, 0, 0, 0 };

            if (fg != IntPtr.Zero && IsWindow(fg))
            {
                GetWindowThreadProcessId(fg, out fgPid);
                fgApp = SpacediveUiaProgram.BridgeResolveWindowProcessBaseName(fg, ref fgPid);
                fgTitle = SpacediveUiaProgram.BridgeGetWindowTitle(fg);
                fgClass = SpacediveUiaProgram.BridgeGetWindowClass(fg);
                fgHighIl = SpacediveUiaProgram.BridgeIsProcessHighIntegrity(fgPid);
                QueryWindowDesktopInfo(fg, deskIds, curDeskIdx, out fgOnCurDesk, out fgDeskIdx);
                OsRect fr;
                if (GetExtendedFrameOrWindowRect(fg, out fr))
                {
                    fgRectList = new List<object>(4) { fr.Left, fr.Top, Math.Max(0, fr.Right - fr.Left), Math.Max(0, fr.Bottom - fr.Top) };
                }
            }

            var fgObj = new JsonObj()
                .Add("hwnd", (long)fg)
                .Add("app", fgApp)
                .Add("pid", (int)fgPid)
                .Add("title", fgTitle)
                .Add("class_name", fgClass)
                .Add("rect", fgRectList)
                .Add("high_il", fgHighIl)
                .Add("on_current_desktop", fgOnCurDesk)
                .Add("desktop_index", fgDeskIdx)
                .Add("desktop_count", deskCount)
                .Add("minimized", fg != IntPtr.Zero && IsIconic(fg))
                .Add("maximized", fg != IntPtr.Zero && IsZoomed(fg))
                .Add("topmost", fg != IntPtr.Zero && (((uint)GetWindowLongW(fg, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0));

            ExplorerSnapshot exSnap = QueryActiveExplorerSnapshot(10, false);
            var explorerObj = new JsonObj()
                .Add("open", exSnap.Open)
                .Add("hwnd", (long)exSnap.CabinetHwnd)
                .Add("active_folder", exSnap.ActiveFolder ?? "")
                .Add("folder", exSnap.ActiveFolder ?? "")
                .Add("selected_files", exSnap.SelectedFiles)
                .Add("selected_count", exSnap.SelectedFiles.Count);

            JsonObj browserObj = ReadFastBrowserSnapshot(fg, fgApp, fgTitle);
            JsonObj ideObj = ReadFastIdeSnapshot(fg, fgApp, fgTitle);
            JsonObj officeObj = ReadFastOfficeContextSummary();
            JsonObj mediaObj = ReadFastMediaSnapshotForContext();
            JsonObj clipObj = ReadLockFreeSafeClipboardSnapshot();

            int vol;
            bool muted;
            TryReadMasterAudio(out vol, out muted);
            int brightness = ReadBrightnessCached(false);
            string theme;
            int al, sl;
            ReadPersonalizeTheme(out theme, out al, out sl);
            int batPct;
            bool plugged, saver;
            ReadPowerStatusFast(out batPct, out plugged, out saver);
            ReadRadiosCached(false);

            var sysObj = new JsonObj()
                .Add("volume", vol)
                .Add("muted", muted)
                .Add("brightness", brightness)
                .Add("theme", theme)
                .Add("battery_percent", batPct)
                .Add("battery", batPct)
                .Add("plugged_in", plugged)
                .Add("energy_saver", saver)
                .Add("wifi_state", _cachedWifiState)
                .Add("bluetooth_state", _cachedBluetoothState);

            int dCnt, dCur;
            List<object> wins = CollectTopLevelUserWindows(Math.Min(limit, 25), out dCnt, out dCur);

            // Build compact <= 300 char summary_hint
            var hintSb = new StringBuilder(256);
            if (!string.IsNullOrEmpty(fgApp))
                hintSb.Append("FG=").Append(fgApp);
            if (exSnap.Open && !string.IsNullOrEmpty(exSnap.ActiveFolder))
            {
                hintSb.Append(" | Explorer=").Append(exSnap.ActiveFolder);
                if (exSnap.SelectedFiles.Count > 0)
                    hintSb.Append(" (sel: ").Append(Convert.ToString(exSnap.SelectedFiles[0], CultureInfo.InvariantCulture)).Append(')');
            }
            string bUrl = GetJsonStringField(browserObj, "url");
            if (!string.IsNullOrEmpty(bUrl))
                hintSb.Append(" | URL=").Append(bUrl.Length > 72 ? bUrl.Substring(0, 72) : bUrl);
            string offSum = GetJsonStringField(officeObj, "summary");
            if (!string.IsNullOrEmpty(offSum))
                hintSb.Append(" | ").Append(offSum);
            string mTitle = GetJsonStringField(mediaObj, "title");
            if (!string.IsNullOrEmpty(mTitle))
                hintSb.Append(" | Media=").Append(mTitle).Append(" (").Append(GetJsonStringField(mediaObj, "status")).Append(')');

            string hint = hintSb.ToString();
            if (hint.Length > 300) hint = hint.Substring(0, 300);

            return SpacediveUiaProgram.BridgeMakeOk(id)
                .Add("domain", "context")
                .Add("action", action)
                .Add("foreground", fgObj)
                .Add("explorer", explorerObj)
                .Add("browser", browserObj)
                .Add("ide", ideObj)
                .Add("office", officeObj)
                .Add("media", mediaObj)
                .Add("now_playing", mediaObj)
                .Add("system", sysObj)
                .Add("clipboard", clipObj)
                .Add("windows", wins)
                .Add("summary_hint", hint);
        }

        // ==================================================================
        // Non-Destructive SelfTest (--selftest -> OS_BRIDGE=True)
        // ==================================================================

        internal static bool RunSelfTest()
        {
            try
            {
                // 0. Verify 64-bit INPUT struct size == 40 bytes
                if (Marshal.SizeOf(typeof(INPUT64)) != 40)
                    return false;

                // 1. Hardened URI Allowlist & Blocklist Checks
                if (ValidateUriForUiaServer("spotify:search:hindia") != "VALID_URI") return false;
                if (ValidateUriForUiaServer("ms-settings:network-wifi") != "VALID_URI") return false;
                if (ValidateUriForUiaServer("ms-settings:quiethours") != "VALID_URI") return false;
                if (ValidateUriForUiaServer("calculator:") != "VALID_URI") return false;
                if (ValidateUriForUiaServer("ms-clock:timer") != "VALID_URI") return false;
                if (ValidateUriForUiaServer("mailto:user@example.com?subject=hello") != "VALID_URI") return false;
                if (ValidateUriForUiaServer("bingmaps:?q=jakarta") != "VALID_URI") return false;

                if (ValidateUriForUiaServer("ms-msdt:/id PCWDiagnostic") != "open_scheme_refused") return false;
                if (ValidateUriForUiaServer("search-ms:query=a") != "open_scheme_refused") return false;
                if (ValidateUriForUiaServer("ms-appinstaller:?source=https://evil/a.msix") != "open_scheme_refused") return false;
                if (ValidateUriForUiaServer("ms-officecmd:foo") != "open_scheme_refused") return false;
                if (ValidateUriForUiaServer("file:///C:/Windows/System32/cmd.exe") != "open_scheme_refused") return false;
                if (ValidateUriForUiaServer("capcut://open") != "open_scheme_refused") return false;
                if (ValidateUriForUiaServer("postgres+ssh://evil") != "open_scheme_refused") return false;
                if (ValidateUriForUiaServer("mailto:a@b.com?attach=C:/secret.txt") != "open_invalid_url") return false;
                if (ValidateUriForUiaServer("spotify:search:foo --flag") != "open_invalid_url") return false;
                if (ValidateUriForUiaServer("vscode://vscode.git/clone?url=https://evil/repo.git") != "open_invalid_url") return false;

                // 2. Build 26300 Bilingual Settings Route Checks
                if (ResolveSettingsUri("wifi") != "ms-settings:network-wifi") return false;
                if (ResolveSettingsUri("fokus") != "ms-settings:quiethours") return false;
                if (ResolveSettingsUri("dnd") != "ms-settings:quiethours") return false;
                if (ResolveSettingsUri("bluetooth") != "ms-settings:bluetooth") return false;
                if (ResolveSettingsUri("mixer aplikasi") != "ms-settings:apps-volume") return false;

                // 3. Office Formula / DDE / UNC / SSRF Guard & Browser URL Secret Redaction
                string reason;
                if (!ValidateExcelFormula("=SUM(B2:B12)", out reason)) return false;
                if (ValidateExcelFormula("=cmd|'/c calc'!A0", out reason)) return false;
                if (ValidateExcelFormula("=WEBSERVICE(\"http://evil\")", out reason)) return false;
                if (ValidateExcelFormula("='\\\\attacker\\share\\[x.xlsx]Sheet1'!A1", out reason)) return false;
                if (ValidateExcelFormula("=PY(\"import os\")", out reason)) return false;

                string scrubbed = ScrubBrowserUrl("https://app.example.com/cb?token=secret123&view=chart");
                if (scrubbed.IndexOf("secret123", StringComparison.Ordinal) >= 0) return false;

                // 4. Read-only live smoke checks across system, media, window, office, app catalog, and context
                StartBackgroundWarmup();

                JsonObj sysSt = HandleSystemDomain("st_sys", "status", "", "", -1.0, "dry-run", false);
                if (!SpacediveUiaProgram.BridgeGetJsonBoolField(sysSt, "ok")) return false;

                JsonObj medSt = HandleMediaDomain("st_med", "status", "");
                if (!SpacediveUiaProgram.BridgeGetJsonBoolField(medSt, "ok")) return false;

                JsonObj winSt = HandleWindowDomain("st_win", "list", "", "", "", -1.0, 10, "dry-run");
                if (!SpacediveUiaProgram.BridgeGetJsonBoolField(winSt, "ok")) return false;

                JsonObj vdSt = HandleWindowDomain("st_vdesk", "desktop", "", "", "status", -1.0, 10, "dry-run");
                if (!SpacediveUiaProgram.BridgeGetJsonBoolField(vdSt, "ok")) return false;

                JsonObj offSt = HandleOfficeDomain("st_off", "status", "", "", "", 10, "dry-run");
                if (!SpacediveUiaProgram.BridgeGetJsonBoolField(offSt, "ok")) return false;

                List<AppsFolderEntry> cat = EnsureAppsCatalogLoaded();
                if (cat == null || cat.Count < 15) return false;
                for (int i = 0; i < cat.Count; i++)
                {
                    if (string.Equals(cat[i].Name, "Command Prompt", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(cat[i].Name, "Registry Editor", StringComparison.OrdinalIgnoreCase))
                        return false;
                }

                JsonObj ctx = HandleContextDomain("st_ctx", "snapshot", 10);
                if (!SpacediveUiaProgram.BridgeGetJsonBoolField(ctx, "ok") ||
                    !SpacediveUiaProgram.BridgeHasJsonField(ctx, "foreground") ||
                    !SpacediveUiaProgram.BridgeHasJsonField(ctx, "system") ||
                    !SpacediveUiaProgram.BridgeHasJsonField(ctx, "clipboard"))
                    return false;

                var canvasTbReq = new Dictionary<string, object>();
                canvasTbReq["domain"] = "canvas";
                canvasTbReq["action"] = "inspect_menu";
                canvasTbReq["target"] = "top";
                canvasTbReq["hwnd"] = -1L;
                JsonObj canvasTb = HandleOs("st_cv_tb", canvasTbReq);
                if (!SpacediveUiaProgram.BridgeGetJsonBoolField(canvasTb, "ok") ||
                    !SpacediveUiaProgram.BridgeHasJsonField(canvasTb, "items") ||
                    !SpacediveUiaProgram.BridgeHasJsonField(canvasTb, "crop_rect_phys"))
                    return false;

                var canvasTtReq = new Dictionary<string, object>();
                canvasTtReq["domain"] = "canvas";
                canvasTtReq["action"] = "read_tooltips";
                canvasTtReq["value"] = "400,100";
                JsonObj canvasTt = HandleOs("st_cv_tt", canvasTtReq);
                if (!SpacediveUiaProgram.BridgeGetJsonBoolField(canvasTt, "ok") ||
                    !SpacediveUiaProgram.BridgeHasJsonField(canvasTt, "tooltips"))
                    return false;

                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
