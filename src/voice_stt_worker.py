#!/usr/bin/env python3
"""
Freedive — Pre-warmed Local CPU Speech-to-Text Worker for User ("YOU") Mic Utterances.
Uses VoiceStudio's local sherpa-onnx int8 Whisper model (~90ms inference, 0 API quota, 0 torch overhead)
so the user's spoken words appear live under 'YOU' while Alice's response is read 100% verbatim from UIA.
"""

import json
import os
import re
import sys
import wave
import numpy as np
import sherpa_onnx

MODEL_ROOT = r"D:\VoiceStudio\runtime\VoiceStudio\models\models--csukuangfj--sherpa-onnx-whisper-tiny\snapshots"

HALLUCINATION_PATTERNS = re.compile(
    r"^(\[.*?\]|\(.*?\)|terima kasih\.?|thank you\.?|subtitle.*|you)$",
    re.IGNORECASE,
)


def find_snapshot_dir() -> str:
    if not os.path.isdir(MODEL_ROOT):
        return ""
    for entry in os.listdir(MODEL_ROOT):
        cand = os.path.join(MODEL_ROOT, entry)
        if os.path.isfile(os.path.join(cand, "tiny-encoder.int8.onnx")):
            return cand
    return ""


def load_recognizer() -> sherpa_onnx.OfflineRecognizer | None:
    sdir = find_snapshot_dir()
    if not sdir:
        return None
    return sherpa_onnx.OfflineRecognizer.from_whisper(
        encoder=os.path.join(sdir, "tiny-encoder.int8.onnx"),
        decoder=os.path.join(sdir, "tiny-decoder.int8.onnx"),
        tokens=os.path.join(sdir, "tiny-tokens.txt"),
        language="id",
        task="transcribe",
        num_threads=4,
    )


def transcribe_wav(rec: sherpa_onnx.OfflineRecognizer, wav_path: str) -> str:
    if not os.path.isfile(wav_path):
        return ""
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
        rec = load_recognizer()
        sdir = find_snapshot_dir()
        test_wav = os.path.join(sdir, "test_wavs", "0.wav") if sdir else ""
        ok = rec is not None and os.path.isfile(test_wav)
        print(f"STT_WORKER_READY={ok}")
        return 0 if ok else 1

    rec = load_recognizer()
    if rec is None:
        sys.stdout.write(json.dumps({"ev": "stt_status", "ready": False}) + "\n")
        sys.stdout.flush()
        return 0

    sys.stdout.write(json.dumps({"ev": "stt_status", "ready": True}) + "\n")
    sys.stdout.flush()

    for line in sys.stdin:
        line = line.strip()
        if not line or not line.startswith("{"):
            continue
        try:
            req = json.loads(line)
            wav_path = str(req.get("wav", ""))
            seq = int(req.get("seq", 0))
            is_final = bool(req.get("final", False))
            text = transcribe_wav(rec, wav_path)
            if text:
                out = {
                    "ev": "you_stt",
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
