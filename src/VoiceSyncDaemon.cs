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

namespace Freedive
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

    /// <summary>
    /// Shared-mode WASAPI 3-band analyzer + optional 16kHz mono PCM resampler for live user microphone STT.
    /// </summary>
    internal sealed class SharedBandAnalyzer : IDisposable
    {
        private IAudioClient _client;
        private IAudioCaptureClient _capture;
        private int _channels;
        private int _sampleRate;
        private int _bytesPerSample;
        private bool _isFloat;
        private float _lpLow;
        private float _lpMid;
        private double _resamplePhase;

        public float BandLow;
        public float BandMid;
        public float BandHigh;
        public float Rms;

        public bool Init(IMMDevice dev, bool loopback)
        {
            try
            {
                Guid iidClient = typeof(IAudioClient).GUID;
                object obj;
                if (dev.Activate(ref iidClient, 0x17, IntPtr.Zero, out obj) != 0 || obj == null) return false;
                _client = (IAudioClient)obj;

                IntPtr fmtPtr;
                if (_client.GetMixFormat(out fmtPtr) != 0 || fmtPtr == IntPtr.Zero) return false;
                WAVEFORMATEX wfx = (WAVEFORMATEX)Marshal.PtrToStructure(fmtPtr, typeof(WAVEFORMATEX));
                _channels = Math.Max(1, (int)wfx.nChannels);
                _sampleRate = Math.Max(8000, (int)wfx.nSamplesPerSec);
                _bytesPerSample = Math.Max(2, (int)(wfx.wBitsPerSample / 8));
                _isFloat = (wfx.wFormatTag == 3) || (wfx.wFormatTag == 0xFFFE && wfx.wBitsPerSample == 32);

                uint flags = loopback ? 0x00020000u : 0u;
                int hr = _client.Initialize(0, flags, 500000, 0, fmtPtr, IntPtr.Zero); // 50ms shared buffer
                Marshal.FreeCoTaskMem(fmtPtr);
                if (hr != 0) return false;

                Guid iidCap = typeof(IAudioCaptureClient).GUID;
                object capObj;
                if (_client.GetService(ref iidCap, out capObj) != 0 || capObj == null) return false;
                _capture = (IAudioCaptureClient)capObj;
                return _client.Start() == 0;
            }
            catch
            {
                return false;
            }
        }

        public void DrainAndMeasure(List<short> out16kPcm)
        {
            if (_capture == null) return;
            try
            {
                double sumSq = 0, sumLow = 0, sumMid = 0, sumHigh = 0;
                int bandSamples = 0;
                double step16k = (double)_sampleRate / 16000.0;
                uint packetFrames;
                int guard = 0;

                while (_capture.GetNextPacketSize(out packetFrames) == 0 && packetFrames > 0 && guard++ < 24)
                {
                    IntPtr dataPtr;
                    uint numFrames, flags;
                    ulong devPos, qpcPos;
                    if (_capture.GetBuffer(out dataPtr, out numFrames, out flags, out devPos, out qpcPos) != 0) break;

                    bool silent = (flags & 0x2) != 0;
                    int nFrames = (int)numFrames;
                    int frameStride = _channels * _bytesPerSample;

                    if (out16kPcm != null && nFrames > 0)
                    {
                        while (_resamplePhase < nFrames)
                        {
                            int fIdx = (int)_resamplePhase;
                            float s = 0f;
                            if (!silent && dataPtr != IntPtr.Zero)
                            {
                                IntPtr fp = IntPtr.Add(dataPtr, fIdx * frameStride);
                                if (_isFloat)
                                {
                                    int bits = Marshal.ReadInt32(fp);
                                    s = bits != 0 ? BitConverter.ToSingle(BitConverter.GetBytes(bits), 0) : 0f;
                                }
                                else if (_bytesPerSample == 2)
                                {
                                    s = Marshal.ReadInt16(fp) / 32768f;
                                }
                                if (float.IsNaN(s) || float.IsInfinity(s)) s = 0f;
                            }
                            int pcm16 = (int)Math.Round(Math.Max(-1f, Math.Min(1f, s * 1.35f)) * 32767f);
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
                            float s = 0f;
                            IntPtr fp = IntPtr.Add(dataPtr, f * frameStride);
                            if (_isFloat)
                            {
                                int bits = Marshal.ReadInt32(fp);
                                s = bits != 0 ? BitConverter.ToSingle(BitConverter.GetBytes(bits), 0) : 0f;
                            }
                            else if (_bytesPerSample == 2)
                            {
                                s = Marshal.ReadInt16(fp) / 32768f;
                            }
                            if (float.IsNaN(s) || float.IsInfinity(s)) s = 0f;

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
            }
            catch { }
        }

        public void Dispose()
        {
            try { if (_client != null) _client.Stop(); } catch { }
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

        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool IsWindow(IntPtr hWnd);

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
    }

    internal static class VoiceSyncProgram
    {
        private static readonly object OutLock = new object();
        private static volatile float LatestMicPeak = 0f;
        private static volatile float LatestAlicePeak = 0f;
        private static volatile bool VoiceCardOpen = false;
        private static volatile bool VoiceMicMuted = false;
        private static volatile bool ShouldExit = false;

        private static readonly Dictionary<uint, bool> PidIsAliceCache = new Dictionary<uint, bool>();
        private static DateTime _nextPidCacheClear = DateTime.UtcNow.AddSeconds(5);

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

        private static void WriteWav16kMono(string path, List<short> samples)
        {
            int dataBytes = samples.Count * 2;
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                bw.Write(36 + dataBytes);
                bw.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                bw.Write(16);
                bw.Write((ushort)1); // PCM
                bw.Write((ushort)1); // Mono
                bw.Write(16000);
                bw.Write(32000);
                bw.Write((ushort)2);
                bw.Write((ushort)16);
                bw.Write(Encoding.ASCII.GetBytes("data"));
                bw.Write(dataBytes);
                for (int i = 0; i < samples.Count; i++)
                {
                    bw.Write(samples[i]);
                }
            }
        }

        private static bool IsAliceProcess(uint pid)
        {
            if (pid == 0) return false;
            if (DateTime.UtcNow > _nextPidCacheClear)
            {
                PidIsAliceCache.Clear();
                _nextPidCacheClear = DateTime.UtcNow.AddSeconds(5);
            }
            bool cached;
            if (PidIsAliceCache.TryGetValue(pid, out cached)) return cached;

            bool match = false;
            try
            {
                using (Process p = Process.GetProcessById((int)pid))
                {
                    string pn = (p.ProcessName ?? "").ToLowerInvariant();
                    match = pn.Contains("antigravity") || pn.StartsWith("agy-desktop");
                }
            }
            catch { }
            PidIsAliceCache[pid] = match;
            return match;
        }

        private static float ReadAliceSessionPeak(IAudioSessionManager2 mgr2)
        {
            if (mgr2 == null) return 0f;
            float maxPeak = 0f;
            try
            {
                IAudioSessionEnumerator enumerator;
                if (mgr2.GetSessionEnumerator(out enumerator) != 0 || enumerator == null) return 0f;
                int count;
                if (enumerator.GetCount(out count) != 0) return 0f;
                for (int i = 0; i < count; i++)
                {
                    IAudioSessionControl ctrl;
                    if (enumerator.GetSession(i, out ctrl) != 0 || ctrl == null) continue;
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
            }
            catch { }
            return maxPeak;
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

            try
            {
                devEnum = (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObject());
                if (devEnum.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eConsole, out renderDev) == 0 && renderDev != null)
                {
                    Guid iidMgr2 = typeof(IAudioSessionManager2).GUID;
                    object mgrObj;
                    if (renderDev.Activate(ref iidMgr2, 0x17, IntPtr.Zero, out mgrObj) == 0)
                        sessionMgr2 = mgrObj as IAudioSessionManager2;
                    loopBands.Init(renderDev, true);
                }

                if (devEnum.GetDefaultAudioEndpoint(EDataFlow.eCapture, ERole.eCommunications, out captureDev) != 0 || captureDev == null)
                    devEnum.GetDefaultAudioEndpoint(EDataFlow.eCapture, ERole.eConsole, out captureDev);
                if (captureDev != null)
                {
                    Guid iidMeter = typeof(IAudioMeterInformation).GUID;
                    object mObj;
                    if (captureDev.Activate(ref iidMeter, 0x17, IntPtr.Zero, out mObj) == 0)
                        micMeter = mObj as IAudioMeterInformation;
                    micBands.Init(captureDev, false);
                }
            }
            catch { }

            int quietTicks = 0;
            while (!ShouldExit)
            {
                try
                {
                    bool canRecordUser = VoiceCardOpen && !VoiceMicMuted;
                    micBands.DrainAndMeasure(null);
                    loopBands.DrainAndMeasure(null);

                    float alicePk = ReadAliceSessionPeak(sessionMgr2);
                    float micPk = micBands.Rms;
                    if (micMeter != null)
                    {
                        float hwMic;
                        if (micMeter.GetPeakValue(out hwMic) == 0 && hwMic > micPk)
                            micPk = hwMic;
                    }

                    float gatedMic = canRecordUser ? micPk : 0f;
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

                    bool hasSignal = VoiceCardOpen || alicePk > 0.005f;
                    if (hasSignal || quietTicks < 8)
                    {
                        if (!hasSignal) quietTicks++;
                        else quietTicks = 0;

                        string line = string.Format(
                            CultureInfo.InvariantCulture,
                            "{{\"ev\":\"audio\",\"voiceOpen\":{0},\"mic\":{1:F3},\"alice\":{2:F3},\"bands\":[{3:F3},{4:F3},{5:F3}]}}",
                            VoiceCardOpen ? "true" : "false",
                            gatedMic,
                            alicePk,
                            b0, b1, b2
                        );
                        EmitJson(line);
                    }
                }
                catch { }

                Thread.Sleep(22);
            }

            micBands.Dispose();
            loopBands.Dispose();
        }

        private static AutomationElement FindBottomDockForWindow(AutomationElement agyWin)
        {
            try
            {
                var msgCond = new PropertyCondition(AutomationElement.NameProperty, "Message input");
                AutomationElement cb = agyWin.FindFirst(TreeScope.Descendants, msgCond);
                if (cb == null) return null;
                TreeWalker rw = TreeWalker.RawViewWalker;
                AutomationElement cur = cb;
                AutomationElement best = null;
                for (int d = 0; d <= 8 && cur != null; d++)
                {
                    string cls = cur.Current.ClassName ?? "";
                    if (cls.Contains("flex-col") && cls.Contains("isolate") && cls.Contains("h-full"))
                        return cur;
                    if (d == 8) best = cur;
                    cur = rw.GetParent(cur);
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
        /// when the user minimizes Antigravity during an active Voice Mode call:
        /// - Standard Win32 minimize (WS_ICONIC / SIZE_MINIMIZED) triggers Chromium RenderWidgetHostImpl::WasHidden(),
        ///   which freezes Blink requestAnimationFrame (0 FPS) and stops UIA word-span mutations.
        /// - SmartBackgroundParker converts minimize during an active Voice Mode session into an invisible,
        ///   click-through, bottom-Z-order background state (WS_EX_LAYERED | WS_EX_TRANSPARENT, alpha=1/255,
        ///   SW_SHOWNOACTIVATE, HWND_BOTTOM) and restores full opacity & original style within <25ms the
        ///   moment the user clicks Antigravity on the Taskbar, Alt+Tabs to it, or ends the voice call.
        /// </summary>
        private static class SmartBackgroundParker
        {
            private static readonly object ParkLock = new object();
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
                        NativeWin32.SWP_NOMOVE | NativeWin32.SWP_NOSIZE | NativeWin32.SWP_NOACTIVATE);

                    _parkedHwnd = agyHwnd;
                    _origExStyle = cleanOrigEx;
                    _wasMaximized = wasMax;
                    _parkedAtUtc = DateTime.UtcNow;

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
                    if (_parkedHwnd == IntPtr.Zero) return;
                    h = _parkedHwnd;
                    origEx = _origExStyle;
                    wasMax = _wasMaximized;
                    _parkedHwnd = IntPtr.Zero;
                    _origExStyle = 0;
                    _wasMaximized = false;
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

                        if (restoreVisibleToUser && wasMax)
                        {
                            NativeWin32.ShowWindow(h, NativeWin32.SW_SHOWMAXIMIZED);
                        }
                        else if (!restoreVisibleToUser && reMinimize)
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
                    try
                    {
                        IntPtr h = ParkedHwnd;
                        if (h != IntPtr.Zero)
                        {
                            if (!NativeWin32.IsWindow(h))
                            {
                                Unpark(false, false);
                            }
                            else
                            {
                                double ageMs;
                                lock (ParkLock) { ageMs = (DateTime.UtcNow - _parkedAtUtc).TotalMilliseconds; }
                                if (ageMs > 220.0)
                                {
                                    // If user clicked Antigravity on Taskbar or selected it via Alt+Tab, restore immediately!
                                    if (NativeWin32.GetForegroundWindow() == h)
                                    {
                                        Unpark(true, false);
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
                        }
                    }
                    catch { }

                    Thread.Sleep(25);
                }
            }
        }

        internal static class TranscriptFallback
        {
            private static string _cachedVoiceChatPath = null;
            private static string _cachedTranscriptPath = null;
            private static DateTime _nextScanUtc = DateTime.MinValue;
            private static DateTime _lastVcWriteUtc = DateTime.MinValue;
            private static long _lastVcLength = -1;
            private static DateTime _lastTrWriteUtc = DateTime.MinValue;
            private static long _lastTrLength = -1;

            private static string _cachedWho = "alice";
            private static string _cachedText = "";
            private static string _cachedPrevUser = "";
            private static DateTime _cachedSourceUtc = DateTime.MinValue;

            private static readonly Regex TalkerLineRx = new Regex(
                @"\[[^\]]+\]\s+(user|talker):\s+""((?:[^""\\]|\\.)*)""",
                RegexOptions.Compiled);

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

            private static string FindNewestFileInDir(string dir, string searchPattern, bool subdirsTranscript)
            {
                if (!Directory.Exists(dir)) return null;
                string bestPath = null;
                DateTime bestTime = DateTime.MinValue;
                if (subdirsTranscript)
                {
                    string[] dirs = Directory.GetDirectories(dir);
                    for (int i = 0; i < dirs.Length; i++)
                    {
                        string candidate = Path.Combine(dirs[i], ".system_generated", "logs", "transcript.jsonl");
                        if (File.Exists(candidate))
                        {
                            DateTime wt = File.GetLastWriteTimeUtc(candidate);
                            if (wt > bestTime) { bestTime = wt; bestPath = candidate; }
                        }
                    }
                }
                else
                {
                    string[] files = Directory.GetFiles(dir, searchPattern);
                    for (int i = 0; i < files.Length; i++)
                    {
                        DateTime wt = File.GetLastWriteTimeUtc(files[i]);
                        if (wt > bestTime) { bestTime = wt; bestPath = files[i]; }
                    }
                }
                return bestPath;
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
                    DateTime now = DateTime.UtcNow;
                    if (now >= _nextScanUtc)
                    {
                        string agyRoot = Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                            ".gemini", "antigravity");
                        _cachedVoiceChatPath = FindNewestFileInDir(Path.Combine(agyRoot, "voice_chats"), "*.json", false);
                        _cachedTranscriptPath = FindNewestFileInDir(Path.Combine(agyRoot, "brain"), null, true);
                        _nextScanUtc = now.AddSeconds(1.5);
                    }

                    // 1. Prefer active voice_chats/<id>.json (where latest session has startedAt and NO stoppedAt)
                    if (!string.IsNullOrEmpty(_cachedVoiceChatPath) && File.Exists(_cachedVoiceChatPath))
                    {
                        FileInfo vfi = new FileInfo(_cachedVoiceChatPath);
                        if (vfi.LastWriteTimeUtc != _lastVcWriteUtc || vfi.Length != _lastVcLength)
                        {
                            _lastVcWriteUtc = vfi.LastWriteTimeUtc;
                            _lastVcLength = vfi.Length;
                            string vcTail = ReadTailUtf8(_cachedVoiceChatPath, vfi.Length, 65536);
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

                    // 2. Also check handoff <talker_agent_context> lines written within the last 10 seconds
                    if (!string.IsNullOrEmpty(_cachedTranscriptPath) && File.Exists(_cachedTranscriptPath))
                    {
                        FileInfo tfi = new FileInfo(_cachedTranscriptPath);
                        if ((now - tfi.LastWriteTimeUtc).TotalSeconds <= 10.0 &&
                            (tfi.LastWriteTimeUtc != _lastTrWriteUtc || tfi.Length != _lastTrLength))
                        {
                            _lastTrWriteUtc = tfi.LastWriteTimeUtc;
                            _lastTrLength = tfi.Length;
                            string chunk = ReadTailUtf8(_cachedTranscriptPath, tfi.Length, 65536);
                            string latestUser = "";
                            string latestTalker = "";
                            string latestWho = "";
                            MatchCollection matches = TalkerLineRx.Matches(chunk);
                            for (int i = 0; i < matches.Count; i++)
                            {
                                string role = matches[i].Groups[1].Value;
                                string val = UnescapeJsonString(matches[i].Groups[2].Value);
                                if (string.IsNullOrWhiteSpace(val)) continue;
                                if (role == "user") { latestUser = val; latestWho = "you"; }
                                else if (role == "talker") { latestTalker = val; latestWho = "alice"; }
                            }
                            if (!string.IsNullOrEmpty(latestWho) && tfi.LastWriteTimeUtc >= _cachedSourceUtc)
                            {
                                _cachedWho = latestWho;
                                _cachedText = (latestWho == "you") ? latestUser : latestTalker;
                                _cachedPrevUser = (latestWho == "alice") ? latestUser : "";
                                _cachedSourceUtc = tfi.LastWriteTimeUtc;
                            }
                        }
                    }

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

        /// <summary>
        /// Reads the exact live Group(name='Voice mode') from Antigravity's bottom dock and concatenates
        /// 100% of Alice's animated word & space Text spans inside the transcript body (after @container/callbar).
        /// </summary>
        private sealed class AliceDockEntry
        {
            public IntPtr Hwnd;
            public AutomationElement Dock;
        }

        private static void RunUiaVoiceCardWatcher()
        {
            var cachedDocks = new List<AliceDockEntry>();
            string lastUiaBody = "";
            string lastUiaWho = "alice";
            DateTime lastUiaChangeUtc = DateTime.MinValue;
            DateTime nextWindowScan = DateTime.MinValue;
            string lastSignature = "";
            string rememberedUserTurn = "";
            IntPtr activeVoiceHwnd = IntPtr.Zero;
            bool activeVoiceWasMaximized = false;
            int missingVoiceTicks = 0;

            while (!ShouldExit)
            {
                try
                {
                    // If user minimized the active Voice Mode Antigravity window, seamlessly convert to Smart Background Park
                    // so Chromium RenderWidgetHost stays awake and UIA word-streaming never freezes!
                    if (activeVoiceHwnd != IntPtr.Zero && NativeWin32.IsWindow(activeVoiceHwnd) && NativeWin32.IsIconic(activeVoiceHwnd))
                    {
                        if (SmartBackgroundParker.TryParkMinimizedWindow(activeVoiceHwnd, activeVoiceWasMaximized))
                        {
                            cachedDocks.Clear();
                            nextWindowScan = DateTime.MinValue;
                        }
                    }

                    if (cachedDocks.Count == 0 || DateTime.UtcNow >= nextWindowScan)
                    {
                        cachedDocks.Clear();
                        var winCond = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Window);
                        AutomationElementCollection topWins = AutomationElement.RootElement.FindAll(TreeScope.Children, winCond);
                        foreach (AutomationElement w in topWins)
                        {
                            try
                            {
                                uint pid = (uint)w.Current.ProcessId;
                                if (IsAliceProcess(pid))
                                {
                                    IntPtr wHwnd = new IntPtr(w.Current.NativeWindowHandle);
                                    if (wHwnd != IntPtr.Zero && NativeWin32.IsIconic(wHwnd))
                                    {
                                        if (activeVoiceHwnd == wHwnd && SmartBackgroundParker.TryParkMinimizedWindow(wHwnd, activeVoiceWasMaximized))
                                        {
                                            // Window is now un-iconic in background park; locate its live dock
                                        }
                                        else
                                        {
                                            continue;
                                        }
                                    }
                                    AutomationElement dock = FindBottomDockForWindow(w);
                                    if (dock != null)
                                    {
                                        cachedDocks.Add(new AliceDockEntry { Hwnd = wHwnd, Dock = dock });
                                    }
                                }
                            }
                            catch { }
                        }
                        nextWindowScan = DateTime.UtcNow.AddSeconds(4.0);
                    }

                    bool foundVoiceMode = false;
                    bool micMuted = false;
                    string headerWho = "alice";
                    string bodyFullText = "";
                    IntPtr matchedVoiceHwnd = IntPtr.Zero;

                    for (int dIdx = 0; dIdx < cachedDocks.Count; dIdx++)
                    {
                        AliceDockEntry entry = cachedDocks[dIdx];
                        if (entry.Hwnd != IntPtr.Zero && NativeWin32.IsIconic(entry.Hwnd))
                        {
                            if (activeVoiceHwnd == entry.Hwnd && SmartBackgroundParker.TryParkMinimizedWindow(entry.Hwnd, activeVoiceWasMaximized))
                            {
                                cachedDocks.Clear();
                                break;
                            }
                            continue;
                        }

                        AutomationElement dock = entry.Dock;
                        AutomationElementCollection topKids;
                        try
                        {
                            topKids = dock.FindAll(TreeScope.Children, Condition.TrueCondition);
                        }
                        catch
                        {
                            cachedDocks.Clear();
                            break;
                        }
                        if (topKids == null) continue;

                        AutomationElement voiceGroup = null;
                        for (int tc = 0; tc < topKids.Count; tc++)
                        {
                            AutomationElement child = topKids[tc];
                            string cCls = "";
                            string cNm = "";
                            try
                            {
                                cCls = child.Current.ClassName ?? "";
                                cNm = child.Current.Name ?? "";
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
                            AutomationElementCollection desc = voiceGroup.FindAll(TreeScope.Descendants, Condition.TrueCondition);
                            if (desc != null)
                            {
                                bool passedEndButton = false;
                                var rawTokens = new List<string>(desc.Count);
                                TreeWalker rw = TreeWalker.RawViewWalker;

                                for (int i = 0; i < desc.Count; i++)
                                {
                                    AutomationElement el = desc[i];
                                    ControlType ct = null;
                                    string nm = "";
                                    try
                                    {
                                        ct = el.Current.ControlType;
                                        nm = el.Current.Name ?? "";
                                    }
                                    catch { continue; }

                                    if (ct == ControlType.Button)
                                    {
                                        if (nm.IndexOf("Unmute mic", StringComparison.OrdinalIgnoreCase) >= 0)
                                            micMuted = true;
                                        if (nm.IndexOf("End", StringComparison.OrdinalIgnoreCase) >= 0)
                                            passedEndButton = true;
                                        continue;
                                    }

                                    if (!passedEndButton)
                                    {
                                        if (ct == ControlType.Text)
                                        {
                                            string hTrim = nm.Trim();
                                            if (hTrim.Equals("You", StringComparison.OrdinalIgnoreCase))
                                                headerWho = "you";
                                            else if (hTrim.Equals("Antigravity", StringComparison.OrdinalIgnoreCase))
                                                headerWho = "alice";
                                        }
                                        continue;
                                    }

                                    if (ct != ControlType.Text)
                                        continue;

                                    // Skip any Text node whose parent is inside @container/callbar or a Button
                                    bool inHeaderOrButton = false;
                                    try
                                    {
                                        AutomationElement p = rw.GetParent(el);
                                        for (int depth = 0; depth < 3 && p != null; depth++)
                                        {
                                            if (p.Current.ControlType == ControlType.Button)
                                            {
                                                inHeaderOrButton = true;
                                                break;
                                            }
                                            string pCls = p.Current.ClassName ?? "";
                                            if (pCls.Contains("callbar"))
                                            {
                                                inHeaderOrButton = true;
                                                break;
                                            }
                                            p = rw.GetParent(p);
                                        }
                                    }
                                    catch { }

                                    if (!inHeaderOrButton)
                                    {
                                        rawTokens.Add(nm);
                                    }
                                }

                                bodyFullText = VoiceTextAssembler.AssembleParagraphTokens(rawTokens);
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
                        // During the brief ~110ms window minimize transition before SmartBackgroundParker un-freezes UIA,
                        // keep the session alive without flickering the orb off.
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
                                    // Voice call ended while parked -> restore normal style and leave cleanly minimized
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

                    // Supplement with active voice_chats/*.json or live handoff log ONLY while Voice Mode is genuinely open,
                    // never forcing foundVoiceMode=true after the user ends a call!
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

                Thread.Sleep(VoiceCardOpen ? 75 : 380);
            }
        }

        [STAThread]
        public static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;

            if (args != null && args.Length > 0 && args[0] == "--selftest")
            {
                bool wasapiOk = false;
                try
                {
                    var de = (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObject());
                    IMMDevice dev;
                    wasapiOk = de.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eConsole, out dev) == 0 && dev != null;
                }
                catch { }
                bool uiaOk = AutomationElement.RootElement != null;

                // Regression self-test for exact word-span assembly (reproducing the exact bug from user's screenshot!)
                var sampleSpans = new string[] {
                    "Halo!", " ", "Ada", " ", "yang", " ", "bisa", " ", "saya", " ", "bantu",
                    " ", "terkait", " ", "aplikasi", " ", "Freedive", " ", "atau", " ", "fitur", " ", "lainnya?"
                };
                string assembled = VoiceTextAssembler.AssembleParagraphTokens(sampleSpans);
                bool textOk = assembled == "Halo! Ada yang bisa saya bantu terkait aplikasi Freedive atau fitur lainnya?";

                string vcWho, vcText, vcPrev;
                bool activeVcOk = TranscriptFallback.ParseActiveVoiceChatJson(
                    "{\"chats\":[{\"startedAt\":\"2026-12-17T03:00:00Z\",\"lines\":[{\"role\":\"ROLE_USER\",\"text\":\"Tes minimize\"},{\"role\":\"ROLE_VOICE\",\"text\":\"Transkrip tetap jalan.\"}]}]}",
                    out vcWho, out vcText, out vcPrev) && vcWho == "alice" && vcText == "Transkrip tetap jalan." && vcPrev == "Tes minimize";
                string endedWho, endedText, endedPrev;
                bool endedVcRejected = !TranscriptFallback.ParseActiveVoiceChatJson(
                    "{\"chats\":[{\"startedAt\":\"2026-12-17T03:00:00Z\",\"stoppedAt\":\"2026-12-17T03:05:00Z\",\"lines\":[{\"role\":\"ROLE_VOICE\",\"text\":\"Lama\"}]}]}",
                    out endedWho, out endedText, out endedPrev);

                Console.WriteLine("SELFTEST WASAPI=" + wasapiOk + " UIA=" + uiaOk + " SPAN_ASSEMBLY=" + textOk + " VOICE_CHAT_GUARD=" + (activeVcOk && endedVcRejected));
                return (wasapiOk && uiaOk && textOk && activeVcOk && endedVcRejected) ? 0 : 1;
            }

            SmartBackgroundParker.RecoverOrphanedAliceWindows();
            AppDomain.CurrentDomain.ProcessExit += (s, e) => SmartBackgroundParker.Unpark(false, true);
            Console.CancelKeyPress += (s, e) => { SmartBackgroundParker.Unpark(false, true); };

            var unparkWatch = new Thread(SmartBackgroundParker.RunFastWatchLoop);
            unparkWatch.IsBackground = true;
            unparkWatch.Start();

            var stdinWatch = new Thread(() =>
            {
                try { while (Console.In.ReadLine() != null) { } } catch { }
                ShouldExit = true;
                SmartBackgroundParker.Unpark(false, true);
                Environment.Exit(0);
            });
            stdinWatch.IsBackground = true;
            stdinWatch.Start();

            var audioThread = new Thread(RunWasapiAudioLoop);
            audioThread.IsBackground = true;
            audioThread.Start();

            try
            {
                RunUiaVoiceCardWatcher();
            }
            finally
            {
                SmartBackgroundParker.Unpark(false, true);
            }
            return 0;
        }
    }
}
