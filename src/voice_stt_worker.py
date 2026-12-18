#!/usr/bin/env python3
"""
Spacedive — Zero-Idle On-Demand Local Speech-to-Text Worker (`voice_stt_worker.py`).

Note: Antigravity Voice Mode transcripts are streamed directly via UIA (`VoiceSyncDaemon.cs`)
and `~/.gemini/antigravity/voice_chats/*.json` (`0 MB` extra RAM, `<1ms` latency).
If invoked standalone, this worker lazy-loads `numpy` and `sherpa_onnx` strictly on the first
audio transcription request so standby memory overhead is ~0 MB.
"""

from __future__ import annotations

import base64
import json
import os
import re
import sys
from typing import Any
import urllib.request
import wave

MODEL_ROOT = r"D:\VoiceStudio\runtime\VoiceStudio\models\models--csukuangfj--sherpa-onnx-whisper-tiny\snapshots"
GEMINI_STT_URL = (
    "https://generativelanguage.googleapis.com/v1beta/models/"
    "gemini-3.5-flash-lite:generateContent"
)

HALLUCINATION_PATTERNS = re.compile(
    r"^(\[.*?\]|\(.*?\)|terima kasih\.?|thank you\.?|subtitle.*|you)$",
    re.IGNORECASE,
)

_RECOGNIZER: Any = None
_LOAD_ATTEMPTED: bool = False


def find_snapshot_dir() -> str:
    if not os.path.isdir(MODEL_ROOT):
        return ""
    try:
        for entry in os.listdir(MODEL_ROOT):
            cand = os.path.join(MODEL_ROOT, entry)
            if os.path.isfile(os.path.join(cand, "tiny-encoder.int8.onnx")):
                return cand
    except OSError:
        return ""
    return ""


def has_model_files() -> bool:
    sdir = find_snapshot_dir()
    if not sdir:
        return False
    return (
        os.path.isfile(os.path.join(sdir, "tiny-encoder.int8.onnx"))
        and os.path.isfile(os.path.join(sdir, "tiny-decoder.int8.onnx"))
        and os.path.isfile(os.path.join(sdir, "tiny-tokens.txt"))
    )


def get_or_load_recognizer() -> Any:
    global _RECOGNIZER, _LOAD_ATTEMPTED
    if _RECOGNIZER is not None:
        return _RECOGNIZER
    if _LOAD_ATTEMPTED:
        return None
    _LOAD_ATTEMPTED = True
    sdir = find_snapshot_dir()
    if not sdir:
        return None
    try:
        import sherpa_onnx  # Lazy import: avoids 269 MB RSS until actually used

        _RECOGNIZER = sherpa_onnx.OfflineRecognizer.from_whisper(
            encoder=os.path.join(sdir, "tiny-encoder.int8.onnx"),
            decoder=os.path.join(sdir, "tiny-decoder.int8.onnx"),
            tokens=os.path.join(sdir, "tiny-tokens.txt"),
            language="id",
            task="transcribe",
            num_threads=4,
        )
    except Exception:
        _RECOGNIZER = None
    return _RECOGNIZER


def _read_stt_api_key() -> str:
    for name in ("SPACEDIVE_TTS_API_KEY", "GEMINI_API_KEY", "GOOGLE_API_KEY"):
        v = os.environ.get(name, "").strip()
        if v:
            return v
    if os.name == "nt":
        try:
            import winreg

            for root in (winreg.HKEY_CURRENT_USER, winreg.HKEY_LOCAL_MACHINE):
                sub = (
                    "Environment"
                    if root == winreg.HKEY_CURRENT_USER
                    else r"SYSTEM\CurrentControlSet\Control\Session Manager\Environment"
                )
                try:
                    with winreg.OpenKey(root, sub) as k:
                        for name in ("SPACEDIVE_TTS_API_KEY", "GEMINI_API_KEY", "GOOGLE_API_KEY"):
                            try:
                                val, _ = winreg.QueryValueEx(k, name)
                                if isinstance(val, str) and val.strip():
                                    return val.strip()
                            except OSError:
                                pass
                except OSError:
                    pass
        except Exception:
            pass
    return ""


def _wav_has_speech(wav_path: str) -> bool:
    if not wav_path or not os.path.isfile(wav_path):
        return False
    import numpy as np

    with wave.open(wav_path, "rb") as wf:
        rate = wf.getframerate()
        nframes = wf.getnframes()
        if nframes < int(rate * 0.22):
            return False
        raw = wf.readframes(nframes)
    pcm = np.frombuffer(raw, dtype=np.int16).astype(np.float32) / 32768.0
    return float(np.max(np.abs(pcm))) >= 0.015


