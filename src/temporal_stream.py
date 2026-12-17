"""Event-Driven Visual Delta Verifier, Stroke Coverage Analyzer & HiDPI Visual Echo Renderer.

Module 1 (`temporal-stream-engine`) of Spacedive v0.6.0:
- `compute_temporal_diff`: `<6ms` pure-Pillow C RGB threshold (`>= 18`) difference analyzer,
  ROI delta %, `<= 120`-point `7x7` trajectory stroke coverage %, dropdown/popup detector,
  and actionable closed-loop AI self-correction guidance.
- `build_temporal_strip_jpeg`: `<12ms` side-by-side `[BEFORE | 4px divider | AFTER]` visual
  verification strip with `100px` frame-space coordinate grid, cyan diff bounding box, and
  semantic status banner (`[BEFORE]` / `[AFTER • Δ=...% • <verdict>]`).
- `build_canvas_grid_jpeg`: AI-only graph-paper spatial coordinate overlay (`step_px=100` in
  frame space) for `canvas.verify_canvas` without touching the user's screen.
- `build_menu_magnifier_jpeg`: `1:1` physical HiDPI toolbar/ribbon/popup magnifier with
  non-overlapping `#1..#N` badges and emerald `"★ ACTIVE"` highlight rings for `is_selected`.
"""

from __future__ import annotations

import base64
import ctypes
from io import BytesIO
import math
from pathlib import Path
import sys
import threading
from typing import Any, Sequence

from PIL import Image, ImageChops, ImageDraw, ImageFont, ImageStat, JpegImagePlugin  # noqa: F401

Image.preinit()


class _PowerThrottlingState(ctypes.Structure):
    _fields_ = [
        ("Version", ctypes.c_uint32),
        ("ControlMask", ctypes.c_uint32),
        ("StateMask", ctypes.c_uint32),
    ]


_QOS_TLS = threading.local()
_PROC_QOS_DONE = False


def _ensure_high_qos() -> None:
    """Opt active visual-diff compute out of Windows 11 LP-E EcoQoS core throttling (0% idle impact)."""
    global _PROC_QOS_DONE
    if getattr(_QOS_TLS, "done", False):
        return
    _QOS_TLS.done = True
    if sys.platform != "win32":
        return
    try:
        k32 = ctypes.windll.kernel32
        state = _PowerThrottlingState(1, 1, 0)
        if not _PROC_QOS_DONE:
            _PROC_QOS_DONE = True
            k32.SetProcessInformation(k32.GetCurrentProcess(), 4, ctypes.byref(state), ctypes.sizeof(state))
        k32.SetThreadInformation(k32.GetCurrentThread(), 4, ctypes.byref(state), ctypes.sizeof(state))
    except Exception:
        pass

# Precomputed C lookup tables for `max(|dR|, |dG|, |dB|) >= 18` binary mask extraction
_DIFF_THRESHOLD = 18
_LUT_THRESH_18_RGB: list[int] = ([0] * _DIFF_THRESHOLD + [255] * (256 - _DIFF_THRESHOLD)) * 3
_LUT_NONZERO_L: list[int] = [0] + [255] * 255

_FONT_LOCK = threading.Lock()
_FONT_CACHE: dict[tuple[int, bool], Any] = {}

# Pre-warm libjpeg-turbo encoder once at import so the very first call stays `<6-12ms`
try:
    _warm_buf = BytesIO()
    Image.new("RGB", (8, 8), (0, 0, 0)).save(_warm_buf, format="JPEG", quality=84, optimize=False)
    del _warm_buf
except Exception:
    pass


def _get_font(size: int = 12, bold: bool = True) -> Any:
    """Load crisp Windows 11 Segoe UI / Consolas TrueType font with thread-safe caching."""
    key = (int(size), bool(bold))
    cached = _FONT_CACHE.get(key)
    if cached is not None:
        return cached
    with _FONT_LOCK:
        cached = _FONT_CACHE.get(key)
        if cached is not None:
            return cached
        candidates = (
            ("C:/Windows/Fonts/segoeuib.ttf", "C:/Windows/Fonts/consolab.ttf", "C:/Windows/Fonts/arialbd.ttf")
            if bold
            else ("C:/Windows/Fonts/segoeui.ttf", "C:/Windows/Fonts/consola.ttf", "C:/Windows/Fonts/arial.ttf")
        )
        font_obj: Any = None
        for fp in candidates:
            if Path(fp).is_file():
                try:
                    font_obj = ImageFont.truetype(fp, int(size))
                    break
                except Exception:
                    continue
        if font_obj is None:
            try:
                font_obj = ImageFont.load_default(size=int(size))
            except TypeError:
                font_obj = ImageFont.load_default()
        _FONT_CACHE[key] = font_obj
        return font_obj


def _measure_text(draw: ImageDraw.ImageDraw, text: str, font: Any) -> tuple[int, int]:
    try:
        l, t, r, b = draw.textbbox((0, 0), text, font=font)
        return max(1, int(r - l)), max(1, int(b - t))
    except Exception:
        return max(1, len(text) * 7), 12


def _encode_jpeg_b64(img: Image.Image, quality: int) -> str:
    if img.mode != "RGB":
        img = img.convert("RGB")
    q = max(50, min(95, int(quality)))
    buf = BytesIO()
    img.save(buf, format="JPEG", quality=q, optimize=False)
    return base64.b64encode(buf.getvalue()).decode("ascii")


def _fit_size(width: int, height: int, max_edge: int) -> tuple[int, int]:
    if max_edge <= 0:
        return width, height
    long_edge = max(width, height)
    if long_edge <= max_edge:
        return width, height
    scale = max_edge / float(long_edge)
    return max(1, round(width * scale)), max(1, round(height * scale))


