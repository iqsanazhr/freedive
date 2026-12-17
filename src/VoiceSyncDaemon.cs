using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Automation;

namespace Spacedive
{
    internal enum EDataFlow { eRender = 0, eCapture = 1, eAll = 2 }
    internal enum ERole { eConsole = 0, eMultimedia = 1, eCommunications = 2 }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    internal class MMDeviceEnumeratorComObject { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(EDataFlow dataFlow, uint dwStateMask, out IntPtr ppDevices);
        int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice ppEndpoint);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IMMDevice
    {
        int Activate(ref Guid iid, uint dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioMeterInformation
    {
        int GetPeakValue(out float pfPeak);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionManager2
    {
        int GetAudioSessionControl(IntPtr AudioSessionGuid, uint StreamFlags, out IntPtr SessionControl);
        int GetSimpleAudioVolume(IntPtr AudioSessionGuid, uint StreamFlags, out IntPtr AudioVolume);
        int GetSessionEnumerator(out IAudioSessionEnumerator SessionEnum);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionEnumerator
    {
        int GetCount(out int SessionCount);
        int GetSession(int SessionCount, out IAudioSessionControl Session);
    }

    [ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionControl
    {
        int GetState(out int pRetVal);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioSessionControl2
    {
        int GetState(out int pRetVal);
        int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string Value, IntPtr EventContext);
        int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string Value, IntPtr EventContext);
        int GetGroupingParam(out Guid pRetVal);
        int SetGroupingParam(ref Guid Override, IntPtr EventContext);
        int RegisterAudioSessionNotification(IntPtr NewNotifications);
        int UnregisterAudioSessionNotification(IntPtr NewNotifications);
        int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string pRetVal);
        int GetProcessId(out uint pRetVal);
        int IsSystemSoundsSession();
        int SetDuckingPreference(bool optOut);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioClient
    {
        int Initialize(int ShareMode, uint StreamFlags, long hnsBufferDuration, long hnsPeriodicity, IntPtr pFormat, IntPtr AudioSessionGuid);
        int GetBufferSize(out uint pNumBufferFrames);
        int GetStreamLatency(out long phnsLatency);
        int GetCurrentPadding(out uint pNumPaddingFrames);
        int IsFormatSupported(int ShareMode, IntPtr pFormat, out IntPtr ppClosestMatch);
        int GetMixFormat(out IntPtr ppDeviceFormat);
        int GetDevicePeriod(out long phnsDefaultDevicePeriod, out long phnsMinimumDevicePeriod);
        int Start();
        int Stop();
        int Reset();
        int SetEventHandle(IntPtr eventHandle);
        int GetService(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioCaptureClient
    {
        int GetBuffer(out IntPtr ppData, out uint pNumFramesToRead, out uint pdwFlags, out ulong pu64DevicePosition, out ulong pu64QPCPosition);
        int ReleaseBuffer(uint NumFramesRead);
        int GetNextPacketSize(out uint pNumFramesInNextPacket);
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    internal struct WAVEFORMATEX
    {
        public ushort wFormatTag;
        public ushort nChannels;
        public uint nSamplesPerSec;
        public uint nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    internal static class ComReleaseHelper
    {
        public static void Release<T>(ref T obj) where T : class
        {
            T cur = obj;
            obj = null;
            if (cur != null)
            {
                try
                {
                    if (Marshal.IsComObject(cur))
                        Marshal.ReleaseComObject(cur);
                }
                catch { }
            }
        }
    }

    /// <summary>
    /// Zero-allocation shared-mode WASAPI 3-band analyzer with on-demand start/stop lifecycle.
    /// Converts IEEE-754 float32 / PCM16 samples directly in-place without heap allocations.
    /// </summary>
    internal sealed class SharedBandAnalyzer : IDisposable
    {
        [StructLayout(LayoutKind.Explicit)]
        private struct FloatIntUnion
        {
            [FieldOffset(0)]
            public int Bits;
            [FieldOffset(0)]
            public float Value;
        }

        private IAudioClient _client;
        private IAudioCaptureClient _capture;
        private int _channels;
        private int _sampleRate;
        private int _bytesPerSample;
        private bool _isFloat;
        private float _lpLow;
        private float _lpMid;
        private double _resamplePhase;
        private bool _active;

        public float BandLow;
        public float BandMid;
        public float BandHigh;
        public float Rms;

        public bool IsActive
        {
            get { return _active && _capture != null; }
        }

        public static float Int32BitsToSingle(int bits)
        {
            if (bits == 0) return 0f;
            FloatIntUnion u;
            u.Value = 0f;
            u.Bits = bits;
            return u.Value;
        }

        public bool Init(IMMDevice dev, bool loopback)
        {
            StopAndRelease();
            if (dev == null) return false;
            IntPtr fmtPtr = IntPtr.Zero;
            try
            {
                Guid iidClient = typeof(IAudioClient).GUID;
                object obj;
                if (dev.Activate(ref iidClient, 0x17, IntPtr.Zero, out obj) != 0 || obj == null)
                    return false;
                _client = (IAudioClient)obj;

                if (_client.GetMixFormat(out fmtPtr) != 0 || fmtPtr == IntPtr.Zero)
                {
                    StopAndRelease();
                    return false;
                }
                WAVEFORMATEX wfx = (WAVEFORMATEX)Marshal.PtrToStructure(fmtPtr, typeof(WAVEFORMATEX));
                _channels = Math.Max(1, (int)wfx.nChannels);
                _sampleRate = Math.Max(8000, (int)wfx.nSamplesPerSec);
                _bytesPerSample = Math.Max(2, (int)(wfx.wBitsPerSample / 8));
                _isFloat = (wfx.wFormatTag == 3) || (wfx.wFormatTag == 0xFFFE && wfx.wBitsPerSample == 32);

                uint flags = loopback ? 0x00020000u : 0u;
                int hr = _client.Initialize(0, flags, 500000, 0, fmtPtr, IntPtr.Zero); // 50ms shared buffer
                Marshal.FreeCoTaskMem(fmtPtr);
                fmtPtr = IntPtr.Zero;
                if (hr != 0)
                {
                    StopAndRelease();
                    return false;
                }

                Guid iidCap = typeof(IAudioCaptureClient).GUID;
                object capObj;
                if (_client.GetService(ref iidCap, out capObj) != 0 || capObj == null)
                {
                    StopAndRelease();
                    return false;
                }
                _capture = (IAudioCaptureClient)capObj;
                if (_client.Start() != 0)
                {
                    StopAndRelease();
                    return false;
                }
                _lpLow = 0f;
                _lpMid = 0f;
                _resamplePhase = 0.0;
                _active = true;
                return true;
            }
            catch
            {
                if (fmtPtr != IntPtr.Zero)
                {
                    try { Marshal.FreeCoTaskMem(fmtPtr); } catch { }
                }
                StopAndRelease();
                return false;
            }
        }

        private float ReadSampleInPlace(IntPtr fp)
        {
            float s = 0f;
            if (_isFloat)
            {
                int bits = Marshal.ReadInt32(fp);
                s = Int32BitsToSingle(bits);
            }
            else if (_bytesPerSample == 2)
            {
                s = Marshal.ReadInt16(fp) * (1.0f / 32768.0f);
            }
            else if (_bytesPerSample == 4)
            {
                s = Marshal.ReadInt32(fp) * (1.0f / 2147483648.0f);
            }
            if (float.IsNaN(s) || float.IsInfinity(s))
                return 0f;
            return s;
        }

        public bool DrainAndMeasure(List<short> out16kPcm)
        {
            if (!_active || _capture == null) return false;
            try
            {
                double sumSq = 0, sumLow = 0, sumMid = 0, sumHigh = 0;
                int bandSamples = 0;
                double step16k = (double)_sampleRate / 16000.0;
                uint packetFrames;
                int guard = 0;

                int hrNext = _capture.GetNextPacketSize(out packetFrames);
                if (hrNext != 0)
                {
                    // Device invalidated / disconnected (e.g., AUDCLNT_E_DEVICE_INVALIDATED)
                    StopAndRelease();
                    return false;
                }

                while (packetFrames > 0 && guard++ < 24)
                {
                    IntPtr dataPtr;
                    uint numFrames, flags;
                    ulong devPos, qpcPos;
                    if (_capture.GetBuffer(out dataPtr, out numFrames, out flags, out devPos, out qpcPos) != 0)
                        break;

                    bool silent = (flags & 0x2) != 0;
                    int nFrames = (int)numFrames;
                    int frameStride = _channels * _bytesPerSample;

                    if (out16kPcm != null && nFrames > 0)
                    {
                        while (_resamplePhase < nFrames)
                        {
                            int fIdx = (int)_resamplePhase;
                            float s = (!silent && dataPtr != IntPtr.Zero)
                                ? ReadSampleInPlace(IntPtr.Add(dataPtr, fIdx * frameStride))
                                : 0f;
                            float boosted = s * 1.35f;
                            if (boosted > 1f) boosted = 1f;
                            else if (boosted < -1f) boosted = -1f;
                            int pcm16 = (int)Math.Round(boosted * 32767f);
                            out16kPcm.Add((short)pcm16);
                            _resamplePhase += step16k;
                        }
                        _resamplePhase -= nFrames;
                        if (_resamplePhase < 0) _resamplePhase = 0;
                    }

                    if (!silent && dataPtr != IntPtr.Zero && nFrames > 0)
                    {
                        int frameStep = Math.Max(1, nFrames / 240);
                        for (int f = 0; f < nFrames; f += frameStep)
                        {
                            float s = ReadSampleInPlace(IntPtr.Add(dataPtr, f * frameStride));

                            _lpLow += 0.06f * (s - _lpLow);
                            _lpMid += 0.30f * (s - _lpMid);
                            float low = _lpLow;
                            float mid = _lpMid - _lpLow;
                            float high = s - _lpMid;

                            sumSq += s * s;
                            sumLow += low * low;
                            sumMid += mid * mid;
                            sumHigh += high * high;
                            bandSamples++;
                        }
                    }

                    _capture.ReleaseBuffer(numFrames);
                    if (_capture.GetNextPacketSize(out packetFrames) != 0)
                    {
                        StopAndRelease();
                        return false;
                    }
                }

                if (bandSamples > 0)
                {
                    Rms = (float)Math.Min(1.0, Math.Sqrt(sumSq / bandSamples) * 3.6);
                    BandLow = (float)Math.Min(1.0, Math.Sqrt(sumLow / bandSamples) * 4.4);
                    BandMid = (float)Math.Min(1.0, Math.Sqrt(sumMid / bandSamples) * 5.2);
                    BandHigh = (float)Math.Min(1.0, Math.Sqrt(sumHigh / bandSamples) * 6.5);
                }
                else
                {
                    Rms *= 0.72f;
                    BandLow *= 0.72f;
                    BandMid *= 0.72f;
                    BandHigh *= 0.72f;
                }
                return true;
            }
            catch
            {
                StopAndRelease();
                return false;
            }
        }

        public void StopAndRelease()
        {
            _active = false;
            Rms = 0f;
            BandLow = 0f;
            BandMid = 0f;
            BandHigh = 0f;
            _lpLow = 0f;
            _lpMid = 0f;
            try
            {
                if (_client != null)
                {
                    try { _client.Stop(); } catch { }
                    try { _client.Reset(); } catch { }
                }
            }
            catch { }
            ComReleaseHelper.Release(ref _capture);
            ComReleaseHelper.Release(ref _client);
        }

        public void Dispose()
        {
            StopAndRelease();
        }
    }

    public static class VoiceTextAssembler
    {
        private static readonly Regex MultiSpace = new Regex(@"[ \t]{2,}", RegexOptions.Compiled);

        /// <summary>
        /// Pure, unit-testable token assembler that reconstructs 100% of Alice's animated word/space
        /// UIA Text spans without ever dropping or splitting words across line wraps.
        /// </summary>
        public static string AssembleParagraphTokens(IList<string> rawTokens)
        {
            if (rawTokens == null || rawTokens.Count == 0) return "";
            var sb = new StringBuilder(rawTokens.Count * 6);
            for (int i = 0; i < rawTokens.Count; i++)
            {
                string tok = rawTokens[i];
                if (tok == null) continue;
                string norm = tok.Replace("\r", " ").Replace("\n", " ");
                if (norm.Length == 0) continue;

                if (string.IsNullOrWhiteSpace(norm))
                {
                    if (sb.Length > 0 && sb[sb.Length - 1] != ' ')
                        sb.Append(' ');
                }
                else
                {
                    string trimmed = norm.Trim();
                    // If adjacent word spans have no explicit ' ' span between them, insert a space unless punctuation
                    if (sb.Length > 0 && sb[sb.Length - 1] != ' ')
                    {
                        char first = trimmed[0];
                        bool attachesLeft = first == '.' || first == ',' || first == '?' || first == '!' || first == ':' || first == ';' || first == ')' || first == '”' || first == '\'';
                        if (!attachesLeft)
                            sb.Append(' ');
                    }
                    sb.Append(trimmed);
                }
            }
            return MultiSpace.Replace(sb.ToString(), " ").Trim();
        }
    }

    internal static class NativeWin32
    {
        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct WINDOWPLACEMENT
        {
            public int length;
            public uint flags;
            public uint showCmd;
            public POINT ptMinPosition;
            public POINT ptMaxPosition;
            public RECT rcNormalPosition;
        }

        public const int GWL_EXSTYLE = -20;
        public const long WS_EX_TRANSPARENT = 0x00000020L;
        public const long WS_EX_LAYERED = 0x00080000L;
        public const uint LWA_ALPHA = 0x00000002u;

        public const int SW_SHOWMAXIMIZED = 3;
        public const int SW_SHOWNOACTIVATE = 4;
        public const int SW_MINIMIZE = 6;
        public const uint WPF_RESTORETOMAXIMIZED = 0x0002u;

        public const uint SWP_NOSIZE = 0x0001u;
        public const uint SWP_NOMOVE = 0x0002u;
        public const uint SWP_NOZORDER = 0x0004u;
        public const uint SWP_NOACTIVATE = 0x0010u;
        public const uint SWP_FRAMECHANGED = 0x0020u;
        public static readonly IntPtr HWND_BOTTOM = new IntPtr(1);

        public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000u;
        public const uint STILL_ACTIVE = 259u;

        [DllImport("user32.dll")]
        public static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
        public static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        public static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll")]
        public static extern bool SetLayeredWindowAttributes(IntPtr hWnd, uint crKey, byte bAlpha, uint dwFlags);

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        public static extern bool GetWindowPlacement(IntPtr hWnd, ref WINDOWPLACEMENT lpwndpl);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetExitCodeProcess(IntPtr hProcess, out uint lpExitCode);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern bool QueryFullProcessImageNameW(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref uint lpdwSize);
    }

    internal static class VoiceSyncProgram
    {
        private static readonly object OutLock = new object();
        private static volatile float LatestMicPeak = 0f;
        private static volatile float LatestAlicePeak = 0f;
        private static volatile bool VoiceCardOpen = false;
        private static volatile bool VoiceMicMuted = false;
        private static volatile bool ShouldExit = false;

        private static readonly object PidCacheLock = new object();
        private static readonly Dictionary<uint, bool> PidIsAliceCache = new Dictionary<uint, bool>();
        private static DateTime _nextPidPruneUtc = DateTime.UtcNow.AddSeconds(30);

        private static void EmitJson(string jsonLine)
        {
            lock (OutLock)
            {
                try
                {
                    Console.Out.WriteLine(jsonLine);
                    Console.Out.Flush();
                }
                catch
                {
                    ShouldExit = true;
                    SmartBackgroundParker.SignalShutdown();
                }
            }
        }

        private static string EscapeJson(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length + 12);
            foreach (char c in s)
            {
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\n': sb.Append(" "); break;
                    case '\r': break;
                    case '\t': sb.Append(" "); break;
                    default:
                        if (c >= 32) sb.Append(c);
                        break;
                }
            }
            return sb.ToString().Trim();
        }

        private static bool IsProcessAliveFast(uint pid)
        {
            if (pid == 0) return false;
            IntPtr hProc = NativeWin32.OpenProcess(NativeWin32.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (hProc == IntPtr.Zero) return false;
            try
            {
                uint code;
                if (NativeWin32.GetExitCodeProcess(hProc, out code))
                    return code == NativeWin32.STILL_ACTIVE;
                return false;
            }
            finally
            {
                NativeWin32.CloseHandle(hProc);
            }
        }

        private static bool CheckIsAlicePidUncached(uint pid)
        {
            if (pid == 0) return false;
            IntPtr hProc = NativeWin32.OpenProcess(NativeWin32.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (hProc != IntPtr.Zero)
            {
                try
                {
                    var sb = new StringBuilder(512);
                    uint sz = (uint)sb.Capacity;
                    if (NativeWin32.QueryFullProcessImageNameW(hProc, 0, sb, ref sz) && sz > 0)
                    {
                        string exeName = Path.GetFileNameWithoutExtension(sb.ToString()).ToLowerInvariant();
                        return exeName.Contains("antigravity") || exeName.StartsWith("agy-desktop");
                    }
                }
                catch { }
                finally
                {
                    NativeWin32.CloseHandle(hProc);
                }
            }

            try
            {
                using (Process p = Process.GetProcessById((int)pid))
                {
                    string pn = (p.ProcessName ?? "").ToLowerInvariant();
                    return pn.Contains("antigravity") || pn.StartsWith("agy-desktop");
                }
            }
            catch
            {
                return false;
            }
        }

        private static bool IsAliceProcess(uint pid)
        {
            if (pid == 0) return false;
            DateTime now = DateTime.UtcNow;

            lock (PidCacheLock)
            {
                if (now >= _nextPidPruneUtc)
                {
                    _nextPidPruneUtc = now.AddSeconds(30);
                    if (PidIsAliceCache.Count > 0)
                    {
                        var deadPids = new List<uint>();
                        foreach (KeyValuePair<uint, bool> kv in PidIsAliceCache)
                        {
                            if (!IsProcessAliveFast(kv.Key))
                                deadPids.Add(kv.Key);
                        }
                        for (int i = 0; i < deadPids.Count; i++)
                        {
                            PidIsAliceCache.Remove(deadPids[i]);
                        }
                    }
                }

                bool cached;
                if (PidIsAliceCache.TryGetValue(pid, out cached))
                    return cached;
            }

            bool match = CheckIsAlicePidUncached(pid);
            lock (PidCacheLock)
            {
                PidIsAliceCache[pid] = match;
            }
            return match;
        }

        private static bool ReadAliceSessionPeak(IAudioSessionManager2 mgr2, out float peakOut)
        {
            peakOut = 0f;
            if (mgr2 == null) return false;
            IAudioSessionEnumerator enumerator = null;
            try
            {
                if (mgr2.GetSessionEnumerator(out enumerator) != 0 || enumerator == null)
                    return false;
                int count;
                if (enumerator.GetCount(out count) != 0)
                    return false;

                float maxPeak = 0f;
                for (int i = 0; i < count; i++)
                {
                    IAudioSessionControl ctrl = null;
                    try
                    {
                        if (enumerator.GetSession(i, out ctrl) != 0 || ctrl == null)
                            continue;
                        var ctrl2 = ctrl as IAudioSessionControl2;
                        var meter = ctrl as IAudioMeterInformation;
                        if (ctrl2 != null && meter != null)
                        {
                            uint pid;
                            if (ctrl2.GetProcessId(out pid) == 0 && IsAliceProcess(pid))
                            {
                                float pk;
                                if (meter.GetPeakValue(out pk) == 0 && pk > maxPeak)
                                    maxPeak = pk;
                            }
                        }
                    }
                    finally
                    {
                        ComReleaseHelper.Release(ref ctrl);
                    }
                }
                peakOut = maxPeak;
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                ComReleaseHelper.Release(ref enumerator);
            }
        }

        private static bool AcquireRenderSessionManager(
            IMMDeviceEnumerator devEnum,
            ref IMMDevice renderDev,
            ref IAudioSessionManager2 sessionMgr2)
        {
            ComReleaseHelper.Release(ref sessionMgr2);
            ComReleaseHelper.Release(ref renderDev);
            if (devEnum == null) return false;
            try
            {
                if (devEnum.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eConsole, out renderDev) == 0 && renderDev != null)
                {
                    Guid iidMgr2 = typeof(IAudioSessionManager2).GUID;
                    object mgrObj;
                    if (renderDev.Activate(ref iidMgr2, 0x17, IntPtr.Zero, out mgrObj) == 0 && mgrObj != null)
                    {
                        sessionMgr2 = mgrObj as IAudioSessionManager2;
                        if (sessionMgr2 == null)
                            ComReleaseHelper.Release(ref mgrObj);
                        return sessionMgr2 != null;
                    }
                }
            }
            catch { }
            return false;
        }

        private static void RunWasapiAudioLoop()
        {
            IMMDeviceEnumerator devEnum = null;
            IMMDevice renderDev = null;
            IMMDevice captureDev = null;
            IAudioSessionManager2 sessionMgr2 = null;
            IAudioMeterInformation micMeter = null;
            var micBands = new SharedBandAnalyzer();
            var loopBands = new SharedBandAnalyzer();
            bool micCaptureOpen = false;
            DateTime nextRenderCheckUtc = DateTime.UtcNow.AddSeconds(8);

            try
            {
                devEnum = (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObject());
                AcquireRenderSessionManager(devEnum, ref renderDev, ref sessionMgr2);
                // CRITICAL: Do NOT open captureDev / micBands at startup!
                // Dynamic On-Demand Mic Capture keeps Windows 11 Taskbar Mic Privacy LED completely OFF at idle.
            }
            catch { }

            int quietTicks = 8; // Start quiet so we don't spin or open loopback until active
            while (!ShouldExit)
            {
                bool isVoiceOpen = VoiceCardOpen;
                bool wantMicCapture = isVoiceOpen && !VoiceMicMuted;
                float alicePk = 0f;

                try
                {
                    // 1. Dynamic On-Demand Microphone Capture: open ONLY while VoiceCardOpen && !VoiceMicMuted
                    if (wantMicCapture && !micCaptureOpen)
                    {
                        if (devEnum != null)
                        {
                            if (devEnum.GetDefaultAudioEndpoint(EDataFlow.eCapture, ERole.eCommunications, out captureDev) != 0 || captureDev == null)
                                devEnum.GetDefaultAudioEndpoint(EDataFlow.eCapture, ERole.eConsole, out captureDev);
                            if (captureDev != null)
                            {
                                Guid iidMeter = typeof(IAudioMeterInformation).GUID;
                                object mObj;
                                if (captureDev.Activate(ref iidMeter, 0x17, IntPtr.Zero, out mObj) == 0 && mObj != null)
                                {
                                    micMeter = mObj as IAudioMeterInformation;
                                    if (micMeter == null)
                                        ComReleaseHelper.Release(ref mObj);
                                }
                                micBands.Init(captureDev, false);
                                micCaptureOpen = true;
                            }
                        }
                    }
                    else if (!wantMicCapture && micCaptureOpen)
                    {
                        micBands.StopAndRelease();
                        ComReleaseHelper.Release(ref micMeter);
                        ComReleaseHelper.Release(ref captureDev);
                        micCaptureOpen = false;
                        LatestMicPeak = 0f;
                    }

                    // 2. Read Alice per-process audio session peak (with proper RCW release + endpoint hot-swap recovery)
                    if (sessionMgr2 == null || !ReadAliceSessionPeak(sessionMgr2, out alicePk))
                    {
                        if (DateTime.UtcNow >= nextRenderCheckUtc)
                        {
                            loopBands.StopAndRelease();
                            AcquireRenderSessionManager(devEnum, ref renderDev, ref sessionMgr2);
                            nextRenderCheckUtc = DateTime.UtcNow.AddSeconds(5);
                        }
                    }

                    // 3. Only run render loopback 3-band EQ analyzer while Voice Mode is open or Alice is audible
                    bool wantLoopBands = isVoiceOpen || alicePk > 0.004f || quietTicks < 8;
                    if (wantLoopBands)
                    {
                        if (!loopBands.IsActive && renderDev != null)
                            loopBands.Init(renderDev, true);
                        if (loopBands.IsActive && !loopBands.DrainAndMeasure(null))
                        {
                            AcquireRenderSessionManager(devEnum, ref renderDev, ref sessionMgr2);
                        }
                    }
                    else if (loopBands.IsActive)
                    {
                        loopBands.StopAndRelease();
                    }

                    float micPk = 0f;
                    if (wantMicCapture && micCaptureOpen)
                    {
                        if (!micBands.DrainAndMeasure(null))
                        {
                            // Mic endpoint invalidated (headset hot-swap); release so next tick re-acquires cleanly
                            micBands.StopAndRelease();
                            ComReleaseHelper.Release(ref micMeter);
                            ComReleaseHelper.Release(ref captureDev);
                            micCaptureOpen = false;
                        }
                        else
                        {
                            micPk = micBands.Rms;
                            if (micMeter != null)
                            {
                                float hwMic;
                                if (micMeter.GetPeakValue(out hwMic) == 0 && hwMic > micPk)
                                    micPk = hwMic;
                            }
                        }
                    }

                    float gatedMic = wantMicCapture ? micPk : 0f;
                    LatestMicPeak = gatedMic;
                    LatestAlicePeak = alicePk;

                    float b0 = 0f, b1 = 0f, b2 = 0f;
                    if (alicePk > 0.006f)
                    {
                        float scale = Math.Min(1.6f, Math.Max(0.45f, alicePk * 2.2f));
                        b0 = Math.Min(1f, Math.Max(alicePk * 0.85f, loopBands.BandLow * scale));
                        b1 = Math.Min(1f, Math.Max(alicePk * 0.95f, loopBands.BandMid * scale));
                        b2 = Math.Min(1f, Math.Max(alicePk * 0.65f, loopBands.BandHigh * scale));
                    }
                    else if (gatedMic > 0.010f)
                    {
                        b0 = Math.Min(1f, micBands.BandLow * 1.3f);
                        b1 = Math.Min(1f, micBands.BandMid * 1.3f);
                        b2 = Math.Min(1f, micBands.BandHigh * 1.3f);
                    }

                    bool hasSignal = isVoiceOpen || alicePk > 0.005f;
                    if (hasSignal || quietTicks < 8)
                    {
                        if (!hasSignal) quietTicks++;
                        else quietTicks = 0;

                        string line = string.Format(
                            CultureInfo.InvariantCulture,
                            "{{\"ev\":\"audio\",\"voiceOpen\":{0},\"mic\":{1:F3},\"alice\":{2:F3},\"bands\":[{3:F3},{4:F3},{5:F3}]}}",
                            isVoiceOpen ? "true" : "false",
                            gatedMic,
                            alicePk,
                            b0, b1, b2
                        );
                        EmitJson(line);
                    }
                }
                catch { }

                // Throttle idle render session check to ~9.1 Hz (110ms) when VoiceCardOpen == false; 22ms when active
                Thread.Sleep((isVoiceOpen || alicePk > 0.005f) ? 22 : 110);
            }

            micBands.Dispose();
            loopBands.Dispose();
            ComReleaseHelper.Release(ref micMeter);
            ComReleaseHelper.Release(ref captureDev);
            ComReleaseHelper.Release(ref sessionMgr2);
            ComReleaseHelper.Release(ref renderDev);
            ComReleaseHelper.Release(ref devEnum);
        }

        private static AutomationElement FindBottomDockForWindow(AutomationElement agyWin, CacheRequest basicCache)
        {
            try
            {
                Condition dockSearchCond = new OrCondition(
                    new PropertyCondition(AutomationElement.NameProperty, "Voice mode"),
                    new PropertyCondition(AutomationElement.NameProperty, "Message input")
                );

                AutomationElement anchor;
                using (basicCache.Activate())
                {
                    anchor = agyWin.FindFirst(TreeScope.Descendants, dockSearchCond);
                }
                if (anchor == null) return null;

                TreeWalker rw = TreeWalker.RawViewWalker;
                string anchorName = "";
                try { anchorName = anchor.Cached.Name ?? ""; } catch { }
                if (anchorName == "Voice mode")
                {
                    AutomationElement parentDock = rw.GetParent(anchor, basicCache);
                    if (parentDock != null) return parentDock;
                }

                AutomationElement cur = anchor;
                AutomationElement best = null;
                for (int d = 0; d <= 8 && cur != null; d++)
                {
                    string cls = "";
                    try { cls = cur.Cached.ClassName ?? ""; }
                    catch
                    {
                        try { cls = cur.Current.ClassName ?? ""; } catch { }
                    }
                    if (cls.Contains("flex-col") && cls.Contains("isolate") && cls.Contains("h-full"))
                        return cur;
                    if (d == 8) best = cur;
                    cur = rw.GetParent(cur, basicCache);
                }
                return best;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Keeps Antigravity's Chromium renderer & Windows UIA Voice Mode DOM streaming live at 60+ FPS
        /// when the user minimizes Antigravity during an active Voice Mode call.
        /// Parked on a ManualResetEvent (0.0% idle CPU) whenever _parkedHwnd == IntPtr.Zero.
        /// </summary>
        private static class SmartBackgroundParker
        {
            private static readonly object ParkLock = new object();
            private static readonly ManualResetEvent ParkWakeEvent = new ManualResetEvent(false);
            private static IntPtr _parkedHwnd = IntPtr.Zero;
            private static long _origExStyle = 0;
            private static bool _wasMaximized = false;
            private static DateTime _parkedAtUtc = DateTime.MinValue;

            public static bool IsParked
            {
                get { lock (ParkLock) { return _parkedHwnd != IntPtr.Zero; } }
            }

            public static IntPtr ParkedHwnd
            {
                get { lock (ParkLock) { return _parkedHwnd; } }
            }

            public static void SignalShutdown()
            {
                try { ParkWakeEvent.Set(); } catch { }
            }

            public static void RecoverOrphanedAliceWindows()
            {
                try
                {
                    NativeWin32.EnumWindows((hWnd, lParam) =>
                    {
                        try
                        {
                            uint pid;
                            NativeWin32.GetWindowThreadProcessId(hWnd, out pid);
                            if (pid != 0 && IsAliceProcess(pid))
                            {
                                long ex = NativeWin32.GetWindowLongPtr(hWnd, NativeWin32.GWL_EXSTYLE).ToInt64();
                                if ((ex & NativeWin32.WS_EX_TRANSPARENT) != 0)
                                {
                                    NativeWin32.SetLayeredWindowAttributes(hWnd, 0, 255, NativeWin32.LWA_ALPHA);
                                    long cleanEx = ex & ~(NativeWin32.WS_EX_TRANSPARENT | NativeWin32.WS_EX_LAYERED);
                                    NativeWin32.SetWindowLongPtr(hWnd, NativeWin32.GWL_EXSTYLE, new IntPtr(cleanEx));
                                    NativeWin32.SetWindowPos(
                                        hWnd, IntPtr.Zero, 0, 0, 0, 0,
                                        NativeWin32.SWP_NOMOVE | NativeWin32.SWP_NOSIZE | NativeWin32.SWP_NOZORDER | NativeWin32.SWP_NOACTIVATE | NativeWin32.SWP_FRAMECHANGED);
                                }
                            }
                        }
                        catch { }
                        return true;
                    }, IntPtr.Zero);
                }
                catch { }
            }

            public static bool TryParkMinimizedWindow(IntPtr agyHwnd, bool wasMaximizedHint)
            {
                if (agyHwnd == IntPtr.Zero || !NativeWin32.IsWindow(agyHwnd) || !NativeWin32.IsIconic(agyHwnd))
                    return false;

                // Allow Windows 11 minimize transition to finish shifting foreground focus away first
                Thread.Sleep(110);

                lock (ParkLock)
                {
                    if (_parkedHwnd != IntPtr.Zero)
                        return _parkedHwnd == agyHwnd;
                    if (!NativeWin32.IsWindow(agyHwnd) || !NativeWin32.IsIconic(agyHwnd))
                        return false;
                    if (NativeWin32.GetForegroundWindow() == agyHwnd)
                        return false;

                    var wp = new NativeWin32.WINDOWPLACEMENT();
                    wp.length = Marshal.SizeOf(typeof(NativeWin32.WINDOWPLACEMENT));
                    bool gotWp = NativeWin32.GetWindowPlacement(agyHwnd, ref wp);
                    bool wasMax = wasMaximizedHint || (gotWp && (wp.flags & NativeWin32.WPF_RESTORETOMAXIMIZED) != 0);

                    long rawEx = NativeWin32.GetWindowLongPtr(agyHwnd, NativeWin32.GWL_EXSTYLE).ToInt64();
                    long cleanOrigEx = rawEx & ~(NativeWin32.WS_EX_TRANSPARENT | NativeWin32.WS_EX_LAYERED);
                    long parkedEx = cleanOrigEx | NativeWin32.WS_EX_LAYERED | NativeWin32.WS_EX_TRANSPARENT;

                    NativeWin32.SetWindowLongPtr(agyHwnd, NativeWin32.GWL_EXSTYLE, new IntPtr(parkedEx));
                    NativeWin32.SetLayeredWindowAttributes(agyHwnd, 0, 1, NativeWin32.LWA_ALPHA);
                    NativeWin32.ShowWindow(agyHwnd, NativeWin32.SW_SHOWNOACTIVATE);
                    NativeWin32.SetWindowPos(
                        agyHwnd,
                        NativeWin32.HWND_BOTTOM,
                        0, 0, 0, 0,
                        NativeWin32.SWP_NOMOVE | NativeWin32.SWP_NOSIZE | NativeWin32.SWP_NOACTIVATE | NativeWin32.SWP_FRAMECHANGED);

                    _parkedHwnd = agyHwnd;
                    _origExStyle = cleanOrigEx;
                    _wasMaximized = wasMax;
                    _parkedAtUtc = DateTime.UtcNow;
                    if (!ShouldExit)
                        ParkWakeEvent.Set();

                    EmitJson(string.Format(
                        CultureInfo.InvariantCulture,
                        "{{\"ev\":\"agy_park\",\"parked\":true,\"hwnd\":{0},\"origEx\":{1}}}",
                        agyHwnd.ToInt64(),
                        (uint)(cleanOrigEx & 0xFFFFFFFFL)));
                    return true;
                }
            }

            public static void Unpark(bool restoreVisibleToUser, bool reMinimize)
            {
                IntPtr h;
                long origEx;
                bool wasMax;

                lock (ParkLock)
                {
                    if (_parkedHwnd == IntPtr.Zero)
                    {
                        if (!ShouldExit)
                            ParkWakeEvent.Reset();
                        return;
                    }
                    h = _parkedHwnd;
                    origEx = _origExStyle;
                    wasMax = _wasMaximized;
                    _parkedHwnd = IntPtr.Zero;
                    _origExStyle = 0;
                    _wasMaximized = false;
                    if (!ShouldExit)
                        ParkWakeEvent.Reset();
                }

                try
                {
                    if (NativeWin32.IsWindow(h))
                    {
                        NativeWin32.SetLayeredWindowAttributes(h, 0, 255, NativeWin32.LWA_ALPHA);
                        NativeWin32.SetWindowLongPtr(h, NativeWin32.GWL_EXSTYLE, new IntPtr(origEx));
                        NativeWin32.SetWindowPos(
                            h, IntPtr.Zero, 0, 0, 0, 0,
                            NativeWin32.SWP_NOMOVE | NativeWin32.SWP_NOSIZE | NativeWin32.SWP_NOZORDER | NativeWin32.SWP_NOACTIVATE | NativeWin32.SWP_FRAMECHANGED);

                        if (restoreVisibleToUser)
                        {
                            if (wasMax)
                                NativeWin32.ShowWindow(h, NativeWin32.SW_SHOWMAXIMIZED);
                            else
                                NativeWin32.SetWindowPos(
                                    h, IntPtr.Zero, 0, 0, 0, 0,
                                    NativeWin32.SWP_NOMOVE | NativeWin32.SWP_NOSIZE | NativeWin32.SWP_NOZORDER | NativeWin32.SWP_NOACTIVATE | NativeWin32.SWP_FRAMECHANGED);
                        }
                        else if (reMinimize)
                        {
                            NativeWin32.ShowWindow(h, NativeWin32.SW_MINIMIZE);
                        }
                    }
                }
                catch { }

                EmitJson("{\"ev\":\"agy_park\",\"parked\":false}");
            }

            public static void RunFastWatchLoop()
            {
                while (!ShouldExit)
                {
                    // Completely sleep on kernel event (0% CPU) whenever no window is parked!
                    ParkWakeEvent.WaitOne();
                    if (ShouldExit) break;

                    try
                    {
                        IntPtr h = ParkedHwnd;
                        if (h == IntPtr.Zero)
                            continue;

                        if (!NativeWin32.IsWindow(h))
                        {
                            Unpark(false, false);
                            continue;
                        }

                        double ageMs;
                        lock (ParkLock) { ageMs = (DateTime.UtcNow - _parkedAtUtc).TotalMilliseconds; }
                        if (ageMs > 220.0)
                        {
                            // If user clicked Antigravity on Taskbar or selected it via Alt+Tab, restore immediately!
                            if (NativeWin32.GetForegroundWindow() == h)
                            {
                                Unpark(true, false);
                                continue;
                            }
                            else if (!NativeWin32.IsIconic(h))
                            {
                                // Keep parked window tucked at HWND_BOTTOM so it stays out of Z-order
                                NativeWin32.SetWindowPos(
                                    h,
                                    NativeWin32.HWND_BOTTOM,
                                    0, 0, 0, 0,
                                    NativeWin32.SWP_NOMOVE | NativeWin32.SWP_NOSIZE | NativeWin32.SWP_NOACTIVATE);
                            }
                        }
                    }
                    catch { }

                    Thread.Sleep(25);
                }
            }
        }

        /// <summary>
        /// Event-driven FileSystemWatcher over ~/.gemini/antigravity/voice_chats/*.json
        /// (completely eliminating the 545-directory brain/ NTFS scan storm; falls back softly if folder is absent).
        /// </summary>
        internal static class TranscriptFallback
        {
            private static readonly object WatcherLock = new object();
            private static FileSystemWatcher _vcWatcher = null;
            private static DateTime _nextDirProbeUtc = DateTime.MinValue;
            private static string _latestVoiceChatPath = null;
            private static int _vcDirtyGen = 0;
            private static int _vcProcessedGen = -1;

            private static string _cachedWho = "alice";
            private static string _cachedText = "";
            private static string _cachedPrevUser = "";
            private static DateTime _cachedSourceUtc = DateTime.MinValue;

            private static readonly Regex VoiceChatLineRx = new Regex(
                @"\{""role"":""(ROLE_USER|ROLE_VOICE)"",""text"":""((?:[^""\\]|\\.)*)""[^}]*\}",
                RegexOptions.Compiled);

            private static string UnescapeJsonString(string s)
            {
                if (string.IsNullOrEmpty(s)) return "";
                return s.Replace("\\\"", "\"")
                        .Replace("\\n", " ")
                        .Replace("\\r", "")
                        .Replace("\\t", " ")
                        .Replace("\\\\", "\\")
                        .Trim();
            }

            public static bool ParseActiveVoiceChatJson(string json, out string who, out string text, out string prevUser)
            {
                who = "";
                text = "";
                prevUser = "";
                if (string.IsNullOrEmpty(json)) return false;

                int lastStart = json.LastIndexOf("\"startedAt\"", StringComparison.Ordinal);
                if (lastStart < 0) return false;

                string tailChat = json.Substring(lastStart);
                // If this chat entry already has "stoppedAt", the voice call has ended — never emit stale history!
                if (tailChat.IndexOf("\"stoppedAt\"", StringComparison.Ordinal) >= 0)
                    return false;

                string latestUser = "";
                string latestVoice = "";
                string latestWho = "";

                MatchCollection matches = VoiceChatLineRx.Matches(tailChat);
                for (int i = 0; i < matches.Count; i++)
                {
                    string role = matches[i].Groups[1].Value;
                    string val = UnescapeJsonString(matches[i].Groups[2].Value);
                    if (string.IsNullOrWhiteSpace(val)) continue;
                    if (role == "ROLE_USER")
                    {
                        latestUser = val;
                        latestWho = "you";
                    }
                    else if (role == "ROLE_VOICE")
                    {
                        latestVoice = val;
                        latestWho = "alice";
                    }
                }

                if (string.IsNullOrEmpty(latestWho)) return false;
                who = latestWho;
                text = (latestWho == "you") ? latestUser : latestVoice;
                prevUser = (latestWho == "alice") ? latestUser : "";
                return !string.IsNullOrWhiteSpace(text);
            }

            private static void OnVoiceChatFsEvent(object sender, FileSystemEventArgs e)
            {
                if (e == null || string.IsNullOrEmpty(e.FullPath)) return;
                if (!e.FullPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return;
                lock (WatcherLock)
                {
                    _latestVoiceChatPath = e.FullPath;
                }
                Interlocked.Increment(ref _vcDirtyGen);
            }

            private static void EnsureVoiceChatsWatcher()
            {
                if (_vcWatcher != null) return;
                DateTime now = DateTime.UtcNow;
                if (now < _nextDirProbeUtc) return;
                _nextDirProbeUtc = now.AddSeconds(10.0);

                try
                {
                    string voiceChatsDir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                        ".gemini", "antigravity", "voice_chats");
                    if (!Directory.Exists(voiceChatsDir))
                        return; // Soft fallback when folder does not exist yet

                    lock (WatcherLock)
                    {
                        if (_vcWatcher != null) return;

                        // Seed once with newest existing .json file in voice_chats
                        string bestPath = null;
                        DateTime bestTime = DateTime.MinValue;
                        string[] files = Directory.GetFiles(voiceChatsDir, "*.json");
                        for (int i = 0; i < files.Length; i++)
                        {
                            DateTime wt = File.GetLastWriteTimeUtc(files[i]);
                            if (wt > bestTime)
                            {
                                bestTime = wt;
                                bestPath = files[i];
                            }
                        }
                        if (bestPath != null)
                        {
                            _latestVoiceChatPath = bestPath;
                            Interlocked.Increment(ref _vcDirtyGen);
                        }

                        var fsw = new FileSystemWatcher(voiceChatsDir, "*.json");
                        fsw.NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size;
                        fsw.IncludeSubdirectories = false;
                        fsw.Created += OnVoiceChatFsEvent;
                        fsw.Changed += OnVoiceChatFsEvent;
                        fsw.Renamed += (s, ev) => OnVoiceChatFsEvent(s, ev);
                        fsw.Error += (s, ev) =>
                        {
                            lock (WatcherLock)
                            {
                                try { if (_vcWatcher != null) _vcWatcher.Dispose(); } catch { }
                                _vcWatcher = null;
                            }
                        };
                        fsw.EnableRaisingEvents = true;
                        _vcWatcher = fsw;
                    }
                }
                catch
                {
                    // Soft fallback: never throw if folder is missing or inaccessible
                }
            }

            private static string ReadTailUtf8(string path, long fileLen, int maxBytes)
            {
                int readBytes = (int)Math.Min(maxBytes, fileLen);
                if (readBytes <= 0) return "";
                byte[] buf = new byte[readBytes];
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    if (fileLen > readBytes)
                        fs.Seek(fileLen - readBytes, SeekOrigin.Begin);
                    int offset = 0;
                    while (offset < readBytes)
                    {
                        int n = fs.Read(buf, offset, readBytes - offset);
                        if (n <= 0) break;
                        offset += n;
                    }
                }
                return Encoding.UTF8.GetString(buf);
            }

            public static bool TryGetLatestActive(out string who, out string text, out string prevUser, out DateTime writeUtc)
            {
                who = _cachedWho;
                text = _cachedText;
                prevUser = _cachedPrevUser;
                writeUtc = _cachedSourceUtc;

                try
                {
                    EnsureVoiceChatsWatcher();

                    int curGen = Volatile.Read(ref _vcDirtyGen);
                    if (curGen != _vcProcessedGen)
                    {
                        string targetPath;
                        lock (WatcherLock)
                        {
                            targetPath = _latestVoiceChatPath;
                        }
                        _vcProcessedGen = curGen;

                        if (!string.IsNullOrEmpty(targetPath) && File.Exists(targetPath))
                        {
                            FileInfo vfi = new FileInfo(targetPath);
                            if (vfi.Length > 0)
                            {
                                string vcTail = ReadTailUtf8(targetPath, vfi.Length, 65536);
                                string pWho, pText, pPrev;
                                if (ParseActiveVoiceChatJson(vcTail, out pWho, out pText, out pPrev))
                                {
                                    _cachedWho = pWho;
                                    _cachedText = pText;
                                    _cachedPrevUser = pPrev;
                                    _cachedSourceUtc = vfi.LastWriteTimeUtc;
                                }
                            }
                        }
                    }

                    DateTime now = DateTime.UtcNow;
                    who = _cachedWho;
                    text = _cachedText;
                    prevUser = _cachedPrevUser;
                    writeUtc = _cachedSourceUtc;
                    return !string.IsNullOrWhiteSpace(text) && (now - _cachedSourceUtc).TotalSeconds <= 15.0;
                }
                catch
                {
                    return false;
                }
            }
        }

        private sealed class AliceDockEntry
        {
            public IntPtr Hwnd;
            public AutomationElement Dock;
        }

        /// <summary>
        /// Walks the prefetched CacheRequest(TreeScope.Subtree) voiceGroup in-memory with ZERO cross-process UIA RPCs.
        /// Preserves exact pre-order semantics of the Voice Mode callbar / transcript body token collector.
        /// </summary>
        private static void WalkCachedVoiceSubtree(
            AutomationElement node,
            ref bool passedEndButton,
            ref bool micMuted,
            ref string headerWho,
            List<string> rawTokens,
            int buttonAncestorTtl,
            int callbarAncestorTtl,
            bool isRoot)
        {
            if (node == null) return;

            int nextButtonTtl = buttonAncestorTtl > 0 ? buttonAncestorTtl - 1 : 0;
            int nextCallbarTtl = callbarAncestorTtl > 0 ? callbarAncestorTtl - 1 : 0;

            if (!isRoot)
            {
                ControlType ct = null;
                string nm = "";
                string cls = "";
                bool isCtrl = true;
                try
                {
                    ct = node.Cached.ControlType;
                    nm = node.Cached.Name ?? "";
                    cls = node.Cached.ClassName ?? "";
                    isCtrl = node.Cached.IsControlElement;
                }
                catch
                {
                    return;
                }

                if (cls.Contains("callbar"))
                    nextCallbarTtl = 3;

                if (isCtrl && ct == ControlType.Button)
                {
                    if (nm.IndexOf("Unmute mic", StringComparison.OrdinalIgnoreCase) >= 0)
                        micMuted = true;
                    if (nm.IndexOf("End", StringComparison.OrdinalIgnoreCase) >= 0)
                        passedEndButton = true;
                    nextButtonTtl = 3;
                }
                else if (isCtrl && ct == ControlType.Text)
                {
                    if (!passedEndButton)
                    {
                        string hTrim = nm.Trim();
                        if (hTrim.Equals("You", StringComparison.OrdinalIgnoreCase))
                            headerWho = "you";
                        else if (hTrim.Equals("Antigravity", StringComparison.OrdinalIgnoreCase))
                            headerWho = "alice";
                    }
                    else if (buttonAncestorTtl == 0 && callbarAncestorTtl == 0)
                    {
                        rawTokens.Add(nm);
                    }
                }
            }

            AutomationElementCollection kids = null;
            try { kids = node.CachedChildren; } catch { kids = null; }
            if (kids != null)
            {
                int count = kids.Count;
                for (int i = 0; i < count; i++)
                {
                    WalkCachedVoiceSubtree(
                        kids[i],
                        ref passedEndButton,
                        ref micMuted,
                        ref headerWho,
                        rawTokens,
                        nextButtonTtl,
                        nextCallbarTtl,
                        false);
                }
            }
        }

        private static List<IntPtr> EnumAliceTopWindowsFast()
        {
            var hwnds = new List<IntPtr>(4);
            try
            {
                NativeWin32.EnumWindows((hWnd, lParam) =>
                {
                    try
                    {
                        if (!NativeWin32.IsWindowVisible(hWnd) && SmartBackgroundParker.ParkedHwnd != hWnd)
                            return true;
                        uint pid;
                        NativeWin32.GetWindowThreadProcessId(hWnd, out pid);
                        if (pid != 0 && IsAliceProcess(pid))
                            hwnds.Add(hWnd);
                    }
                    catch { }
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
            return hwnds;
        }

        private static void RunUiaVoiceCardWatcher()
        {
            var cachedDocks = new List<AliceDockEntry>();
            string lastUiaBody = "";
            string lastUiaWho = "alice";
            DateTime lastUiaChangeUtc = DateTime.MinValue;
            DateTime nextWindowProbeUtc = DateTime.MinValue;
            string lastSignature = "";
            string lastYouPartialEmitted = "";
            string rememberedUserTurn = "";
            IntPtr activeVoiceHwnd = IntPtr.Zero;
            bool activeVoiceWasMaximized = false;
            int missingVoiceTicks = 0;

            // Reusable CacheRequests on this MTA thread eliminate ~700 cross-process UIA RPCs per tick
            var basicNodeCache = new CacheRequest();
            basicNodeCache.Add(AutomationElement.NameProperty);
            basicNodeCache.Add(AutomationElement.ClassNameProperty);
            basicNodeCache.Add(AutomationElement.ControlTypeProperty);
            basicNodeCache.TreeScope = TreeScope.Element;

            var dockChildrenCache = new CacheRequest();
            dockChildrenCache.Add(AutomationElement.NameProperty);
            dockChildrenCache.Add(AutomationElement.ClassNameProperty);
            dockChildrenCache.Add(AutomationElement.ControlTypeProperty);
            dockChildrenCache.TreeScope = TreeScope.Element | TreeScope.Children;

            var voiceSubtreeCache = new CacheRequest();
            voiceSubtreeCache.Add(AutomationElement.NameProperty);
            voiceSubtreeCache.Add(AutomationElement.ClassNameProperty);
            voiceSubtreeCache.Add(AutomationElement.ControlTypeProperty);
            voiceSubtreeCache.Add(AutomationElement.IsControlElementProperty);
            voiceSubtreeCache.TreeFilter = Automation.RawViewCondition;
            voiceSubtreeCache.TreeScope = TreeScope.Subtree;

            while (!ShouldExit)
            {
                try
                {
                    if (activeVoiceHwnd != IntPtr.Zero && NativeWin32.IsWindow(activeVoiceHwnd) && NativeWin32.IsIconic(activeVoiceHwnd))
                    {
                        if (SmartBackgroundParker.TryParkMinimizedWindow(activeVoiceHwnd, activeVoiceWasMaximized))
                        {
                            cachedDocks.Clear();
                            nextWindowProbeUtc = DateTime.MinValue;
                        }
                    }

                    // Prune closed HWNDs from cachedDocks without throwing away valid live docks!
                    for (int i = cachedDocks.Count - 1; i >= 0; i--)
                    {
                        if (cachedDocks[i].Hwnd == IntPtr.Zero || !NativeWin32.IsWindow(cachedDocks[i].Hwnd))
                            cachedDocks.RemoveAt(i);
                    }

                    DateTime now = DateTime.UtcNow;
                    if (cachedDocks.Count == 0 || now >= nextWindowProbeUtc)
                    {
                        List<IntPtr> aliceHwnds = EnumAliceTopWindowsFast();
                        for (int hIdx = 0; hIdx < aliceHwnds.Count; hIdx++)
                        {
                            IntPtr wHwnd = aliceHwnds[hIdx];
                            bool alreadyCached = false;
                            for (int cIdx = 0; cIdx < cachedDocks.Count; cIdx++)
                            {
                                if (cachedDocks[cIdx].Hwnd == wHwnd)
                                {
                                    alreadyCached = true;
                                    break;
                                }
                            }
                            if (alreadyCached) continue;

                            if (NativeWin32.IsIconic(wHwnd))
                            {
                                if (activeVoiceHwnd == wHwnd && SmartBackgroundParker.TryParkMinimizedWindow(wHwnd, activeVoiceWasMaximized))
                                {
                                    // Un-iconic in background park; proceed to cache dock
                                }
                                else
                                {
                                    continue;
                                }
                            }

                            try
                            {
                                AutomationElement wEl;
                                using (basicNodeCache.Activate())
                                {
                                    wEl = AutomationElement.FromHandle(wHwnd);
                                }
                                if (wEl != null)
                                {
                                    AutomationElement dock = FindBottomDockForWindow(wEl, basicNodeCache);
                                    if (dock != null)
                                    {
                                        cachedDocks.Add(new AliceDockEntry { Hwnd = wHwnd, Dock = dock });
                                    }
                                }
                            }
                            catch { }
                        }
                        nextWindowProbeUtc = now.AddSeconds(VoiceCardOpen ? 2.5 : 4.5);
                    }

                    bool foundVoiceMode = false;
                    bool micMuted = false;
                    string headerWho = "alice";
                    string bodyFullText = "";
                    IntPtr matchedVoiceHwnd = IntPtr.Zero;

                    for (int dIdx = cachedDocks.Count - 1; dIdx >= 0; dIdx--)
                    {
                        AliceDockEntry entry = cachedDocks[dIdx];
                        if (entry.Hwnd != IntPtr.Zero && NativeWin32.IsIconic(entry.Hwnd))
                        {
                            if (activeVoiceHwnd == entry.Hwnd && SmartBackgroundParker.TryParkMinimizedWindow(entry.Hwnd, activeVoiceWasMaximized))
                            {
                                cachedDocks.Clear();
                                nextWindowProbeUtc = DateTime.MinValue;
                                break;
                            }
                            continue;
                        }

                        AutomationElement updatedDock;
                        AutomationElementCollection topKids;
                        try
                        {
                            // Single bulk cross-process prefetch of dock + immediate children
                            updatedDock = entry.Dock.GetUpdatedCache(dockChildrenCache);
                            topKids = updatedDock.CachedChildren;
                        }
                        catch
                        {
                            cachedDocks.RemoveAt(dIdx);
                            nextWindowProbeUtc = DateTime.MinValue;
                            continue;
                        }
                        if (topKids == null) continue;

                        AutomationElement voiceGroup = null;
                        int topCount = topKids.Count;
                        for (int tc = 0; tc < topCount; tc++)
                        {
                            AutomationElement child = topKids[tc];
                            string cCls = "";
                            string cNm = "";
                            try
                            {
                                cCls = child.Cached.ClassName ?? "";
                                cNm = child.Cached.Name ?? "";
                            }
                            catch { continue; }

                            if (cCls.Contains("scrollbar-hide") || cCls.Contains("md-table-bleed"))
                                continue;

                            if (cNm == "Voice mode")
                            {
                                voiceGroup = child;
                                break;
                            }
                            if (cCls.Contains("surface-composer") || cNm == "Message input")
                                break;
                        }

                        if (voiceGroup != null)
                        {
                            foundVoiceMode = true;
                            matchedVoiceHwnd = entry.Hwnd;
                            try
                            {
                                // Single bulk cross-process UIA subtree prefetch!
                                AutomationElement cachedVoiceRoot = voiceGroup.GetUpdatedCache(voiceSubtreeCache);
                                bool passedEndButton = false;
                                var rawTokens = new List<string>(64);
                                WalkCachedVoiceSubtree(
                                    cachedVoiceRoot,
                                    ref passedEndButton,
                                    ref micMuted,
                                    ref headerWho,
                                    rawTokens,
                                    0,
                                    0,
                                    true);
                                bodyFullText = VoiceTextAssembler.AssembleParagraphTokens(rawTokens);
                            }
                            catch
                            {
                                cachedDocks.RemoveAt(dIdx);
                            }
                            break;
                        }
                    }

                    if (foundVoiceMode)
                    {
                        missingVoiceTicks = 0;
                        if (matchedVoiceHwnd != IntPtr.Zero)
                        {
                            activeVoiceHwnd = matchedVoiceHwnd;
                            if (!SmartBackgroundParker.IsParked && !NativeWin32.IsIconic(matchedVoiceHwnd))
                            {
                                var wp = new NativeWin32.WINDOWPLACEMENT();
                                wp.length = Marshal.SizeOf(typeof(NativeWin32.WINDOWPLACEMENT));
                                if (NativeWin32.GetWindowPlacement(matchedVoiceHwnd, ref wp))
                                {
                                    activeVoiceWasMaximized = (wp.showCmd == (uint)NativeWin32.SW_SHOWMAXIMIZED);
                                }
                            }
                        }

                        if (bodyFullText != lastUiaBody || headerWho != lastUiaWho)
                        {
                            lastUiaBody = bodyFullText;
                            lastUiaWho = headerWho;
                            lastUiaChangeUtc = DateTime.UtcNow;
                        }
                    }
                    else
                    {
                        if (activeVoiceHwnd != IntPtr.Zero && NativeWin32.IsWindow(activeVoiceHwnd) && NativeWin32.IsIconic(activeVoiceHwnd))
                        {
                            foundVoiceMode = true;
                            headerWho = lastUiaWho;
                            bodyFullText = lastUiaBody;
                        }
                        else
                        {
                            missingVoiceTicks++;
                            if (missingVoiceTicks >= 3)
                            {
                                if (SmartBackgroundParker.IsParked)
                                {
                                    SmartBackgroundParker.Unpark(false, true);
                                }
                                activeVoiceHwnd = IntPtr.Zero;
                            }
                            else if (activeVoiceHwnd != IntPtr.Zero)
                            {
                                foundVoiceMode = true;
                                headerWho = lastUiaWho;
                                bodyFullText = lastUiaBody;
                            }
                        }
                    }

                    if (foundVoiceMode)
                    {
                        string fbWho, fbText, fbPrevUser;
                        DateTime fbWriteUtc;
                        if (TranscriptFallback.TryGetLatestActive(out fbWho, out fbText, out fbPrevUser, out fbWriteUtc) &&
                            fbWriteUtc > lastUiaChangeUtc.AddSeconds(0.6))
                        {
                            headerWho = fbWho;
                            bodyFullText = fbText;
                            if (!string.IsNullOrWhiteSpace(fbPrevUser))
                                rememberedUserTurn = fbPrevUser;
                        }
                        else if (headerWho == "you" && !string.IsNullOrWhiteSpace(bodyFullText))
                        {
                            rememberedUserTurn = bodyFullText;
                        }
                    }
                    else
                    {
                        rememberedUserTurn = "";
                        lastUiaBody = "";
                    }

                    VoiceCardOpen = foundVoiceMode;
                    VoiceMicMuted = micMuted;

                    // Emit streaming partial user transcript immediately so Spacedive pre-warms UIA before speech ends!
                    if (foundVoiceMode && headerWho == "you" && !string.IsNullOrWhiteSpace(bodyFullText))
                    {
                        if (bodyFullText != lastYouPartialEmitted)
                        {
                            lastYouPartialEmitted = bodyFullText;
                            EmitJson(string.Format(
                                "{{\"ev\":\"you_partial\",\"text\":\"{0}\"}}",
                                EscapeJson(bodyFullText)
                            ));
                        }
                    }
                    else
                    {
                        lastYouPartialEmitted = "";
                    }

                    string prevUserToEmit = (foundVoiceMode && headerWho == "alice") ? rememberedUserTurn : "";
                    string sig = (foundVoiceMode ? "1|" : "0|") + headerWho + "|" + bodyFullText + "|" + prevUserToEmit;
                    if (sig != lastSignature)
                    {
                        lastSignature = sig;
                        EmitJson(string.Format(
                            "{{\"ev\":\"voice_chat\",\"active\":{0},\"who\":\"{1}\",\"text\":\"{2}\",\"prevUser\":\"{3}\"}}",
                            foundVoiceMode ? "true" : "false",
                            EscapeJson(headerWho),
                            EscapeJson(bodyFullText),
                            EscapeJson(prevUserToEmit)
                        ));
                    }
                }
                catch { }

                Thread.Sleep(VoiceCardOpen ? 75 : 420);
            }
        }

        [MTAThread]
        public static int Main(string[] args)
        {
            try
            {
                if (!NativeWin32.SetProcessDpiAwarenessContext(new IntPtr(-4)))
                    NativeWin32.SetProcessDPIAware();
            }
            catch
            {
                try { NativeWin32.SetProcessDPIAware(); } catch { }
            }

            Console.OutputEncoding = Encoding.UTF8;

            if (args != null && args.Length > 0 && args[0] == "--selftest")
            {
                bool wasapiOk = false;
                IMMDeviceEnumerator de = null;
                IMMDevice dev = null;
                try
                {
                    de = (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObject());
                    wasapiOk = de.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eConsole, out dev) == 0 && dev != null;
                }
                catch { }
                finally
                {
                    ComReleaseHelper.Release(ref dev);
                    ComReleaseHelper.Release(ref de);
                }

                bool uiaOk = false;
                try
                {
                    var cr = new CacheRequest();
                    cr.Add(AutomationElement.ControlTypeProperty);
                    using (cr.Activate())
                    {
                        uiaOk = AutomationElement.RootElement != null;
                    }
                }
                catch { }

                float floatCheck = SharedBandAnalyzer.Int32BitsToSingle(0x3F800000); // IEEE-754 1.0f
                bool zeroAllocFloatOk = Math.Abs(floatCheck - 1.0f) < 1e-6f && SharedBandAnalyzer.Int32BitsToSingle(0) == 0f;
                bool mtaOk = Thread.CurrentThread.GetApartmentState() == ApartmentState.MTA;

                var sampleSpans = new string[] {
                    "Halo!", " ", "Ada", " ", "yang", " ", "bisa", " ", "saya", " ", "bantu",
                    " ", "terkait", " ", "aplikasi", " ", "Spacedive", " ", "atau", " ", "fitur", " ", "lainnya?"
                };
                string assembled = VoiceTextAssembler.AssembleParagraphTokens(sampleSpans);
                bool textOk = assembled == "Halo! Ada yang bisa saya bantu terkait aplikasi Spacedive atau fitur lainnya?";

                string vcWho, vcText, vcPrev;
                bool activeVcOk = TranscriptFallback.ParseActiveVoiceChatJson(
                    "{\"chats\":[{\"startedAt\":\"2026-12-17T03:00:00Z\",\"lines\":[{\"role\":\"ROLE_USER\",\"text\":\"Tes minimize\"},{\"role\":\"ROLE_VOICE\",\"text\":\"Transkrip tetap jalan.\"}]}]}",
                    out vcWho, out vcText, out vcPrev) && vcWho == "alice" && vcText == "Transkrip tetap jalan." && vcPrev == "Tes minimize";
                string endedWho, endedText, endedPrev;
                bool endedVcRejected = !TranscriptFallback.ParseActiveVoiceChatJson(
                    "{\"chats\":[{\"startedAt\":\"2026-12-17T03:00:00Z\",\"stoppedAt\":\"2026-12-17T03:05:00Z\",\"lines\":[{\"role\":\"ROLE_VOICE\",\"text\":\"Lama\"}]}]}",
                    out endedWho, out endedText, out endedPrev);

                Console.WriteLine(
                    "SELFTEST WASAPI=" + wasapiOk +
                    " UIA=" + uiaOk +
                    " MTA=" + mtaOk +
                    " ZERO_ALLOC_FLOAT=" + zeroAllocFloatOk +
                    " SPAN_ASSEMBLY=" + textOk +
                    " VOICE_CHAT_GUARD=" + (activeVcOk && endedVcRejected));
                return (wasapiOk && uiaOk && mtaOk && zeroAllocFloatOk && textOk && activeVcOk && endedVcRejected) ? 0 : 1;
            }

            SmartBackgroundParker.RecoverOrphanedAliceWindows();
            AppDomain.CurrentDomain.ProcessExit += (s, e) =>
            {
                ShouldExit = true;
                SmartBackgroundParker.SignalShutdown();
                SmartBackgroundParker.Unpark(false, true);
            };
            Console.CancelKeyPress += (s, e) =>
            {
                ShouldExit = true;
                SmartBackgroundParker.SignalShutdown();
                SmartBackgroundParker.Unpark(false, true);
            };

            var unparkWatch = new Thread(SmartBackgroundParker.RunFastWatchLoop);
            unparkWatch.IsBackground = true;
            unparkWatch.Start();

            var stdinWatch = new Thread(() =>
            {
                try { while (Console.In.ReadLine() != null) { } } catch { }
                ShouldExit = true;
                SmartBackgroundParker.SignalShutdown();
                SmartBackgroundParker.Unpark(false, true);
                Environment.Exit(0);
            });
            stdinWatch.IsBackground = true;
            stdinWatch.Start();

            var audioThread = new Thread(RunWasapiAudioLoop);
            audioThread.SetApartmentState(ApartmentState.MTA);
            audioThread.IsBackground = true;
            audioThread.Start();

            try
            {
                // Ensure UIA reads execute off the STA thread on an MTA thread using bulk CacheRequests
                if (Thread.CurrentThread.GetApartmentState() == ApartmentState.MTA)
                {
                    RunUiaVoiceCardWatcher();
                }
                else
                {
                    var uiaMtaThread = new Thread(RunUiaVoiceCardWatcher);
                    uiaMtaThread.SetApartmentState(ApartmentState.MTA);
                    uiaMtaThread.IsBackground = false;
                    uiaMtaThread.Start();
                    uiaMtaThread.Join();
                }
            }
            finally
            {
                ShouldExit = true;
                SmartBackgroundParker.SignalShutdown();
                SmartBackgroundParker.Unpark(false, true);
            }
            return 0;
        }
    }
}
