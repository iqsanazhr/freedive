using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace FreedivePrism
{
    /// <summary>
    /// Freedive PRISM — Obsidian Smoked Prism Liquid Glass & Pelagic Manta 3D Renderer (x64 unsafe).
    /// - Real-time SDF meniscus lens refraction + RGB chromatic edge dispersion + 3-pass separable Gaussian vibrancy.
    /// - Desain 1 Pelagic Cyan (#00E5FF), Deep Sapphire (#2563EB / #3B82F6) & Abyss Violet (#A855F7) Fresnel rims.
    /// - True Gaussian-blurred whisper-soft anisotropic Pelagic Manta shadow (26% wide near -> 9% narrow far).
    /// - Articulated outward-cambered Pelagic Manta crystal body + 3D Rostral Sonar + Centered Surfaced Checkmark Bubble.
    /// </summary>
    public static unsafe class LiquidGlass
    {
        public const int SRCCOPY = 0x00CC0020;

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern bool BitBlt(
            IntPtr hdcDest, int xDest, int yDest, int wDest, int hDest,
            IntPtr hdcSrc, int xSrc, int ySrc, int rop);

        public static Bitmap CaptureDesktopPatch(Rectangle screenRect)
        {
            int w = Math.Max(4, screenRect.Width);
            int h = Math.Max(4, screenRect.Height);
            Bitmap bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                IntPtr dstDc = g.GetHdc();
                IntPtr srcDc = Win32.GetDC(IntPtr.Zero);
                try
                {
                    BitBlt(dstDc, 0, 0, w, h, srcDc, screenRect.X, screenRect.Y, SRCCOPY);
                }
                finally
                {
                    Win32.ReleaseDC(IntPtr.Zero, srcDc);
                    g.ReleaseHdc(dstDc);
                }
            }
            return bmp;
        }

        public enum RimMode
        {
            ObsidianPrism = 0,   // Top specular white + Top-Left #00E5FF Bio Cyan + Bottom-Right #A855F7/#3B82F6 Sapphire-Violet
            PrismThumb = 1,      // Cyan-to-Deep-Sapphire active pill + #A5F3FC Ice-Cyan specular border
            RecessedWell = 2,    // Deep carved smoked inner chamber + cool bottom lip
            PrismaticLens = 3    // Clear optical magnifier lens + Cyan/Violet chromatic rim glow
        }

        public struct GlassStyle
        {
            public int BlurRadius;
            public float Saturation;
            public float RefractPx;
            public float BevelPx;
            public float ChromaticPx;
            public Color TintTopLeft;
            public Color TintBottomRight;
            public float SpecularIntensity;
            public float InnerGlow;
            public RimMode Mode;

            /// <summary>Main Obsidian Smoked Prism Flyout Sheet (Windows 11 Tray Popover).</summary>
            public static GlassStyle PrismSheet
            {
                get
                {
                    GlassStyle s = new GlassStyle();
                    s.BlurRadius = 20;
                    s.Saturation = 1.92f;
                    s.RefractPx = 15.0f;
                    s.BevelPx = 24.0f;
                    s.ChromaticPx = 2.3f;
                    s.TintTopLeft = Color.FromArgb(148, 13, 21, 39);
                    s.TintBottomRight = Color.FromArgb(140, 14, 17, 36);
                    s.SpecularIntensity = 0.96f;
                    s.InnerGlow = 0.20f;
                    s.Mode = RimMode.ObsidianPrism;
                    return s;
                }
            }

            /// <summary>Floating Smoked Prism HUD Capsule (`LabelPill`, `ConfirmPill`, `SpeechBubble`).</summary>
            public static GlassStyle PrismCapsule
            {
                get
                {
                    GlassStyle s = new GlassStyle();
                    s.BlurRadius = 15;
                    s.Saturation = 1.95f;
                    s.RefractPx = 12.5f;
                    s.BevelPx = 15.0f;
                    s.ChromaticPx = 2.0f;
                    s.TintTopLeft = Color.FromArgb(146, 13, 20, 38);
                    s.TintBottomRight = Color.FromArgb(138, 15, 18, 36);
                    s.SpecularIntensity = 0.96f;
                    s.InnerGlow = 0.22f;
                    s.Mode = RimMode.ObsidianPrism;
                    return s;
                }
            }

            /// <summary>Recessed Smoked Well (Command Bar, Segmented Track, Telemetry Card).</summary>
            public static GlassStyle PrismWell
            {
                get
                {
                    GlassStyle s = new GlassStyle();
                    s.BlurRadius = 22;
                    s.Saturation = 1.55f;
                    s.RefractPx = 5.0f;
                    s.BevelPx = 10.0f;
                    s.ChromaticPx = 0.8f;
                    s.TintTopLeft = Color.FromArgb(164, 4, 8, 18);
                    s.TintBottomRight = Color.FromArgb(152, 7, 13, 26);
                    s.SpecularIntensity = 0.56f;
                    s.InnerGlow = 0.08f;
                    s.Mode = RimMode.RecessedWell;
                    return s;
                }
            }

            /// <summary>Desain 1 Bioluminescent Cyan-to-Sapphire Active Prism Thumb (`Background` / `⊞` / `Surface`).</summary>
            public static GlassStyle PrismThumb
            {
                get
                {
                    GlassStyle s = new GlassStyle();
                    s.BlurRadius = 10;
                    s.Saturation = 1.98f;
                    s.RefractPx = 9.0f;
                    s.BevelPx = 11.0f;
                    s.ChromaticPx = 1.5f;
                    s.TintTopLeft = Color.FromArgb(118, 0, 229, 255);
                    s.TintBottomRight = Color.FromArgb(108, 37, 99, 235);
                    s.SpecularIntensity = 1.0f;
                    s.InnerGlow = 0.28f;
                    s.Mode = RimMode.PrismThumb;
                    return s;
                }
            }

            /// <summary>Clear Iridescent Prismatic Magnifier Lens (`highlight` / `box` on screen).</summary>
            public static GlassStyle PrismaticLens(Color accent)
            {
                GlassStyle s = new GlassStyle();
                s.BlurRadius = 1;
                s.Saturation = 1.48f;
                s.RefractPx = 14.0f;
                s.BevelPx = 18.0f;
                s.ChromaticPx = 2.4f;
                s.TintTopLeft = Color.FromArgb(24, 0, 229, 255);
                s.TintBottomRight = Color.FromArgb(24, accent.R, accent.G, accent.B);
                s.SpecularIntensity = 0.95f;
                s.InnerGlow = 0.22f;
                s.Mode = RimMode.PrismaticLens;
                return s;
            }
        }

        public static void DrawRoundedGlass(
            Graphics g,
            Bitmap backdrop,
            Point backdropOrigin,
            RectangleF destRect,
            float cornerRadius,
            GlassStyle style,
            bool drawElevationShadow)
        {
            int w = Math.Max(4, (int)Math.Ceiling(destRect.Width));
            int h = Math.Max(4, (int)Math.Ceiling(destRect.Height));
            float r = Math.Min(cornerRadius, Math.Min(w, h) * 0.5f);

            if (drawElevationShadow)
            {
                DrawPrismShadow(g, destRect, r);
            }
            else if (style.Mode == RimMode.PrismThumb)
            {
                RectangleF glowR = RectangleF.Inflate(destRect, 2.5f, 2.5f);
                using (GraphicsPath gp = FreediveOverlayWindow.RoundedRect(glowR, r + 2.5f))
                using (SolidBrush gb = new SolidBrush(Color.FromArgb(30, 0, 212, 255)))
                {
                    g.FillPath(gb, gp);
                }
            }
            else if (style.Mode == RimMode.PrismaticLens)
            {
                // Dual chromatic outer halo (-2,-2 Bio Cyan + +2,+2 Abyss Violet)
                RectangleF cyanHalo = new RectangleF(destRect.X - 2.0f, destRect.Y - 2.0f, destRect.Width + 2.5f, destRect.Height + 2.5f);
                RectangleF violetHalo = new RectangleF(destRect.X - 0.5f, destRect.Y - 0.5f, destRect.Width + 2.5f, destRect.Height + 2.5f);
                using (GraphicsPath cp = FreediveOverlayWindow.RoundedRect(cyanHalo, r + 2))
                using (Pen cPen = new Pen(Color.FromArgb(68, 0, 229, 255), 2.8f))
                    g.DrawPath(cPen, cp);
                using (GraphicsPath vp = FreediveOverlayWindow.RoundedRect(violetHalo, r + 2))
                using (Pen vPen = new Pen(Color.FromArgb(64, 168, 85, 247), 2.8f))
                    g.DrawPath(vPen, vp);
            }

            if (backdrop == null) return;

            int pad = Math.Max(22, style.BlurRadius + (int)Math.Ceiling(style.RefractPx) + 6);
            int bx0 = (int)Math.Floor(destRect.X) - backdropOrigin.X - pad;
            int by0 = (int)Math.Floor(destRect.Y) - backdropOrigin.Y - pad;
            int sw = w + pad * 2;
            int sh = h + pad * 2;

            byte[] sharpBuf = ExtractClampedPatch(backdrop, bx0, by0, sw, sh);
            byte[] blurredBuf = (byte[])sharpBuf.Clone();
            if (style.BlurRadius > 0)
            {
                GaussianBlur3Pass(blurredBuf, sw, sh, style.BlurRadius);
            }

            using (Bitmap glassBmp = new Bitmap(w, h, PixelFormat.Format32bppPArgb))
            {
                BitmapData bd = glassBmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
                try
                {
                    float cx = w * 0.5f;
                    float cy = h * 0.5f;
                    float hx = cx - r;
                    float hy = cy - r;
                    float bevel = Math.Max(2.0f, Math.Min(style.BevelPx, Math.Min(w, h) * 0.48f));
                    float invBevel = 1.0f / bevel;

                    byte* dstBase = (byte*)bd.Scan0;
                    int dstStride = bd.Stride;

                    fixed (byte* pSharp = sharpBuf)
                    fixed (byte* pBlur = blurredBuf)
                    {
                        for (int y = 0; y < h; y++)
                        {
                            byte* row = dstBase + y * dstStride;
                            float py = (y + 0.5f) - cy;
                            float ay = Math.Abs(py) - hy;
                            float normY = h > 1 ? (float)y / (h - 1) : 0.5f;

                            for (int x = 0; x < w; x++)
                            {
                                float px = (x + 0.5f) - cx;
                                float ax = Math.Abs(px) - hx;

                                float qx = ax > 0 ? ax : 0;
                                float qy = ay > 0 ? ay : 0;
                                float outLen = (float)Math.Sqrt(qx * qx + qy * qy);
                                float inMax = ax > ay ? ax : ay;
                                float sdf = (inMax < 0 ? inMax : 0) + outLen - r;

                                if (sdf >= 0.75f)
                                {
                                    *(uint*)(row + x * 4) = 0;
                                    continue;
                                }
                                float alpha = sdf <= -0.65f ? 1.0f : (0.75f - sdf) / 1.40f;

                                float nx, ny;
                                if (outLen > 1e-4f)
                                {
                                    nx = (px >= 0 ? qx : -qx) / outLen;
                                    ny = (py >= 0 ? qy : -qy) / outLen;
                                }
                                else if (ax > ay)
                                {
                                    nx = px >= 0 ? 1.0f : -1.0f;
                                    ny = 0.0f;
                                }
                                else
                                {
                                    nx = 0.0f;
                                    ny = py >= 0 ? 1.0f : -1.0f;
                                }

                                float dIn = Math.Max(0.0f, -sdf);
                                float rimT = dIn < bevel ? (1.0f - dIn * invBevel) : 0.0f;
                                float meniscus = rimT * rimT * (0.62f + 0.38f * rimT);

                                float shift = -meniscus * style.RefractPx;
                                float disp = meniscus * meniscus * style.ChromaticPx;

                                float sxBase = x + pad;
                                float syBase = y + pad;

                                float clearRimMix = rimT > 0.74f ? (rimT - 0.74f) / 0.26f * 0.38f : 0.0f;
                                if (style.Mode == RimMode.PrismaticLens) clearRimMix = 0.92f;

                                float rBlur = SampleChannelBilinear(pBlur, sw, sh, sxBase + nx * (shift - disp), syBase + ny * (shift - disp), 2);
                                float gBlur = SampleChannelBilinear(pBlur, sw, sh, sxBase + nx * shift, syBase + ny * shift, 1);
                                float bBlur = SampleChannelBilinear(pBlur, sw, sh, sxBase + nx * (shift + disp), syBase + ny * (shift + disp), 0);

                                if (clearRimMix > 0.001f)
                                {
                                    float rSh = SampleChannelBilinear(pSharp, sw, sh, sxBase + nx * (shift - disp), syBase + ny * (shift - disp), 2);
                                    float gSh = SampleChannelBilinear(pSharp, sw, sh, sxBase + nx * shift, syBase + ny * shift, 1);
                                    float bSh = SampleChannelBilinear(pSharp, sw, sh, sxBase + nx * (shift + disp), syBase + ny * (shift + disp), 0);
                                    rBlur = rBlur * (1.0f - clearRimMix) + rSh * clearRimMix;
                                    gBlur = gBlur * (1.0f - clearRimMix) + gSh * clearRimMix;
                                    bBlur = bBlur * (1.0f - clearRimMix) + bSh * clearRimMix;
                                }

                                float luma = 0.2126f * rBlur + 0.7152f * gBlur + 0.0722f * bBlur;
                                float sat = style.Saturation;
                                float vr = luma + (rBlur - luma) * sat;
                                float vg = luma + (gBlur - luma) * sat;
                                float vb = luma + (bBlur - luma) * sat;

                                float normX = w > 1 ? (float)x / (w - 1) : 0.5f;
                                float diag = Math.Max(0.0f, Math.Min(1.0f, normX * 0.48f + normY * 0.52f));
                                float tintA = Lerp(style.TintTopLeft.A, style.TintBottomRight.A, diag) / 255.0f;
                                float tintR = Lerp(style.TintTopLeft.R, style.TintBottomRight.R, diag);
                                float tintG = Lerp(style.TintTopLeft.G, style.TintBottomRight.G, diag);
                                float tintB = Lerp(style.TintTopLeft.B, style.TintBottomRight.B, diag);

                                vr = vr * (1.0f - tintA) + tintR * tintA;
                                vg = vg * (1.0f - tintA) + tintG * tintA;
                                vb = vb * (1.0f - tintA) + tintB * tintA;

                                if (style.Mode == RimMode.RecessedWell)
                                {
                                    if (y < 6)
                                    {
                                        float shTop = (1.0f - y / 6.0f) * 0.25f;
                                        vr *= (1.0f - shTop); vg *= (1.0f - shTop); vb *= (1.0f - shTop);
                                    }
                                    if (dIn < 1.6f)
                                    {
                                        float lip = (1.0f - dIn / 1.6f);
                                        float botBias = 0.30f + 0.70f * Math.Max(0.0f, ny * 0.7f + nx * 0.3f);
                                        float add = lip * lip * botBias * 56.0f * style.SpecularIntensity;
                                        vr += add * 0.80f; vg += add * 0.96f; vb += add * 1.12f;
                                    }
                                }
                                else
                                {
                                    // Inner Pelagic Cyan-Sapphire ambient glow inside glass wall
                                    if (style.InnerGlow > 0.001f && dIn > 0.6f && dIn < bevel * 0.9f)
                                    {
                                        float bell = (float)Math.Sin(Math.Min(1.0f, dIn / (bevel * 0.9f)) * Math.PI);
                                        float cAdd = bell * style.InnerGlow * 40.0f;
                                        float coolW = Math.Max(0.0f, -(nx * 0.65f + ny * 0.65f));
                                        float violetW = Math.Max(0.0f, (nx * 0.65f + ny * 0.65f));
                                        vr += cAdd * (0.15f + 0.95f * violetW);
                                        vg += cAdd * (0.78f + 0.95f * coolW + 0.25f * violetW);
                                        vb += cAdd * (1.15f + 1.25f * coolW + 1.15f * violetW);
                                    }

                                    // Freedive Obsidian Prism Pelagic Rim (2.2px optical feather)
                                    if (dIn < 2.25f && style.SpecularIntensity > 0.001f)
                                    {
                                        float edge = 1.0f - (dIn / 2.25f);
                                        edge = edge * edge;

                                        if (style.Mode == RimMode.PrismThumb)
                                        {
                                            // Ice-Cyan (#A5F3FC) + Top White Specular Border
                                            float topSpec = (float)Math.Pow(Math.Max(0.0f, -ny * 0.85f - nx * 0.35f), 2.0);
                                            float baseRim = 0.55f + 0.45f * topSpec;
                                            vr += edge * (0.62f * baseRim + 0.38f * topSpec) * 245.0f * style.SpecularIntensity;
                                            vg += edge * (0.94f * baseRim + 0.06f * topSpec) * 252.0f * style.SpecularIntensity;
                                            vb += edge * baseRim * 255.0f * style.SpecularIntensity;
                                        }
                                        else
                                        {
                                            // 1) Top specular white key (-0.28, -0.96)
                                            // 2) Top-Left Bio Cyan #00E5FF (-0.86, -0.42)
                                            // 3) Bottom-Right Sapphire-Violet #6366F1/#A855F7 (+0.76, +0.65)
                                            float wTop = (float)Math.Pow(Math.Max(0.0f, -nx * 0.28f - ny * 0.96f), 2.2);
                                            float wCyan = (float)Math.Pow(Math.Max(0.0f, -nx * 0.86f - ny * 0.42f), 1.8);
                                            float wViolet = (float)Math.Pow(Math.Max(0.0f, nx * 0.76f + ny * 0.65f), 1.8);
                                            float baseHairline = 0.22f;

                                            float addR = baseHairline * 200.0f + wTop * 220.0f + wCyan * 12.0f  + wViolet * 168.0f;
                                            float addG = baseHairline * 220.0f + wTop * 232.0f + wCyan * 229.0f + wViolet * 92.0f;
                                            float addB = baseHairline * 245.0f + wTop * 248.0f + wCyan * 255.0f + wViolet * 247.0f;

                                            float k = edge * style.SpecularIntensity * 0.86f;
                                            vr += addR * k;
                                            vg += addG * k;
                                            vb += addB * k;
                                        }
                                    }
                                }

                                int outA = ClampByte(alpha * 255.0f);
                                float pm = outA / 255.0f;
                                row[x * 4 + 0] = (byte)ClampByte(vb * pm);
                                row[x * 4 + 1] = (byte)ClampByte(vg * pm);
                                row[x * 4 + 2] = (byte)ClampByte(vr * pm);
                                row[x * 4 + 3] = (byte)outA;
                            }
                        }
                    }
                }
                finally
                {
                    glassBmp.UnlockBits(bd);
                }

                g.DrawImage(glassBmp, destRect.X, destRect.Y, w, h);
            }
        }

        public static GraphicsPath BuildMantaPath(MantaWingGeometry wg)
        {
            GraphicsPath p = new GraphicsPath();
            p.AddBezier(wg.Nose, wg.RLeadC1, wg.RLeadC2, wg.RTip);
            p.AddBezier(wg.RTip, wg.RTrailC, new PointF(53.0f, 39.0f), wg.RWaist);
            p.AddLine(wg.RWaist, wg.Tail);
            p.AddBezier(wg.Tail, new PointF(55.0f, 60.0f), new PointF(47.5f, 53.5f), wg.LWaist);
            p.AddBezier(wg.LWaist, new PointF(39.0f, 53.0f), wg.LTrailC, wg.LTip);
            p.AddBezier(wg.LTip, wg.LLeadC2, wg.LLeadC1, wg.Nose);
            p.CloseFigure();
            return p;
        }

        public static GraphicsPath BuildVentralPath(MantaWingGeometry wg)
        {
            GraphicsPath p = new GraphicsPath();
            PointF noseV = new PointF(13.5f, 13.5f);
            PointF rTipV = new PointF(wg.RTip.X - 4.0f, wg.RTip.Y + 2.0f);
            PointF lTipV = new PointF(wg.LTip.X + 2.0f, wg.LTip.Y - 4.0f);
            PointF waist = new PointF(44.0f, 44.0f);
            p.AddBezier(noseV,
                new PointF(wg.RLeadC1.X + 2.0f, wg.RLeadC1.Y + 3.0f),
                new PointF(wg.RLeadC2.X - 2.0f, wg.RLeadC2.Y + 4.0f),
                rTipV);
            p.AddBezier(rTipV, new PointF(55.0f, 34.0f), new PointF(48.0f, 39.0f), waist);
            p.AddBezier(waist, new PointF(39.0f, 48.0f), new PointF(34.0f, 55.0f), lTipV);
            p.AddBezier(lTipV,
                new PointF(wg.LLeadC2.X + 4.0f, wg.LLeadC2.Y - 2.0f),
                new PointF(wg.LLeadC1.X + 3.0f, wg.LLeadC1.Y + 2.0f),
                noseV);
            p.CloseFigure();
            return p;
        }

        /// <summary>
        /// Renders the complete 60 FPS Desain 1 Pelagic Manta:
        /// - Outward convex fluid-loaded wings
        /// - True Gaussian-blurred whisper-soft anisotropic shadow (26% wide near -> 9% narrow far)
        /// - 3D Rostral Sonar (Listening / Thinking)
        /// - Surfaced (Done) with Centered 3D Checkmark Liquid-Glass Bubble at (31, 31)
        /// </summary>
        public static void DrawPelagicManta(
            Graphics g,
            PointF noseScreenPt,
            float sizePx,
            float scale,
            float headingOffsetDeg,
            double swimPhase,
            float flapAmp,
            float fluidLoad,
            float turnBias,
            float altitude,
            BuddyState state,
            bool drawFloorShadow,
            double now)
        {
            MantaWingGeometry wg = PelagicPhysics.ComputeWingGeometry(swimPhase, flapAmp, fluidLoad, turnBias);
            AnisotropicShadowParams sh = PelagicPhysics.ComputeShadow(altitude, wg.ThrustMid, 1.0f);

            float unit = (sizePx * scale) / 80.0f;
            double p = PelagicPhysics.Wrap01(swimPhase);
            double a = p * PelagicPhysics.Tau;

            using (GraphicsPath mantaPath = BuildMantaPath(wg))
            using (GraphicsPath ventralPath = BuildVentralPath(wg))
            {
                // 1. Whisper-Soft True Gaussian-Blurred Anisotropic Shadow ('jangan terlalu jelas')
                if (drawFloorShadow && sizePx >= 28.0f)
                {
                    DrawTrueGaussianMantaShadow(g, mantaPath, noseScreenPt, unit, headingOffsetDeg, sh);
                }

                GraphicsState gsMain = g.Save();
                // Anchor so local (10, 10) nose maps to noseScreenPt, then rotate around local centroid (38, 38)
                g.TranslateTransform(noseScreenPt.X, noseScreenPt.Y);
                g.ScaleTransform(unit, unit);
                g.TranslateTransform(-10.0f, -10.0f);

                // Rotate around Manta body center (38, 38)
                g.TranslateTransform(38.0f, 38.0f);
                if (Math.Abs(headingOffsetDeg) > 0.05f) g.RotateTransform(headingOffsetDeg);
                g.TranslateTransform(-38.0f, -38.0f);

                // Subtle vertical body lift coupled to altitude & forward thrust impulse
                float liftX = -sh.TFar * 2.2f - wg.ThrustRoot * 1.1f;
                float liftY = -1.4f - sh.TFar * 7.6f - wg.ThrustRoot * 1.1f;
                g.TranslateTransform(liftX, liftY);

                // 2. Under-body effects: 3D Rostral Sonar Cone OR Surfaced Water-Surface Meniscus Rings
                if (state == BuddyState.Listening || state == BuddyState.Thinking)
                {
                    DrawRostralSonarUnder(g, a);
                }
                else if (state == BuddyState.Done)
                {
                    DrawSurfacedMeniscusUnder(g, p);
                }

                // 3. Ventral Under-Wing Hydrofoil Depth Plane (+1.6, +2.8)
                GraphicsState gsVent = g.Save();
                g.TranslateTransform(1.6f, 2.8f);
                using (LinearGradientBrush vb = new LinearGradientBrush(
                    new PointF(10, 10), new PointF(72, 72),
                    Color.FromArgb(148, 0x38, 0xBD, 0xF8),
                    Color.FromArgb(156, 0x4C, 0x1D, 0x95)))
                {
                    g.FillPath(vb, ventralPath);
                }
                g.Restore(gsVent);

                // 4. Primary Sculpted Crystal Delta Body (#F0FFFF -> #00E5FF -> #2563EB -> #17153B)
                Color coreHi = Theme.BioIce;
                Color coreMid = Theme.BioCyan;
                Color coreSapphire = Theme.DeepSapphire;
                Color coreDeep = Theme.TrenchIndigo;

                if (state == BuddyState.Waiting || state == BuddyState.Paused)
                {
                    coreMid = Theme.Hold;
                    coreSapphire = Color.FromArgb(255, 0xD9, 0x77, 0x06);
                }
                else if (state == BuddyState.Error)
                {
                    coreMid = Theme.Cutaway;
                    coreSapphire = Color.FromArgb(255, 0xBE, 0x12, 0x3C);
                }

                using (PathGradientBrush pgb = new PathGradientBrush(mantaPath))
                {
                    pgb.CenterPoint = new PointF(26.0f, 27.0f);
                    pgb.CenterColor = Color.FromArgb(248, coreHi);
                    pgb.SurroundColors = new Color[] { Color.FromArgb(232, coreDeep) };
                    ColorBlend cb = new ColorBlend();
                    cb.Positions = new float[] { 0.0f, 0.34f, 0.72f, 1.0f };
                    cb.Colors = new Color[] {
                        Color.FromArgb(236, coreDeep),
                        Color.FromArgb(224, coreSapphire),
                        Color.FromArgb(234, coreMid),
                        Color.FromArgb(248, coreHi)
                    };
                    pgb.InterpolationColors = cb;
                    g.FillPath(pgb, mantaPath);
                }

                // Iridescent Fresnel Rim (#FFFFFF -> #67E8F9 -> #A855F7)
                using (LinearGradientBrush rimBrush = new LinearGradientBrush(
                    new PointF(8, 8), new PointF(76, 76),
                    Color.FromArgb(250, Color.White),
                    Color.FromArgb(230, Theme.AbyssViolet)))
                {
                    ColorBlend rcb = new ColorBlend();
                    rcb.Positions = new float[] { 0.0f, 0.46f, 1.0f };
                    rcb.Colors = new Color[] {
                        Color.FromArgb(252, Color.White),
                        Color.FromArgb(196, Theme.SkyCyan),
                        Color.FromArgb(232, Theme.AbyssViolet)
                    };
                    rimBrush.InterpolationColors = rcb;
                    using (Pen rimPen = new Pen(rimBrush, 1.65f))
                    {
                        rimPen.LineJoin = LineJoin.Round;
                        g.DrawPath(rimPen, mantaPath);
                    }
                }

                // 5. Bioluminescent Neural Spine & Travelling Thrust Pulse Node
                using (Pen spineGlow = new Pen(Color.FromArgb(72, 0x00, 0xE5, 0xFF), 4.4f))
                {
                    spineGlow.StartCap = LineCap.Round; spineGlow.EndCap = LineCap.Round;
                    g.DrawLine(spineGlow, 13.5f, 13.5f, 46.0f, 46.0f);
                }
                using (Pen spineCore = new Pen(Color.FromArgb(232, 0xE0, 0xFF, 0xFF), 2.0f))
                {
                    spineCore.StartCap = LineCap.Round; spineCore.EndCap = LineCap.Round;
                    g.DrawLine(spineCore, 13.5f, 13.5f, 46.0f, 46.0f);
                }

                float pulsePos = (float)((p * 1.45) % 1.0);
                float px = 13.5f + pulsePos * 32.0f;
                int pulseAlpha = Math.Max(40, Math.Min(250, (int)((1.0f - pulsePos * 0.52f) * 245)));
                using (SolidBrush pHalo = new SolidBrush(Color.FromArgb(pulseAlpha / 3, 0x00, 0xE5, 0xFF)))
                    g.FillEllipse(pHalo, px - 4.6f, px - 4.6f, 9.2f, 9.2f);
                using (SolidBrush pCore = new SolidBrush(Color.FromArgb(pulseAlpha, Color.White)))
                    g.FillEllipse(pCore, px - 2.3f, px - 2.3f, 4.6f, 4.6f);

                // 6. Outward-Bowed Bioluminescent Gill Ribs
                int gAlpha1 = Math.Max(60, Math.Min(240, (int)((0.50f + 0.40f * wg.ThrustRoot) * 240)));
                int gAlpha2 = Math.Max(50, Math.Min(220, (int)((0.40f + 0.40f * wg.ThrustMid) * 225)));
                using (Pen gp1 = new Pen(Color.FromArgb(gAlpha1, Color.White), 1.45f))
                using (Pen gp2 = new Pen(Color.FromArgb(gAlpha2, 0xA5, 0xF3, 0xFC), 1.15f))
                {
                    gp1.StartCap = LineCap.Round; gp1.EndCap = LineCap.Round;
                    gp2.StartCap = LineCap.Round; gp2.EndCap = LineCap.Round;

                    g.DrawBezier(gp1, new PointF(24, 18),
                        new PointF(35, 17.5f - wg.ThrustRoot * 2.2f),
                        new PointF(46, 21.0f - wg.ThrustMid * 2.4f),
                        new PointF(55 + wg.ThrustTip * 2.5f, 28 + wg.ThrustTip * 1.5f));
                    g.DrawBezier(gp2, new PointF(29, 24),
                        new PointF(38, 23.5f - wg.ThrustRoot * 1.6f),
                        new PointF(46, 26.5f - wg.ThrustMid * 1.8f),
                        new PointF(52 + wg.ThrustTip * 2.0f, 33 + wg.ThrustTip * 1.2f));

                    g.DrawBezier(gp1, new PointF(18, 24),
                        new PointF(17.5f - wg.ThrustRoot * 2.2f, 35),
                        new PointF(21.0f - wg.ThrustMid * 2.4f, 46),
                        new PointF(28 + wg.ThrustTip * 1.5f, 55 + wg.ThrustTip * 2.5f));
                    g.DrawBezier(gp2, new PointF(24, 29),
                        new PointF(23.5f - wg.ThrustRoot * 1.6f, 38),
                        new PointF(26.5f - wg.ThrustMid * 1.8f, 46),
                        new PointF(33 + wg.ThrustTip * 1.2f, 52 + wg.ThrustTip * 2.0f));
                }

                // 7. Dynamic -42 deg Curved Glass Meniscus Dome Sheen + Rostral Nose Jewel
                GraphicsState gsSheen = g.Save();
                float sx = 28.5f + wg.ThrustRoot * 1.4f;
                float sy = 24.0f - wg.ThrustRoot * 1.0f;
                g.TranslateTransform(sx, sy);
                g.RotateTransform(-42.0f);
                float rx = 9.5f + wg.ThrustRoot * 0.8f;
                using (SolidBrush sb = new SolidBrush(Color.FromArgb(142, Color.White)))
                {
                    g.FillEllipse(sb, -rx, -4.1f, rx * 2.0f, 8.2f);
                }
                g.Restore(gsSheen);

                using (SolidBrush nb = new SolidBrush(Color.White))
                {
                    g.FillEllipse(nb, 10.6f - 1.7f, 10.6f - 1.7f, 3.4f, 3.4f);
                }

                // 8. Over-body State Overlays:
                //    - 3D Rostral Sonar Wavefront Arcs (Listening / Thinking)
                //    - Centered 3D Checkmark Liquid-Glass Bubble at (31, 31) + Rising Pearls (Done / Surfaced)
                if (state == BuddyState.Listening || state == BuddyState.Thinking)
                {
                    DrawRostralSonarOver(g, p, a);
                }
                else if (state == BuddyState.Done)
                {
                    DrawSurfacedCenteredBubbleOver(g, p, a);
                }

                g.Restore(gsMain);
            }
        }

        [ThreadStatic]
        private static Bitmap _cachedShadowBmp;
        [ThreadStatic]
        private static byte[] _cachedShadowBuf;

        private static void DrawTrueGaussianMantaShadow(
            Graphics g,
            GraphicsPath mantaPath,
            PointF noseScreenPt,
            float unit,
            float headingOffsetDeg,
            AnisotropicShadowParams sh)
        {
            // Render into a compact persistent offscreen buffer & blur via GaussianBlur3Pass (zero per-frame Bitmap churn)
            const int bufSide = 128;
            const float bufScale = 0.85f;
            const float origin = 32.0f;

            if (_cachedShadowBmp == null)
            {
                _cachedShadowBmp = new Bitmap(bufSide, bufSide, PixelFormat.Format32bppPArgb);
            }
            Bitmap shBmp = _cachedShadowBmp;

            using (Graphics gs = Graphics.FromImage(shBmp))
            {
                gs.Clear(Color.Transparent);
                gs.SmoothingMode = SmoothingMode.HighQuality;
                gs.TranslateTransform(origin, origin);
                gs.ScaleTransform(bufScale, bufScale);

                // Anisotropic sky-dome umbra transform around centroid (34, 34):
                // rotate(-45) aligns X' with Spine Length and Y' with Lateral Wingspan Width!
                gs.TranslateTransform(34.0f, 34.0f);
                gs.RotateTransform(45.0f);
                gs.ScaleTransform(sh.LenScale, sh.WidthScale);
                gs.RotateTransform(-45.0f);
                gs.TranslateTransform(-34.0f, -34.0f);

                int umbraA = Math.Max(8, Math.Min(115, (int)(sh.UmbraOpacity * 255.0f)));
                using (SolidBrush ub = new SolidBrush(Color.FromArgb(umbraA, 0, 3, 10)))
                {
                    gs.FillPath(ub, mantaPath);
                }

                // Whisper-subtle cyan transmitted glass tint along spine inside shadow
                int caustA = Math.Max(3, Math.Min(55, (int)(sh.CausticOpacity * 255.0f)));
                using (Pen cp = new Pen(Color.FromArgb(caustA, 0x00, 0xE5, 0xFF), 5.2f))
                {
                    cp.StartCap = LineCap.Round; cp.EndCap = LineCap.Round;
                    gs.DrawLine(cp, 16.0f, 16.0f, 50.0f, 50.0f);
                }
            }

            int blurR = 4 + (int)Math.Round(sh.TFar * 4.5f); // 4px soft near -> 9px wide diffused far
            BlurBitmapInPlace(shBmp, blurR);

            GraphicsState st = g.Save();
            g.TranslateTransform(noseScreenPt.X, noseScreenPt.Y);
            g.ScaleTransform(unit, unit);
            g.TranslateTransform(-10.0f, -10.0f);
            g.TranslateTransform(38.0f, 38.0f);
            if (Math.Abs(headingOffsetDeg) > 0.05f) g.RotateTransform(headingOffsetDeg);
            g.TranslateTransform(-38.0f, -38.0f);
            g.TranslateTransform(sh.OffsetX, sh.OffsetY);

            float inv = 1.0f / bufScale;
            g.DrawImage(shBmp, -origin * inv, -origin * inv, bufSide * inv, bufSide * inv);
            g.Restore(st);
        }

        private static void BlurBitmapInPlace(Bitmap bmp, int radius)
        {
            int w = bmp.Width;
            int h = bmp.Height;
            BitmapData bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadWrite, PixelFormat.Format32bppPArgb);
            try
            {
                int len = w * h * 4;
                if (_cachedShadowBuf == null || _cachedShadowBuf.Length != len)
                {
                    _cachedShadowBuf = new byte[len];
                }
                Marshal.Copy(bd.Scan0, _cachedShadowBuf, 0, len);
                GaussianBlur3Pass(_cachedShadowBuf, w, h, radius);
                Marshal.Copy(_cachedShadowBuf, 0, bd.Scan0, len);
            }
            finally
            {
                bmp.UnlockBits(bd);
            }
        }

        private static void DrawRostralSonarUnder(Graphics g, double a)
        {
            float sweepAng = (float)(Math.Sin(a) * 16.0);
            GraphicsState gs = g.Save();
            g.TranslateTransform(10.0f, 10.0f);
            g.RotateTransform(sweepAng);
            g.TranslateTransform(-10.0f, -10.0f);
            using (GraphicsPath cone = new GraphicsPath())
            {
                cone.AddLine(new PointF(10, 10), new PointF(-24, -2));
                cone.AddBezier(new PointF(-24, -2), new PointF(-14, -20), new PointF(-2, -25), new PointF(16, -22));
                cone.CloseFigure();
                using (LinearGradientBrush cb = new LinearGradientBrush(
                    new PointF(12, 12), new PointF(-24, -24),
                    Color.FromArgb(118, Theme.BioCyan),
                    Color.FromArgb(0, Theme.Sapphire)))
                {
                    g.FillPath(cb, cone);
                }
            }
            g.Restore(gs);
        }

        private static void DrawRostralSonarOver(Graphics g, double p, double a)
        {
            for (int k = 0; k < 3; k++)
            {
                double sp = (p + k / 3.0) % 1.0;
                float dist = (float)(5.0 + sp * 26.0);
                float cx = 10.0f - dist * 0.60f;
                float cy = 10.0f - dist * 0.60f;
                float span = (float)(11.0 + sp * 24.0);
                float fade = (float)(Math.Sin(sp * Math.PI) * (1.0 - sp * 0.25));
                int alpha = Math.Max(0, Math.Min(245, (int)(fade * 235)));
                if (alpha < 6) continue;

                Color col = k == 0 ? Theme.BioCyan : (k == 1 ? Theme.SkyCyan : Theme.AbyssViolet);
                PointF p1 = new PointF(cx + span * 0.80f, cy - span * 0.44f);
                PointF p2 = new PointF(cx - span * 0.44f, cy + span * 0.80f);
                PointF ctrl = new PointF(cx - dist * 0.38f, cy - dist * 0.38f);
                // Quadratic Bezier via cubic control points
                PointF c1 = new PointF(p1.X + (2.0f / 3.0f) * (ctrl.X - p1.X), p1.Y + (2.0f / 3.0f) * (ctrl.Y - p1.Y));
                PointF c2 = new PointF(p2.X + (2.0f / 3.0f) * (ctrl.X - p2.X), p2.Y + (2.0f / 3.0f) * (ctrl.Y - p2.Y));

                using (Pen arcPen = new Pen(Color.FromArgb(alpha, col), (float)(2.2 - sp * 1.0)))
                {
                    arcPen.StartCap = LineCap.Round; arcPen.EndCap = LineCap.Round;
                    g.DrawBezier(arcPen, p1, c1, c2, p2);
                }
            }

            // Glowing cephalic electro-receptor lobes flanking nose
            using (SolidBrush lb = new SolidBrush(Color.FromArgb(230, Theme.BioIce)))
            {
                g.FillEllipse(lb, 17.5f - 1.8f, 11.5f - 1.8f, 3.6f, 3.6f);
                g.FillEllipse(lb, 11.5f - 1.8f, 17.5f - 1.8f, 3.6f, 3.6f);
            }
        }

        private static void DrawSurfacedMeniscusUnder(Graphics g, double p)
        {
            GraphicsState gs = g.Save();
            g.TranslateTransform(32.0f, 32.0f);
            g.RotateTransform(-42.0f);
            for (int k = 0; k < 2; k++)
            {
                double rp = (p + k * 0.5) % 1.0;
                float rad = (float)(21.0 + rp * 25.0);
                int alpha = Math.Max(0, Math.Min(220, (int)((1.0 - rp) * 215)));
                if (alpha < 6) continue;
                float rx = rad * 1.18f;
                float ry = rad * 0.65f;
                using (Pen mp = new Pen(Color.FromArgb(alpha, k == 0 ? Theme.BioIce : Theme.BioCyan), k == 0 ? 1.7f : 1.4f))
                {
                    g.DrawEllipse(mp, -rx, -ry, rx * 2.0f, ry * 2.0f);
                }
            }
            g.Restore(gs);
        }

        private static void DrawSurfacedCenteredBubbleOver(Graphics g, double p, double a)
        {
            // 1. Ascending specular glass oxygen micro-pearls
            float[] bxArr = new float[] { 53.0f, 18.0f, 52.0f };
            float[] byArr = new float[] { 20.0f, 52.0f, 49.0f };
            float[] brArr = new float[] { 3.0f, 2.6f, 2.2f };
            double[] offArr = new double[] { 0.0, 0.33, 0.66 };

            for (int i = 0; i < 3; i++)
            {
                double bp = (p + offArr[i]) % 1.0;
                int bAlpha = Math.Max(0, Math.Min(235, (int)(Math.Sin(bp * Math.PI) * 235)));
                if (bAlpha < 8) continue;
                float cx = bxArr[i] + (float)Math.Sin((bp + offArr[i]) * PelagicPhysics.Tau) * 2.0f;
                float cy = byArr[i] - (float)bp * 14.0f;
                float r = brArr[i];
                using (SolidBrush bb = new SolidBrush(Color.FromArgb(bAlpha * 2 / 3, Theme.SkyCyan)))
                    g.FillEllipse(bb, cx - r, cy - r, r * 2, r * 2);
                using (Pen bpPen = new Pen(Color.FromArgb(bAlpha, Theme.BioIce), 0.7f))
                    g.DrawEllipse(bpPen, cx - r, cy - r, r * 2, r * 2);
                using (SolidBrush gl = new SolidBrush(Color.FromArgb(bAlpha, Color.White)))
                    g.FillEllipse(gl, cx - r * 0.55f, cy - r * 0.55f, r * 0.65f, r * 0.65f);
            }

            // 2. CENTERED 3D Liquid-Glass Checkmark Bubble at Manta's dorsal core (31, 31)!
            GraphicsState gs = g.Save();
            float bubLift = (float)Math.Sin(a) * 1.1f;
            float bubScale = 1.0f + (float)Math.Sin(a) * 0.045f;
            g.TranslateTransform(31.0f, 31.0f + bubLift);
            g.ScaleTransform(bubScale, bubScale);

            // Soft dark optical cushion underneath bubble so white checkmark pops cleanly over glowing spine
            for (int si = 3; si >= 1; si--)
            {
                float cr = 12.2f + si * 1.6f;
                using (SolidBrush cb = new SolidBrush(Color.FromArgb(32 * (4 - si), 1, 5, 20)))
                    g.FillEllipse(cb, -cr + 1.2f, -cr + 2.2f, cr * 2, cr * 2);
            }

            // Spherical 3D Liquid-Glass Bubble Shell (r = 13.0)
            RectangleF shellRect = new RectangleF(-13.0f, -13.0f, 26.0f, 26.0f);
            using (LinearGradientBrush sFill = new LinearGradientBrush(
                new PointF(-13, -13), new PointF(13, 13),
                Color.FromArgb(228, 0x0D, 0x3B, 0x56),
                Color.FromArgb(232, 0x1E, 0x3A, 0x8A)))
            {
                ColorBlend scb = new ColorBlend();
                scb.Positions = new float[] { 0.0f, 0.52f, 1.0f };
                scb.Colors = new Color[] {
                    Color.FromArgb(228, 0x0D, 0x3B, 0x56),
                    Color.FromArgb(204, 0x08, 0x91, 0xB2),
                    Color.FromArgb(232, 0x1E, 0x3A, 0x8A)
                };
                sFill.InterpolationColors = scb;
                g.FillEllipse(sFill, shellRect);
            }

            using (LinearGradientBrush sRim = new LinearGradientBrush(
                new PointF(-13, -13), new PointF(13, 13),
                Color.FromArgb(250, Color.White),
                Color.FromArgb(225, Theme.SurfacedAqua)))
            using (Pen rimP = new Pen(sRim, 1.45f))
            {
                g.DrawEllipse(rimP, shellRect);
            }

            // Inner meniscus ring
            using (Pen innerP = new Pen(Color.FromArgb(95, Theme.SkyCyan), 0.85f))
            {
                g.DrawEllipse(innerP, -10.4f, -10.4f, 20.8f, 20.8f);
            }

            // Top-left curved bubble dome highlight
            GraphicsState gsHi = g.Save();
            g.TranslateTransform(-4.2f, -5.2f);
            g.RotateTransform(-36.0f);
            using (SolidBrush hb = new SolidBrush(Color.FromArgb(182, Color.White)))
            {
                g.FillEllipse(hb, -5.5f, -2.4f, 11.0f, 4.8f);
            }
            g.Restore(gsHi);

            // Crisp Bioluminescent Checkmark centered inside bubble
            PointF[] chk = new PointF[] {
                new PointF(-4.8f, 0.5f),
                new PointF(-1.3f, 4.0f),
                new PointF(5.2f, -3.5f)
            };
            using (Pen cGlow = new Pen(Color.FromArgb(92, Theme.BioCyan), 4.4f))
            {
                cGlow.StartCap = LineCap.Round; cGlow.EndCap = LineCap.Round; cGlow.LineJoin = LineJoin.Round;
                g.DrawLines(cGlow, chk);
            }
            using (Pen cCore = new Pen(Color.White, 2.4f))
            {
                cCore.StartCap = LineCap.Round; cCore.EndCap = LineCap.Round; cCore.LineJoin = LineJoin.Round;
                g.DrawLines(cCore, chk);
            }

            g.Restore(gs);
        }

        private static void DrawPrismShadow(Graphics g, RectangleF rect, float radius)
        {
            // Refined natural Windows 11 Flyout elevation shadow (subtle & smooth, not harsh!)
            int layers = 6;
            for (int i = layers; i >= 1; i--)
            {
                float spread = i * 2.5f;
                float offsetY = i * 1.6f;
                int alpha = (int)(12 * (layers + 1 - i) / 1.5f);
                RectangleF sr = new RectangleF(rect.X - spread, rect.Y - spread * 0.45f + offsetY, rect.Width + spread * 2.0f, rect.Height + spread * 1.45f);
                using (GraphicsPath sp = FreediveOverlayWindow.RoundedRect(sr, radius + spread * 0.8f))
                using (SolidBrush sb = new SolidBrush(Color.FromArgb(Math.Max(2, Math.Min(48, alpha)), 1, 4, 14)))
                {
                    g.FillPath(sb, sp);
                }
            }
        }

        private static byte[] ExtractClampedPatch(Bitmap src, int x0, int y0, int w, int h)
        {
            int sw = src.Width;
            int sh = src.Height;
            byte[] dst = new byte[w * h * 4];
            BitmapData sbd = src.LockBits(new Rectangle(0, 0, sw, sh), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                byte* pSrc = (byte*)sbd.Scan0;
                int sStride = sbd.Stride;
                fixed (byte* pDst = dst)
                {
                    for (int y = 0; y < h; y++)
                    {
                        int sy = y0 + y;
                        if (sy < 0) sy = 0; else if (sy >= sh) sy = sh - 1;
                        byte* sRow = pSrc + sy * sStride;
                        byte* dRow = pDst + y * w * 4;
                        for (int x = 0; x < w; x++)
                        {
                            int sx = x0 + x;
                            if (sx < 0) sx = 0; else if (sx >= sw) sx = sw - 1;
                            *(uint*)(dRow + x * 4) = *(uint*)(sRow + sx * 4);
                        }
                    }
                }
            }
            finally
            {
                src.UnlockBits(sbd);
            }
            return dst;
        }

        public static void GaussianBlur3Pass(byte[] buf, int w, int h, int radius)
        {
            if (radius <= 0 || w < 3 || h < 3) return;
            int r = Math.Min(radius, Math.Min(w - 1, h - 1) / 2);
            if (r <= 0) return;
            byte[] tmp = new byte[buf.Length];
            fixed (byte* pA = buf)
            fixed (byte* pB = tmp)
            {
                for (int pass = 0; pass < 3; pass++)
                {
                    BoxBlurH(pA, pB, w, h, r);
                    BoxBlurV(pB, pA, w, h, r);
                }
            }
        }

        private static void BoxBlurH(byte* src, byte* dst, int w, int h, int r)
        {
            float inv = 1.0f / (r + r + 1);
            int rowBytes = w * 4;
            for (int y = 0; y < h; y++)
            {
                byte* sRow = src + y * rowBytes;
                byte* dRow = dst + y * rowBytes;
                int sumB = 0, sumG = 0, sumR = 0, sumA = 0;
                for (int i = -r; i <= r; i++)
                {
                    int ix = i < 0 ? 0 : (i >= w ? w - 1 : i);
                    byte* p = sRow + ix * 4;
                    sumB += p[0]; sumG += p[1]; sumR += p[2]; sumA += p[3];
                }
                for (int x = 0; x < w; x++)
                {
                    byte* d = dRow + x * 4;
                    d[0] = (byte)(sumB * inv);
                    d[1] = (byte)(sumG * inv);
                    d[2] = (byte)(sumR * inv);
                    d[3] = (byte)(sumA * inv);

                    int outIdx = x - r; if (outIdx < 0) outIdx = 0;
                    int inIdx = x + r + 1; if (inIdx >= w) inIdx = w - 1;
                    byte* pOut = sRow + outIdx * 4;
                    byte* pIn = sRow + inIdx * 4;
                    sumB += pIn[0] - pOut[0];
                    sumG += pIn[1] - pOut[1];
                    sumR += pIn[2] - pOut[2];
                    sumA += pIn[3] - pOut[3];
                }
            }
        }

        private static void BoxBlurV(byte* src, byte* dst, int w, int h, int r)
        {
            float inv = 1.0f / (r + r + 1);
            int stride = w * 4;
            for (int x = 0; x < w; x++)
            {
                int colOff = x * 4;
                int sumB = 0, sumG = 0, sumR = 0, sumA = 0;
                for (int i = -r; i <= r; i++)
                {
                    int iy = i < 0 ? 0 : (i >= h ? h - 1 : i);
                    byte* p = src + iy * stride + colOff;
                    sumB += p[0]; sumG += p[1]; sumR += p[2]; sumA += p[3];
                }
                for (int y = 0; y < h; y++)
                {
                    byte* d = dst + y * stride + colOff;
                    d[0] = (byte)(sumB * inv);
                    d[1] = (byte)(sumG * inv);
                    d[2] = (byte)(sumR * inv);
                    d[3] = (byte)(sumA * inv);

                    int outIdx = y - r; if (outIdx < 0) outIdx = 0;
                    int inIdx = y + r + 1; if (inIdx >= h) inIdx = h - 1;
                    byte* pOut = src + outIdx * stride + colOff;
                    byte* pIn = src + inIdx * stride + colOff;
                    sumB += pIn[0] - pOut[0];
                    sumG += pIn[1] - pOut[1];
                    sumR += pIn[2] - pOut[2];
                    sumA += pIn[3] - pOut[3];
                }
            }
        }

        private static float SampleChannelBilinear(byte* buf, int w, int h, float fx, float fy, int ch)
        {
            if (fx < 0) fx = 0; else if (fx > w - 1.001f) fx = w - 1.001f;
            if (fy < 0) fy = 0; else if (fy > h - 1.001f) fy = h - 1.001f;
            int x0 = (int)fx;
            int y0 = (int)fy;
            int x1 = x0 + 1 < w ? x0 + 1 : x0;
            int y1 = y0 + 1 < h ? y0 + 1 : y0;
            float tx = fx - x0;
            float ty = fy - y0;

            int row0 = y0 * w * 4;
            int row1 = y1 * w * 4;
            float c00 = buf[row0 + x0 * 4 + ch];
            float c10 = buf[row0 + x1 * 4 + ch];
            float c01 = buf[row1 + x0 * 4 + ch];
            float c11 = buf[row1 + x1 * 4 + ch];
            float top = c00 + (c10 - c00) * tx;
            float bot = c01 + (c11 - c01) * tx;
            return top + (bot - top) * ty;
        }

        private static float Lerp(float a, float b, float t) { return a + (b - a) * t; }

        private static int ClampByte(float v)
        {
            if (v <= 0.0f) return 0;
            if (v >= 255.0f) return 255;
            return (int)(v + 0.5f);
        }
    }
}