def _unpack_roi(
    roi: Sequence[int | float] | None,
    fw: int,
    fh: int,
) -> tuple[int, int, int, int] | None:
    if roi is None or len(roi) < 4:
        return None
    try:
        rx = int(round(float(roi[0])))
        ry = int(round(float(roi[1])))
        rw = int(round(float(roi[2])))
        rh = int(round(float(roi[3])))
    except Exception:
        return None
    if rw <= 0 or rh <= 0:
        return None
    x1 = max(0, min(fw - 1, rx))
    y1 = max(0, min(fh - 1, ry))
    x2 = max(x1 + 1, min(fw, rx + rw))
    y2 = max(y1 + 1, min(fh, ry + rh))
    return x1, y1, x2 - x1, y2 - y1


def _resample_trajectory_points(
    raw_points: Sequence[Any],
    max_samples: int = 120,
) -> list[tuple[float, float]]:
    """Sample `<= 120` evenly spaced points along a 2D polyline trajectory.
    Supports:
    1. Flat point list: `[(x0, y0), (x1, y1), ...]`
    2. `None`-separated multi-subpath list: `[(x0, y0), (x1, y1), None, (x2, y2), (x3, y3)]`
    3. Nested `parse_canvas_strokes` list-of-strokes: `[[(x0, y0), (x1, y1)], [(x2, y2), (x3, y3)]]`
    without interpolating across pen-up jumps between subpaths."""
    subpaths: list[list[tuple[float, float]]] = []
    cur: list[tuple[float, float]] = []

    def _consume_item(pt: Any) -> None:
        nonlocal cur
        if pt is None:
            if cur:
                subpaths.append(cur)
                cur = []
            return
        if isinstance(pt, (tuple, list)) and len(pt) > 0:
            # Check if `pt` is itself a nested stroke list `[(x, y), ...]`
            first = pt[0]
            if isinstance(first, (tuple, list)):
                if cur:
                    subpaths.append(cur)
                    cur = []
                nested_sp: list[tuple[float, float]] = []
                for sub_pt in pt:
                    if isinstance(sub_pt, (tuple, list)) and len(sub_pt) >= 2:
                        try:
                            sx_f, sy_f = float(sub_pt[0]), float(sub_pt[1])
                            if math.isfinite(sx_f) and math.isfinite(sy_f):
                                nested_sp.append((sx_f, sy_f))
                        except Exception:
                            continue
                if nested_sp:
                    subpaths.append(nested_sp)
                return
            if len(pt) >= 2:
                try:
                    px, py = float(pt[0]), float(pt[1])
                    if math.isfinite(px) and math.isfinite(py):
                        if len(pt) >= 3 and pt[2] is False and cur:
                            subpaths.append(cur)
                            cur = [(px, py)]
                        else:
                            cur.append((px, py))
                except Exception:
                    return

    for item in raw_points:
        _consume_item(item)
    if cur:
        subpaths.append(cur)
    if not subpaths:
        return []

    # Build segments `(x0, y0, x1, y1, seg_len)` across all continuous subpaths
    segments: list[tuple[float, float, float, float, float]] = []
    singletons: list[tuple[float, float]] = []
    total_len = 0.0
    for sp in subpaths:
        if len(sp) == 1:
            singletons.append(sp[0])
            continue
        has_nonzero = False
        for i in range(len(sp) - 1):
            x0, y0 = sp[i]
            x1, y1 = sp[i + 1]
            slen = math.hypot(x1 - x0, y1 - y0)
            if slen > 1e-6:
                segments.append((x0, y0, x1, y1, slen))
                total_len += slen
                has_nonzero = True
        if not has_nonzero:
            singletons.append(sp[0])

    if not segments:
        return singletons[:max_samples]

    budget = max(2, min(int(max_samples) - len(singletons), int(round(total_len / 4.0)) + 1))
    budget = max(2, min(int(max_samples), budget))

    sampled: list[tuple[float, float]] = list(singletons[: max(0, int(max_samples) - budget)])
    step = total_len / float(budget - 1) if budget > 1 else total_len

    seg_idx = 0
    seg_acc = 0.0
    num_segs = len(segments)

    for s_i in range(budget):
        target_d = min(total_len, s_i * step)
        while seg_idx < num_segs - 1 and (seg_acc + segments[seg_idx][4]) < target_d - 1e-9:
            seg_acc += segments[seg_idx][4]
            seg_idx += 1
        x0, y0, x1, y1, slen = segments[seg_idx]
        t = 0.0 if slen <= 1e-9 else max(0.0, min(1.0, (target_d - seg_acc) / slen))
        sampled.append((x0 + (x1 - x0) * t, y0 + (y1 - y0) * t))

    return sampled[:max_samples]


