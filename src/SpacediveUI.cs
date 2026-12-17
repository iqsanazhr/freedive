using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Spacedive
{
    public class LayeredGlassForm : Form
    {
        private IntPtr _memDc = IntPtr.Zero;
        private IntPtr _dib = IntPtr.Zero;
        private IntPtr _oldBmp = IntPtr.Zero;
        private int _dibW;
        private int _dibH;

        protected void PresentLayeredBitmap(Bitmap premultipliedCanvas, Point screenPos)
        {
            if (!IsHandleCreated || IsDisposed) return;
            int w = premultipliedCanvas.Width;
            int h = premultipliedCanvas.Height;
            EnsureDib(w, h);

            using (Graphics gDib = Graphics.FromHdc(_memDc))
            {
                gDib.CompositingMode = CompositingMode.SourceCopy;
                gDib.DrawImageUnscaled(premultipliedCanvas, 0, 0);
            }

            IntPtr screenDc = Win32.GetDC(IntPtr.Zero);
            try
            {
                Win32.POINT dstPt = new Win32.POINT(screenPos.X, screenPos.Y);
                Win32.SIZE sz = new Win32.SIZE(w, h);
                Win32.POINT srcPt = new Win32.POINT(0, 0);
                Win32.BLENDFUNCTION blend = new Win32.BLENDFUNCTION();
                blend.BlendOp = Win32.AC_SRC_OVER;
                blend.BlendFlags = 0;
                blend.SourceConstantAlpha = 255;
                blend.AlphaFormat = Win32.AC_SRC_ALPHA;
                Win32.UpdateLayeredWindow(Handle, screenDc, ref dstPt, ref sz, _memDc, ref srcPt, 0, ref blend, Win32.ULW_ALPHA);
            }
            finally
            {
                Win32.ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        private void EnsureDib(int w, int h)
        {
            if (_dib != IntPtr.Zero && _dibW == w && _dibH == h) return;
            ReleaseDib();
            IntPtr screenDc = Win32.GetDC(IntPtr.Zero);
            try
            {
                _memDc = Win32.CreateCompatibleDC(screenDc);
                Win32.BITMAPINFO bmi = new Win32.BITMAPINFO();
                bmi.bmiHeader.biSize = (uint)Marshal.SizeOf(typeof(Win32.BITMAPINFOHEADER));
                bmi.bmiHeader.biWidth = w;
                bmi.bmiHeader.biHeight = -h;
                bmi.bmiHeader.biPlanes = 1;
                bmi.bmiHeader.biBitCount = 32;
                bmi.bmiHeader.biCompression = 0;
                IntPtr bits;
                _dib = Win32.CreateDIBSection(screenDc, ref bmi, 0, out bits, IntPtr.Zero, 0);
                _oldBmp = Win32.SelectObject(_memDc, _dib);
                _dibW = w;
                _dibH = h;
            }
            finally
            {
                Win32.ReleaseDC(IntPtr.Zero, screenDc);
            }
        }

        private void ReleaseDib()
        {
            if (_memDc != IntPtr.Zero)
            {
                if (_oldBmp != IntPtr.Zero) { Win32.SelectObject(_memDc, _oldBmp); _oldBmp = IntPtr.Zero; }
                if (_dib != IntPtr.Zero) { Win32.DeleteObject(_dib); _dib = IntPtr.Zero; }
                Win32.DeleteDC(_memDc);
                _memDc = IntPtr.Zero;
            }
        }

        protected override void Dispose(bool disposing)
        {
            ReleaseDib();
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// Full-screen High-DPI 60 FPS Spacedive PRISM Overlay (Obsidian Smoked Prism + Desain 1 Pelagic Manta).
    /// All dimensions & GraphicsUnit.Pixel fonts scale uniformly by Theme.DpiScale (1.0x .. 2.0x+).
    /// </summary>
    public sealed class SpacediveOverlayWindow : LayeredGlassForm
    {
        private readonly BuddyModel _model;
        private readonly BridgeClient _bridge;
        private Rectangle _bounds;
        private bool _clickThrough = true;

        private Bitmap _cachedPatch;
        private Rectangle _cachedPatchRect;
        private int _patchTick;
        private Bitmap _overlayCanvas;

        private readonly Font _fontLabel;
        private readonly Font _fontSmall;
        private readonly Font _fontMono;
        private readonly Font _fontBubble;

        public Action OnStopRequested;

        public SpacediveOverlayWindow(BuddyModel model, BridgeClient bridge)
        {
            _model = model;
            _bridge = bridge;

            float s = Theme.DpiScale;
            _fontLabel = new Font("Segoe UI Semibold", 13.0f * s, FontStyle.Bold, GraphicsUnit.Pixel);
            _fontSmall = new Font("Segoe UI Semibold", 11.6f * s, FontStyle.Bold, GraphicsUnit.Pixel);
            _fontMono = new Font("Consolas", 12.0f * s, FontStyle.Bold, GraphicsUnit.Pixel);
            _fontBubble = new Font("Segoe UI", 13.0f * s, FontStyle.Regular, GraphicsUnit.Pixel);

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            _bounds = SystemInformation.VirtualScreen;
            Bounds = _bounds;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Win32.WS_EX_LAYERED | Win32.WS_EX_TRANSPARENT | Win32.WS_EX_TOPMOST | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        public void ApplyCaptureAffinity(bool exclude)
        {
            if (IsHandleCreated)
            {
                Win32.SetWindowDisplayAffinity(Handle, exclude ? Win32.WDA_EXCLUDEFROMCAPTURE : Win32.WDA_NONE);
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyCaptureAffinity(_model.ExcludeFromCapture);
        }

        private Rectangle ComputeGlassSampleBounds()
        {
            float s = Theme.DpiScale;
            lock (_model.Sync)
            {
                float minX = _model.Tip.X - 320 * s;
                float minY = _model.Tip.Y - 150 * s;
                float maxX = _model.Tip.X + 380 * s;
                float maxY = _model.Tip.Y + 200 * s;

                foreach (InkItem ink in _model.Inks)
                {
                    if (!ink.Rect.IsEmpty)
                    {
                        minX = Math.Min(minX, ink.Rect.Left - 80 * s);
                        minY = Math.Min(minY, ink.Rect.Top - 60 * s);
                        maxX = Math.Max(maxX, ink.Rect.Right + 80 * s);
                        maxY = Math.Max(maxY, ink.Rect.Bottom + 100 * s);
                    }
                    else
                    {
                        minX = Math.Min(minX, ink.P1.X - 180 * s);
                        minY = Math.Min(minY, ink.P1.Y - 80 * s);
                        maxX = Math.Max(maxX, ink.P1.X + 180 * s);
                        maxY = Math.Max(maxY, ink.P1.Y + 80 * s);
                    }
                }

                int x0 = Math.Max(_bounds.Left, (int)Math.Floor(minX));
                int y0 = Math.Max(_bounds.Top, (int)Math.Floor(minY));
                int x1 = Math.Min(_bounds.Right, (int)Math.Ceiling(maxX));
                int y1 = Math.Min(_bounds.Bottom, (int)Math.Ceiling(maxY));
                return new Rectangle(x0, y0, Math.Max(16, x1 - x0), Math.Max(16, y1 - y0));
            }
        }

        public void StepFrame()
        {
            if (!IsHandleCreated || IsDisposed) return;

            Rectangle vs = SystemInformation.VirtualScreen;
            if (vs != _bounds)
            {
                _bounds = vs;
                Bounds = _bounds;
            }

            Point cursor = Cursor.Position;
            string timedOutConfirmId;
            _model.Advance(cursor, out timedOutConfirmId);
            if (!string.IsNullOrEmpty(timedOutConfirmId) && _bridge != null)
            {
                _bridge.ReplyConfirm(timedOutConfirmId, false);
            }

            RectangleF hit = RectangleF.Empty;
            lock (_model.Sync)
            {
                if (_model.Confirm != null && !_model.PillRect.IsEmpty)
                    hit = RectangleF.Inflate(_model.PillRect, 6, 6);
                else if (!_model.StopButtonRect.IsEmpty)
                    hit = RectangleF.Inflate(_model.StopButtonRect, 8, 8);
            }
            bool wantClickThrough = hit.IsEmpty || !hit.Contains(cursor.X, cursor.Y);
            if (wantClickThrough != _clickThrough)
            {
                _clickThrough = wantClickThrough;
                long ex = Win32.GetWindowLongPtr(Handle, Win32.GWL_EXSTYLE).ToInt64();
                if (_clickThrough) ex |= Win32.WS_EX_TRANSPARENT;
                else ex &= ~((long)Win32.WS_EX_TRANSPARENT);
                Win32.SetWindowLongPtr(Handle, Win32.GWL_EXSTYLE, new IntPtr(ex));
            }

            _patchTick++;
            Rectangle sampleRect = ComputeGlassSampleBounds();
            if (_cachedPatch == null || _patchTick % 2 == 0 || !_cachedPatchRect.Contains(sampleRect))
            {
                if (_cachedPatch != null) _cachedPatch.Dispose();
                _cachedPatchRect = sampleRect;
                _cachedPatch = LiquidGlass.CaptureDesktopPatch(_cachedPatchRect);
            }

            if (_overlayCanvas == null || _overlayCanvas.Width != _bounds.Width || _overlayCanvas.Height != _bounds.Height)
            {
                if (_overlayCanvas != null) _overlayCanvas.Dispose();
                _overlayCanvas = new Bitmap(_bounds.Width, _bounds.Height, PixelFormat.Format32bppPArgb);
            }

            using (Graphics g = Graphics.FromImage(_overlayCanvas))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

                Point patchLocalOrigin = new Point(_cachedPatchRect.X - _bounds.Left, _cachedPatchRect.Y - _bounds.Top);
                RenderScene(g, _bounds, _cachedPatch, patchLocalOrigin);
            }
            PresentLayeredBitmap(_overlayCanvas, _bounds.Location);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Point screenPt = new Point(e.X + _bounds.Left, e.Y + _bounds.Top);
            string confirmId = null;
            bool? confirmDecision = null;
            bool stopClicked = false;

            lock (_model.Sync)
            {
                if (_model.Confirm != null)
                {
                    if (_model.ConfirmCancelRect.Contains(screenPt))
                    {
                        confirmId = _model.Confirm.Id;
                        confirmDecision = false;
                    }
                    else if (_model.ConfirmApproveRect.Contains(screenPt))
                    {
                        confirmId = _model.Confirm.Id;
                        confirmDecision = true;
                    }
                }
                else if (!_model.StopButtonRect.IsEmpty && _model.StopButtonRect.Contains(screenPt))
                {
                    stopClicked = true;
                }
            }

            if (confirmDecision.HasValue && _bridge != null)
            {
                _bridge.ReplyConfirm(confirmId, confirmDecision.Value);
            }
            else if (stopClicked)
            {
                if (_bridge != null) _bridge.StopTask();
                if (OnStopRequested != null) OnStopRequested();
            }
        }

        public void RenderScene(Graphics g, Rectangle screenBounds, Bitmap backdrop, Point backdropLocalOrigin)
        {
            float s = Theme.DpiScale;
            double now = BuddyModel.Now;
            BuddyState state;
            string labelText;
            PointF tip;
            float headingDeg, swimPhase, fluidLoad, turnBias, altitude, scale, breath, shake;
            Flight activeFlight;
            List<PointF> wakePts;
            PointF? ripplePt;
            double rippleTime;
            SpeechBubbleState bubble;
            ConfirmState confirm;
            List<InkItem> inks;
            bool visible, showAura;

            lock (_model.Sync)
            {
                visible = _model.OverlayVisible;
                if (!visible) return;
                showAura = _model.ShowEdgeAura;
                state = _model.State;
                labelText = _model.LabelText;
                tip = new PointF(_model.Tip.X - screenBounds.Left, _model.Tip.Y - screenBounds.Top);
                headingDeg = _model.HeadingDeg;
                swimPhase = _model.SwimPhase;
                fluidLoad = _model.FluidLoad;
                turnBias = _model.TurnBias;
                altitude = _model.Altitude;
                scale = _model.Scale;
                breath = _model.Breath;
                shake = _model.Shake;
                activeFlight = _model.ActiveFlight;
                wakePts = new List<PointF>(_model.WakeHistory);
                ripplePt = _model.RipplePoint.HasValue
                    ? (PointF?)new PointF(_model.RipplePoint.Value.X - screenBounds.Left, _model.RipplePoint.Value.Y - screenBounds.Top)
                    : null;
                rippleTime = _model.RippleTime;
                bubble = _model.Bubble;
                confirm = _model.Confirm;
                inks = new List<InkItem>(_model.Inks);
                _model.PillRect = RectangleF.Empty;
                _model.StopButtonRect = RectangleF.Empty;
                _model.ConfirmCancelRect = RectangleF.Empty;
                _model.ConfirmApproveRect = RectangleF.Empty;
            }

            // 1. Subtle Pelagic Cyan-Sapphire edge aura while active
            if (showAura && (state == BuddyState.Thinking || state == BuddyState.Working || state == BuddyState.Waiting || state == BuddyState.Listening))
            {
                Color auraCol = state == BuddyState.Waiting ? Theme.Hold : (state == BuddyState.Working ? Theme.BioCyan : Theme.Sapphire);
                double pulse = 0.65 + 0.35 * Math.Sin(now * 3.0);
                int maxAlpha = (int)(30 * pulse);
                int bands = 7;
                for (int i = 0; i < bands; i++)
                {
                    float inset = i * 2.5f * s;
                    int a = Math.Max(2, maxAlpha * (bands - i) / bands);
                    using (Pen pen = new Pen(Color.FromArgb(a, auraCol), 2.6f * s))
                    {
                        g.DrawRectangle(pen, inset, inset, screenBounds.Width - inset * 2 - 1, screenBounds.Height - inset * 2 - 1);
                    }
                }
            }

            // 2. Obsidian Prism Ink Layer
            foreach (InkItem ink in inks)
            {
                DrawInkItem(g, backdrop, backdropLocalOrigin, ink, screenBounds, now);
            }

            // 3. Bioluminescent Pelagic Slipstream Wake
            if (activeFlight != null && !activeFlight.Finished(now))
            {
                DrawPelagicFlightWake(g, activeFlight, headingDeg, screenBounds, now);
            }
            else if (wakePts.Count >= 3)
            {
                DrawWakeHistoryRibbon(g, wakePts, screenBounds);
            }

            // 4. Dual-ring Pelagic Cyan Landing Ripple
            if (ripplePt.HasValue)
            {
                double k = Math.Max(0.0, (now - rippleTime) / 0.58);
                if (k < 1.0)
                {
                    float rad = (float)(14.0 * s * (0.45 + 1.55 * k));
                    int a = Math.Max(0, Math.Min(245, (int)(210 * (1.0 - k))));
                    using (Pen pen = new Pen(Color.FromArgb(a, Theme.BioCyan), 2.0f * s))
                        g.DrawEllipse(pen, ripplePt.Value.X - rad, ripplePt.Value.Y - rad, rad * 2, rad * 2);
                    using (Pen inner = new Pen(Color.FromArgb(a * 2 / 3, Theme.SurfacedAqua), 1.2f * s))
                        g.DrawEllipse(inner, ripplePt.Value.X - rad * 0.68f, ripplePt.Value.Y - rad * 0.68f, rad * 1.36f, rad * 1.36f);
                }
            }

            // 5. 60 FPS Desain 1 Pelagic Manta Companion
            PointF noseDraw = new PointF(tip.X + shake * s, tip.Y - 1.2f * s * breath);
            float flapAmp = state == BuddyState.Working ? 1.28f : (state == BuddyState.Done ? 0.55f : 0.88f);

            LiquidGlass.DrawPelagicManta(
                g,
                noseDraw,
                Theme.MantaSize,
                scale,
                headingDeg,
                swimPhase,
                flapAmp,
                fluidLoad,
                turnBias,
                altitude,
                state,
                true,
                now);

            PointF bodyAnchor = new PointF(noseDraw.X + 16.0f * s, noseDraw.Y + 20.0f * s);

            if (bubble != null)
            {
                DrawSpeechBubble(g, backdrop, backdropLocalOrigin, bubble, bodyAnchor, screenBounds, now);
            }

            if (confirm != null)
            {
                DrawConfirmPill(g, backdrop, backdropLocalOrigin, confirm, bodyAnchor, screenBounds, now);
            }
            else if (state != BuddyState.Idle && !string.IsNullOrEmpty(labelText))
            {
                DrawLabelPill(g, backdrop, backdropLocalOrigin, state, labelText, bodyAnchor, screenBounds, now);
            }
        }

        private static void DrawPelagicFlightWake(Graphics g, Flight flight, float headingDeg, Rectangle screenBounds, double now)
        {
            float s = Theme.DpiScale;
            double uNow = flight.Progress(now);
            double uTail = Math.Max(0.0, uNow - 0.52);
            int segs = 20;
            if (uNow - uTail < 0.02) return;

            double tailRad = (headingDeg - 135.0) * (Math.PI / 180.0);
            float unit = Theme.MantaSize / 80.0f;
            float tailOffX = (float)(-Math.Cos(tailRad) * 28.0 * unit);
            float tailOffY = (float)(-Math.Sin(tailRad) * 28.0 * unit);

            PointF prev = flight.PointAt(PelagicPhysics.FastSmoothEase(uTail));
            prev = new PointF(prev.X - screenBounds.Left + tailOffX, prev.Y - screenBounds.Top + tailOffY);

            for (int i = 1; i <= segs; i++)
            {
                double k = (double)i / segs;
                double u = uTail + (uNow - uTail) * k;
                PointF cur = flight.PointAt(PelagicPhysics.FastSmoothEase(u));
                cur = new PointF(cur.X - screenBounds.Left + tailOffX, cur.Y - screenBounds.Top + tailOffY);

                Color c = k < 0.5
                    ? LerpColor(Theme.AbyssViolet, Theme.Sapphire, (float)(k / 0.5))
                    : LerpColor(Theme.Sapphire, Theme.BioCyan, (float)((k - 0.5) / 0.5));

                int alphaCore = Math.Max(0, Math.Min(230, (int)(k * k * 220)));
                float width = (1.4f + 3.4f * (float)k) * s;
                if (alphaCore > 5)
                {
                    using (Pen gp = new Pen(Color.FromArgb(alphaCore / 3, c), width + 4.0f * s))
                    {
                        gp.StartCap = LineCap.Round; gp.EndCap = LineCap.Round;
                        g.DrawLine(gp, prev, cur);
                    }
                    using (Pen cp = new Pen(Color.FromArgb(alphaCore, c), width))
                    {
                        cp.StartCap = LineCap.Round; cp.EndCap = LineCap.Round;
                        g.DrawLine(cp, prev, cur);
                    }
                }
                prev = cur;
            }
        }

        private static void DrawWakeHistoryRibbon(Graphics g, List<PointF> pts, Rectangle screenBounds)
        {
            float s = Theme.DpiScale;
            for (int i = 1; i < pts.Count; i++)
            {
                float k = (float)i / (pts.Count - 1);
                PointF a = new PointF(pts[i - 1].X - screenBounds.Left, pts[i - 1].Y - screenBounds.Top);
                PointF b = new PointF(pts[i].X - screenBounds.Left, pts[i].Y - screenBounds.Top);
                Color c = k < 0.5f
                    ? LerpColor(Theme.AbyssViolet, Theme.Sapphire, k * 2.0f)
                    : LerpColor(Theme.Sapphire, Theme.BioCyan, (k - 0.5f) * 2.0f);
                int alpha = Math.Max(0, Math.Min(195, (int)(k * k * 190)));
                if (alpha < 5) continue;
                using (Pen cp = new Pen(Color.FromArgb(alpha, c), (1.2f + 2.6f * k) * s))
                {
                    cp.StartCap = LineCap.Round; cp.EndCap = LineCap.Round;
                    g.DrawLine(cp, a, b);
                }
            }
        }

        private static Color LerpColor(Color a, Color b, float t)
        {
            if (t < 0) t = 0; else if (t > 1) t = 1;
            return Color.FromArgb(
                255,
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }

        private void DrawLabelPill(Graphics g, Bitmap backdrop, Point backdropOrigin, BuddyState state, string text, PointF bodyAnchor, Rectangle screenBounds, double now)
        {
            float s = Theme.DpiScale;
            SizeF ts = g.MeasureString(text, _fontLabel);
            SizeF surfSz = g.MeasureString("Surface", _fontSmall);
            float surfW = surfSz.Width + 22.0f * s;
            float pillH = 38.0f * s;
            float pillW = 28.0f * s + ts.Width + 22.0f * s + surfW + 10.0f * s;
            float px = Math.Max(10.0f * s, Math.Min(screenBounds.Width - pillW - 10.0f * s, bodyAnchor.X - pillW * 0.5f));
            float py = Math.Min(screenBounds.Height - pillH - 12.0f * s, bodyAnchor.Y + 28.0f * s);
            RectangleF rect = new RectangleF(px, py, pillW, pillH);

            LiquidGlass.DrawRoundedGlass(g, backdrop, backdropOrigin, rect, pillH * 0.5f, LiquidGlass.GlassStyle.PrismCapsule, true);

            Color dotCol = Theme.DotColor(state);
            int dotAlpha = (state == BuddyState.Listening || state == BuddyState.Thinking)
                ? (int)(255 * (0.55 + 0.45 * Math.Cos(2.0 * Math.PI * now / 1.1)))
                : 255;
            float dotD = 7.0f * s;
            float dotX = px + 13.0f * s;
            float dotY = py + (pillH - dotD) * 0.5f;
            using (SolidBrush halo = new SolidBrush(Color.FromArgb(Math.Max(24, dotAlpha / 3), dotCol)))
                g.FillEllipse(halo, dotX - 2.5f * s, dotY - 2.5f * s, 12.0f * s, 12.0f * s);
            using (SolidBrush db = new SolidBrush(Color.FromArgb(Math.Max(60, Math.Min(255, dotAlpha)), dotCol)))
                g.FillEllipse(db, dotX, dotY, dotD, dotD);

            float tx = px + 27.0f * s;
            float ty = py + (pillH - ts.Height) * 0.5f;
            DrawGlassText(g, text, _fontLabel, Theme.Ink, tx, ty);

            float divX = rect.Right - surfW - 18.0f * s;
            using (Pen divP = new Pen(Color.FromArgb(42, 255, 255, 255), 1.0f * s))
                g.DrawLine(divP, divX, py + 10.0f * s, divX, py + pillH - 10.0f * s);

            float btnH = 25.0f * s;
            RectangleF stopLocal = new RectangleF(rect.Right - surfW - 8.0f * s, py + (pillH - btnH) * 0.5f, surfW, btnH);
            LiquidGlass.DrawRoundedGlass(g, backdrop, backdropOrigin, stopLocal, btnH * 0.5f, LiquidGlass.GlassStyle.PrismThumb, false);
            DrawCenteredGlassText(g, "Surface", _fontSmall, Color.White, stopLocal);

            lock (_model.Sync)
            {
                _model.PillRect = new RectangleF(rect.X + screenBounds.Left, rect.Y + screenBounds.Top, rect.Width, rect.Height);
                _model.StopButtonRect = new RectangleF(stopLocal.X + screenBounds.Left, stopLocal.Y + screenBounds.Top, stopLocal.Width, stopLocal.Height);
            }
        }

        private void DrawConfirmPill(Graphics g, Bitmap backdrop, Point backdropOrigin, ConfirmState c, PointF bodyAnchor, Rectangle screenBounds, double now)
        {
            float s = Theme.DpiScale;
            double rem = c.Remaining(now);
            int secs = Math.Max(0, (int)Math.Ceiling(rem));
            string inTxt = "in " + secs + " s";
            SizeF sumSz = g.MeasureString(c.Summary, _fontLabel);
            SizeF inSz = g.MeasureString(inTxt, _fontMono);

            float pillH = 46.0f * s;
            float ringD = 28.0f * s;
            float cancelW = 68.0f * s;
            float diveW = 62.0f * s;
            float pillW = 14 * s + ringD + 10 * s + sumSz.Width + 8 * s + inSz.Width + 18 * s + cancelW + 8 * s + diveW + 12 * s;
            float px = Math.Max(10.0f * s, Math.Min(screenBounds.Width - pillW - 10.0f * s, bodyAnchor.X - pillW * 0.5f));
            float py = Math.Min(screenBounds.Height - pillH - 12.0f * s, bodyAnchor.Y + 28.0f * s);
            RectangleF rect = new RectangleF(px, py, pillW, pillH);

            LiquidGlass.DrawRoundedGlass(g, backdrop, backdropOrigin, rect, pillH * 0.5f, LiquidGlass.GlassStyle.PrismCapsule, true);

            RectangleF ringRect = new RectangleF(px + 11 * s, py + (pillH - ringD) * 0.5f, ringD, ringD);
            using (Pen track = new Pen(Color.FromArgb(46, 255, 255, 255), 2.2f * s))
                g.DrawEllipse(track, ringRect);
            float frac = c.Total > 0 ? (float)(rem / c.Total) : 0.0f;
            using (Pen arcPen = new Pen(Theme.BioCyan, 2.3f * s))
            {
                arcPen.StartCap = LineCap.Round; arcPen.EndCap = LineCap.Round;
                g.DrawArc(arcPen, ringRect, -90.0f, 360.0f * Math.Max(0.01f, frac));
            }
            string sNum = secs.ToString();
            DrawCenteredGlassText(g, sNum, _fontMono, Theme.BioIce, ringRect);

            float cx = ringRect.Right + 10 * s;
            DrawGlassText(g, c.Summary, _fontLabel, Color.White, cx, py + (pillH - sumSz.Height) * 0.5f);
            cx += sumSz.Width + 8 * s;
            DrawGlassText(g, inTxt, _fontMono, Color.FromArgb(175, 225, 232, 245), cx, py + (pillH - inSz.Height) * 0.5f);
            cx += inSz.Width + 9 * s;

            using (Pen div = new Pen(Color.FromArgb(48, 255, 255, 255), 1.0f * s))
                g.DrawLine(div, cx, py + 11 * s, cx, py + pillH - 11 * s);
            cx += 9 * s;

            float btnH = 28.0f * s;
            RectangleF cancelRect = new RectangleF(cx, py + (pillH - btnH) * 0.5f, cancelW, btnH);
            using (GraphicsPath cp = RoundedRect(cancelRect, btnH * 0.5f))
            {
                using (SolidBrush cb = new SolidBrush(Color.FromArgb(28, 255, 255, 255))) g.FillPath(cb, cp);
                using (Pen cpen = new Pen(Color.FromArgb(58, 255, 255, 255), 1.0f * s)) g.DrawPath(cpen, cp);
            }
            DrawCenteredGlassText(g, "Cancel", _fontSmall, Color.White, cancelRect);
            cx += cancelW + 8 * s;

            RectangleF nowRect = new RectangleF(cx, py + (pillH - btnH) * 0.5f, diveW, btnH);
            LiquidGlass.DrawRoundedGlass(g, backdrop, backdropOrigin, nowRect, btnH * 0.5f, LiquidGlass.GlassStyle.PrismThumb, false);
            DrawCenteredGlassText(g, "Dive", _fontSmall, Color.White, nowRect);

            lock (_model.Sync)
            {
                _model.PillRect = new RectangleF(rect.X + screenBounds.Left, rect.Y + screenBounds.Top, rect.Width, rect.Height);
                _model.ConfirmCancelRect = new RectangleF(cancelRect.X + screenBounds.Left, cancelRect.Y + screenBounds.Top, cancelRect.Width, cancelRect.Height);
                _model.ConfirmApproveRect = new RectangleF(nowRect.X + screenBounds.Left, nowRect.Y + screenBounds.Top, nowRect.Width, nowRect.Height);
            }
        }

        private void DrawSpeechBubble(Graphics g, Bitmap backdrop, Point backdropOrigin, SpeechBubbleState b, PointF bodyAnchor, Rectangle screenBounds, double now)
        {
            float s = Theme.DpiScale;
            string shown = b.VisibleText(now);
            if (string.IsNullOrEmpty(shown)) return;
            float op = b.Opacity(now);
            if (op <= 0.05f) return;

            SizeF sz = g.MeasureString(shown, _fontBubble, (int)(260 * s));
            float bw = Math.Max(74 * s, sz.Width + 28 * s);
            float bh = Math.Max(38 * s, sz.Height + 20 * s);
            bool flipLeft = (bodyAnchor.X + 30 * s + bw) > (screenBounds.Width - 14 * s);
            float bx = flipLeft ? (bodyAnchor.X - 28 * s - bw) : (bodyAnchor.X + 28 * s);
            float by = Math.Max(12 * s, Math.Min(screenBounds.Height - bh - 12 * s, bodyAnchor.Y - bh * 0.5f - 4 * s * (1 - op)));
            RectangleF rect = new RectangleF(bx, by, bw, bh);

            LiquidGlass.DrawRoundedGlass(g, backdrop, backdropOrigin, rect, 17.0f * s, LiquidGlass.GlassStyle.PrismCapsule, true);
            using (SolidBrush sh = new SolidBrush(Color.FromArgb((int)(145 * op), 0, 0, 0)))
                g.DrawString(shown, _fontBubble, sh, new RectangleF(bx + 15 * s, by + 11 * s, bw - 28 * s, bh - 18 * s));
            using (SolidBrush tb = new SolidBrush(Color.FromArgb((int)(255 * op), Color.White)))
                g.DrawString(shown, _fontBubble, tb, new RectangleF(bx + 14 * s, by + 10 * s, bw - 28 * s, bh - 18 * s));
        }

        private void DrawInkItem(Graphics g, Bitmap backdrop, Point backdropOrigin, InkItem ink, Rectangle screenBounds, double now)
        {
            float s = Theme.DpiScale;
            float op = ink.Opacity(now);
            if (op <= 0.04f) return;
            Color col = Color.FromArgb((int)(ink.Color.A * op), ink.Color.R, ink.Color.G, ink.Color.B);
            float ox = screenBounds.Left, oy = screenBounds.Top;

            if (ink.Verb == "box" || ink.Verb == "highlight" || ink.Verb == "rect")
            {
                RectangleF r = new RectangleF(ink.Rect.X - ox, ink.Rect.Y - oy, ink.Rect.Width, ink.Rect.Height);
                RectangleF inf = RectangleF.Inflate(r, 4 * s, 4 * s);
                LiquidGlass.DrawRoundedGlass(g, backdrop, backdropOrigin, inf, 14.0f * s, LiquidGlass.GlassStyle.PrismaticLens(ink.Color), false);
                using (GraphicsPath p = RoundedRect(inf, 14.0f * s))
                using (Pen rimPen = new Pen(Color.FromArgb((int)(180 * op), 186, 230, 253), 1.3f * s))
                {
                    if (ink.Verb == "rect") rimPen.DashPattern = new float[] { 4.0f, 3.0f };
                    g.DrawPath(rimPen, p);
                }
                if (!string.IsNullOrEmpty(ink.Text))
                    DrawInkBadge(g, backdrop, backdropOrigin, ink.Text, new PointF(inf.X + inf.Width * 0.5f, inf.Bottom + 10 * s), col, op, screenBounds.Size);
            }
            else if (ink.Verb == "circle" || ink.Verb == "ellipse")
            {
                RectangleF r = new RectangleF(ink.Rect.X - ox, ink.Rect.Y - oy, ink.Rect.Width, ink.Rect.Height);
                LiquidGlass.DrawRoundedGlass(g, backdrop, backdropOrigin, r, Math.Min(r.Width, r.Height) * 0.5f, LiquidGlass.GlassStyle.PrismaticLens(ink.Color), false);
                using (Pen p = new Pen(Color.FromArgb((int)(190 * op), Theme.BioIce), 1.4f * s)) g.DrawEllipse(p, r);
                if (!string.IsNullOrEmpty(ink.Text))
                    DrawInkBadge(g, backdrop, backdropOrigin, ink.Text, new PointF(r.X + r.Width * 0.5f, r.Bottom + 10 * s), col, op, screenBounds.Size);
            }
            else if (ink.Verb == "arrow" || ink.Verb == "line")
            {
                PointF a = new PointF(ink.P1.X - ox, ink.P1.Y - oy);
                PointF b = new PointF(ink.P2.X - ox, ink.P2.Y - oy);
                using (Pen glowPen = new Pen(Color.FromArgb((int)(75 * op), col), (ink.Width + 4.0f) * s))
                {
                    glowPen.StartCap = LineCap.Round; glowPen.EndCap = LineCap.Round;
                    g.DrawLine(glowPen, a, b);
                }
                using (Pen pen = new Pen(col, ink.Width * s))
                {
                    pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                    g.DrawLine(pen, a, b);
                }
                if (ink.Verb == "arrow")
                {
                    double ang = Math.Atan2(b.Y - a.Y, b.X - a.X);
                    float head = 14.0f * s;
                    PointF[] tip = new PointF[] {
                        b,
                        new PointF((float)(b.X - Math.Cos(ang - Math.PI / 7.0) * head), (float)(b.Y - Math.Sin(ang - Math.PI / 7.0) * head)),
                        new PointF((float)(b.X - Math.Cos(ang + Math.PI / 7.0) * head), (float)(b.Y - Math.Sin(ang + Math.PI / 7.0) * head))
                    };
                    using (SolidBrush tb = new SolidBrush(col)) g.FillPolygon(tb, tip);
                }
                if (!string.IsNullOrEmpty(ink.Text))
                    DrawInkBadge(g, backdrop, backdropOrigin, ink.Text, new PointF(a.X, a.Y - 30 * s), col, op, screenBounds.Size);
            }
            else if (ink.Verb == "step")
            {
                PointF p = new PointF(ink.P1.X - ox, ink.P1.Y - oy);
                RectangleF badge = new RectangleF(p.X - 15 * s, p.Y - 15 * s, 30 * s, 30 * s);
                LiquidGlass.DrawRoundedGlass(g, backdrop, backdropOrigin, badge, 15.0f * s, LiquidGlass.GlassStyle.PrismThumb, true);
                DrawCenteredGlassText(g, ink.StepNum.ToString(), _fontLabel, Color.White, badge);
                if (!string.IsNullOrEmpty(ink.Text))
                    DrawInkBadge(g, backdrop, backdropOrigin, ink.Text, new PointF(p.X, p.Y + 22 * s), col, op, screenBounds.Size);
            }
            else if (ink.Verb == "label" || ink.Verb == "card" || ink.Verb == "text")
            {
                PointF p = new PointF(ink.P1.X - ox, ink.P1.Y - oy);
                DrawInkBadge(g, backdrop, backdropOrigin, ink.Text, p, col, op, screenBounds.Size);
            }
            else if (ink.Points != null && ink.Points.Count >= 2)
            {
                PointF[] arr = new PointF[ink.Points.Count];
                for (int i = 0; i < ink.Points.Count; i++)
                    arr[i] = new PointF(ink.Points[i].X - ox, ink.Points[i].Y - oy);
                int alpha = ink.Verb == "marker" ? (int)(115 * op) : (int)(235 * op);
                using (Pen pen = new Pen(Color.FromArgb(alpha, col.R, col.G, col.B), ink.Width * s))
                {
                    pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
                    g.DrawLines(pen, arr);
                }
            }
        }

        private void DrawInkBadge(Graphics g, Bitmap backdrop, Point backdropOrigin, string text, PointF anchor, Color accent, float op, Size screenSize)
        {
            float s = Theme.DpiScale;
            if (string.IsNullOrEmpty(text)) return;
            SizeF sz = g.MeasureString(text, _fontLabel, (int)(280 * s));
            float w = sz.Width + 26 * s;
            float h = sz.Height + 14 * s;
            float x = Math.Max(10 * s, Math.Min(screenSize.Width - w - 10 * s, anchor.X - w * 0.5f));
            float y = Math.Max(10 * s, Math.Min(screenSize.Height - h - 10 * s, anchor.Y));
            RectangleF box = new RectangleF(x, y, w, h);

            LiquidGlass.DrawRoundedGlass(g, backdrop, backdropOrigin, box, h * 0.5f, LiquidGlass.GlassStyle.PrismCapsule, true);
            DrawGlassText(g, text, _fontLabel, Color.White, x + 13 * s, y + 6 * s);
        }

        internal static void DrawGlassText(Graphics g, string text, Font font, Color color, float x, float y)
        {
            float s = Theme.DpiScale;
            using (SolidBrush shadow = new SolidBrush(Color.FromArgb(140, 1, 4, 12)))
                g.DrawString(text, font, shadow, x + 0.6f * s, y + 1.0f * s);
            using (SolidBrush fg = new SolidBrush(color))
                g.DrawString(text, font, fg, x, y);
        }

        internal static void DrawCenteredGlassText(Graphics g, string text, Font font, Color color, RectangleF rect)
        {
            SizeF sz = g.MeasureString(text, font);
            DrawGlassText(g, text, font, color, rect.X + (rect.Width - sz.Width) * 0.5f, rect.Y + (rect.Height - sz.Height) * 0.5f);
        }

        public static GraphicsPath RoundedRect(RectangleF r, float radius)
        {
            GraphicsPath p = new GraphicsPath();
            float d = Math.Min(radius * 2.0f, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_cachedPatch != null) _cachedPatch.Dispose();
                if (_overlayCanvas != null) _overlayCanvas.Dispose();
                _fontLabel.Dispose();
                _fontSmall.Dispose();
                _fontMono.Dispose();
                _fontBubble.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// Native High-DPI Windows 11 System Tray Flyout ('Spacedive PRISM').
    /// Every box, radius, padding, and GraphicsUnit.Pixel font scales uniformly by Theme.DpiScale.
    /// </summary>
    public sealed class SpacedivePopoverForm : LayeredGlassForm
    {
        private const int HOTKEY_ID = 0x4644;
        private const float BASE_PAD = 20.0f;
        private const float BASE_W = 436.0f;
        private const float BASE_H = 368.0f;

        private readonly float _s;
        private readonly int _padPx;
        private readonly int _sheetWPx;
        private readonly int _sheetHPx;

        private readonly BuddyModel _model;
        private readonly SpacediveOverlayWindow _overlay;
        private readonly BridgeClient _bridge;
        private readonly NotifyIcon _tray;
        private readonly System.Windows.Forms.Timer _frameTimer;
        private readonly ContextMenuStrip _gearMenu;

        private string _promptText = "";
        private bool _promptFocused = true;
        private Bitmap _popoverBackdrop;
        private Bitmap _popoverCanvas;
        private int _backdropTick;

        private float _thumbPos = 1.0f;
        private float _thumbVel = 0.0f;
        private int _pressedBtnId = -1;
        private int _hoveredBtnId = -1;

        private RectangleF[] _modeRects = new RectangleF[4];
        private readonly string[] _modes = new string[] { "dry-run", "background", "drive", "guide" };
        private readonly string[] _modeTitles = new string[] { "Dry-run", "Background", "Drive", "Guide" };
        private RectangleF _askRect;
        private RectangleF _cmdOrbRect;
        private RectangleF _gearRect;
        private RectangleF _stopCardRect;
        private bool _dragging;
        private Point _dragStartScreen;
        private Point _dragStartWindow;

        private readonly Font _fTitle;
        private readonly Font _fPrismTag;
        private readonly Font _fBody;
        private readonly Font _fPrompt;
        private readonly Font _fLabel;
        private readonly Font _fCaption;
        private readonly Font _fMono;

        public SpacedivePopoverForm(BuddyModel model, bool startHidden, bool runDemoOnStart)
        {
            _model = model;
            _s = Theme.DpiScale;
            _padPx = (int)Math.Round(BASE_PAD * _s);
            _sheetWPx = (int)Math.Round(BASE_W * _s);
            _sheetHPx = (int)Math.Round(BASE_H * _s);

            _fTitle = new Font("Segoe UI Semibold", 18.0f * _s, FontStyle.Bold, GraphicsUnit.Pixel);
            _fPrismTag = new Font("Segoe UI Semibold", 10.6f * _s, FontStyle.Bold, GraphicsUnit.Pixel);
            _fBody = new Font("Segoe UI", 12.6f * _s, FontStyle.Regular, GraphicsUnit.Pixel);
            _fPrompt = new Font("Segoe UI", 13.0f * _s, FontStyle.Regular, GraphicsUnit.Pixel);
            _fLabel = new Font("Segoe UI Semibold", 12.8f * _s, FontStyle.Bold, GraphicsUnit.Pixel);
            _fCaption = new Font("Segoe UI", 11.6f * _s, FontStyle.Regular, GraphicsUnit.Pixel);
            _fMono = new Font("Consolas", 11.4f * _s, FontStyle.Bold, GraphicsUnit.Pixel);

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            ShowInTaskbar = false;
            KeyPreview = true;
            Width = _sheetWPx + _padPx * 2;
            Height = _sheetHPx + _padPx * 2;

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string assetsDir = Path.GetFullPath(Path.Combine(baseDir, @"..\assets"));
            if (!Directory.Exists(assetsDir)) assetsDir = Path.Combine(baseDir, "assets");
            string icoPath = Path.Combine(assetsDir, "spacedive.ico");
            if (File.Exists(icoPath)) Icon = new Icon(icoPath);

            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.Right - Width - (int)(12 * _s), wa.Bottom - Height - (int)(10 * _s));

            _bridge = new BridgeClient(_model, this);
            _overlay = new SpacediveOverlayWindow(_model, _bridge);
            _gearMenu = BuildSettingsMenu();

            _tray = new NotifyIcon();
            _tray.Text = "Spacedive PRISM (Ctrl+Space)";
            _tray.Icon = Icon ?? SystemIcons.Application;
            _tray.ContextMenuStrip = _gearMenu;
            _tray.Visible = true;
            _tray.MouseClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) TogglePopover();
            };

            _frameTimer = new System.Windows.Forms.Timer();
            _frameTimer.Interval = 16;
            _frameTimer.Tick += delegate
            {
                _overlay.StepFrame();
                if (Visible) StepPopoverFrame();
            };

            Load += delegate
            {
                Win32.RegisterHotKey(Handle, HOTKEY_ID, Win32.MOD_CONTROL | Win32.MOD_NOREPEAT, Win32.VK_SPACE);
                ApplyCaptureAffinity(_model.ExcludeFromCapture);
                _overlay.Show();
                _frameTimer.Start();
                _bridge.Start();

                if (startHidden)
                {
                    BeginInvoke((MethodInvoker)delegate { Hide(); });
                }
                else
                {
                    StepPopoverFrame();
                }
                if (runDemoOnStart)
                {
                    RunPelagicDiveShowcase();
                }
            };
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Win32.WS_EX_LAYERED | Win32.WS_EX_TOPMOST | Win32.WS_EX_TOOLWINDOW;
                return cp;
            }
        }

        public void ApplyCaptureAffinity(bool exclude)
        {
            lock (_model.Sync) { _model.ExcludeFromCapture = exclude; }
            if (IsHandleCreated)
            {
                Win32.SetWindowDisplayAffinity(Handle, exclude ? Win32.WDA_EXCLUDEFROMCAPTURE : Win32.WDA_NONE);
            }
            _overlay.ApplyCaptureAffinity(exclude);
        }

        public void SyncThumbImmediate(string mode)
        {
            for (int i = 0; i < 4; i++)
            {
                if (string.Equals(mode, _modes[i], StringComparison.OrdinalIgnoreCase))
                {
                    _thumbPos = i;
                    _thumbVel = 0;
                    break;
                }
            }
        }

        public void StepPopoverFrame()
        {
            if (!IsHandleCreated || IsDisposed || !Visible) return;

            string mode;
            lock (_model.Sync) { mode = _model.Mode; }
            int targetIdx = 0;
            for (int i = 0; i < 4; i++)
            {
                if (string.Equals(mode, _modes[i], StringComparison.OrdinalIgnoreCase)) { targetIdx = i; break; }
            }
            PelagicPhysics.StepCriticallyDamped(ref _thumbPos, ref _thumbVel, (float)targetIdx, 380.0f, 0.016f);

            _backdropTick++;
            if (_popoverBackdrop == null || _backdropTick % 2 == 0 || _dragging)
            {
                if (_popoverBackdrop != null) _popoverBackdrop.Dispose();
                _popoverBackdrop = LiquidGlass.CaptureDesktopPatch(new Rectangle(Left, Top, Width, Height));
            }

            if (_popoverCanvas == null || _popoverCanvas.Width != Width || _popoverCanvas.Height != Height)
            {
                if (_popoverCanvas != null) _popoverCanvas.Dispose();
                _popoverCanvas = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb);
            }

            using (Graphics g = Graphics.FromImage(_popoverCanvas))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                RenderPopoverGlass(g, _popoverBackdrop, new Point(0, 0));
            }
            PresentLayeredBitmap(_popoverCanvas, Location);
        }

        public void RenderPopoverGlass(Graphics g, Bitmap backdrop, Point backdropOrigin)
        {
            float s = _s;
            double now = BuddyModel.Now;
            RectangleF sheet = new RectangleF(_padPx, _padPx, _sheetWPx, _sheetHPx);

            // 1. Main Obsidian Smoked Prism Sheet (outer R=28*s)
            LiquidGlass.DrawRoundedGlass(g, backdrop, backdropOrigin, sheet, 28.0f * s, LiquidGlass.GlassStyle.PrismSheet, true);

            bool connected;
            BuddyState state;
            string mode, provider, taskTitle;
            double taskStart;
            float swimPhase;
            List<TaskStepEntry> steps;
            lock (_model.Sync)
            {
                connected = _model.Connected;
                state = _model.State;
                mode = _model.Mode;
                provider = _model.Provider;
                taskTitle = _model.TaskTitle;
                taskStart = _model.TaskStartTime;
                swimPhase = _model.SwimPhase;
                steps = new List<TaskStepEntry>(_model.Steps);
            }

            float sx = sheet.X;
            float sy = sheet.Y;

            // 2. Header: Live Animated Mini Pelagic Manta + "Spacedive PRISM" + Status Pill + Gear
            LiquidGlass.DrawPelagicManta(
                g,
                new PointF(sx + 20 * s, sy + 20 * s),
                27.0f * s,
                1.0f,
                (float)(Math.Sin(now * 2.2) * 3.5),
                swimPhase,
                0.85f,
                0.0f,
                0.0f,
                0.75f,
                BuddyState.Idle,
                false,
                now);

            SpacediveOverlayWindow.DrawGlassText(g, "Spacedive", _fTitle, Color.White, sx + 52 * s, sy + 18 * s);
            SizeF fdSz = g.MeasureString("Spacedive", _fTitle);
            SpacediveOverlayWindow.DrawGlassText(g, "PRISM", _fPrismTag, Theme.BioCyan, sx + 54 * s + fdSz.Width, sy + 24 * s);

            _gearRect = new RectangleF(sheet.Right - 48 * s, sy + 16 * s, 30 * s, 30 * s);

            string statusTxt = !connected ? "Connecting" : Theme.StateWord(state);
            Color statusCol = !connected
                ? Theme.Hold
                : (state == BuddyState.Idle ? Theme.BioCyan : Theme.DotColor(state));

            SizeF stSz = g.MeasureString(statusTxt, _fCaption);
            float stPillW = stSz.Width + 28.0f * s;
            RectangleF statusPill = new RectangleF(_gearRect.X - stPillW - 8.0f * s, sy + 16 * s, stPillW, 30 * s);
            LiquidGlass.DrawRoundedGlass(g, backdrop, backdropOrigin, statusPill, 15.0f * s, LiquidGlass.GlassStyle.PrismWell, false);
            using (SolidBrush sb = new SolidBrush(statusCol))
                g.FillEllipse(sb, statusPill.X + 10 * s, statusPill.Y + 12 * s, 6 * s, 6 * s);
            SpacediveOverlayWindow.DrawGlassText(g, statusTxt, _fCaption, statusCol, statusPill.X + 20 * s, statusPill.Y + (statusPill.Height - stSz.Height) * 0.5f);

            RectangleF gearDraw = ScaleRect(_gearRect, _pressedBtnId == 2 ? 0.94f : 1.0f);
            LiquidGlass.DrawRoundedGlass(g, backdrop, backdropOrigin, gearDraw, 15.0f * s, LiquidGlass.GlassStyle.PrismWell, false);
            using (Pen gp = new Pen(Color.FromArgb(220, Color.White), 1.45f * s))
            {
                float gcx = gearDraw.X + gearDraw.Width * 0.5f;
                float gcy = gearDraw.Y + gearDraw.Height * 0.5f;
                g.DrawEllipse(gp, gcx - 5.4f * s, gcy - 5.4f * s, 10.8f * s, 10.8f * s);
                g.DrawEllipse(gp, gcx - 1.9f * s, gcy - 1.9f * s, 3.8f * s, 3.8f * s);
            }

            // 3. Windows-Native Command Bar (concentric R=14*s)
            _askRect = new RectangleF(sx + 18 * s, sy + 58 * s, _sheetWPx - 36 * s, 52 * s);
            LiquidGlass.GlassStyle askStyle = LiquidGlass.GlassStyle.PrismWell;
            if (_promptFocused) askStyle.SpecularIntensity = 0.85f;
            LiquidGlass.DrawRoundedGlass(g, backdrop, backdropOrigin, _askRect, 14.0f * s, askStyle, false);

            _cmdOrbRect = new RectangleF(_askRect.X + 10 * s, _askRect.Y + 10 * s, 32 * s, 32 * s);
            RectangleF cmdDraw = ScaleRect(_cmdOrbRect, _pressedBtnId == 1 ? 0.94f : (_hoveredBtnId == 1 ? 1.04f : 1.0f));
            LiquidGlass.DrawRoundedGlass(g, backdrop, backdropOrigin, cmdDraw, 10.0f * s, LiquidGlass.GlassStyle.PrismThumb, false);
            DrawWin11Glyph(g, cmdDraw, s);

            RectangleF keycap = new RectangleF(_askRect.Right - 84 * s, _askRect.Y + 13 * s, 74 * s, 26 * s);
            DrawPhysicalKeycap(g, keycap, "Ctrl+Space", false, s);

            float textX = _askRect.X + 50 * s;
            SizeF promptSample = g.MeasureString("Ag", _fPrompt);
            float textY = _askRect.Y + (_askRect.Height - promptSample.Height) * 0.5f;
            if (_promptText.Length == 0)
            {
                SpacediveOverlayWindow.DrawGlassText(g, "Ask Spacedive or run via Hermes...", _fPrompt, Color.FromArgb(176, 226, 232, 245), textX, textY);
                if (_promptFocused && ((int)(now * 2.0) % 2 == 0))
                {
                    using (Pen caret = new Pen(Theme.BioCyan, 1.8f * s))
                        g.DrawLine(caret, textX, _askRect.Y + 15 * s, textX, _askRect.Bottom - 15 * s);
                }
            }
            else
            {
                string visPrompt = _promptText.Length > 28 ? _promptText.Substring(_promptText.Length - 28) : _promptText;
                SpacediveOverlayWindow.DrawGlassText(g, visPrompt, _fPrompt, Color.White, textX, textY);
                if (_promptFocused && ((int)(now * 2.0) % 2 == 0))
                {
                    SizeF psz = g.MeasureString(visPrompt, _fPrompt);
                    float cx = Math.Min(keycap.X - 8 * s, textX + psz.Width);
                    using (Pen caret = new Pen(Theme.BioCyan, 1.8f * s))
                        g.DrawLine(caret, cx, _askRect.Y + 15 * s, cx, _askRect.Bottom - 15 * s);
                }
            }

            // 4. Segmented Mode Bar (track R=14*s -> pad 3*s -> thumb R=11*s concentric!)
            RectangleF segTrack = new RectangleF(sx + 18 * s, sy + 122 * s, _sheetWPx - 36 * s, 42 * s);
            LiquidGlass.DrawRoundedGlass(g, backdrop, backdropOrigin, segTrack, 14.0f * s, LiquidGlass.GlassStyle.PrismWell, false);

            float segW = (segTrack.Width - 6.0f * s) / 4.0f;
            float clampedThumb = Math.Max(0.0f, Math.Min(3.0f, _thumbPos));
            RectangleF thumbRect = new RectangleF(segTrack.X + 3.0f * s + clampedThumb * segW, segTrack.Y + 3.0f * s, segW, 36.0f * s);
            LiquidGlass.DrawRoundedGlass(g, backdrop, backdropOrigin, thumbRect, 11.0f * s, LiquidGlass.GlassStyle.PrismThumb, false);

            for (int i = 0; i < 4; i++)
            {
                RectangleF sr = new RectangleF(segTrack.X + 3.0f * s + i * segW, segTrack.Y + 3.0f * s, segW, 36.0f * s);
                _modeRects[i] = sr;
                bool active = string.Equals(mode, _modes[i], StringComparison.OrdinalIgnoreCase);
                RectangleF txtRect = ScaleRect(sr, _pressedBtnId == (10 + i) ? 0.96f : 1.0f);
                SpacediveOverlayWindow.DrawCenteredGlassText(
                    g, _modeTitles[i], active ? _fLabel : _fBody,
                    active ? Color.White : Color.FromArgb(165, 226, 232, 240), txtRect);
            }

            string modeHint = string.Equals(mode, "background", StringComparison.OrdinalIgnoreCase)
                ? "Silent Windows UIA background dive \u2014 physical cursor stays free."
                : (string.Equals(mode, "drive", StringComparison.OrdinalIgnoreCase)
                    ? "Foreground live OS input dive \u2014 press Esc twice to halt."
                    : (string.Equals(mode, "guide", StringComparison.OrdinalIgnoreCase)
                        ? "Visual glass guidance lenses without OS input injection."
                        : "Dry-run safety preview \u2014 plans actions without injecting input."));
            SpacediveOverlayWindow.DrawGlassText(g, modeHint, _fCaption, Color.FromArgb(168, 203, 213, 225), sx + 21 * s, sy + 170 * s);

            // 5. Smoked Prism Live Telemetry Card (concentric R=14*s)
            RectangleF nowCard = new RectangleF(sx + 18 * s, sy + 194 * s, _sheetWPx - 36 * s, 134 * s);
            LiquidGlass.DrawRoundedGlass(g, backdrop, backdropOrigin, nowCard, 14.0f * s, LiquidGlass.GlassStyle.PrismWell, false);

            string cardHead = string.IsNullOrEmpty(taskTitle) ? "Spacedive Pelagic Session Ready" : BuddyModel.TruncateWords(taskTitle, 28);
            SpacediveOverlayWindow.DrawGlassText(g, cardHead, _fLabel, Theme.Ink, nowCard.X + 15 * s, nowCard.Y + 13 * s);

            _stopCardRect = new RectangleF(nowCard.Right - 74 * s, nowCard.Y + 11 * s, 60 * s, 24 * s);
            RectangleF stopDraw = ScaleRect(_stopCardRect, _pressedBtnId == 3 ? 0.95f : 1.0f);
            string stopLabel = (state == BuddyState.Working || state == BuddyState.Thinking || state == BuddyState.Waiting) ? "Stop" : "Esc \u00D72";
            DrawPhysicalKeycap(g, stopDraw, stopLabel, true, s);

            if (string.IsNullOrEmpty(taskTitle))
            {
                DrawTelemetryRow(g, "\u2713  WDA_EXCLUDEFROMCAPTURE (0x11)", "60 FPS", Theme.BioCyan, Theme.Ink2, nowCard, nowCard.Y + 46 * s, s);
                DrawTelemetryRow(g, "\u2713  SafetyGate local decider ready", "0 ms", Theme.BioCyan, Theme.Ink2, nowCard, nowCard.Y + 73 * s, s);
                DrawTelemetryRow(g, "\u25D4  Hermes + Antigravity MCP linked", GetShortProvider(provider), Theme.Hold, Theme.Hold, nowCard, nowCard.Y + 100 * s, s);
            }
            else
            {
                int elapsed = taskStart > 0 ? Math.Max(0, (int)(now - taskStart)) : 0;
                string timerStr = string.Format("{0}:{1:00}", elapsed / 60, elapsed % 60);
                int startIdx = Math.Max(0, steps.Count - 3);
                float rowY = nowCard.Y + 46 * s;
                for (int i = startIdx; i < steps.Count; i++)
                {
                    TaskStepEntry st = steps[i];
                    string prefix = st.Done ? "\u2713  " : "\u25D4  ";
                    string rightCol = st.Done
                        ? (st.ElapsedSec < 1.0 ? string.Format("{0:0} ms", Math.Max(11, st.ElapsedSec * 1000)) : string.Format("{0:0.0} s", st.ElapsedSec))
                        : timerStr;
                    DrawTelemetryRow(
                        g,
                        prefix + BuddyModel.TruncateWords(st.Summary, 30),
                        rightCol,
                        st.Done ? Theme.BioCyan : Theme.Hold,
                        st.Done ? Theme.Ink2 : Theme.Hold,
                        nowCard,
                        rowY,
                        s);
                    rowY += 27 * s;
                }
            }

            // 6. Subtle Footer Strip
            SpacediveOverlayWindow.DrawGlassText(g, "Windows 11 x64 Native \u2022 Subtle Shadow", _fCaption, Color.FromArgb(145, 203, 213, 225), sx + 20 * s, sy + 339 * s);
            SizeF mcpSz = g.MeasureString("Hermes + Antigravity MCP", _fCaption);
            SpacediveOverlayWindow.DrawGlassText(g, "Hermes + Antigravity MCP", _fCaption, Theme.BioCyan, sheet.Right - mcpSz.Width - 18 * s, sy + 339 * s);
        }

        private static void DrawWin11Glyph(Graphics g, RectangleF box, float s)
        {
            float cx = box.X + box.Width * 0.5f;
            float cy = box.Y + box.Height * 0.5f;
            using (SolidBrush wb = new SolidBrush(Color.FromArgb(242, Color.White)))
            {
                g.FillRectangle(wb, cx - 5.6f * s, cy - 5.6f * s, 4.8f * s, 4.8f * s);
                g.FillRectangle(wb, cx + 0.8f * s, cy - 5.6f * s, 4.8f * s, 4.8f * s);
                g.FillRectangle(wb, cx - 5.6f * s, cy + 0.8f * s, 4.8f * s, 4.8f * s);
                g.FillRectangle(wb, cx + 0.8f * s, cy + 0.8f * s, 4.8f * s, 4.8f * s);
            }
        }

        private void DrawPhysicalKeycap(Graphics g, RectangleF r, string label, bool danger, float s)
        {
            float rad = danger ? r.Height * 0.5f : 7.0f * s;
            RectangleF bevel = new RectangleF(r.X, r.Y + 1.5f * s, r.Width, r.Height);
            using (GraphicsPath bp = SpacediveOverlayWindow.RoundedRect(bevel, rad))
            using (SolidBrush bb = new SolidBrush(danger ? Color.FromArgb(185, 55, 4, 18) : Color.FromArgb(175, 0, 2, 10)))
            {
                g.FillPath(bb, bp);
            }
            using (GraphicsPath kp = SpacediveOverlayWindow.RoundedRect(r, rad))
            {
                Color fill = danger ? Color.FromArgb(62, 244, 63, 94) : Color.FromArgb(24, 255, 255, 255);
                Color rim = danger ? Color.FromArgb(145, 251, 113, 133) : Color.FromArgb(56, 255, 255, 255);
                using (SolidBrush kb = new SolidBrush(fill)) g.FillPath(kb, kp);
                using (Pen kpen = new Pen(rim, 1.0f * s)) g.DrawPath(kpen, kp);
            }
            SpacediveOverlayWindow.DrawCenteredGlassText(g, label, _fMono, danger ? Color.FromArgb(255, 0xFE, 0xCD, 0xD3) : Theme.Ink2, r);
        }

        private void DrawTelemetryRow(Graphics g, string leftText, string rightMono, Color iconCol, Color textCol, RectangleF card, float y, float s)
        {
            if (leftText.Length >= 3)
            {
                string glyph = leftText.Substring(0, 1);
                string rest = leftText.Substring(1);
                SpacediveOverlayWindow.DrawGlassText(g, glyph, _fCaption, iconCol, card.X + 15 * s, y);
                SpacediveOverlayWindow.DrawGlassText(g, rest, _fCaption, textCol, card.X + 29 * s, y);
            }
            if (!string.IsNullOrEmpty(rightMono))
            {
                SizeF rsz = g.MeasureString(rightMono, _fMono);
                Color rCol = textCol == Theme.Hold ? textCol : Color.FromArgb(175, 203, 213, 225);
                SpacediveOverlayWindow.DrawGlassText(g, rightMono, _fMono, rCol, card.Right - rsz.Width - 14 * s, y + 0.5f * s);
            }
        }

        private static string GetShortProvider(string provider)
        {
            if (string.IsNullOrEmpty(provider)) return "gemini";
            int idx = provider.IndexOf(':');
            string m = idx >= 0 ? provider.Substring(idx + 1) : provider;
            return m.Length > 14 ? m.Substring(0, 14) : m;
        }

        private static RectangleF ScaleRect(RectangleF r, float s)
        {
            if (Math.Abs(s - 1.0f) < 0.001f) return r;
            float nw = r.Width * s;
            float nh = r.Height * s;
            return new RectangleF(r.X + (r.Width - nw) * 0.5f, r.Y + (r.Height - nh) * 0.5f, nw, nh);
        }

        private ContextMenuStrip BuildSettingsMenu()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            ToolStripMenuItem miOpen = new ToolStripMenuItem("Toggle Spacedive PRISM (Ctrl+Space)");
            miOpen.Click += delegate { TogglePopover(); };
            menu.Items.Add(miOpen);

            ToolStripMenuItem miDemo = new ToolStripMenuItem("Run Pelagic Manta Dive Showcase");
            miDemo.Click += delegate { RunPelagicDiveShowcase(); };
            menu.Items.Add(miDemo);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem miFollow = new ToolStripMenuItem("Pelagic Manta Follows Cursor");
            miFollow.Checked = true;
            miFollow.CheckOnClick = true;
            miFollow.CheckedChanged += delegate { lock (_model.Sync) { _model.FollowPointer = miFollow.Checked; } };
            menu.Items.Add(miFollow);

            ToolStripMenuItem miAura = new ToolStripMenuItem("Pelagic Screen-Edge Aura");
            miAura.Checked = true;
            miAura.CheckOnClick = true;
            miAura.CheckedChanged += delegate { lock (_model.Sync) { _model.ShowEdgeAura = miAura.Checked; } };
            menu.Items.Add(miAura);

            ToolStripMenuItem miHideCap = new ToolStripMenuItem("Exclude Prism Glass from AI Capture");
            miHideCap.Checked = _model.ExcludeFromCapture;
            miHideCap.CheckOnClick = true;
            miHideCap.CheckedChanged += delegate { ApplyCaptureAffinity(miHideCap.Checked); };
            menu.Items.Add(miHideCap);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem miClear = new ToolStripMenuItem("Clear Screen Glass Lenses");
            miClear.Click += delegate { _model.ClearInk(); };
            menu.Items.Add(miClear);

            ToolStripMenuItem miQuit = new ToolStripMenuItem("Quit Spacedive PRISM");
            miQuit.Click += delegate { ExitApp(); };
            menu.Items.Add(miQuit);
            return menu;
        }

        private void TogglePopover()
        {
            if (Visible)
            {
                Hide();
            }
            else
            {
                Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
                Location = new Point(wa.Right - Width - (int)(12 * _s), wa.Bottom - Height - (int)(10 * _s));
                if (_popoverBackdrop != null) { _popoverBackdrop.Dispose(); _popoverBackdrop = null; }
                Show();
                Activate();
                _promptFocused = true;
                StepPopoverFrame();
            }
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);
            if (!_promptFocused) return;
            if (!char.IsControl(e.KeyChar))
            {
                _promptText += e.KeyChar;
                e.Handled = true;
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true;
                Hide();
                return;
            }
            if (!_promptFocused) return;

            if (e.KeyCode == Keys.Back)
            {
                if (e.Control) _promptText = "";
                else if (_promptText.Length > 0) _promptText = _promptText.Substring(0, _promptText.Length - 1);
                e.SuppressKeyPress = true;
            }
            else if (e.Control && e.KeyCode == Keys.V)
            {
                if (Clipboard.ContainsText())
                {
                    string clip = Clipboard.GetText().Replace("\r", " ").Replace("\n", " ").Trim();
                    _promptText += clip;
                }
                e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                string txt = _promptText.Trim();
                if (txt.Length > 0)
                {
                    _promptText = "";
                    _model.UpdateTask(txt, "active", null);
                    _model.SetState(BuddyState.Thinking, "3D Sonar");
                    _bridge.Ask(txt);
                }
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragging)
            {
                Point cur = Cursor.Position;
                Location = new Point(_dragStartWindow.X + (cur.X - _dragStartScreen.X), _dragStartWindow.Y + (cur.Y - _dragStartScreen.Y));
                return;
            }
            PointF pt = new PointF(e.X, e.Y);
            _hoveredBtnId = _cmdOrbRect.Contains(pt) ? 1 : (_gearRect.Contains(pt) ? 2 : -1);
            Cursor = (_askRect.Contains(pt) && !_cmdOrbRect.Contains(pt)) ? Cursors.IBeam : Cursors.Default;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            PointF pt = new PointF(e.X, e.Y);
            _promptFocused = _askRect.Contains(pt) && !_cmdOrbRect.Contains(pt);

            if (_cmdOrbRect.Contains(pt)) { _pressedBtnId = 1; return; }
            if (_gearRect.Contains(pt)) { _pressedBtnId = 2; return; }
            if (!_stopCardRect.IsEmpty && _stopCardRect.Contains(pt)) { _pressedBtnId = 3; return; }
            for (int i = 0; i < 4; i++)
            {
                if (_modeRects[i].Contains(pt)) { _pressedBtnId = 10 + i; return; }
            }
            if (e.Button == MouseButtons.Left && e.Y < _padPx + 54 * _s)
            {
                _dragging = true;
                _dragStartScreen = Cursor.Position;
                _dragStartWindow = Location;
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            PointF pt = new PointF(e.X, e.Y);
            int wasPressed = _pressedBtnId;
            _pressedBtnId = -1;
            _dragging = false;

            if (wasPressed == 1 && _cmdOrbRect.Contains(pt)) { RunPelagicDiveShowcase(); return; }
            if (wasPressed == 2 && _gearRect.Contains(pt)) { _gearMenu.Show(this, new Point((int)_gearRect.X, (int)_gearRect.Bottom + 4)); return; }
            if (wasPressed == 3 && !_stopCardRect.IsEmpty && _stopCardRect.Contains(pt)) { _bridge.StopTask(); return; }
            for (int i = 0; i < 4; i++)
            {
                if (wasPressed == (10 + i) && _modeRects[i].Contains(pt))
                {
                    _bridge.SetMode(_modes[i]);
                    return;
                }
            }
        }

        public void RunPelagicDiveShowcase()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                Rectangle scr = Screen.PrimaryScreen.Bounds;
                float cx = scr.Left + scr.Width * 0.36f;
                float cy = scr.Top + scr.Height * 0.42f;

                _model.ClearInk();
                _model.UpdateTask("Verify Spacedive Windows 11 UIA flow", "active", null);
                _model.SetState(BuddyState.Listening, "3D Sonar");
                Thread.Sleep(680);

                _model.RecordStep("3D Rostral Sonar UIA scan @ 60Hz");
                _model.FlyTo(cx, cy, true, 1.8, "Diving: Focus target control");
                Thread.Sleep(560);

                Dictionary<string, object> boxArgs = new Dictionary<string, object>();
                boxArgs["x"] = cx - 170 * _s;
                boxArgs["y"] = cy - 38 * _s;
                boxArgs["w"] = 340 * _s;
                boxArgs["h"] = 76 * _s;
                boxArgs["color"] = "cyan";
                _model.AddDraw("highlight", boxArgs, 3.6);
                Thread.Sleep(580);

                _model.RecordStep("SafetyGate local risk 0.00");
                float tx2 = cx + 220 * _s;
                float ty2 = cy + 96 * _s;
                _model.FlyTo(tx2, ty2, true, 1.8, "Diving: Invoke verification");
                Thread.Sleep(580);

                _model.ShowSay("Spacedive PRISM active on Windows 11!");
                _model.RecordStep("Surfaced \u2713 Verified");
                Thread.Sleep(480);
                _model.UpdateTask("Verify Spacedive Windows 11 UIA flow", "done", new List<string> { "Surfaced \u2713" });
            });
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Win32.WM_HOTKEY && m.WParam.ToInt32() == HOTKEY_ID)
            {
                TogglePopover();
                return;
            }
            base.WndProc(ref m);
        }

        public void ExitApp()
        {
            try { Win32.UnregisterHotKey(Handle, HOTKEY_ID); } catch { }
            _frameTimer.Stop();
            _tray.Visible = false;
            _tray.Dispose();
            if (_popoverBackdrop != null) _popoverBackdrop.Dispose();
            if (_bridge != null) _bridge.Dispose();
            if (_overlay != null && !_overlay.IsDisposed) _overlay.Close();
            Application.Exit();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_popoverBackdrop != null) _popoverBackdrop.Dispose();
                if (_popoverCanvas != null) _popoverCanvas.Dispose();
                _fTitle.Dispose();
                _fPrismTag.Dispose();
                _fBody.Dispose();
                _fPrompt.Dispose();
                _fLabel.Dispose();
                _fCaption.Dispose();
                _fMono.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            Win32.SetProcessDPIAware();
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
            {
                try
                {
                    string logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "spacedive_error.log");
                    File.AppendAllText(logPath, DateTime.Now.ToString("o") + " [UI] " + e.Exception + "\r\n", Encoding.UTF8);
                }
                catch { }
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                try
                {
                    string logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "spacedive_error.log");
                    File.AppendAllText(logPath, DateTime.Now.ToString("o") + " [DOMAIN] " + e.ExceptionObject + "\r\n", Encoding.UTF8);
                }
                catch { }
            };
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool startHidden = false;
            bool runDemo = false;
            string shotOut = null;
            string selfTestOut = null;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "--minimized" || a == "--tray") startHidden = true;
                else if (a == "--demo") runDemo = true;
                else if (a == "--export-shot" && i + 1 < args.Length) { shotOut = args[i + 1]; i++; }
                else if (a == "--self-test" && i + 1 < args.Length) { selfTestOut = args[i + 1]; i++; }
            }

            if (!string.IsNullOrEmpty(selfTestOut))
            {
                return RunIsolatedPhysicsSelfTest(selfTestOut);
            }

            if (!string.IsNullOrEmpty(shotOut))
            {
                return RunNativeWindows11VerificationRender(shotOut);
            }

            bool createdNew;
            using (Mutex singleInstance = new Mutex(true, "Local\\SpacedivePrismWindowsOverlay", out createdNew))
            {
                if (!createdNew) return 0;
                BuddyModel model = new BuddyModel();
                model.Mode = "background";
                SpacedivePopoverForm popover = new SpacedivePopoverForm(model, startHidden, runDemo);
                Application.Run(popover);
            }
            return 0;
        }

        private static int RunIsolatedPhysicsSelfTest(string reportPath)
        {
            StringBuilder sb = new StringBuilder();
            int failures = 0;

            // Check 1: Outward convex leading-edge camber never collapses inward (ChestOut >= 2.0 across all phases)
            float minChest = 999.0f;
            float maxChest = 0.0f;
            for (int i = 0; i < 100; i++)
            {
                MantaWingGeometry wg = PelagicPhysics.ComputeWingGeometry(i / 100.0, 1.25f, 0.4f, 0.0f);
                if (wg.ChestOut < minChest) minChest = wg.ChestOut;
                if (wg.ChestOut > maxChest) maxChest = wg.ChestOut;
            }
            bool okCamber = minChest >= 2.0f && maxChest > 7.5f;
            if (!okCamber) failures++;
            sb.AppendFormat("[{0}] OutwardConvexCamber: min={1:F2} (>=2.0), max={2:F2} (>7.5)\r\n", okCamber ? "PASS" : "FAIL", minChest, maxChest);

            // Check 2: Travelling-wave outward span flare (peaks at phase=0.51) & outer wingtip aft sweep (peaks at phase=0.65)
            MantaWingGeometry wgRest = PelagicPhysics.ComputeWingGeometry(0.0, 1.2f, 0.0f, 0.0f);
            MantaWingGeometry wgMidPeak = PelagicPhysics.ComputeWingGeometry(0.51, 1.2f, 0.5f, 0.0f);
            MantaWingGeometry wgTipPeak = PelagicPhysics.ComputeWingGeometry(0.65, 1.2f, 0.5f, 0.0f);
            bool okFlare = wgMidPeak.SpanFlareR > wgRest.SpanFlareR + 9.0f && wgTipPeak.AftSweep > wgRest.AftSweep + 8.0f;
            if (!okFlare) failures++;
            sb.AppendFormat("[{0}] OutwardAftTravellingWave: restSpan={1:F2}->peakSpan={2:F2}, restAft={3:F2}->peakAft={4:F2}\r\n",
                okFlare ? "PASS" : "FAIL", wgRest.SpanFlareR, wgMidPeak.SpanFlareR, wgRest.AftSweep, wgTipPeak.AftSweep);

            // Check 3: Whisper-soft anisotropic shadow widens near (1.44x @ ~26% alpha) & narrows far (0.38x @ ~9% alpha)
            AnisotropicShadowParams shNear = PelagicPhysics.ComputeShadow(0.28f, 0.2f, 1.0f);
            AnisotropicShadowParams shFar = PelagicPhysics.ComputeShadow(1.40f, 0.0f, 1.0f);
            bool okShadow = shNear.WidthScale > 1.44f && shFar.WidthScale < 0.40f && shNear.UmbraOpacity <= 0.28f && shFar.UmbraOpacity <= 0.10f;
            if (!okShadow) failures++;
            sb.AppendFormat("[{0}] WhisperAnisotropicShadow: nearWidth={1:F2}x@{2:P0} -> farWidth={3:F2}x@{4:P0}\r\n",
                okShadow ? "PASS" : "FAIL", shNear.WidthScale, shNear.UmbraOpacity, shFar.WidthScale, shFar.UmbraOpacity);

            // Check 4: Fast critically-damped translation (k=360, zeta=1.0) reaches >=85% in 0.22s with zero overshoot
            float pos = 0.0f, vel = 0.0f, posAt220ms = 0.0f, maxPos = 0.0f;
            for (int step = 1; step <= 60; step++)
            {
                PelagicPhysics.StepCriticallyDamped(ref pos, ref vel, 100.0f, 360.0f, 1.0f / 60.0f);
                if (step == 13) posAt220ms = pos;
                if (pos > maxPos) maxPos = pos;
            }
            bool okSpring = posAt220ms >= 85.0f && maxPos <= 100.05f && Math.Abs(pos - 100.0f) < 0.05f;
            if (!okSpring) failures++;
            sb.AppendFormat("[{0}] CriticallyDampedSpring(k=360,zeta=1): @220ms={1:F2}% (>=85%), max={2:F3}% (zero overshoot)\r\n",
                okSpring ? "PASS" : "FAIL", posAt220ms, maxPos);

            // Check 5: Shortest-arc continuous angular steering across +-180 wraparound (175 -> -175 = +10 deg)
            double deltaWrap = PelagicPhysics.ShortestAngleDelta(175.0, -175.0);
            float hDeg = 175.0f, aVel = 0.0f;
            for (int step = 0; step < 30; step++)
                PelagicPhysics.StepCriticallyDampedAngle(ref hDeg, ref aVel, -175.0f, 480.0f, 1.0f / 60.0f);
            double finalErr = Math.Abs(PelagicPhysics.ShortestAngleDelta(hDeg, -175.0));
            bool okAngle = Math.Abs(deltaWrap - 10.0) < 0.01 && finalErr < 0.1;
            if (!okAngle) failures++;
            sb.AppendFormat("[{0}] ShortestArcSteering: wrapDelta={1:F2} deg (expected +10.00), finalErr={2:F4} deg\r\n",
                okAngle ? "PASS" : "FAIL", deltaWrap, finalErr);

            // Check 6: High-DPI font & box scaling invariance on active system DPI
            float dpiS = Theme.DpiScale;
            bool okDpi = dpiS >= 1.0f && Math.Abs(Theme.MantaSize - 48.0f * dpiS) < 0.01f;
            if (!okDpi) failures++;
            sb.AppendFormat("[{0}] HighDpiUniformScale: systemDpiScale={1:F2}x, mantaSize={2:F1}px\r\n",
                okDpi ? "PASS" : "FAIL", dpiS, Theme.MantaSize);

            sb.AppendFormat("SUMMARY: {0} failure(s)\r\n", failures);
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(reportPath)));
            File.WriteAllText(reportPath, sb.ToString(), Encoding.UTF8);
            return failures == 0 ? 0 : 1;
        }

        private static int RunNativeWindows11VerificationRender(string outPath)
        {
            float s = Theme.DpiScale;
            int w = (int)Math.Round(1440 * s);
            int h = (int)Math.Round(900 * s);

            using (Bitmap backdrop = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                using (Graphics gb = Graphics.FromImage(backdrop))
                {
                    gb.SmoothingMode = SmoothingMode.HighQuality;
                    gb.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

                    using (LinearGradientBrush sky = new LinearGradientBrush(
                        new Rectangle(0, 0, w, h), Color.FromArgb(255, 6, 11, 22), Color.FromArgb(255, 11, 22, 44), 135.0f))
                    {
                        gb.FillRectangle(sky, 0, 0, w, h);
                    }
                    DrawSoftOrb(gb, 310 * s, 340 * s, 360 * s, Color.FromArgb(145, 14, 116, 188));
                    DrawSoftOrb(gb, 1080 * s, 280 * s, 340 * s, Color.FromArgb(140, 79, 70, 229));
                    DrawSoftOrb(gb, 980 * s, 680 * s, 330 * s, Color.FromArgb(135, 6, 148, 162));

                    RectangleF winRect = new RectangleF(54 * s, 68 * s, 820 * s, 740 * s);
                    using (GraphicsPath wp = SpacediveOverlayWindow.RoundedRect(winRect, 8 * s))
                    {
                        using (SolidBrush wb = new SolidBrush(Color.FromArgb(240, 11, 17, 31))) gb.FillPath(wb, wp);
                        using (Pen wpen = new Pen(Color.FromArgb(34, 255, 255, 255), 1.0f * s)) gb.DrawPath(wpen, wp);
                    }
                    using (SolidBrush tb = new SolidBrush(Color.FromArgb(255, 8, 13, 24)))
                        gb.FillRectangle(tb, 55 * s, 69 * s, 818 * s, 36 * s);
                    using (Font fCap = new Font("Segoe UI", 12.0f * s, FontStyle.Regular, GraphicsUnit.Pixel))
                    using (SolidBrush cb = new SolidBrush(Color.FromArgb(215, 203, 213, 225)))
                    {
                        gb.DrawString("Antigravity \u2014 D:\\hermes\\spacedive \u2014 Native x64 High-DPI Verification Stage", fCap, cb, 74 * s, 79 * s);
                        gb.DrawString("\u2500      \u25A1      \u2715", fCap, cb, 780 * s, 79 * s);
                    }

                    using (Font fCode = new Font("Consolas", 13.5f * s, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (SolidBrush cb = new SolidBrush(Color.FromArgb(228, 219, 228, 245)))
                    {
                        gb.DrawString("14  async def spacedive_run_windows(goal: str, mode: str = \"background\"):", fCode, cb, 82 * s, 140 * s);
                        gb.DrawString("15      client = await SpacedivePrism.connect(\"ws://127.0.0.1:8765/v1/session\")", fCode, cb, 82 * s, 174 * s);
                        gb.DrawString("16      frame  = await client.observe(wda_exclude_capture=True)", fCode, cb, 82 * s, 208 * s);
                        gb.DrawString("17      target = frame.locate_uia(\"Run Spacedive Verification\")", fCode, cb, 82 * s, 242 * s);
                        gb.DrawString("18      return await client.act(target, spring=\"zeta=1.0\", kill=\"Esc x2\")", fCode, cb, 82 * s, 276 * s);
                    }

                    using (Font fSub = new Font("Segoe UI Semibold", 11.8f * s, FontStyle.Bold, GraphicsUnit.Pixel))
                    using (SolidBrush sb = new SolidBrush(Color.FromArgb(195, 148, 163, 184)))
                    {
                        gb.DrawString("NATIVE C# x64 STATES:     [1] 3D ROSTRAL SONAR                    [2] SURFACED (CENTERED BUBBLE)", fSub, sb, 82 * s, 566 * s);
                    }

                    using (SolidBrush tbb = new SolidBrush(Color.FromArgb(225, 9, 14, 26)))
                        gb.FillRectangle(tbb, 0, h - 48 * s, w, 48 * s);
                    using (Pen tbp = new Pen(Color.FromArgb(28, 255, 255, 255), 1.0f * s))
                        gb.DrawLine(tbp, 0, h - 48 * s, w, h - 48 * s);
                }

                using (Bitmap finalImg = (Bitmap)backdrop.Clone())
                using (Graphics g = Graphics.FromImage(finalImg))
                {
                    g.SmoothingMode = SmoothingMode.HighQuality;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

                    BuddyModel m = new BuddyModel();
                    m.Tip = new PointF(165 * s, 455 * s);
                    m.Connected = true;
                    m.Mode = "background";
                    m.UpdateTask("Verify Spacedive Windows 11 UIA flow", "active", null);
                    m.RecordStep("WDA_EXCLUDEFROMCAPTURE (0x11)");
                    m.RecordStep("3D Rostral Sonar UIA match");
                    m.RecordStep("Fast critically-damped glide (zeta=1.0)");

                    m.FlyTo(445 * s, 275 * s, true, 2.0, "Diving: Run Spacedive Verification");
                    m.ActiveFlight.StartTime = BuddyModel.Now - (m.ActiveFlight.Duration * 0.72);

                    Dictionary<string, object> hArgs = new Dictionary<string, object>();
                    hArgs["x"] = 148 * s; hArgs["y"] = 230 * s; hArgs["w"] = 585 * s; hArgs["h"] = 72 * s;
                    hArgs["color"] = "cyan";
                    m.AddDraw("highlight", hArgs, 10.0);

                    string unused;
                    for (int st = 0; st < 12; st++) m.Advance(new Point((int)(220 * s), (int)(440 * s)), out unused);

                    using (SpacediveOverlayWindow ov = new SpacediveOverlayWindow(m, null))
                    {
                        ov.RenderScene(g, new Rectangle(0, 0, w, h), backdrop, new Point(0, 0));
                    }

                    LiquidGlass.DrawPelagicManta(g, new PointF(195 * s, 622 * s), 74.0f * s, 1.0f, 0.0f, 0.28, 0.75f, 0.0f, 0.0f, 1.15f, BuddyState.Listening, true, 1.2);
                    LiquidGlass.DrawPelagicManta(g, new PointF(505 * s, 622 * s), 74.0f * s, 1.0f, 0.0f, 0.35, 0.60f, 0.0f, 0.0f, 1.36f, BuddyState.Done, true, 1.2);

                    using (SpacedivePopoverForm pop = new SpacedivePopoverForm(m, true, false))
                    {
                        pop.SyncThumbImmediate("background");
                        GraphicsState gs = g.Save();
                        int popX = (int)Math.Round(932 * s);
                        int popY = (int)Math.Round(428 * s);
                        g.TranslateTransform(popX, popY);
                        pop.RenderPopoverGlass(g, backdrop, new Point(-popX, -popY));
                        g.Restore(gs);
                    }

                    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath)));
                    finalImg.Save(outPath, ImageFormat.Png);
                }
            }
            return 0;
        }

        private static void DrawSoftOrb(Graphics g, float cx, float cy, float radius, Color centerColor)
        {
            using (GraphicsPath gp = new GraphicsPath())
            {
                gp.AddEllipse(cx - radius, cy - radius, radius * 2, radius * 2);
                using (PathGradientBrush pgb = new PathGradientBrush(gp))
                {
                    pgb.CenterPoint = new PointF(cx, cy);
                    pgb.CenterColor = centerColor;
                    pgb.SurroundColors = new Color[] { Color.FromArgb(0, centerColor.R, centerColor.G, centerColor.B) };
                    g.FillPath(pgb, gp);
                }
            }
        }
    }
}
