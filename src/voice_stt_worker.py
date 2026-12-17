#!/usr/bin/env python3
"""
Spacedive — Zero-Idle On-Demand Local Speech-to-Text Worker (`voice_stt_worker.py`).

Note: Antigravity Voice Mode transcripts are streamed directly via UIA (`VoiceSyncDaemon.cs`)
and `~/.gemini/antigravity/voice_chats/*.json` (`0 MB` extra RAM, `<1ms` latency).
If invoked standalone, this worker lazy-loads `numpy` and `sherpa_onnx` strictly on the first
audio transcription request so standby memory overhead is ~0 MB.
"""

from __future__ import annotations

import json
import os
import re
import sys
from typing import Any
import wave

MODEL_ROOT = r"D:\VoiceStudio\runtime\VoiceStudio\models\models--csukuangfj--sherpa-onnx-whisper-tiny\snapshots"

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


def transcribe_wav(wav_path: str) -> str:
    if not wav_path or not os.path.isfile(wav_path):
        return ""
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
            req = json.loads(line)
            wav_path = str(req.get("wav", ""))
            seq = int(req.get("seq", 0))
            is_final = bool(req.get("final", False))
            text = transcribe_wav(wav_path)
            if text:
                ev_name = "you_stt" if is_final else "you_partial"
                out = {
                    "ev": ev_name,
                    "seq": seq,
                    "text": text,
                    "final": is_final,
                }
                sys.stdout.write(json.dumps(out, ensure_ascii=False) + "\n")
                sys.stdout.flush()
        except Exception:
            pass
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