def compute_temporal_diff(
    before_rgb: Image.Image,
    after_rgb: Image.Image,
    roi_frame: tuple[int, int, int, int] | None = None,
    stroke_points_frame: list[tuple[float, float]] | None = None,
) -> dict[str, Any]:
    """Compute `<6ms` pure-Pillow C visual delta, ROI change %, `7x7` trajectory stroke coverage %,
    dropdown/popup candidate detection, verdict, and actionable 1-sentence AI guidance."""
    _ensure_high_qos()
    if before_rgb.mode != "RGB":
        before_rgb = before_rgb.convert("RGB")
    if after_rgb.mode != "RGB":
        after_rgb = after_rgb.convert("RGB")
    fw, fh = before_rgb.size
    if after_rgb.size != (fw, fh):
        after_rgb = after_rgb.resize((fw, fh), Image.Resampling.NEAREST)

    total_px = max(1, fw * fh)
    diff_rgb = ImageChops.difference(before_rgb, after_rgb)
    nz_box = diff_rgb.getbbox()

    diff_bbox_frame: list[int] | None = None
    mask_sub: Image.Image | None = None
    bx1 = by1 = bx2 = by2 = 0
    changed_px = 0.0

    if nz_box is not None:
        nx1, ny1, nx2, ny2 = nz_box
        nz_area = (nx2 - nx1) * (ny2 - ny1)
        if nz_area <= int(total_px * 0.72):
            thresh_sub = diff_rgb.crop(nz_box).point(_LUT_THRESH_18_RGB)
            sb = thresh_sub.getbbox()
            if sb is not None:
                bx1 = nx1 + sb[0]
                by1 = ny1 + sb[1]
                bx2 = nx1 + sb[2]
                by2 = ny1 + sb[3]
                diff_bbox_frame = [bx1, by1, bx2 - bx1, by2 - by1]
                mask_sub = thresh_sub.crop(sb).convert("L").point(_LUT_NONZERO_L)
                changed_px = float(ImageStat.Stat(mask_sub).sum[0]) / 255.0
        else:
            thresh_full = diff_rgb.point(_LUT_THRESH_18_RGB)
            sb = thresh_full.getbbox()
            if sb is not None:
                bx1, by1, bx2, by2 = sb
                diff_bbox_frame = [bx1, by1, bx2 - bx1, by2 - by1]
                mask_sub = thresh_full.crop(sb).convert("L").point(_LUT_NONZERO_L)
                changed_px = float(ImageStat.Stat(mask_sub).sum[0]) / 255.0

    changed_pct = round(min(100.0, (changed_px * 100.0) / float(total_px)), 4)

    norm_roi = _unpack_roi(roi_frame, fw, fh)
    if norm_roi is None:
        roi_changed_pct = changed_pct
    else:
        rx, ry, rw, rh = norm_roi
        pad = 28
        ex1 = max(0, rx - pad)
        ey1 = max(0, ry - pad)
        ex2 = min(fw, rx + rw + pad)
        ey2 = min(fh, ry + rh + pad)
        roi_area = max(1, (ex2 - ex1) * (ey2 - ey1))
        if mask_sub is None:
            roi_changed_pct = 0.0
        else:
            ix1 = max(ex1, bx1)
            iy1 = max(ey1, by1)
            ix2 = min(ex2, bx2)
            iy2 = min(ey2, by2)
            if ix2 <= ix1 or iy2 <= iy1:
                roi_changed_pct = 0.0
            else:
                roi_crop = mask_sub.crop((ix1 - bx1, iy1 - by1, ix2 - bx1, iy2 - by1))
                roi_px = float(ImageStat.Stat(roi_crop).sum[0]) / 255.0
                roi_changed_pct = round(min(100.0, (roi_px * 100.0) / float(roi_area)), 4)

    stroke_coverage_pct: float | None = None
    if stroke_points_frame is not None:
        sampled_pts = _resample_trajectory_points(stroke_points_frame, max_samples=120)
        if not sampled_pts:
            stroke_coverage_pct = 0.0
        elif mask_sub is None:
            stroke_coverage_pct = 0.0
        else:
            mw = bx2 - bx1
            mh = by2 - by1
            raw_mask = mask_sub.tobytes()
            hits = 0
            for px, py in sampled_pts:
                cx = int(round(px))
                cy = int(round(py))
                # 7x7 neighborhood [cx - 3 .. cx + 3, cy - 3 .. cy + 3] in frame coordinates
                qx1 = max(bx1, cx - 3) - bx1
                qy1 = max(by1, cy - 3) - by1
                qx2 = min(bx2, cx + 4) - bx1
                qy2 = min(by2, cy + 4) - by1
                if qx2 <= qx1 or qy2 <= qy1:
                    continue
                found = False
                for row_y in range(qy1, qy2):
                    if row_y >= mh:
                        break
                    off = row_y * mw
                    if any(raw_mask[off + qx1 : off + min(mw, qx2)]):
                        found = True
                        break
                if found:
                    hits += 1
            stroke_coverage_pct = round((hits * 100.0) / float(len(sampled_pts)), 2)

    popup_candidate = False
    if diff_bbox_frame is not None:
        bw_box, bh_box = diff_bbox_frame[2], diff_bbox_frame[3]
        if bw_box >= 60 and bh_box >= 28:
            box_fill_pct = (changed_px * 100.0) / float(max(1, bw_box * bh_box))
            if box_fill_pct >= 18.0:
                popup_candidate = True

    if roi_changed_pct < 0.08 or (stroke_coverage_pct is not None and stroke_coverage_pct < 6.0):
        verdict = "no_visual_change_warning"
    elif stroke_coverage_pct is not None and 6.0 <= stroke_coverage_pct < 35.0:
        verdict = "stroke_partial_warning"
    elif popup_candidate and stroke_points_frame is None:
        verdict = "popup_or_menu_opened"
    else:
        verdict = "verified_visual_change"

    if verdict == "no_visual_change_warning":
        if stroke_coverage_pct is not None:
            guidance = (
                f"WARNING: {roi_changed_pct:.2f}% pixel change in target area ({stroke_coverage_pct:.1f}% stroke coverage) "
                "— stroke produced no visible mark (check active tool, brush color, or window focus via inspect_menu first)."
            )
        else:
            guidance = (
                f"WARNING: {roi_changed_pct:.2f}% pixel change in target area — click/action produced no visible change "
                "(check active tool, window focus, or call inspect_menu first)."
            )
    elif verdict == "stroke_partial_warning":
        guidance = (
            f"WARNING: Partial stroke rendered ({stroke_coverage_pct:.1f}% path coverage inside {diff_bbox_frame}); "
            "inspect AFTER panel, press Ctrl+Z if clipped or misplaced, and redraw inside canvas bounds."
        )
    elif verdict == "popup_or_menu_opened":
        guidance = (
            f"Dropdown/popup container opened at {diff_bbox_frame} ({roi_changed_pct:.1f}% delta); "
            "read options in AFTER panel or call canvas.inspect_menu(target='popup') to select accurately."
        )
    else:
        if stroke_coverage_pct is not None:
            guidance = (
                f"Verified: stroke rendered across {stroke_coverage_pct:.1f}% of path inside {diff_bbox_frame}. "
                "Visually check shape proportions in AFTER panel; press Ctrl+Z if crooked."
            )
        else:
            guidance = (
                f"Verified: {roi_changed_pct:.2f}% visual change inside {diff_bbox_frame}. "
                "Inspect AFTER panel coordinate grid for follow-up placement."
            )

    return {
        "changed_pct": changed_pct,
        "roi_changed_pct": roi_changed_pct,
        "diff_bbox_frame": diff_bbox_frame,
        "stroke_coverage_pct": stroke_coverage_pct,
        "popup_candidate": popup_candidate,
        "popup_opened": bool(popup_candidate and stroke_points_frame is None),
        "verdict": verdict,
        "guidance": guidance,
    }


