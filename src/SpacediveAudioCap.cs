using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Threading;

namespace SpacediveAudioCap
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

    [StructLayout(LayoutKind.Explicit)]
    internal struct FloatIntUnion
    {
        [FieldOffset(0)]
        public int Bits;
        [FieldOffset(0)]
        public float Value;
    }

    internal static class ComHelper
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
    /// Pure DSP helpers for 48 kHz Stereo Int16 soft-knee mixing, format conversion, and linear resampling.
    /// </summary>
    internal static class AudioMixerMath
    {
        public const int TargetSampleRate = 48000;

        public static float Int32BitsToSingle(int bits)
        {
            if (bits == 0) return 0f;
            FloatIntUnion u;
            u.Value = 0f;
            u.Bits = bits;
            return u.Value;
        }

        public static short FloatToPcm16(float sample)
        {
            if (float.IsNaN(sample) || float.IsInfinity(sample))
                return 0;
            if (sample >= 1.0f) return 32767;
            if (sample <= -1.0f) return -32768;
            int v = (int)Math.Round(sample * 32767.0f);
            if (v > 32767) return 32767;
            if (v < -32768) return -32768;
            return (short)v;
        }

        /// <summary>
        /// Bit-accurate linear sum up to +/-28000 (~85% FS), with smooth rational soft-knee
        /// compression asymptotically approaching +/-32767 so simultaneous loud speech + music never hard-clips.
        /// </summary>
        public static short MixPcm16(int a, int b)
        {
            int sum = a + b;
            if (sum >= -28000 && sum <= 28000)
                return (short)sum;

            bool neg = sum < 0;
            double absVal = neg ? -(double)sum : (double)sum;
            double excess = (absVal - 28000.0) / 4767.0;
            int compressed = 28000 + (int)Math.Round(4767.0 * (excess / (1.0 + excess)));
            int res = neg ? -compressed : compressed;
            if (res > 32767) return 32767;
            if (res < -32768) return -32768;
            return (short)res;
        }

        public static void MixBuffersToBytes(short[] loopStereo, short[] micStereo, int stereoFrames, byte[] dstBytes)
        {
            int samples = stereoFrames * 2;
            int byteIdx = 0;
            for (int i = 0; i < samples; i++)
            {
                short mixed = MixPcm16(loopStereo[i], micStereo[i]);
                dstBytes[byteIdx++] = (byte)(mixed & 0xFF);
                dstBytes[byteIdx++] = (byte)((mixed >> 8) & 0xFF);
            }
        }
    }

    /// <summary>
    /// Bounded thread-safe stereo PCM16 ring buffer (~0.25s max capacity = 12,000 stereo frames)
    /// so capture latency never accumulates and underruns decay smoothly without audible clicks.
    /// </summary>
    internal sealed class StereoRingBuffer
    {
        private readonly object _lock = new object();
        private readonly short[] _buf;
        private readonly int _capacityFrames;
        private int _readFrame;
        private int _writeFrame;
        private int _countFrames;
        private short _lastL;
        private short _lastR;

        public StereoRingBuffer(int capacityFrames)
        {
            _capacityFrames = Math.Max(480, capacityFrames);
            _buf = new short[_capacityFrames * 2];
        }

        public int CountFrames
        {
            get
            {
                lock (_lock) { return _countFrames; }
            }
        }

        public void TrimToMaxFrames(int keepFrames)
        {
            if (keepFrames < 0) keepFrames = 0;
            lock (_lock)
            {
                if (_countFrames > keepFrames)
                {
                    int drop = _countFrames - keepFrames;
                    _readFrame = (_readFrame + drop) % _capacityFrames;
                    _countFrames = keepFrames;
                }
            }
        }

        public void WriteStereoFrames(short[] srcInterleaved, int frameCount)
        {
            if (srcInterleaved == null || frameCount <= 0) return;
            int srcOffsetFrames = 0;
            if (frameCount > _capacityFrames)
            {
                srcOffsetFrames = frameCount - _capacityFrames;
                frameCount = _capacityFrames;
            }

            lock (_lock)
            {
                int overflow = (_countFrames + frameCount) - _capacityFrames;
                if (overflow > 0)
                {
                    _readFrame = (_readFrame + overflow) % _capacityFrames;
                    _countFrames -= overflow;
                }

                int firstFrames = Math.Min(frameCount, _capacityFrames - _writeFrame);
                Array.Copy(srcInterleaved, srcOffsetFrames * 2, _buf, _writeFrame * 2, firstFrames * 2);
                int remFrames = frameCount - firstFrames;
                if (remFrames > 0)
                {
                    Array.Copy(srcInterleaved, (srcOffsetFrames + firstFrames) * 2, _buf, 0, remFrames * 2);
                }

                _writeFrame = (_writeFrame + frameCount) % _capacityFrames;
                _countFrames += frameCount;
            }
        }

        public int ReadStereoFrames(short[] dstInterleaved, int requestedFrames)
        {
            if (requestedFrames <= 0) return 0;
            int copied = 0;
            lock (_lock)
            {
                copied = Math.Min(requestedFrames, _countFrames);
                if (copied > 0)
                {
                    int firstFrames = Math.Min(copied, _capacityFrames - _readFrame);
                    Array.Copy(_buf, _readFrame * 2, dstInterleaved, 0, firstFrames * 2);
                    int remFrames = copied - firstFrames;
                    if (remFrames > 0)
                    {
                        Array.Copy(_buf, 0, dstInterleaved, firstFrames * 2, remFrames * 2);
                    }
                    _readFrame = (_readFrame + copied) % _capacityFrames;
                    _countFrames -= copied;
                    _lastL = dstInterleaved[(copied - 1) * 2];
                    _lastR = dstInterleaved[(copied - 1) * 2 + 1];
                }
            }

            // Fill any missing frames (e.g. WASAPI Loopback silence delivers 0 packets) with click-free decay to 0
            for (int f = copied; f < requestedFrames; f++)
            {
                if (_lastL != 0)
                {
                    _lastL = (short)((_lastL * 7) / 8);
                    if (_lastL >= -2 && _lastL <= 2) _lastL = 0;
                }
                if (_lastR != 0)
                {
                    _lastR = (short)((_lastR * 7) / 8);
                    if (_lastR >= -2 && _lastR <= 2) _lastR = 0;
                }
                dstInterleaved[f * 2] = _lastL;
                dstInterleaved[f * 2 + 1] = _lastR;
            }
            return copied;
        }
    }

    /// <summary>
    /// Shared-mode WASAPI capture stream supporting kernel 48kHz Stereo PCM16 resampling
    /// (AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM | AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY) with
    /// automatic fallback to native GetMixFormat() (IEEE Float / PCM 16/24/32-bit, Mono/Stereo/Surround, arbitrary Hz).
    /// </summary>
    internal sealed class WasapiCaptureStream : IDisposable
    {
        private const int AUDCLNT_SHAREMODE_SHARED = 0;
        private const uint AUDCLNT_STREAMFLAGS_LOOPBACK = 0x00020000u;
        private const uint AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM = 0x80000000u;
        private const uint AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY = 0x08000000u;
        private const uint AUDCLNT_BUFFERFLAGS_SILENT = 0x2u;

        private static readonly Guid KSDATAFORMAT_SUBTYPE_IEEE_FLOAT = new Guid("00000003-0000-0010-8000-00aa00389b71");

        private readonly bool _isLoopback;
        private readonly float _gain;
        private readonly StereoRingBuffer _ring;

        private IMMDevice _device;
        private IAudioClient _client;
        private IAudioCaptureClient _capture;

        private bool _direct48kStereoPcm16;
        private int _srcChannels;
        private int _srcRate;
        private int _bytesPerSample;
        private bool _isFloat;
        private bool _active;

        // Resampler state for fallback non-48kHz devices
        private bool _hasPrevFrame;
        private float _prevL;
        private float _prevR;
        private double _resamplePhase;

        // Reusable decode scratch buffers
        private short[] _pcmScratch = new short[4800 * 2];
        private float[] _extL = new float[4801];
        private float[] _extR = new float[4801];

        public WasapiCaptureStream(bool isLoopback, float gain, StereoRingBuffer ring)
        {
            _isLoopback = isLoopback;
            _gain = gain;
            _ring = ring;
        }

        public bool IsActive
        {
            get { return _active && _capture != null; }
        }

        public bool OpenDefault(IMMDeviceEnumerator enumerator)
        {
            StopAndRelease();
            if (enumerator == null) return false;

            IMMDevice dev = null;
            EDataFlow flow = _isLoopback ? EDataFlow.eRender : EDataFlow.eCapture;
            ERole[] roles = _isLoopback
                ? new ERole[] { ERole.eConsole, ERole.eMultimedia }
                : new ERole[] { ERole.eConsole, ERole.eCommunications, ERole.eMultimedia };

            for (int i = 0; i < roles.Length; i++)
            {
                IMMDevice candidate;
                if (enumerator.GetDefaultAudioEndpoint(flow, roles[i], out candidate) == 0 && candidate != null)
                {
                    dev = candidate;
                    break;
                }
            }
            if (dev == null) return false;

            _device = dev;
            if (TryInitKernel48kPcm16(dev) || TryInitNativeMixFormat(dev))
            {
                _hasPrevFrame = false;
                _prevL = 0f;
                _prevR = 0f;
                _resamplePhase = 0.0;
                _active = true;
                return true;
            }

            StopAndRelease();
            return false;
        }

        private bool TryInitKernel48kPcm16(IMMDevice dev)
        {
            IntPtr fmtPtr = IntPtr.Zero;
            IAudioClient client = null;
            IAudioCaptureClient capture = null;
            try
            {
                Guid iidClient = typeof(IAudioClient).GUID;
                object obj;
                if (dev.Activate(ref iidClient, 0x17, IntPtr.Zero, out obj) != 0 || obj == null)
                    return false;
                client = (IAudioClient)obj;

                WAVEFORMATEX target = new WAVEFORMATEX();
                target.wFormatTag = 1; // WAVE_FORMAT_PCM
                target.nChannels = 2;
                target.nSamplesPerSec = 48000;
                target.wBitsPerSample = 16;
                target.nBlockAlign = 4;
                target.nAvgBytesPerSec = 48000 * 4;
                target.cbSize = 0;

                fmtPtr = Marshal.AllocCoTaskMem(Marshal.SizeOf(typeof(WAVEFORMATEX)));
                Marshal.StructureToPtr(target, fmtPtr, false);

                uint flags = (_isLoopback ? AUDCLNT_STREAMFLAGS_LOOPBACK : 0u)
                    | AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM
                    | AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY;

                // 100ms shared buffer (1,000,000 * 100ns)
                int hr = client.Initialize(AUDCLNT_SHAREMODE_SHARED, flags, 1000000, 0, fmtPtr, IntPtr.Zero);
                Marshal.FreeCoTaskMem(fmtPtr);
                fmtPtr = IntPtr.Zero;

                if (hr != 0)
                {
                    ComHelper.Release(ref client);
                    return false;
                }

                Guid iidCap = typeof(IAudioCaptureClient).GUID;
                object capObj;
                if (client.GetService(ref iidCap, out capObj) != 0 || capObj == null)
                {
                    ComHelper.Release(ref client);
                    return false;
                }
                capture = (IAudioCaptureClient)capObj;

                if (client.Start() != 0)
                {
                    ComHelper.Release(ref capture);
                    ComHelper.Release(ref client);
                    return false;
                }

                _client = client;
                _capture = capture;
                _direct48kStereoPcm16 = true;
                _srcChannels = 2;
                _srcRate = 48000;
                _bytesPerSample = 2;
                _isFloat = false;
                return true;
            }
            catch
            {
                if (fmtPtr != IntPtr.Zero)
                {
                    try { Marshal.FreeCoTaskMem(fmtPtr); } catch { }
                }
                ComHelper.Release(ref capture);
                ComHelper.Release(ref client);
                return false;
            }
        }

        private bool TryInitNativeMixFormat(IMMDevice dev)
        {
            IntPtr fmtPtr = IntPtr.Zero;
            IAudioClient client = null;
            IAudioCaptureClient capture = null;
            try
            {
                Guid iidClient = typeof(IAudioClient).GUID;
                object obj;
                if (dev.Activate(ref iidClient, 0x17, IntPtr.Zero, out obj) != 0 || obj == null)
                    return false;
                client = (IAudioClient)obj;

                if (client.GetMixFormat(out fmtPtr) != 0 || fmtPtr == IntPtr.Zero)
                {
                    ComHelper.Release(ref client);
                    return false;
                }

                WAVEFORMATEX wfx = (WAVEFORMATEX)Marshal.PtrToStructure(fmtPtr, typeof(WAVEFORMATEX));
                int channels = Math.Max(1, (int)wfx.nChannels);
                int sampleRate = Math.Max(8000, (int)wfx.nSamplesPerSec);
                int bytesPerSample = Math.Max(2, (int)(wfx.wBitsPerSample / 8));
                bool isFloat = (wfx.wFormatTag == 3);
                if (wfx.wFormatTag == 0xFFFE)
                {
                    if (wfx.cbSize >= 22)
                    {
                        byte[] guidBytes = new byte[16];
                        Marshal.Copy(IntPtr.Add(fmtPtr, 24), guidBytes, 0, 16);
                        Guid subFormat = new Guid(guidBytes);
                        isFloat = (subFormat == KSDATAFORMAT_SUBTYPE_IEEE_FLOAT);
                    }
                    else
                    {
                        isFloat = (wfx.wBitsPerSample == 32);
                    }
                }

                uint flags = _isLoopback ? AUDCLNT_STREAMFLAGS_LOOPBACK : 0u;
                int hr = client.Initialize(AUDCLNT_SHAREMODE_SHARED, flags, 1000000, 0, fmtPtr, IntPtr.Zero);
                Marshal.FreeCoTaskMem(fmtPtr);
                fmtPtr = IntPtr.Zero;

                if (hr != 0)
                {
                    ComHelper.Release(ref client);
                    return false;
                }

                Guid iidCap = typeof(IAudioCaptureClient).GUID;
                object capObj;
                if (client.GetService(ref iidCap, out capObj) != 0 || capObj == null)
                {
                    ComHelper.Release(ref client);
                    return false;
                }
                capture = (IAudioCaptureClient)capObj;

                if (client.Start() != 0)
                {
                    ComHelper.Release(ref capture);
                    ComHelper.Release(ref client);
                    return false;
                }

                _client = client;
                _capture = capture;
                _direct48kStereoPcm16 = (!isFloat && sampleRate == 48000 && channels == 2 && bytesPerSample == 2);
                _srcChannels = channels;
                _srcRate = sampleRate;
                _bytesPerSample = bytesPerSample;
                _isFloat = isFloat;
                return true;
            }
            catch
            {
                if (fmtPtr != IntPtr.Zero)
                {
                    try { Marshal.FreeCoTaskMem(fmtPtr); } catch { }
                }
                ComHelper.Release(ref capture);
                ComHelper.Release(ref client);
                return false;
            }
        }

        private float ReadNormalizedSample(IntPtr samplePtr)
        {
            float s = 0f;
            if (_isFloat && _bytesPerSample == 4)
            {
                s = AudioMixerMath.Int32BitsToSingle(Marshal.ReadInt32(samplePtr));
            }
            else if (!_isFloat && _bytesPerSample == 2)
            {
                s = Marshal.ReadInt16(samplePtr) * (1.0f / 32768.0f);
            }
            else if (!_isFloat && _bytesPerSample == 3)
            {
                int b0 = Marshal.ReadByte(samplePtr);
                int b1 = Marshal.ReadByte(samplePtr, 1);
                int b2 = (sbyte)Marshal.ReadByte(samplePtr, 2);
                int v24 = b0 | (b1 << 8) | (b2 << 16);
                s = v24 * (1.0f / 8388608.0f);
            }
            else if (_bytesPerSample == 4)
            {
                s = Marshal.ReadInt32(samplePtr) * (1.0f / 2147483648.0f);
            }

            if (float.IsNaN(s) || float.IsInfinity(s))
                return 0f;
            return s * _gain;
        }

        private void EnsurePcmScratchFrames(int stereoFrames)
        {
            int needed = stereoFrames * 2;
            if (_pcmScratch.Length < needed)
                _pcmScratch = new short[needed + 2048];
        }

        private void DecodeFallbackPacket(IntPtr dataPtr, int nFrames, bool silent)
        {
            if (nFrames <= 0) return;

            if (_srcRate == AudioMixerMath.TargetSampleRate)
            {
                EnsurePcmScratchFrames(nFrames);
                if (silent || dataPtr == IntPtr.Zero)
                {
                    Array.Clear(_pcmScratch, 0, nFrames * 2);
                }
                else
                {
                    int frameStride = _srcChannels * _bytesPerSample;
                    for (int f = 0; f < nFrames; f++)
                    {
                        IntPtr basePtr = IntPtr.Add(dataPtr, f * frameStride);
                        float l = ReadNormalizedSample(basePtr);
                        float r = (_srcChannels >= 2)
                            ? ReadNormalizedSample(IntPtr.Add(basePtr, _bytesPerSample))
                            : l;
                        if (_srcChannels >= 6)
                        {
                            // Fold 5.1/7.1 center channel (ch2) cleanly into stereo L/R
                            float center = ReadNormalizedSample(IntPtr.Add(basePtr, 2 * _bytesPerSample)) * 0.707f;
                            l += center;
                            r += center;
                        }
                        _pcmScratch[f * 2] = AudioMixerMath.FloatToPcm16(l);
                        _pcmScratch[f * 2 + 1] = AudioMixerMath.FloatToPcm16(r);
                    }
                }
                _ring.WriteStereoFrames(_pcmScratch, nFrames);
                return;
            }

            // Arbitrary source sample rate (e.g. 44.1 kHz, 16 kHz, 96 kHz) -> 48 kHz linear interpolation
            if (_extL.Length < nFrames + 1)
            {
                _extL = new float[nFrames + 512];
                _extR = new float[nFrames + 512];
            }

            int stride = _srcChannels * _bytesPerSample;
            for (int f = 0; f < nFrames; f++)
            {
                float l = 0f;
                float r = 0f;
                if (!silent && dataPtr != IntPtr.Zero)
                {
                    IntPtr basePtr = IntPtr.Add(dataPtr, f * stride);
                    l = ReadNormalizedSample(basePtr);
                    r = (_srcChannels >= 2)
                        ? ReadNormalizedSample(IntPtr.Add(basePtr, _bytesPerSample))
                        : l;
                    if (_srcChannels >= 6)
                    {
                        float center = ReadNormalizedSample(IntPtr.Add(basePtr, 2 * _bytesPerSample)) * 0.707f;
                        l += center;
                        r += center;
                    }
                }
                _extL[f + 1] = l;
                _extR[f + 1] = r;
            }

            if (!_hasPrevFrame)
            {
                _prevL = _extL[1];
                _prevR = _extR[1];
                _hasPrevFrame = true;
                _resamplePhase = 1.0;
            }
            _extL[0] = _prevL;
            _extR[0] = _prevR;

            double step = (double)_srcRate / (double)AudioMixerMath.TargetSampleRate;
            int maxOutFrames = (int)(((double)(nFrames + 2)) / step) + 8;
            EnsurePcmScratchFrames(maxOutFrames);

            int outFrames = 0;
            while (_resamplePhase < nFrames)
            {
                int i0 = (int)_resamplePhase;
                float frac = (float)(_resamplePhase - i0);
                float outL = _extL[i0] + (_extL[i0 + 1] - _extL[i0]) * frac;
                float outR = _extR[i0] + (_extR[i0 + 1] - _extR[i0]) * frac;
                _pcmScratch[outFrames * 2] = AudioMixerMath.FloatToPcm16(outL);
                _pcmScratch[outFrames * 2 + 1] = AudioMixerMath.FloatToPcm16(outR);
                outFrames++;
                _resamplePhase += step;
            }

            _prevL = _extL[nFrames];
            _prevR = _extR[nFrames];
            _resamplePhase -= nFrames;
            if (_resamplePhase < 0.0) _resamplePhase = 0.0;

            if (outFrames > 0)
            {
                _ring.WriteStereoFrames(_pcmScratch, outFrames);
            }
        }

        public bool DrainPackets()
        {
            if (!_active || _capture == null) return false;
            try
            {
                uint packetFrames;
                if (_capture.GetNextPacketSize(out packetFrames) != 0)
                {
                    StopAndRelease();
                    return false;
                }

                int guard = 0;
                while (packetFrames > 0 && guard++ < 64)
                {
                    IntPtr dataPtr;
                    uint numFrames, flags;
                    ulong devPos, qpcPos;
                    if (_capture.GetBuffer(out dataPtr, out numFrames, out flags, out devPos, out qpcPos) != 0)
                        break;

                    bool silent = (flags & AUDCLNT_BUFFERFLAGS_SILENT) != 0;
                    int nFrames = (int)numFrames;

                    if (nFrames > 0)
                    {
                        if (_direct48kStereoPcm16)
                        {
                            EnsurePcmScratchFrames(nFrames);
                            if (silent || dataPtr == IntPtr.Zero)
                            {
                                Array.Clear(_pcmScratch, 0, nFrames * 2);
                            }
                            else
                            {
                                Marshal.Copy(dataPtr, _pcmScratch, 0, nFrames * 2);
                                if (_gain != 1.0f)
                                {
                                    int count = nFrames * 2;
                                    for (int i = 0; i < count; i++)
                                    {
                                        int scaled = (int)Math.Round(_pcmScratch[i] * _gain);
                                        if (scaled > 32767) scaled = 32767;
                                        else if (scaled < -32768) scaled = -32768;
                                        _pcmScratch[i] = (short)scaled;
                                    }
                                }
                            }
                            _ring.WriteStereoFrames(_pcmScratch, nFrames);
                        }
                        else
                        {
                            DecodeFallbackPacket(dataPtr, nFrames, silent);
                        }
                    }

                    _capture.ReleaseBuffer(numFrames);
                    if (_capture.GetNextPacketSize(out packetFrames) != 0)
                    {
                        StopAndRelease();
                        return false;
                    }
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
            try
            {
                if (_client != null)
                {
                    try { _client.Stop(); } catch { }
                    try { _client.Reset(); } catch { }
                }
            }
            catch { }
            ComHelper.Release(ref _capture);
            ComHelper.Release(ref _client);
            ComHelper.Release(ref _device);
        }

        public void Dispose()
        {
            StopAndRelease();
        }
    }

    internal static class Program
    {
        private static volatile bool _stopRequested;

        private static void RequestStop()
        {
            _stopRequested = true;
        }

        private static int RunSelfTest()
        {
            IMMDeviceEnumerator enumerator = null;
            try
            {
                enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObject());
                if (enumerator == null)
                {
                    Console.Error.WriteLine("SELFTEST_FAIL: IMMDeviceEnumerator null");
                    return 1;
                }

                // Verify 48 kHz Stereo ring buffer + soft-saturation mixer math without opening live capture streams
                StereoRingBuffer loopRing = new StereoRingBuffer(12000);
                StereoRingBuffer micRing = new StereoRingBuffer(12000);

                short[] fakeLoop = new short[480 * 2];
                short[] fakeMic = new short[480 * 2];
                for (int f = 0; f < 480; f++)
                {
                    short s1 = (short)Math.Round(Math.Sin(2.0 * Math.PI * 440.0 * f / 48000.0) * 14000.0);
                    short s2 = (short)Math.Round(Math.Sin(2.0 * Math.PI * 880.0 * f / 48000.0) * 10000.0);
                    fakeLoop[f * 2] = s1;
                    fakeLoop[f * 2 + 1] = s1;
                    fakeMic[f * 2] = s2;
                    fakeMic[f * 2 + 1] = s2;
                }
                loopRing.WriteStereoFrames(fakeLoop, 480);
                micRing.WriteStereoFrames(fakeMic, 480);

                short[] outLoop = new short[480 * 2];
                short[] outMic = new short[480 * 2];
                byte[] mixedBytes = new byte[480 * 4];
                int r1 = loopRing.ReadStereoFrames(outLoop, 480);
                int r2 = micRing.ReadStereoFrames(outMic, 480);
                AudioMixerMath.MixBuffersToBytes(outLoop, outMic, 480, mixedBytes);

                // Verify silence underrun decay & peak soft-limiter bounds
                short[] silenceFill = new short[480 * 2];
                int rEmpty = loopRing.ReadStereoFrames(silenceFill, 480);
                short softPeak = AudioMixerMath.MixPcm16(30000, 30000);
                short softNeg = AudioMixerMath.MixPcm16(-30000, -30000);
                short exactLinear = AudioMixerMath.MixPcm16(12000, -4500);

                bool mathOk =
                    r1 == 480 &&
                    r2 == 480 &&
                    rEmpty == 0 &&
                    silenceFill[480 * 2 - 1] == 0 &&
                    exactLinear == 7500 &&
                    softPeak > 28000 &&
                    softPeak <= 32767 &&
                    softNeg < -28000 &&
                    softNeg >= -32768;

                if (!mathOk)
                {
                    Console.Error.WriteLine("SELFTEST_FAIL: mixer math verification failed");
                    return 1;
                }

                Console.WriteLine("SELFTEST WASAPI_MUX=True");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("SELFTEST_FAIL: " + ex.Message);
                return 1;
            }
            finally
            {
                ComHelper.Release(ref enumerator);
            }
        }

        private static void StartStdinStopWatcher()
        {
            Thread t = new Thread(delegate()
            {
                try
                {
                    Stream stdin = Console.OpenStandardInput();
                    if (stdin == null) return;
                    byte[] buf = new byte[16];
                    while (!_stopRequested)
                    {
                        int n = stdin.Read(buf, 0, buf.Length);
                        if (n <= 0)
                        {
                            RequestStop();
                            break;
                        }
                        for (int i = 0; i < n; i++)
                        {
                            if (buf[i] == (byte)'q' || buf[i] == (byte)'Q')
                            {
                                RequestStop();
                                return;
                            }
                        }
                    }
                }
                catch
                {
                    RequestStop();
                }
            });
            t.IsBackground = true;
            t.Name = "SpacediveAudioCapStdin";
            t.Start();
        }

        private static bool WritePipeWithTimeout(NamedPipeServerStream pipe, byte[] buffer, int count, int timeoutMs)
        {
            IAsyncResult ar = pipe.BeginWrite(buffer, 0, count, null, null);
            int waited = 0;
            while (!ar.IsCompleted)
            {
                if (_stopRequested || !pipe.IsConnected)
                    return false;
                if (ar.AsyncWaitHandle.WaitOne(50))
                    break;
                waited += 50;
                if (waited >= timeoutMs)
                    return false;
            }
            pipe.EndWrite(ar);
            return true;
        }

        private static int RunPipeCapture(string pipeName)
        {
            if (string.IsNullOrWhiteSpace(pipeName))
            {
                Console.Error.WriteLine("Missing --pipe <pipeName>");
                return 1;
            }

            StartStdinStopWatcher();

            IMMDeviceEnumerator enumerator = null;
            StereoRingBuffer loopRing = new StereoRingBuffer(12000); // 0.25s @ 48 kHz
            StereoRingBuffer micRing = new StereoRingBuffer(12000);  // 0.25s @ 48 kHz
            WasapiCaptureStream loopStream = new WasapiCaptureStream(true, 1.0f, loopRing);
            WasapiCaptureStream micStream = new WasapiCaptureStream(false, 1.15f, micRing);
            NamedPipeServerStream pipe = null;
            Thread captureThread = null;
            volatileFlag captureStop = new volatileFlag();

            try
            {
                enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObject());
                bool loopOk = loopStream.OpenDefault(enumerator);
                bool micOk = micStream.OpenDefault(enumerator);

                if (!loopOk && !micOk)
                {
                    Console.Error.WriteLine("NO_AUDIO_ENDPOINTS");
                    return 2;
                }

                pipe = new NamedPipeServerStream(
                    pipeName,
                    PipeDirection.Out,
                    1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous,
                    0,
                    262144);

                IAsyncResult connAr = pipe.BeginWaitForConnection(null, null);

                // Notify parent main.js that \\.\pipe\<pipeName> is live in the kernel and WASAPI is capturing
                Console.Out.WriteLine("READY loopback=" + (loopOk ? "1" : "0") + " mic=" + (micOk ? "1" : "0"));
                Console.Out.Flush();

                // Background WASAPI drain thread (4 ms cadence + hot-plug recovery if headset switches mid-recording)
                captureThread = new Thread(delegate()
                {
                    long lastLoopRetryMs = 0;
                    long lastMicRetryMs = 0;
                    Stopwatch retryClock = Stopwatch.StartNew();
                    while (!captureStop.Value && !_stopRequested)
                    {
                        if (loopStream.IsActive)
                        {
                            loopStream.DrainPackets();
                        }
                        else if (loopOk && retryClock.ElapsedMilliseconds - lastLoopRetryMs >= 400)
                        {
                            lastLoopRetryMs = retryClock.ElapsedMilliseconds;
                            try { loopStream.OpenDefault(enumerator); } catch { }
                        }

                        if (micStream.IsActive)
                        {
                            micStream.DrainPackets();
                        }
                        else if (micOk && retryClock.ElapsedMilliseconds - lastMicRetryMs >= 400)
                        {
                            lastMicRetryMs = retryClock.ElapsedMilliseconds;
                            try { micStream.OpenDefault(enumerator); } catch { }
                        }

                        Thread.Sleep(4);
                    }
                });
                captureThread.IsBackground = true;
                captureThread.Priority = ThreadPriority.AboveNormal;
                captureThread.Name = "SpacediveWasapiDrain";
                captureThread.Start();

                // Wait up to 8.0s for ffmpeg.exe to connect to \\.\pipe\<pipeName>
                int waitedMs = 0;
                while (!connAr.IsCompleted)
                {
                    if (_stopRequested)
                        return 0;
                    if (connAr.AsyncWaitHandle.WaitOne(40))
                        break;
                    waitedMs += 40;
                    if (waitedMs >= 8000)
                    {
                        Console.Error.WriteLine("PIPE_CONNECT_TIMEOUT");
                        return 3;
                    }
                }

                if (_stopRequested)
                    return 0;

                pipe.EndWaitForConnection(connAr);

                // Keep <= 20ms (960 frames) jitter cushion at t=0 so pre-connect audio never shifts lip-sync
                loopRing.TrimToMaxFrames(960);
                micRing.TrimToMaxFrames(960);

                // Master wall-clock 48 kHz pacer (~10 ms / 480 stereo frames per tick, 0.0 ms A/V drift across silence!)
                const int MaxChunkFrames = 4800;
                short[] loopChunk = new short[MaxChunkFrames * 2];
                short[] micChunk = new short[MaxChunkFrames * 2];
                byte[] outBytes = new byte[MaxChunkFrames * 4];

                Stopwatch masterClock = Stopwatch.StartNew();
                long emittedFrames = 0;

                while (!_stopRequested && pipe.IsConnected)
                {
                    long targetTotalFrames = (long)(masterClock.Elapsed.TotalSeconds * (double)AudioMixerMath.TargetSampleRate);
                    long dueFrames = targetTotalFrames - emittedFrames;
                    if (dueFrames < 240)
                    {
                        Thread.Sleep(4);
                        continue;
                    }

                    while (dueFrames > 0 && !_stopRequested && pipe.IsConnected)
                    {
                        int chunkFrames = (int)Math.Min(dueFrames, (long)MaxChunkFrames);
                        loopRing.ReadStereoFrames(loopChunk, chunkFrames);
                        micRing.ReadStereoFrames(micChunk, chunkFrames);
                        AudioMixerMath.MixBuffersToBytes(loopChunk, micChunk, chunkFrames, outBytes);

                        if (!WritePipeWithTimeout(pipe, outBytes, chunkFrames * 4, 1500))
                        {
                            RequestStop();
                            break;
                        }

                        emittedFrames += chunkFrames;
                        dueFrames -= chunkFrames;
                    }
                }

                return 0;
            }
            catch (IOException)
            {
                // Pipe broken when ffmpeg finishes — normal clean exit
                return 0;
            }
            catch (ObjectDisposedException)
            {
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("AUDIO_CAP_ERR: " + ex.Message);
                return 1;
            }
            finally
            {
                captureStop.Value = true;
                RequestStop();
                if (captureThread != null)
                {
                    try { captureThread.Join(250); } catch { }
                }
                // Deterministic COM release so Windows 11 Microphone indicator turns OFF immediately!
                loopStream.StopAndRelease();
                micStream.StopAndRelease();
                ComHelper.Release(ref enumerator);
                if (pipe != null)
                {
                    try
                    {
                        if (pipe.IsConnected) pipe.Disconnect();
                    }
                    catch { }
                    try { pipe.Dispose(); } catch { }
                }
            }
        }

        private sealed class volatileFlag
        {
            public volatile bool Value;
        }

        [MTAThread]
        private static int Main(string[] args)
        {
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i];
                    if (a == "--selftest")
                    {
                        return RunSelfTest();
                    }
                    if (a == "--pipe" && i + 1 < args.Length)
                    {
                        return RunPipeCapture(args[i + 1]);
                    }
                }
            }
            Console.Error.WriteLine("Usage: SpacediveAudioCap.exe --selftest | --pipe <pipeName>");
            return 1;
        }
    }
}
