using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace Spacedive
{
    internal static class Win32
    {
        public const int WS_EX_LAYERED = 0x00080000;
        public const int WS_EX_TRANSPARENT = 0x00000020;
        public const int WS_EX_TOPMOST = 0x00000008;
        public const int WS_EX_TOOLWINDOW = 0x00000080;
        public const int WS_EX_NOACTIVATE = 0x08000000;
        public const int GWL_EXSTYLE = -20;

        public const byte AC_SRC_OVER = 0x00;
        public const byte AC_SRC_ALPHA = 0x01;
        public const int ULW_ALPHA = 0x00000002;

        public const uint WDA_NONE = 0x00000000;
        public const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;

        public const int WM_HOTKEY = 0x0312;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_NOREPEAT = 0x4000;
        public const uint VK_SPACE = 0x20;

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int x;
            public int y;
            public POINT(int x, int y) { this.x = x; this.y = y; }
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct SIZE
        {
            public int cx;
            public int cy;
            public SIZE(int cx, int cy) { this.cx = cx; this.cy = cy; }
        }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth;
            public int biHeight;
            public ushort biPlanes;
            public ushort biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFO
        {
            public BITMAPINFOHEADER bmiHeader;
            public uint bmiColors;
        }

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UpdateLayeredWindow(
            IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
            IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);

        [DllImport("user32.dll")]
        public static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll", SetLastError = true)]
        public static extern IntPtr CreateCompatibleDC(IntPtr hDC);

        [DllImport("gdi32.dll", SetLastError = true)]
        public static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll", SetLastError = true)]
        public static extern IntPtr CreateDIBSection(
            IntPtr hdc, ref BITMAPINFO pbmi, uint iUsage, out IntPtr ppvBits, IntPtr hSection, uint dwOffset);

        [DllImport("gdi32.dll")]
        public static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

        [DllImport("gdi32.dll")]
        public static extern bool DeleteObject(IntPtr hObject);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
        public static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        public static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
    }

    public enum BuddyState
    {
        Idle,
        Listening,
        Thinking,
        Working,
        Waiting,
        Paused,
        Error,
        Done
    }

    /// <summary>
    /// Spacedive Bioluminescent Cyan, Deep Sapphire & Abyss Violet tokens.
    /// Zero legacy orange accents.
    /// </summary>
    public static class Theme
    {
        public static readonly Color BioCyan = Color.FromArgb(255, 0x00, 0xE5, 0xFF);
        public static readonly Color BioIce = Color.FromArgb(255, 0xE0, 0xFF, 0xFF);
        public static readonly Color SkyCyan = Color.FromArgb(255, 0x67, 0xE8, 0xF9);
        public static readonly Color Sapphire = Color.FromArgb(255, 0x3B, 0x82, 0xF6);
        public static readonly Color DeepSapphire = Color.FromArgb(255, 0x25, 0x63, 0xEB);
        public static readonly Color TrenchIndigo = Color.FromArgb(255, 0x17, 0x15, 0x3B);
        public static readonly Color AbyssViolet = Color.FromArgb(255, 0xA8, 0x55, 0xF7);
        public static readonly Color SurfacedAqua = Color.FromArgb(255, 0x5E, 0xEA, 0xD4);
        public static readonly Color Hold = Color.FromArgb(255, 0xFD, 0xE6, 0x8A);
        public static readonly Color Cutaway = Color.FromArgb(255, 0xFB, 0x71, 0x85);

        public static readonly Color Ink = Color.FromArgb(255, 0xF8, 0xFA, 0xFC);
        public static readonly Color Ink2 = Color.FromArgb(255, 0xCB, 0xD5, 0xE1);
        public static readonly Color Ink3 = Color.FromArgb(255, 0x64, 0x74, 0x8B);

        public static float DpiScale
        {
            get
            {
                if (_dpiScale <= 0.01f)
                {
                    IntPtr hdc = Win32.GetDC(IntPtr.Zero);
                    try
                    {
                        using (Graphics g = Graphics.FromHdc(hdc))
                        {
                            _dpiScale = Math.Max(1.0f, g.DpiX / 96.0f);
                        }
                    }
                    catch
                    {
                        _dpiScale = 1.0f;
                    }
                    finally
                    {
                        Win32.ReleaseDC(IntPtr.Zero, hdc);
                    }
                }
                return _dpiScale;
            }
        }
        private static float _dpiScale = 0.0f;

        public static float S(float logicalPx) { return logicalPx * DpiScale; }

        public static float MantaSize { get { return 48.0f * DpiScale; } }
        public static float RestOffsetX { get { return 24.0f * DpiScale; } }
        public static float RestOffsetY { get { return 20.0f * DpiScale; } }
        public const double BreathPeriod = 3.2;

        public static Color DotColor(BuddyState s)
        {
            if (s == BuddyState.Waiting || s == BuddyState.Paused) return Hold;
            if (s == BuddyState.Error) return Cutaway;
            if (s == BuddyState.Done) return SurfacedAqua;
            return BioCyan;
        }

        public static string StateWord(BuddyState s)
        {
            switch (s)
            {
                case BuddyState.Listening: return "3D Sonar";
                case BuddyState.Thinking: return "3D Sonar";
                case BuddyState.Working: return "Diving";
                case BuddyState.Waiting: return "Waiting for you";
                case BuddyState.Paused: return "Paused";
                case BuddyState.Error: return "Error";
                case BuddyState.Done: return "Surfaced \u2713";
                default: return "Ready";
            }
        }

        public static Color ParseColor(string spec, Color fallback)
        {
            if (string.IsNullOrEmpty(spec)) return fallback;
            string s = spec.Trim().ToLowerInvariant();
            switch (s)
            {
                case "red": return Cutaway;
                case "orange": return BioCyan; // remap legacy orange ink requests to Spacedive BioCyan
                case "yellow": return Hold;
                case "green": case "mint": return SurfacedAqua;
                case "blue": case "sky": return Sapphire;
                case "cyan": case "teal": return BioCyan;
                case "purple": case "indigo": case "violet": return AbyssViolet;
                case "white": return Ink;
                case "gray": return Ink2;
            }
            if (s.StartsWith("#") && (s.Length == 7 || s.Length == 9))
            {
                try
                {
                    int r = Convert.ToInt32(s.Substring(1, 2), 16);
                    int g = Convert.ToInt32(s.Substring(3, 2), 16);
                    int b = Convert.ToInt32(s.Substring(5, 2), 16);
                    int a = s.Length == 9 ? Convert.ToInt32(s.Substring(7, 2), 16) : 255;
                    return Color.FromArgb(a, r, g, b);
                }
                catch { }
            }
            return fallback;
        }
    }

    public struct MantaWingGeometry
    {
        public PointF Nose;
        public PointF RLeadC1, RLeadC2, RTip;
        public PointF RTrailC, RWaist, Tail, LWaist, LTrailC;
        public PointF LTip, LLeadC2, LLeadC1;
        public float ThrustRoot, ThrustMid, ThrustTip;
        public float ChestOut, SpanFlareR, SpanFlareL, AftSweep;
    }

    public struct AnisotropicShadowParams
    {
        public float TFar;
        public float OffsetX;
        public float OffsetY;
        public float LenScale;
        public float WidthScale;
        public float UmbraOpacity;
        public float CausticOpacity;
    }

    /// <summary>
    /// Pure, deterministic mathematical solver for Desain 1 Pelagic Manta:
    /// 1. Outward convex leading-edge camber + outward-aft wingtip flare under fluid dynamic pressure.
    /// 2. Whisper-soft anisotropic ambient shadow (1.44x wide @ 26% near/moving -> 0.38x narrow @ 9% far).
    /// 3. Critically-damped fast translation (zeta = 1.0) & shortest-arc continuous angular steering.
    /// </summary>
    public static class PelagicPhysics
    {
        public const double Tau = Math.PI * 2.0;
        private const float InvSqrt2 = 0.70710678f;

        public static double Wrap01(double v)
        {
            double r = v % 1.0;
            return r < 0.0 ? r + 1.0 : r;
        }

        /// <summary>
        /// Asymmetric fluid propulsion impulse: muscular power surge [0..0.38), smooth elastic recovery [0.38..1.0).
        /// </summary>
        public static float HydroImpulse(double phase)
        {
            double p = Wrap01(phase);
            if (p < 0.38)
            {
                return (float)(0.5 - 0.5 * Math.Cos((p / 0.38) * Math.PI));
            }
            double t = (p - 0.38) / 0.62;
            return (float)(0.5 * (1.0 + Math.Cos(t * Math.PI)) * Math.Exp(-0.55 * t));
        }

        /// <summary>
        /// Fast launch + silky exponential-out deceleration (zero sluggish start, zero overshoot bounce).
        /// </summary>
        public static double FastSmoothEase(double u)
        {
            if (u <= 0.0) return 0.0;
            if (u >= 1.0) return 1.0;
            // Smooth C1 launch knee over first 10% into crisp quintic/cubic ease-out
            return 1.0 - Math.Pow(1.0 - u, 3.3) * (1.0 + 2.3 * u * (1.0 - u) * 0.25);
        }

        /// <summary>
        /// Shortest angular difference in [-180, +180) degrees — guarantees zero 360-wrap snaps.
        /// </summary>
        public static double ShortestAngleDelta(double fromDeg, double toDeg)
        {
            double d = ((toDeg - fromDeg) % 360.0 + 540.0) % 360.0 - 180.0;
            return d;
        }

        /// <summary>
        /// Exact critically-damped (zeta = 1.0) 1D spring step: fast initial response, zero oscillation.
        /// </summary>
        public static void StepCriticallyDamped(ref float pos, ref float vel, float target, float stiffnessK, float dt)
        {
            float damp = 2.0f * (float)Math.Sqrt(stiffnessK);
            float acc = stiffnessK * (target - pos) - damp * vel;
            vel += acc * dt;
            pos += vel * dt;
        }

        /// <summary>
        /// Exact critically-damped (zeta = 1.0) angular steering along shortest arc.
        /// </summary>
        public static void StepCriticallyDampedAngle(ref float headingDeg, ref float angVel, float targetDeg, float stiffnessK, float dt)
        {
            float err = (float)ShortestAngleDelta(headingDeg, targetDeg);
            float damp = 2.0f * (float)Math.Sqrt(stiffnessK);
            float acc = err * stiffnessK - damp * angVel;
            angVel += acc * dt;
            headingDeg = (float)(((headingDeg + angVel * dt) % 360.0 + 360.0) % 360.0);
        }

        /// <summary>
        /// Computes Desain 1 Pelagic Manta wing geometry in 80x80 local space (nose fixed at (10, 10)).
        /// Leading edge ALWAYS bows convexly outward (ChestOut >= 2.0) and wingtips flare outward-aft under thrust.
        /// </summary>
        public static MantaWingGeometry ComputeWingGeometry(double phase, float flapAmp, float loadBoost, float turnBias)
        {
            double p = Wrap01(phase);
            double a = p * Tau;

            float thrustRoot = HydroImpulse(p) * flapAmp + loadBoost * 0.50f;
            float thrustMid  = HydroImpulse(p - 0.13) * flapAmp + loadBoost * 0.70f;
            float thrustTip  = HydroImpulse(p - 0.27) * flapAmp + loadBoost * 0.80f;
            float tailWave   = (float)Math.Sin(a - 1.55) * 2.8f * flapAmp - turnBias * 4.2f;

            float chestOut = 2.0f + thrustRoot * 5.2f;
            float chestFwd = 0.8f + thrustRoot * 1.7f;
            float spanFlareR = (1.5f + thrustMid * 7.4f) * (1.0f - turnBias * 0.22f);
            float spanFlareL = (1.5f + thrustMid * 7.4f) * (1.0f + turnBias * 0.22f);
            float aftSweep = 1.2f + thrustTip * 6.8f;

            MantaWingGeometry g = new MantaWingGeometry();
            g.ThrustRoot = thrustRoot;
            g.ThrustMid = thrustMid;
            g.ThrustTip = thrustTip;
            g.ChestOut = chestOut;
            g.SpanFlareR = spanFlareR;
            g.SpanFlareL = spanFlareL;
            g.AftSweep = aftSweep;

            g.Nose = new PointF(10.0f, 10.0f);

            g.RLeadC1 = new PointF(24.0f + InvSqrt2 * (chestOut * 0.45f) - InvSqrt2 * chestFwd,
                                   10.0f - InvSqrt2 * (chestOut * 0.45f) - InvSqrt2 * chestFwd);
            g.RLeadC2 = new PointF(48.0f + InvSqrt2 * chestOut,
                                   11.0f - InvSqrt2 * (chestOut * 0.85f));
            g.RTip    = new PointF(66.0f + InvSqrt2 * spanFlareR + InvSqrt2 * aftSweep,
                                   24.0f - InvSqrt2 * spanFlareR + InvSqrt2 * aftSweep);

            g.RTrailC = new PointF(63.0f + InvSqrt2 * (spanFlareR * 0.55f) + InvSqrt2 * (aftSweep * 0.8f),
                                   36.0f - InvSqrt2 * (spanFlareR * 0.30f) + InvSqrt2 * (aftSweep * 0.8f));
            g.RWaist  = new PointF(46.5f, 42.0f);
            g.Tail    = new PointF(63.0f + InvSqrt2 * (aftSweep * 0.35f) + tailWave * 0.65f,
                                   60.0f + InvSqrt2 * (aftSweep * 0.35f) - tailWave * 0.65f);
            g.LWaist  = new PointF(42.0f, 46.5f);
            g.LTrailC = new PointF(36.0f - InvSqrt2 * (spanFlareL * 0.30f) + InvSqrt2 * (aftSweep * 0.8f),
                                   63.0f + InvSqrt2 * (spanFlareL * 0.55f) + InvSqrt2 * (aftSweep * 0.8f));

            g.LTip    = new PointF(24.0f - InvSqrt2 * spanFlareL + InvSqrt2 * aftSweep,
                                   66.0f + InvSqrt2 * spanFlareL + InvSqrt2 * aftSweep);
            g.LLeadC2 = new PointF(11.0f - InvSqrt2 * (chestOut * 0.85f),
                                   48.0f + InvSqrt2 * chestOut);
            g.LLeadC1 = new PointF(10.0f - InvSqrt2 * (chestOut * 0.45f) - InvSqrt2 * chestFwd,
                                   24.0f + InvSqrt2 * (chestOut * 0.45f) - InvSqrt2 * chestFwd);
            return g;
        }

        /// <summary>
        /// Computes whisper-soft subtle anisotropic shadow:
        /// Near/moving (alt=0.28): 1.44x wide, 26% peak opacity.
        /// Far/high    (alt=1.40): 0.38x narrow, 9% whisper opacity.
        /// </summary>
        public static AnisotropicShadowParams ComputeShadow(float altitude, float thrustMid, float strength)
        {
            float tFar = Math.Max(0.0f, Math.Min(1.0f, (altitude - 0.28f) / 1.12f));
            AnisotropicShadowParams s = new AnisotropicShadowParams();
            s.TFar = tFar;
            s.OffsetX = 9.5f + tFar * 14.5f;
            s.OffsetY = 15.5f + tFar * 19.5f;
            s.LenScale = (1.15f - tFar * 0.58f) + thrustMid * 0.07f;
            s.WidthScale = (1.44f - tFar * 1.06f) + thrustMid * 0.14f * (1.0f - tFar * 0.65f);
            s.UmbraOpacity = Math.Max(0.04f, Math.Min(0.45f, (0.26f - tFar * 0.17f) * strength));
            s.CausticOpacity = Math.Max(0.01f, Math.Min(0.22f, (0.10f - tFar * 0.07f) * strength));
            return s;
        }
    }

    /// <summary>
    /// Fast, organic curved pelagic dive path with fast exponential-out deceleration.
    /// </summary>
    public sealed class Flight
    {
        public PointF Start;
        public PointF Control;
        public PointF End;
        public double Duration;
        public double StartTime;

        public static Flight Plan(PointF s, PointF t, double time)
        {
            double dx = t.X - s.X;
            double dy = t.Y - s.Y;
            double d = Math.Max(0.001, Math.Sqrt(dx * dx + dy * dy));
            PointF mid = new PointF((float)((s.X + t.X) * 0.5), (float)((s.Y + t.Y) * 0.5));
            double nx = -dy / d;
            double ny = dx / d;
            if (ny > 0 || (ny == 0 && nx > 0))
            {
                nx = -nx;
                ny = -ny;
            }
            double lift = Math.Min(d * 0.16, 78.0);
            PointF c = new PointF((float)(mid.X + nx * lift), (float)(mid.Y + ny * lift));
            // Snappy fast yet silky-smooth duration (0.32s .. 0.68s)
            double dur = Math.Min(Math.Max(d / 1650.0, 0.32), 0.68);
            Flight f = new Flight();
            f.Start = s;
            f.Control = c;
            f.End = t;
            f.Duration = dur;
            f.StartTime = time;
            return f;
        }

        public double Progress(double time)
        {
            return Math.Min(Math.Max((time - StartTime) / Duration, 0.0), 1.0);
        }

        public bool Finished(double time)
        {
            return time >= StartTime + Duration;
        }

        public PointF PointAt(double e)
        {
            double a = (1.0 - e) * (1.0 - e);
            double b = 2.0 * (1.0 - e) * e;
            double c = e * e;
            return new PointF(
                (float)(a * Start.X + b * Control.X + c * End.X),
                (float)(a * Start.Y + b * Control.Y + c * End.Y));
        }

        public PointF TangentAt(double e)
        {
            return new PointF(
                (float)(2.0 * (1.0 - e) * (Control.X - Start.X) + 2.0 * e * (End.X - Control.X)),
                (float)(2.0 * (1.0 - e) * (Control.Y - Start.Y) + 2.0 * e * (End.Y - Control.Y)));
        }
    }

    public sealed class InkItem
    {
        public string Id;
        public string Verb;
        public RectangleF Rect;
        public PointF P1;
        public PointF P2;
        public List<PointF> Points;
        public Color Color;
        public string Text;
        public int StepNum;
        public float Width;
        public bool Keep;
        public double Until;
        public double Fade;

        public float Opacity(double now)
        {
            if (Keep) return 1.0f;
            if (Fade <= 0) return now < Until ? 1.0f : 0.0f;
            double v = (Until - now) / Fade;
            if (v < 0) return 0.0f;
            if (v > 1) return 1.0f;
            return (float)v;
        }
    }

    public sealed class SpeechBubbleState
    {
        public string Text;
        public double Start;

        public string VisibleText(double now)
        {
            if (string.IsNullOrEmpty(Text)) return "";
            double per = Math.Min(0.020, 0.85 / Math.Max(1, Text.Length));
            int count = Math.Min(Text.Length, Math.Max(0, (int)((now - Start) / per)));
            return Text.Substring(0, count);
        }

        public float Opacity(double now)
        {
            double typed = Math.Min(0.85, 0.020 * Text.Length);
            int words = Text.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Length;
            double fadeStart = Start + typed + 3.5 + 0.05 * words;
            if (now < fadeStart) return 1.0f;
            double op = 1.0 - (now - fadeStart) / 0.45;
            return (float)Math.Max(0.0, Math.Min(1.0, op));
        }

        public bool Expired(double now)
        {
            return Opacity(now) <= 0.001f && now > Start + 1.0;
        }
    }

    public sealed class ConfirmState
    {
        public string Id;
        public string Summary;
        public double Total;
        public double Start;
        public double PausedFor;
        public double? HoverStart;

        public double Remaining(double now)
        {
            double paused = PausedFor + (HoverStart.HasValue ? (now - HoverStart.Value) : 0.0);
            return Math.Max(0.0, Total - (now - Start - paused));
        }
    }

    public sealed class TaskStepEntry
    {
        public string Summary;
        public double ElapsedSec;
        public bool Done;
    }

    /// <summary>
    /// 60 Hz Spacedive companion state machine with critically-damped translation,
    /// continuous shortest-arc heading steering, fluid wing load, and subtle anisotropic altitude shadow.
    /// </summary>
    public sealed class BuddyModel
    {
        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        public static double Now { get { return Clock.Elapsed.TotalSeconds; } }

        public readonly object Sync = new object();

        public BuddyState State = BuddyState.Idle;
        public string LabelText = "";
        public string Mode = "dry-run";
        public string Provider = "gemini:gemini-3.5-flash-lite";
        public bool Connected = false;

        // World position of the Manta's precision rostral nose tip!
        public PointF Tip;
        // Continuous shortest-arc angular steering (0 deg = base top-left -135 deg nose direction)
        public float HeadingDeg = 0.0f;
        public float AngVel = 0.0f;
        public float DesiredHeadingDeg = 0.0f;
        public float TurnBias = 0.0f;
        public float SwimPhase = 0.0f;
        public float FluidLoad = 0.0f;
        public float Altitude = 1.10f; // 0.28 (near/moving wide shadow) .. 1.38 (far/high narrow shadow)
        public float Scale = 1.0f;
        public float Breath = 0.0f;
        public float Shake = 0.0f;
        public List<PointF> WakeHistory = new List<PointF>();

        public Flight ActiveFlight;
        public bool FlightRipples = true;
        public double? HoldUntil;
        public PointF? RipplePoint;
        public double RippleTime;
        public double? BurstStart;
        public double? ErrorStart;
        public double? StateReset;
        public double LastStateChange;

        public SpeechBubbleState Bubble;
        public ConfirmState Confirm;
        public List<InkItem> Inks = new List<InkItem>();

        public bool FollowPointer = true;
        public bool ShowEdgeAura = true;
        public bool ExcludeFromCapture = true;
        public bool OverlayVisible = true;

        public string TaskTitle = "";
        public string TaskStatus = "";
        public double TaskStartTime;
        public List<TaskStepEntry> Steps = new List<TaskStepEntry>();
        public double LastStepTime;

        public RectangleF PillRect = RectangleF.Empty;
        public RectangleF StopButtonRect = RectangleF.Empty;
        public RectangleF ConfirmCancelRect = RectangleF.Empty;
        public RectangleF ConfirmApproveRect = RectangleF.Empty;

        private float _velX = 0.0f;
        private float _velY = 0.0f;
        private double _lastAdvance = 0;

        public event Action OnChanged;

        public BuddyModel()
        {
            Point p = Cursor.Position;
            Tip = new PointF(p.X + Theme.RestOffsetX, p.Y + Theme.RestOffsetY);
            LastStateChange = Now;
        }

        private void Notify()
        {
            Action h = OnChanged;
            if (h != null) h();
        }

        public void SetLabel(string protocolLabel, string detail)
        {
            lock (Sync)
            {
                BuddyState next;
                switch (protocolLabel)
                {
                    case "Listening":
                        next = (!string.IsNullOrEmpty(TaskStatus) && TaskStatus == "active") ? BuddyState.Listening : BuddyState.Idle;
                        break;
                    case "Thinking": next = BuddyState.Thinking; break;
                    case "Working": next = BuddyState.Working; break;
                    case "Paused": next = BuddyState.Paused; break;
                    case "Waiting for you": next = BuddyState.Waiting; break;
                    default: next = BuddyState.Idle; break;
                }
                string txt = next == BuddyState.Working
                    ? TruncateWords(string.IsNullOrEmpty(detail) ? "Diving" : detail, 32)
                    : Theme.StateWord(next);
                SetStateInternal(next, txt);
            }
            Notify();
        }

        public void SetState(BuddyState s, string text)
        {
            lock (Sync)
            {
                SetStateInternal(s, text);
            }
            Notify();
        }

        private void SetStateInternal(BuddyState s, string text)
        {
            double t = Now;
            if (s != State) LastStateChange = t;
            State = s;
            LabelText = text ?? Theme.StateWord(s);
            ErrorStart = (s == BuddyState.Error) ? (double?)t : null;
            if (s == BuddyState.Done) BurstStart = t;
            StateReset = (s == BuddyState.Error || s == BuddyState.Done || s == BuddyState.Paused) ? (double?)(t + 3.8) : null;
        }

        public void FlyTo(float x, float y, bool ripple, double holdSec, string stepSummary)
        {
            lock (Sync)
            {
                double t = Now;
                ActiveFlight = Flight.Plan(Tip, new PointF(x, y), t);
                FlightRipples = ripple;
                HoldUntil = t + ActiveFlight.Duration + holdSec;
                if (Math.Abs(x - Tip.X) + Math.Abs(y - Tip.Y) > 4.0f)
                {
                    DesiredHeadingDeg = (float)(Math.Atan2(y - Tip.Y, x - Tip.X) * 180.0 / Math.PI + 135.0);
                }
                SetStateInternal(BuddyState.Working, string.IsNullOrEmpty(stepSummary) ? "Diving" : TruncateWords(stepSummary, 32));
            }
            Notify();
        }

        public void RecordStep(string summary)
        {
            lock (Sync)
            {
                double t = Now;
                if (Steps.Count > 0)
                {
                    TaskStepEntry prev = Steps[Steps.Count - 1];
                    if (!prev.Done)
                    {
                        prev.Done = true;
                        prev.ElapsedSec = Math.Max(0.08, t - LastStepTime);
                    }
                }
                TaskStepEntry entry = new TaskStepEntry();
                entry.Summary = summary;
                entry.Done = false;
                entry.ElapsedSec = 0;
                Steps.Add(entry);
                if (Steps.Count > 8) Steps.RemoveAt(0);
                LastStepTime = t;
            }
            Notify();
        }

        public void UpdateTask(string title, string state, List<string> notes)
        {
            lock (Sync)
            {
                double t = Now;
                if (TaskTitle != title && !string.IsNullOrEmpty(title))
                {
                    TaskTitle = title;
                    TaskStartTime = t;
                    LastStepTime = t;
                    Steps.Clear();
                }
                TaskStatus = state ?? "";
                if (state == "done")
                {
                    for (int i = 0; i < Steps.Count; i++)
                    {
                        if (!Steps[i].Done)
                        {
                            Steps[i].Done = true;
                            Steps[i].ElapsedSec = Math.Max(0.08, t - LastStepTime);
                        }
                    }
                    string doneNote = (notes != null && notes.Count > 0) ? notes[notes.Count - 1] : "Surfaced \u2713";
                    SetStateInternal(BuddyState.Done, TruncateWords(string.IsNullOrEmpty(doneNote) ? "Surfaced \u2713" : doneNote, 32));
                }
                else if (state == "stopped")
                {
                    SetStateInternal(BuddyState.Paused, "Paused");
                }
            }
            Notify();
        }

        public void ShowSay(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            lock (Sync)
            {
                SpeechBubbleState b = new SpeechBubbleState();
                b.Text = text.Trim();
                b.Start = Now;
                Bubble = b;
            }
            Notify();
        }

        public void ShowError(string message)
        {
            lock (Sync)
            {
                SetStateInternal(BuddyState.Error, TruncateWords(string.IsNullOrEmpty(message) ? "Error" : message, 36));
            }
            Notify();
        }

        public void RequestConfirm(string id, string summary, double countdownSec)
        {
            lock (Sync)
            {
                ConfirmState c = new ConfirmState();
                c.Id = id;
                c.Summary = TruncateWords(summary, 38);
                c.Total = Math.Max(1.0, countdownSec);
                c.Start = Now;
                Confirm = c;
                SetStateInternal(BuddyState.Waiting, "Waiting for you");
            }
            Notify();
        }

        public void ClearInk()
        {
            lock (Sync)
            {
                Inks.Clear();
                HoldUntil = null;
            }
            Notify();
        }

        public void AddDraw(string verb, Dictionary<string, object> args, double ttlSec)
        {
            lock (Sync)
            {
                if (verb == "clear") { Inks.Clear(); return; }
                if (verb == "erase")
                {
                    string targetId = GetStr(args, "id", "");
                    if (!string.IsNullOrEmpty(targetId))
                        Inks.RemoveAll(delegate(InkItem item) { return item.Id == targetId; });
                    return;
                }
                if (verb == "answer")
                {
                    string ans = GetStr(args, "text", "");
                    if (!string.IsNullOrEmpty(ans)) ShowSay(ans);
                    if (!args.ContainsKey("x")) return;
                }

                InkItem ink = new InkItem();
                ink.Id = GetStr(args, "id", "");
                ink.Verb = verb;
                ink.Color = Theme.ParseColor(GetStr(args, "color", ""), verb == "highlight" ? Theme.BioCyan : Theme.Sapphire);
                ink.Text = GetStr(args, "text", GetStr(args, "label", ""));
                ink.StepNum = (int)GetNum(args, "n", 1);
                ink.Width = (float)Math.Max(2.0, GetNum(args, "width", 3.0));
                ink.Keep = args.ContainsKey("keep") && Convert.ToBoolean(args["keep"]);
                ink.Until = Now + ttlSec;
                ink.Fade = 0.85;

                float x = (float)GetNum(args, "x", 0);
                float y = (float)GetNum(args, "y", 0);
                float w = (float)GetNum(args, "w", 0);
                float h = (float)GetNum(args, "h", 0);
                float r = (float)GetNum(args, "r", 24);

                if (verb == "circle")
                    ink.Rect = new RectangleF(x - r, y - r, r * 2, r * 2);
                else if (verb == "line" || verb == "arrow")
                {
                    ink.P1 = new PointF((float)GetNum(args, "x1", 0), (float)GetNum(args, "y1", 0));
                    ink.P2 = new PointF((float)GetNum(args, "x2", 0), (float)GetNum(args, "y2", 0));
                }
                else if (verb == "stroke" && args.ContainsKey("pts") && args["pts"] is IList)
                {
                    ink.Points = new List<PointF>();
                    foreach (object ptObj in (IList)args["pts"])
                    {
                        IList pair = ptObj as IList;
                        if (pair != null && pair.Count >= 2)
                            ink.Points.Add(new PointF(Convert.ToSingle(pair[0]), Convert.ToSingle(pair[1])));
                    }
                }
                else if ((verb == "pen" || verb == "marker") && args.ContainsKey("moves") && args["moves"] is IList)
                {
                    ink.Points = new List<PointF>();
                    float cx = x, cy = y;
                    ink.Points.Add(new PointF(cx, cy));
                    foreach (object mvObj in (IList)args["moves"])
                    {
                        IList pair = mvObj as IList;
                        if (pair != null && pair.Count >= 2)
                        {
                            cx += Convert.ToSingle(pair[0]);
                            cy += Convert.ToSingle(pair[1]);
                            ink.Points.Add(new PointF(cx, cy));
                        }
                    }
                    if (verb == "marker") ink.Width = Math.Max(ink.Width, 14.0f);
                }
                else
                {
                    ink.Rect = new RectangleF(x, y, Math.Max(4, w), Math.Max(4, h));
                    ink.P1 = new PointF(x, y);
                }

                if (!string.IsNullOrEmpty(ink.Id))
                    Inks.RemoveAll(delegate(InkItem existing) { return existing.Id == ink.Id; });
                Inks.Add(ink);
                if (Inks.Count > 24) Inks.RemoveAt(0);
            }
            Notify();
        }

        public void Advance(Point cursor, out string timedOutConfirmId)
        {
            timedOutConfirmId = null;
            lock (Sync)
            {
                double t = Now;
                float dt = _lastAdvance == 0 ? (1.0f / 60.0f) : (float)Math.Min(0.04, Math.Max(0.001, t - _lastAdvance));
                _lastAdvance = t;

                PointF prevTip = Tip;
                float instSpeed = 0.0f;

                if (ActiveFlight != null)
                {
                    double u = ActiveFlight.Progress(t);
                    double e = PelagicPhysics.FastSmoothEase(u);
                    PointF pt = ActiveFlight.PointAt(e);
                    PointF tan = ActiveFlight.TangentAt(Math.Min(0.995, e));
                    if (Math.Abs(tan.X) + Math.Abs(tan.Y) > 0.5f)
                    {
                        DesiredHeadingDeg = (float)(Math.Atan2(tan.Y, tan.X) * 180.0 / Math.PI + 135.0);
                    }
                    Tip = pt;
                    instSpeed = (float)(Math.Sqrt((Tip.X - prevTip.X) * (Tip.X - prevTip.X) + (Tip.Y - prevTip.Y) * (Tip.Y - prevTip.Y)) / dt);
                    Scale = (float)(1.0 + 0.06 * Math.Sin(Math.PI * u));

                    if (ActiveFlight.Finished(t))
                    {
                        PointF landed = ActiveFlight.End;
                        ActiveFlight = null;
                        Scale = 1.0f;
                        _velX = 0; _velY = 0;
                        if (FlightRipples)
                        {
                            RipplePoint = landed;
                            RippleTime = t;
                        }
                    }
                }
                else if (FollowPointer && State != BuddyState.Waiting && !(HoldUntil.HasValue && t < HoldUntil.Value))
                {
                    // Fast yet silky-smooth critically-damped spring (k=360, zeta=1.0 -> zero overshoot!)
                    float tx = cursor.X + Theme.RestOffsetX;
                    float ty = cursor.Y + Theme.RestOffsetY;
                    float px = Tip.X, py = Tip.Y;
                    PelagicPhysics.StepCriticallyDamped(ref px, ref _velX, tx, 360.0f, dt);
                    PelagicPhysics.StepCriticallyDamped(ref py, ref _velY, ty, 360.0f, dt);
                    Tip = new PointF(px, py);
                    instSpeed = (float)Math.Sqrt(_velX * _velX + _velY * _velY);

                    if (instSpeed > 18.0f)
                    {
                        DesiredHeadingDeg = (float)(Math.Atan2(_velY, _velX) * 180.0 / Math.PI + 135.0);
                    }
                    else if (instSpeed < 5.0f && State == BuddyState.Idle)
                    {
                        // Gently ease back toward ergonomic top-left pointer orientation (0 deg offset) when resting at cursor
                        DesiredHeadingDeg = 0.0f;
                    }
                }

                // Continuous shortest-arc critically-damped angular steering (k_theta=480, zeta=1.0)
                PelagicPhysics.StepCriticallyDampedAngle(ref HeadingDeg, ref AngVel, DesiredHeadingDeg, 480.0f, dt);
                TurnBias = Math.Max(-0.85f, Math.Min(0.85f, AngVel / 320.0f));

                float targetLoad = Math.Min(0.95f, instSpeed / 340.0f);
                FluidLoad += (targetLoad - FluidLoad) * Math.Min(1.0f, dt * 14.0f);
                SwimPhase = (float)PelagicPhysics.Wrap01(SwimPhase + dt * (0.48f + instSpeed * 0.0036f));

                // Idle breathing modulation
                if (ActiveFlight == null && instSpeed < 15.0f)
                {
                    Breath = (float)((1.0 - Math.Cos(2.0 * Math.PI * t / Theme.BreathPeriod)) * 0.5);
                }
                else
                {
                    Breath = 0.0f;
                }

                // Altitude coupling for whisper-soft anisotropic shadow:
                // Low swoop (0.28 -> wide 1.44x shadow) when diving/moving fast; High float (1.34 -> narrow 0.38x shadow) on Surfaced/high rest!
                float targetAlt;
                if (State == BuddyState.Done)
                    targetAlt = 1.34f;
                else if (State == BuddyState.Listening || State == BuddyState.Thinking)
                    targetAlt = 1.16f + 0.12f * Breath;
                else if (ActiveFlight != null || instSpeed > 35.0f)
                    targetAlt = Math.Max(0.28f, 1.24f - FluidLoad * 1.05f);
                else
                    targetAlt = 0.92f + 0.32f * Breath;

                Altitude += (targetAlt - Altitude) * Math.Min(1.0f, dt * 10.0f);

                // Record wake from rotated tail tip in world coordinates
                double tailRad = (HeadingDeg - 135.0) * (Math.PI / 180.0);
                float unit = Theme.MantaSize / 80.0f;
                PointF tailWorld = new PointF(
                    (float)(Tip.X - Math.Cos(tailRad) * 44.0 * unit),
                    (float)(Tip.Y - Math.Sin(tailRad) * 44.0 * unit));

                if (ActiveFlight != null || instSpeed > 45.0f)
                {
                    WakeHistory.Add(tailWorld);
                    if (WakeHistory.Count > 18) WakeHistory.RemoveAt(0);
                }
                else if (WakeHistory.Count > 0)
                {
                    WakeHistory.RemoveAt(0);
                }

                if (ErrorStart.HasValue && (t - ErrorStart.Value) < 0.4)
                {
                    double u = (t - ErrorStart.Value) / 0.4;
                    Shake = (float)(6.0 * Math.Sin(u * 3.0 * 2.0 * Math.PI) * (1.0 - u));
                }
                else Shake = 0;

                if (StateReset.HasValue && t > StateReset.Value)
                {
                    StateReset = null;
                    SetStateInternal(BuddyState.Idle, "");
                }

                if (Bubble != null && Bubble.Expired(t)) Bubble = null;

                if (Confirm != null)
                {
                    bool overPill = !PillRect.IsEmpty && PillRect.Contains(cursor.X, cursor.Y);
                    if (overPill && !Confirm.HoverStart.HasValue) Confirm.HoverStart = t;
                    if (!overPill && Confirm.HoverStart.HasValue)
                    {
                        Confirm.PausedFor += (t - Confirm.HoverStart.Value);
                        Confirm.HoverStart = null;
                    }
                    if (Confirm.Remaining(t) <= 0)
                    {
                        timedOutConfirmId = Confirm.Id;
                        Confirm = null;
                        SetStateInternal(BuddyState.Idle, "");
                    }
                }

                Inks.RemoveAll(delegate(InkItem item) { return !item.Keep && item.Until < t; });
                if (HoldUntil.HasValue && t >= HoldUntil.Value)
                {
                    HoldUntil = null;
                    _velX = 0; _velY = 0;
                }
                if (RipplePoint.HasValue && (t - RippleTime) > 0.58) RipplePoint = null;
                if (BurstStart.HasValue && (t - BurstStart.Value) > 0.75) BurstStart = null;
            }
        }

        private static string GetStr(Dictionary<string, object> d, string key, string defVal)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null) return Convert.ToString(v);
            return defVal;
        }

        private static double GetNum(Dictionary<string, object> d, string key, double defVal)
        {
            object v;
            if (d != null && d.TryGetValue(key, out v) && v != null)
            {
                try { return Convert.ToDouble(v); } catch { }
            }
            return defVal;
        }

        public static string TruncateWords(string s, int maxChars)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Trim();
            if (s.Length <= maxChars) return s;
            int cut = s.LastIndexOf(' ', maxChars);
            if (cut > 8) return s.Substring(0, cut) + "...";
            return s.Substring(0, maxChars) + "...";
        }
    }

    /// <summary>
    /// Persistent session bridge client driving spacedive_bridge.py on Spacedive's Python runtime.
    /// </summary>
    public sealed class BridgeClient : IDisposable
    {
        private readonly BuddyModel _model;
        private readonly Control _marshalControl;
        private readonly JavaScriptSerializer _json = new JavaScriptSerializer();
        private Process _proc;
        private StreamWriter _stdin;
        private volatile bool _disposed;

        public BridgeClient(BuddyModel model, Control marshalControl)
        {
            _model = model;
            _marshalControl = marshalControl;
        }

        public void Start()
        {
            string pyExe = Environment.GetEnvironmentVariable("SPACEDIVE_PYTHON");
            if (string.IsNullOrEmpty(pyExe) || !File.Exists(pyExe))
                pyExe = @"C:\Program Files\Freefall\brain\python\python.exe";
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string scriptPath = Path.GetFullPath(Path.Combine(baseDir, @"..\src\spacedive_bridge.py"));
            if (!File.Exists(scriptPath))
                scriptPath = Path.Combine(baseDir, "spacedive_bridge.py");
            if (!File.Exists(pyExe) || !File.Exists(scriptPath))
            {
                _model.ShowError("Spacedive Python bridge missing");
                return;
            }

            ProcessStartInfo psi = new ProcessStartInfo();
            psi.FileName = pyExe;
            psi.Arguments = "-B \"" + scriptPath + "\"";
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardInput = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;

            _proc = Process.Start(psi);
            _proc.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e) { };
            _proc.BeginErrorReadLine();
            _stdin = _proc.StandardInput;

            Thread readerThread = new Thread(ReadLoop);
            readerThread.IsBackground = true;
            readerThread.Name = "SpacediveBridgeReader";
            readerThread.Start();
        }

        private void ReadLoop()
        {
            try
            {
                while (!_disposed && _proc != null && !_proc.HasExited)
                {
                    string line = _proc.StandardOutput.ReadLine();
                    if (line == null) break;
                    line = line.Trim();
                    if (line.Length == 0 || line[0] != '{') continue;
                    Dictionary<string, object> msg = _json.Deserialize<Dictionary<string, object>>(line);
                    if (msg != null) HandleBridgeEvent(msg);
                }
            }
            catch { }
        }

        private void HandleBridgeEvent(Dictionary<string, object> msg)
        {
            object uiObj;
            if (!msg.TryGetValue("ui", out uiObj) || uiObj == null) return;
            string kind = Convert.ToString(uiObj);

            switch (kind)
            {
                case "connected":
                    lock (_model.Sync)
                    {
                        _model.Connected = true;
                        if (msg.ContainsKey("provider") && msg["provider"] != null)
                            _model.Provider = Convert.ToString(msg["provider"]);
                        if (msg.ContainsKey("mode") && msg["mode"] != null)
                            _model.Mode = Convert.ToString(msg["mode"]);
                    }
                    TriggerUiRefresh();
                    break;

                case "disconnected":
                    lock (_model.Sync) { _model.Connected = false; }
                    TriggerUiRefresh();
                    break;

                case "mode":
                    if (msg.ContainsKey("mode") && msg["mode"] != null)
                    {
                        lock (_model.Sync) { _model.Mode = Convert.ToString(msg["mode"]); }
                        TriggerUiRefresh();
                    }
                    break;

                case "label":
                    string lbl = msg.ContainsKey("label") ? Convert.ToString(msg["label"]) : "Idle";
                    _model.SetLabel(lbl, null);
                    TriggerUiRefresh();
                    break;

                case "step":
                    string summary = msg.ContainsKey("summary") ? Convert.ToString(msg["summary"]) : "";
                    if (!string.IsNullOrEmpty(summary)) _model.RecordStep(summary);
                    TriggerUiRefresh();
                    break;

                case "fly":
                    float fx = msg.ContainsKey("x") ? Convert.ToSingle(msg["x"]) : _model.Tip.X;
                    float fy = msg.ContainsKey("y") ? Convert.ToSingle(msg["y"]) : _model.Tip.Y;
                    bool ripple = !msg.ContainsKey("ripple") || Convert.ToBoolean(msg["ripple"]);
                    double hold = msg.ContainsKey("hold_s") ? Convert.ToDouble(msg["hold_s"]) : 0.7;
                    string flySum = msg.ContainsKey("summary") ? Convert.ToString(msg["summary"]) : "Diving";
                    _model.FlyTo(fx, fy, ripple, hold, flySum);
                    break;

                case "draw":
                    string verb = msg.ContainsKey("verb") ? Convert.ToString(msg["verb"]) : "box";
                    Dictionary<string, object> dArgs = msg.ContainsKey("args") ? (msg["args"] as Dictionary<string, object>) : new Dictionary<string, object>();
                    double ttl = msg.ContainsKey("ttl_ms") ? (Convert.ToDouble(msg["ttl_ms"]) / 1000.0) : 6.0;
                    _model.AddDraw(verb, dArgs ?? new Dictionary<string, object>(), ttl);
                    break;

                case "task":
                    string title = msg.ContainsKey("title") ? Convert.ToString(msg["title"]) : "";
                    string tState = msg.ContainsKey("state") ? Convert.ToString(msg["state"]) : "";
                    List<string> notes = new List<string>();
                    if (msg.ContainsKey("notes") && msg["notes"] is IList)
                    {
                        foreach (object n in (IList)msg["notes"])
                            if (n != null) notes.Add(Convert.ToString(n));
                    }
                    _model.UpdateTask(title, tState, notes);
                    TriggerUiRefresh();
                    break;

                case "say":
                    if (msg.ContainsKey("text") && msg["text"] != null)
                        _model.ShowSay(Convert.ToString(msg["text"]));
                    break;

                case "confirm":
                    string cid = msg.ContainsKey("confirm_id") ? Convert.ToString(msg["confirm_id"]) : "";
                    string csum = msg.ContainsKey("summary") ? Convert.ToString(msg["summary"]) : "Confirm action";
                    double csec = msg.ContainsKey("countdown_s") ? Convert.ToDouble(msg["countdown_s"]) : 60.0;
                    _model.RequestConfirm(cid, csum, csec);
                    break;

                case "escape":
                case "stopped":
                    _model.ClearInk();
                    _model.SetState(BuddyState.Paused, "Paused");
                    TriggerUiRefresh();
                    break;

                case "error":
                    string emsg = msg.ContainsKey("message") ? Convert.ToString(msg["message"]) : "Task failed";
                    _model.ShowError(emsg);
                    TriggerUiRefresh();
                    break;
            }
        }

        private void TriggerUiRefresh()
        {
            if (_marshalControl != null && _marshalControl.IsHandleCreated && !_marshalControl.IsDisposed)
            {
                try { _marshalControl.BeginInvoke((MethodInvoker)delegate { _marshalControl.Invalidate(true); }); }
                catch { }
            }
        }

        public void Send(Dictionary<string, object> payload)
        {
            if (_disposed || _stdin == null) return;
            try
            {
                string raw = _json.Serialize(payload);
                lock (_stdin)
                {
                    _stdin.WriteLine(raw);
                    _stdin.Flush();
                }
            }
            catch { }
        }

        public void Ask(string text)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["op"] = "ask";
            d["text"] = text;
            Send(d);
        }

        public void SetMode(string mode)
        {
            lock (_model.Sync) { _model.Mode = mode; }
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["op"] = "set_mode";
            d["mode"] = mode;
            Send(d);
        }

        public void StopTask()
        {
            _model.ClearInk();
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["op"] = "stop";
            Send(d);
        }

        public void ReplyConfirm(string confirmId, bool approved)
        {
            lock (_model.Sync)
            {
                if (_model.Confirm != null)
                {
                    if (approved && (BuddyModel.Now - _model.Confirm.Start) < 0.5) return;
                    _model.Confirm = null;
                }
            }
            _model.SetState(approved ? BuddyState.Working : BuddyState.Idle, approved ? "Diving" : "");
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["op"] = "confirm";
            d["confirm_id"] = confirmId;
            d["approved"] = approved;
            Send(d);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["op"] = "quit";
                Send(d);
            }
            catch { }
            try
            {
                if (_proc != null && !_proc.HasExited)
                {
                    if (!_proc.WaitForExit(1200)) _proc.Kill();
                }
            }
            catch { }
        }
    }
}