def _compute_context_crop_window(
    fw: int,
    fh: int,
    roi_frame: tuple[int, int, int, int] | None,
    diff_bbox: Sequence[int] | None,
    pad_px: int = 90,
    min_w: int = 520,
    min_h: int = 380,
) -> tuple[int, int, int, int]:
    """Compute clamped `(wx1, wy1, wx2, wy2)` context window around `roi_frame` (or `diff_bbox`)."""
    norm_roi = _unpack_roi(roi_frame, fw, fh)
    norm_diff = _unpack_roi(diff_bbox, fw, fh)

    if norm_roi is None and norm_diff is None:
        return 0, 0, fw, fh

    if norm_roi is not None and norm_diff is not None:
        rx, ry, rw, rh = norm_roi
        dx, dy, dw, dh = norm_diff
        # Union diff_bbox when it is near the target ROI (e.g. an opened dropdown or stroke extension)
        near_margin = 240
        near = not (
            dx + dw < rx - near_margin
            or dx > rx + rw + near_margin
            or dy + dh < ry - near_margin
            or dy > ry + rh + near_margin
        )
        if near and (dw * dh) <= int(fw * fh * 0.65):
            ux1 = min(rx, dx)
            uy1 = min(ry, dy)
            ux2 = max(rx + rw, dx + dw)
            uy2 = max(ry + rh, dy + dh)
            bx, by, bw, bh = ux1, uy1, ux2 - ux1, uy2 - uy1
        else:
            bx, by, bw, bh = rx, ry, rw, rh
    elif norm_roi is not None:
        bx, by, bw, bh = norm_roi
    else:
        assert norm_diff is not None
        bx, by, bw, bh = norm_diff

    wx1 = bx - pad_px
    wy1 = by - pad_px
    wx2 = bx + bw + pad_px
    wy2 = by + bh + pad_px

    eff_min_w = min(fw, min_w)
    eff_min_h = min(fh, min_h)

    if (wx2 - wx1) < eff_min_w:
        cx = (wx1 + wx2) // 2
        wx1 = cx - eff_min_w // 2
        wx2 = wx1 + eff_min_w
    if (wy2 - wy1) < eff_min_h:
        cy = (wy1 + wy2) // 2
        wy1 = cy - eff_min_h // 2
        wy2 = wy1 + eff_min_h

    if wx1 < 0:
        wx2 = min(fw, wx2 - wx1)
        wx1 = 0
    if wx2 > fw:
        wx1 = max(0, wx1 - (wx2 - fw))
        wx2 = fw

    if wy1 < 0:
        wy2 = min(fh, wy2 - wy1)
        wy1 = 0
    if wy2 > fh:
        wy1 = max(0, wy1 - (wy2 - fh))
        wy2 = fh

    return max(0, wx1), max(0, wy1), min(fw, max(wx1 + 1, wx2)), min(fh, max(wy1 + 1, wy2))