def transcribe_wav_gemini(wav_path: str) -> str:
    api_key = _read_stt_api_key()
    if not api_key or not _wav_has_speech(wav_path):
        return ""
    with open(wav_path, "rb") as f:
        wav_b64 = base64.b64encode(f.read()).decode("ascii")
    payload = {
        "contents": [
            {
                "role": "user",
                "parts": [
                    {"inlineData": {"mimeType": "audio/wav", "data": wav_b64}},
                    {
                        "text": (
                            "Transkripsikan ucapan manusia pada audio ini secara persis kata demi kata dalam bahasa aslinya "
                            "(Bahasa Indonesia / Inggris / istilah teknis komputer). "
                            "Jika hanya noise/hening tanpa ucapan jelas, balas kosong. "
                            "Balas HANYA teks transkrip tanpa tanda kutip atau penjelasan."
                        )
                    },
                ],
            }
        ],
        "generationConfig": {
            "temperature": 0.0,
            "maxOutputTokens": 160,
            "thinkingConfig": {"thinkingLevel": "minimal"},
        },
    }
    req = urllib.request.Request(
        f"{GEMINI_STT_URL}?key={api_key}",
        data=json.dumps(payload).encode("utf-8"),
        headers={"Content-Type": "application/json"},
        method="POST",
    )
    with urllib.request.urlopen(req, timeout=12) as resp:
        data = json.loads(resp.read().decode("utf-8"))
    parts = data.get("candidates", [{}])[0].get("content", {}).get("parts", [])
    txt = "".join(str(p.get("text", "")) for p in parts if isinstance(p, dict) and not p.get("thought")).strip()
    txt = re.sub(r"\s+", " ", txt).strip('"\' ')
    if not txt or HALLUCINATION_PATTERNS.match(txt):
        return ""
    return txt


def transcribe_wav(wav_path: str, *, use_gemini: bool = False) -> str:
    if not wav_path or not os.path.isfile(wav_path):
        return ""
    if use_gemini:
        try:
            g_txt = transcribe_wav_gemini(wav_path)
            if g_txt:
                return g_txt
            if not _wav_has_speech(wav_path):
                return ""
        except Exception:
            pass
    rec = get_or_load_recognizer()
    if rec is None:
        return ""
    import numpy as np  # Lazy import

    with wave.open(wav_path, "rb") as wf:
        rate = wf.getframerate()
        nframes = wf.getnframes()
        if nframes < int(rate * 0.18):
            return ""
        raw = wf.readframes(nframes)
    pcm = np.frombuffer(raw, dtype=np.int16).astype(np.float32) / 32768.0
    if float(np.max(np.abs(pcm))) < 0.012:
        return ""
    stream = rec.create_stream()
    stream.accept_waveform(rate, pcm)
    rec.decode_stream(stream)
    txt = (stream.result.text or "").strip()
    txt = re.sub(r"\s+", " ", txt)
    if not txt or HALLUCINATION_PATTERNS.match(txt):
        return ""
    return txt


def main() -> int:
    if "--selftest" in sys.argv:
        ok = has_model_files()
        print(f"STT_WORKER_READY={ok}")
        return 0

    ready = has_model_files()
    sys.stdout.write(json.dumps({"ev": "stt_status", "ready": ready, "lazy": True}) + "\n")
    sys.stdout.flush()
    if not ready:
        return 0

    for line in sys.stdin:
        line = line.strip()
        if not line or not line.startswith("{"):
            continue
        try:
            import time as _t

            req = json.loads(line)
            wav_path = str(req.get("wav", ""))
            seq = int(req.get("seq", 0))
            is_final = bool(req.get("final", False))
            t0 = _t.perf_counter()
            text = transcribe_wav(wav_path, use_gemini=is_final)
            elapsed_ms = round((_t.perf_counter() - t0) * 1000.0, 1)
            ev_name = "you_stt" if is_final else "you_partial"
            out = {
                "ev": ev_name,
                "seq": seq,
                "text": text,
                "final": is_final,
                "ms": elapsed_ms,
            }
            sys.stdout.write(json.dumps(out, ensure_ascii=False) + "\n")
            sys.stdout.flush()
        except Exception as exc:
            sys.stdout.write(json.dumps({"ev": "you_stt", "seq": 0, "text": "", "final": True, "error": str(exc)}) + "\n")
            sys.stdout.flush()
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