def _draw_frame_coordinate_grid_on_panel(
    panel_rgb: Image.Image,
    origin_fx: int,
    origin_fy: int,
    crop_fw: int,
    crop_fh: int,
    step_px: int = 100,
    top_banner_offset_y: int = 24,
) -> tuple[list[int], list[int]]:
    """Stamp a subtle, semi-transparent frame-coordinate grid (`X=400`, `Y=300`) in-place on `panel_rgb`."""
    pw, ph = panel_rgb.size
    if pw < 16 or ph < 16 or crop_fw <= 0 or crop_fh <= 0:
        return [], []

    scale_x = pw / float(crop_fw)
    scale_y = ph / float(crop_fh)
    dr = ImageDraw.Draw(panel_rgb, "RGBA")
    font = _get_font(size=10, bold=True)

    eff_step = max(20, int(step_px))
    # Dual-line subtle blueprint stroke visible on both bright white Paint and dark IDEs
    grid_primary = (14, 165, 233, 76)
    grid_shadow = (15, 23, 42, 42)
    label_bg = (15, 23, 42, 204)
    label_border = (56, 189, 248, 150)
    label_fg = (224, 242, 254, 255)

    x_ticks: list[int] = []
    first_fx = ((origin_fx + eff_step - 1) // eff_step) * eff_step
    fx = first_fx
    end_fx = origin_fx + crop_fw
    last_label_right = -999
    while fx < end_fx:
        px = int(round((fx - origin_fx) * scale_x))
        if 1 <= px < pw - 1:
            x_ticks.append(fx)
            dr.line([(px, 0), (px, ph - 1)], fill=grid_primary, width=1)
            if px + 1 < pw:
                dr.line([(px + 1, 0), (px + 1, ph - 1)], fill=grid_shadow, width=1)

            lbl = f"X={fx}"
            tw, th = _measure_text(dr, lbl, font)
            lx = max(2, min(pw - tw - 6, px - tw // 2))
            ly = max(2, top_banner_offset_y)
            if lx >= last_label_right + 3 and ly + th + 4 < ph:
                dr.rectangle([lx, ly, lx + tw + 4, ly + th + 2], fill=label_bg, outline=label_border, width=1)
                dr.text((lx + 2, ly + 1), lbl, fill=label_fg, font=font)
                last_label_right = lx + tw + 4
        fx += eff_step

    y_ticks: list[int] = []
    first_fy = ((origin_fy + eff_step - 1) // eff_step) * eff_step
    fy = first_fy
    end_fy = origin_fy + crop_fh
    last_label_bottom = top_banner_offset_y + 14
    while fy < end_fy:
        py = int(round((fy - origin_fy) * scale_y))
        if 1 <= py < ph - 1:
            y_ticks.append(fy)
            dr.line([(0, py), (pw - 1, py)], fill=grid_primary, width=1)
            if py + 1 < ph:
                dr.line([(0, py + 1), (pw - 1, py + 1)], fill=grid_shadow, width=1)

            lbl = f"Y={fy}"
            tw, th = _measure_text(dr, lbl, font)
            lx = 3
            ly = max(2, min(ph - th - 4, py - (th + 2) // 2))
            if ly >= last_label_bottom + 2 and lx + tw + 5 < pw:
                dr.rectangle([lx, ly, lx + tw + 4, ly + th + 2], fill=label_bg, outline=label_border, width=1)
                dr.text((lx + 2, ly + 1), lbl, fill=label_fg, font=font)
                last_label_bottom = ly + th + 2
        fy += eff_step

    return x_ticks, y_ticks


def _draw_dashed_cyan_rect(
    dr: ImageDraw.ImageDraw,
    x1: int,
    y1: int,
    x2: int,
    y2: int,
    dash: int = 7,
    gap: int = 4,
) -> None:
    """Draw a high-contrast dashed cyan bounding box with solid corner brackets."""
    if x2 <= x1 or y2 <= y1:
        return
    halo = (8, 22, 38, 185)
    cyan = (34, 211, 238, 250)
    dr.rectangle([x1, y1, x2, y2], outline=halo, width=1)

    step = max(4, dash + gap)
    for sx in range(x1, x2 + 1, step):
        ex = min(x2, sx + dash)
        dr.line([(sx, y1), (ex, y1)], fill=cyan, width=1)
        dr.line([(sx, y2), (ex, y2)], fill=cyan, width=1)
    for sy in range(y1, y2 + 1, step):
        ey = min(y2, sy + dash)
        dr.line([(x1, sy), (x1, ey)], fill=cyan, width=1)
        dr.line([(x2, sy), (x2, ey)], fill=cyan, width=1)

    # Crisp 6px corner ticks for instant visual lock
    c_len = min(8, max(3, min(x2 - x1, y2 - y1) // 4))
    for cx, cy, dx, dy in (
        (x1, y1, 1, 1),
        (x2, y1, -1, 1),
        (x1, y2, 1, -1),
        (x2, y2, -1, -1),
    ):
        dr.line([(cx, cy), (cx + dx * c_len, cy)], fill=cyan, width=2)
        dr.line([(cx, cy), (cx, cy + dy * c_len)], fill=cyan, width=2)


def _draw_header_pill(
    panel_rgb: Image.Image,
    text: str,
    bg_rgba: tuple[int, int, int, int],
    border_rgba: tuple[int, int, int, int],
    fg_rgba: tuple[int, int, int, int],
    x: int = 6,
    y: int = 4,
) -> int:
    """Stamp a compact top header banner pill and return its bottom Y offset."""
    dr = ImageDraw.Draw(panel_rgb, "RGBA")
    font = _get_font(size=11, bold=True)
    max_chars = max(14, (panel_rgb.width - 20) // 6)
    disp_text = text if len(text) <= max_chars else (text[: max_chars - 1] + "…")
    tw, th = _measure_text(dr, disp_text, font)
    x2 = min(panel_rgb.width - 2, x + tw + 10)
    y2 = min(panel_rgb.height - 2, y + th + 6)
    dr.rectangle([x, y, x2, y2], fill=bg_rgba, outline=border_rgba, width=1)
    dr.text((x + 5, y + 2), disp_text, fill=fg_rgba, font=font)
    return y2 + 3


def build_temporal_strip_jpeg(
    before_rgb: Image.Image,
    after_rgb: Image.Image,
    roi_frame: tuple[int, int, int, int] | None = None,
    diff_info: dict[str, Any] | None = None,
    show_grid: bool = True,
    max_panel_edge: int = 760,
    jpeg_quality: int = 84,
) -> tuple[str, dict[str, Any]]:
    """Build `<12ms` horizontal `[BEFORE | 4px divider | AFTER]` visual echo JPEG (`base64`)
    with `100px` frame-coordinate reference grid, cyan `diff_bbox_frame`, and verdict pill."""
    _ensure_high_qos()
    if before_rgb.mode != "RGB":
        before_rgb = before_rgb.convert("RGB")
    if after_rgb.mode != "RGB":
        after_rgb = after_rgb.convert("RGB")
    fw, fh = before_rgb.size
    if after_rgb.size != (fw, fh):
        after_rgb = after_rgb.resize((fw, fh), Image.Resampling.NEAREST)

    info = diff_info if diff_info is not None else compute_temporal_diff(before_rgb, after_rgb, roi_frame=roi_frame)
    diff_bbox = info.get("diff_bbox_frame")

    wx1, wy1, wx2, wy2 = _compute_context_crop_window(
        fw,
        fh,
        roi_frame=roi_frame,
        diff_bbox=diff_bbox,
        pad_px=90,
        min_w=520,
        min_h=380,
    )
    crop_w = wx2 - wx1
    crop_h = wy2 - wy1

    before_crop = before_rgb.crop((wx1, wy1, wx2, wy2))
    after_crop = after_rgb.crop((wx1, wy1, wx2, wy2))

    pw, ph = _fit_size(crop_w, crop_h, int(max_panel_edge) if max_panel_edge else 760)
    if (pw, ph) != (crop_w, crop_h):
        # Fast resampling: NEAREST for large full-frame crops keeps total latency well under 12ms
        resample = Image.Resampling.NEAREST if (crop_w * crop_h) > 850_000 else Image.Resampling.BILINEAR
        before_panel = before_crop.resize((pw, ph), resample)
        after_panel = after_crop.resize((pw, ph), resample)
    else:
        before_panel = before_crop
        after_panel = after_crop

    scale_x = pw / float(max(1, crop_w))
    scale_y = ph / float(max(1, crop_h))

    # Left panel header: [BEFORE] (dark slate pill)
    _draw_header_pill(
        before_panel,
        "[BEFORE]",
        bg_rgba=(15, 23, 42, 230),
        border_rgba=(100, 116, 139, 235),
        fg_rgba=(241, 245, 249, 255),
        x=6,
        y=4,
    )

    # Right panel header style determined by verdict
    verdict = str(info.get("verdict") or "verified_visual_change")
    delta_pct = float(info.get("roi_changed_pct", info.get("changed_pct", 0.0)) or 0.0)
    stroke_cov = info.get("stroke_coverage_pct")
    if stroke_cov is not None:
        after_label = f"[AFTER • Δ={delta_pct:.2f}% • cov={float(stroke_cov):.0f}% • {verdict}]"
    else:
        after_label = f"[AFTER • Δ={delta_pct:.2f}% • {verdict}]"

    if verdict == "no_visual_change_warning":
        pill_bg = (127, 29, 29, 236)
        pill_border = (248, 113, 113, 255)
        pill_fg = (254, 242, 242, 255)
    elif verdict == "stroke_partial_warning":
        pill_bg = (120, 53, 15, 236)
        pill_border = (251, 191, 36, 255)
        pill_fg = (254, 243, 199, 255)
    else:
        pill_bg = (6, 78, 59, 234)
        pill_border = (16, 185, 129, 255)
        pill_fg = (236, 253, 245, 255)

    # 1. Optional coordinate grid on AFTER panel ONLY (before header pill so header stays crisp on top)
    x_ticks: list[int] = []
    y_ticks: list[int] = []
    if show_grid:
        x_ticks, y_ticks = _draw_frame_coordinate_grid_on_panel(
            after_panel,
            origin_fx=wx1,
            origin_fy=wy1,
            crop_fw=crop_w,
            crop_fh=crop_h,
            step_px=100,
            top_banner_offset_y=25,
        )

    # 2. Cyan bounding box around diff_bbox_frame on AFTER panel ONLY
    if isinstance(diff_bbox, (list, tuple)) and len(diff_bbox) >= 4:
        dbx, dby, dbw, dbh = int(diff_bbox[0]), int(diff_bbox[1]), int(diff_bbox[2]), int(diff_bbox[3])
        px1 = max(0, min(pw - 1, int(round((dbx - wx1) * scale_x))))
        py1 = max(0, min(ph - 1, int(round((dby - wy1) * scale_y))))
        px2 = max(px1 + 1, min(pw - 1, int(round((dbx + dbw - wx1) * scale_x))))
        py2 = max(py1 + 1, min(ph - 1, int(round((dby + dbh - wy1) * scale_y))))
        after_dr = ImageDraw.Draw(after_panel, "RGBA")
        _draw_dashed_cyan_rect(after_dr, px1, py1, px2, py2)

    # 3. Crisp top verdict banner on AFTER panel
    _draw_header_pill(
        after_panel,
        after_label,
        bg_rgba=pill_bg,
        border_rgba=pill_border,
        fg_rgba=pill_fg,
        x=6,
        y=4,
    )

    divider_w = 4
    strip_w = pw * 2 + divider_w
    strip_img = Image.new("RGB", (strip_w, ph), (51, 65, 85))
    strip_img.paste(before_panel, (0, 0))
    strip_img.paste(after_panel, (pw + divider_w, 0))

    jpeg_b64 = _encode_jpeg_b64(strip_img, jpeg_quality)
    meta = {
        "frame_size": [fw, fh],
        "crop_frame": [wx1, wy1, crop_w, crop_h],
        "panel_size": [pw, ph],
        "strip_size": [strip_w, ph],
        "divider_px": divider_w,
        "after_panel_offset_x": pw + divider_w,
        "show_grid": bool(show_grid),
        "grid_step_frame_px": 100 if show_grid else 0,
        "x_ticks": x_ticks,
        "y_ticks": y_ticks,
        "verdict": verdict,
        "roi_changed_pct": delta_pct,
        "diff_bbox_frame": diff_bbox,
    }
    return jpeg_b64, meta


def build_canvas_grid_jpeg(
    frame_rgb: Image.Image,
    roi_frame: tuple[int, int, int, int] | None = None,
    step_px: int = 100,
    jpeg_quality: int = 86,
) -> tuple[str, dict[str, Any]]:
    """Stamp an AI-only graph-paper spatial coordinate grid (`step_px` in frame coordinates,
    labeled along top & left edges) over `roi_frame` (or full canvas) for `canvas.verify_canvas`."""
    if frame_rgb.mode != "RGB":
        frame_rgb = frame_rgb.convert("RGB")
    fw, fh = frame_rgb.size

    norm_roi = _unpack_roi(roi_frame, fw, fh)
    if norm_roi is not None:
        rx, ry, rw, rh = norm_roi
        wx1, wy1, wx2, wy2 = rx, ry, rx + rw, ry + rh
        canvas_img = frame_rgb.crop((wx1, wy1, wx2, wy2))
    else:
        wx1, wy1, wx2, wy2 = 0, 0, fw, fh
        canvas_img = frame_rgb.copy()

    cw = wx2 - wx1
    ch = wy2 - wy1
    eff_step = max(20, int(step_px) if step_px else 100)

    # Optional subtle half-step subdivisions when step_px >= 80 for graph-paper precision
    if eff_step >= 80:
        half_step = eff_step // 2
        dr_sub = ImageDraw.Draw(canvas_img, "RGBA")
        sub_col = (14, 165, 233, 34)
        fx_sub = ((wx1 + half_step - 1) // half_step) * half_step
        while fx_sub < wx2:
            if fx_sub % eff_step != 0:
                px = fx_sub - wx1
                if 0 < px < cw - 1:
                    dr_sub.line([(px, 0), (px, ch - 1)], fill=sub_col, width=1)
            fx_sub += half_step
        fy_sub = ((wy1 + half_step - 1) // half_step) * half_step
        while fy_sub < wy2:
            if fy_sub % eff_step != 0:
                py = fy_sub - wy1
                if 0 < py < ch - 1:
                    dr_sub.line([(0, py), (cw - 1, py)], fill=sub_col, width=1)
            fy_sub += half_step

    x_ticks, y_ticks = _draw_frame_coordinate_grid_on_panel(
        canvas_img,
        origin_fx=wx1,
        origin_fy=wy1,
        crop_fw=cw,
        crop_fh=ch,
        step_px=eff_step,
        top_banner_offset_y=24,
    )

    _draw_header_pill(
        canvas_img,
        f"[CANVAS GRID • step={eff_step}px • bounds=[{wx1},{wy1},{cw},{ch}]]",
        bg_rgba=(15, 23, 42, 224),
        border_rgba=(56, 189, 248, 230),
        fg_rgba=(224, 242, 254, 255),
        x=6,
        y=4,
    )

    jpeg_b64 = _encode_jpeg_b64(canvas_img, jpeg_quality)
    meta = {
        "frame_size": [fw, fh],
        "roi_frame": [wx1, wy1, cw, ch],
        "image_size": [canvas_img.width, canvas_img.height],
        "step_px": eff_step,
        "x_ticks": x_ticks,
        "y_ticks": y_ticks,
    }
    return jpeg_b64, meta


def _rect_intersection_area(
    a: tuple[int, int, int, int],
    b: tuple[int, int, int, int],
) -> int:
    ix1 = max(a[0], b[0])
    iy1 = max(a[1], b[1])
    ix2 = min(a[2], b[2])
    iy2 = min(a[3], b[3])
    if ix2 <= ix1 or iy2 <= iy1:
        return 0
    return (ix2 - ix1) * (iy2 - iy1)


def build_menu_magnifier_jpeg(
    native_rgb: Image.Image,
    origin_phys: tuple[int, int],
    items: list[dict[str, Any]],
    frame_scale: tuple[float, float],
    jpeg_quality: int = 88,
) -> tuple[str, list[dict[str, Any]]]:
    """Stamp high-contrast `#1..#N` badges + emerald `"★ ACTIVE"` selection rings on a `1:1`
    physical HiDPI toolbar/menu crop without obscuring icon artwork, and return
    `(jpeg_b64, enriched_items_with_frame_coords)`."""
    canvas = native_rgb.convert("RGB") if native_rgb.mode != "RGB" else native_rgb.copy()
    cw, ch = canvas.size
    ox_phys = int(round(float(origin_phys[0]))) if origin_phys and len(origin_phys) >= 2 else 0
    oy_phys = int(round(float(origin_phys[1]))) if origin_phys and len(origin_phys) >= 2 else 0

    sx = float(frame_scale[0]) if frame_scale and len(frame_scale) >= 1 and float(frame_scale[0]) > 0 else 1.0
    sy = float(frame_scale[1]) if frame_scale and len(frame_scale) >= 2 and float(frame_scale[1]) > 0 else sx
    disp_ox = float(frame_scale[2]) if frame_scale and len(frame_scale) >= 4 else 0.0
    disp_oy = float(frame_scale[3]) if frame_scale and len(frame_scale) >= 4 else 0.0

    dr = ImageDraw.Draw(canvas, "RGBA")
    font = _get_font(size=12, bold=True)

    # Pre-filter valid items overlapping the crop and compute protected central icon artwork cores
    parsed_entries: list[tuple[dict[str, Any], int, int, int, int, int, int]] = []
    icon_cores: list[tuple[int, int, int, int]] = []

    for raw_item in items or []:
        if not isinstance(raw_item, dict):
            continue
        raw_rect = raw_item.get("rect_phys")
        if raw_rect is None:
            raw_rect = raw_item.get("rect")
        if not isinstance(raw_rect, (list, tuple)) or len(raw_rect) < 4:
            continue
        try:
            rx = int(round(float(raw_rect[0])))
            ry = int(round(float(raw_rect[1])))
            rw = max(1, int(round(float(raw_rect[2]))))
            rh = max(1, int(round(float(raw_rect[3]))))
        except Exception:
            continue

        lx = rx - ox_phys
        ly = ry - oy_phys
        if (lx + rw) <= 0 or (ly + rh) <= 0 or lx >= cw or ly >= ch:
            continue

        parsed_entries.append((raw_item, rx, ry, rw, rh, lx, ly))
        # Inner 56% core holds the icon glyph artwork that must remain unobstructed
        pad_x = max(2, int(round(rw * 0.22)))
        pad_y = max(2, int(round(rh * 0.22)))
        cx1 = max(0, lx + pad_x)
        cy1 = max(0, ly + pad_y)
        cx2 = min(cw, max(cx1 + 1, lx + rw - pad_x))
        cy2 = min(ch, max(cy1 + 1, ly + rh - pad_y))
        icon_cores.append((cx1, cy1, cx2, cy2))

    placed_badges: list[tuple[int, int, int, int]] = []
    enriched_out: list[dict[str, Any]] = []

    for idx, (raw_item, rx, ry, rw, rh, lx, ly) in enumerate(parsed_entries, start=1):
        is_sel = bool(raw_item.get("is_selected", False))
        name = str(raw_item.get("name") or "").strip()
        help_text = str(raw_item.get("help_text") or "").strip()
        automation_id = str(raw_item.get("automation_id") or "").strip()
        label = str(raw_item.get("label") or name or help_text or automation_id or f"item_{idx}").strip()
        has_semantic_label = bool(name or help_text or raw_item.get("label"))

        bx1 = max(0, min(cw - 1, lx))
        by1 = max(0, min(ch - 1, ly))
        bx2 = max(bx1 + 1, min(cw - 1, lx + rw - 1))
        by2 = max(by1 + 1, min(ch - 1, ly + rh - 1))

        # 1. Draw crisp item boundary ring (emerald active ring vs subtle cyan/gold outline)
        if is_sel:
            outer_b1 = (max(0, bx1 - 1), max(0, by1 - 1), min(cw - 1, bx2 + 1), min(ch - 1, by2 + 1))
            dr.rectangle(outer_b1, outline=(4, 47, 36, 220), width=1)
            dr.rectangle([bx1, by1, bx2, by2], outline=(16, 185, 129, 255), width=2)
            badge_text = f"#{idx} ★ ACTIVE"
            badge_bg = (6, 95, 70, 244)
            badge_border = (52, 211, 153, 255)
            badge_fg = (236, 253, 245, 255)
        elif has_semantic_label:
            dr.rectangle([bx1, by1, bx2, by2], outline=(56, 189, 248, 175), width=1)
            badge_text = f"#{idx}"
            badge_bg = (12, 20, 36, 238)
            badge_border = (56, 189, 248, 255)
            badge_fg = (240, 249, 255, 255)
        else:
            # Unlabeled icon-only control: crisp gold badge so caller knows hover_probe can inspect it
            dr.rectangle([bx1, by1, bx2, by2], outline=(245, 158, 11, 185), width=1)
            badge_text = f"#{idx}"
            badge_bg = (28, 19, 8, 238)
            badge_border = (251, 191, 36, 255)
            badge_fg = (254, 243, 199, 255)

        tw, th = _measure_text(dr, badge_text, font)
        tag_w = min(cw, tw + 8)
        tag_h = min(ch, th + 4)

        # Candidate anchor slots prioritized strictly OUTSIDE the icon box first (above / below),
        # falling back to outer corners so the central icon glyph stays 100% visible!
        candidates = [
            (bx1, by1 - tag_h - 2),
            (bx2 - tag_w + 1, by1 - tag_h - 2),
            (bx1, by2 + 2),
            (bx2 - tag_w + 1, by2 + 2),
            (bx1 - tag_w - 2, by1),
            (bx2 + 2, by1),
            (bx1, by1),
            (bx2 - tag_w + 1, by1),
            (bx1, by2 - tag_h + 1),
        ]

        best_box: tuple[int, int, int, int] | None = None
        best_cost = float("inf")

        for cand_idx, (tx, ty) in enumerate(candidates):
            cx = max(0, min(cw - tag_w, tx))
            cy = max(0, min(ch - tag_h, ty))
            cbox = (cx, cy, cx + tag_w, cy + tag_h)

            # Penalize clipping when the raw candidate had to be clamped inward onto the icon
            clamp_shift = abs(cx - tx) + abs(cy - ty)
            badge_overlap = sum(_rect_intersection_area(cbox, pb) for pb in placed_badges)
            core_overlap = sum(_rect_intersection_area(cbox, ic) for ic in icon_cores)

            cost = (badge_overlap * 100.0) + (core_overlap * 35.0) + (clamp_shift * 2.5) + (cand_idx * 0.5)
            if cost < best_cost:
                best_cost = cost
                best_box = cbox
                if cost <= 1.0:
                    break

        assert best_box is not None
        placed_badges.append(best_box)
        px1, py1, px2, py2 = best_box
        dr.rectangle([px1, py1, px2 - 1, py2 - 1], fill=badge_bg, outline=badge_border, width=1)
        dr.text((px1 + 4, py1 + 1), badge_text, fill=badge_fg, font=font)

        pcx = rx + rw * 0.5
        pcy = ry + rh * 0.5
        fcx = int(round((pcx - disp_ox) * sx))
        fcy = int(round((pcy - disp_oy) * sy))
        fx1 = int(round((rx - disp_ox) * sx))
        fy1 = int(round((ry - disp_oy) * sy))
        fw_box = max(1, int(round(rw * sx)))
        fh_box = max(1, int(round(rh * sy)))

        enriched = dict(raw_item)
        enriched.update(
            {
                "index": idx,
                "tag": f"#{idx}",
                "label": label,
                "name": name,
                "help_text": help_text,
                "automation_id": automation_id,
                "is_selected": is_sel,
                "active_badge": "★ ACTIVE" if is_sel else "",
                "rect_phys": [rx, ry, rw, rh],
                "rect": [rx, ry, rw, rh],
                "rect_crop": [lx, ly, rw, rh],
                "badge_rect_crop": [px1, py1, px2 - px1, py2 - py1],
                "phys_center": [int(round(pcx)), int(round(pcy))],
                "rect_frame": [fx1, fy1, fw_box, fh_box],
                "frame_center": [fcx, fcy],
                "frame_x": fcx,
                "frame_y": fcy,
            }
        )
        enriched_out.append(enriched)

    jpeg_b64 = _encode_jpeg_b64(canvas, jpeg_quality)
    return jpeg_b64, enriched_out
