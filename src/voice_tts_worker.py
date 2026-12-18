#!/usr/bin/env python3
"""Spacedive — Persistent Natural Neural TTS Worker (`voice_tts_worker.py`).

Supports:
- Gemini 2.5 Flash TTS (`gemini:Zephyr`, `gemini:Aoede`, `gemini:Puck`, `gemini:Kore`)
  reading `SPACEDIVE_TTS_API_KEY` (or `GEMINI_API_KEY`) from env / Windows User Registry.
- Microsoft Edge Neural TTS (`edge:en-US-AvaMultilingualNeural`, `edge:id-ID-GadisNeural`, etc.)
  with automatic fallback if Gemini TTS is unavailable or rate-limited.

Reads JSON-lines from stdin:
  {"seq": 1, "text": "...", "voice": "gemini:Zephyr"}
Writes JSON-lines to stdout:
  {"ev": "tts_audio", "seq": 1, "mime": "audio/wav", "b64": "...", "voice": "gemini:Zephyr", "ms": 1420}
"""

from __future__ import annotations

import asyncio
import base64
from io import BytesIO
import json
import os
import sys
import time
import urllib.error
import urllib.request
import wave

GEMINI_TTS_URL = (
    "https://generativelanguage.googleapis.com/v1beta/models/"
    "gemini-3.8-flash-lite-tts:generateContent"
)
DEFAULT_FALLBACK_EDGE_VOICE = "en-US-AvaMultilingualNeural"


def _read_api_key() -> str:
    for name in ("SPACEDIVE_TTS_API_KEY", "GEMINI_API_KEY", "GOOGLE_API_KEY"):
        val = os.environ.get(name, "").strip()
        if val:
            return val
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
                                v, _ = winreg.QueryValueEx(k, name)
                                if isinstance(v, str) and v.strip():
                                    return v.strip()
                            except OSError:
                                pass
                except OSError:
                    pass
        except Exception:
            pass
    return ""


def _pcm24k_to_wav_bytes(pcm: bytes) -> bytes:
    import array

    even_len = len(pcm) & ~1
    samples = array.array("h")
    samples.frombytes(pcm[:even_len])
    n = len(samples)
    if n > 0:
        # Smooth 15ms fade-in + 35ms fade-out + 80ms digital silence tail to eliminate end-of-clip pops/glitches
        fade_in = min(360, n // 4)
        for i in range(fade_in):
            samples[i] = int(samples[i] * (i / fade_in))
        fade_out = min(840, n // 3)
        start_out = n - fade_out
        for i in range(fade_out):
            scale = (fade_out - 1 - i) / max(1, fade_out - 1)
            samples[start_out + i] = int(samples[start_out + i] * scale)
        samples.extend([0] * 1920)  # 80ms clean silence at 24kHz
    buf = BytesIO()
    with wave.open(buf, "wb") as wf:
        wf.setnchannels(1)
        wf.setsampwidth(2)
        wf.setframerate(24000)
        wf.writeframes(samples.tobytes())
    return buf.getvalue()


def _synth_gemini_sync(text: str, voice_name: str, api_key: str) -> tuple[str, bytes]:
    if not api_key:
        raise RuntimeError("No SPACEDIVE_TTS_API_KEY")
    payload = {
        "contents": [{"role": "user", "parts": [{"text": text}]}],
        "generationConfig": {
            "responseModalities": ["AUDIO"],
            "speechConfig": {
                "voiceConfig": {
                    "prebuiltVoiceConfig": {"voiceName": voice_name}
                }
            },
        },
    }
    req = urllib.request.Request(
        f"{GEMINI_TTS_URL}?key={api_key}",
        data=json.dumps(payload).encode("utf-8"),
        headers={"Content-Type": "application/json"},
        method="POST",
    )
    with urllib.request.urlopen(req, timeout=22) as resp:
        data = json.loads(resp.read().decode("utf-8"))
    parts = data.get("candidates", [{}])[0].get("content", {}).get("parts", [])
    inline = next((p.get("inlineData") for p in parts if isinstance(p, dict) and p.get("inlineData")), None)
    if not inline or not inline.get("data"):
        raise RuntimeError("Gemini TTS returned no audio")
    raw = base64.b64decode(inline["data"])
    mime = str(inline.get("mimeType") or "").split(";")[0].strip().lower()
    if raw.startswith(b"RIFF") or mime == "audio/wav":
        return "audio/wav", raw
    if mime in ("audio/mpeg", "audio/mp3", "audio/ogg", "audio/webm"):
        return mime, raw
    return "audio/wav", _pcm24k_to_wav_bytes(raw)


async def _synth_edge_async(text: str, edge_voice: str) -> tuple[str, bytes]:
    import edge_tts

    comm = edge_tts.Communicate(text, voice=edge_voice)
    chunks: list[bytes] = []
    async for msg in comm.stream():
        if msg.get("type") == "audio" and msg.get("data"):
            chunks.append(msg["data"])
    raw = b"".join(chunks)
    if not raw:
        raise RuntimeError(f"Edge TTS returned no audio for {edge_voice}")
    return "audio/mpeg", raw


async def synthesize(text: str, voice_spec: str) -> tuple[str, bytes, str]:
    spec = (voice_spec or "gemini:Zephyr").strip()
    kind, _, name = spec.partition(":")
    kind = kind.lower().strip()
    name = name.strip()

    if kind == "gemini":
        vname = name or "Zephyr"
        api_key = _read_api_key()
        try:
            mime, raw = await asyncio.to_thread(_synth_gemini_sync, text, vname, api_key)
            return mime, raw, f"gemini:{vname}"
        except Exception:
            # Graceful fallback to Edge Neural TTS so voice never breaks on 429/network hiccup
            mime, raw = await _synth_edge_async(text, DEFAULT_FALLBACK_EDGE_VOICE)
            return mime, raw, f"edge:{DEFAULT_FALLBACK_EDGE_VOICE}"

    if kind == "edge":
        ename = name or DEFAULT_FALLBACK_EDGE_VOICE
        mime, raw = await _synth_edge_async(text, ename)
        return mime, raw, f"edge:{ename}"

    # Default fallback
    mime, raw = await _synth_edge_async(text, DEFAULT_FALLBACK_EDGE_VOICE)
    return mime, raw, f"edge:{DEFAULT_FALLBACK_EDGE_VOICE}"


async def main_async() -> int:
    sys.stdout.write(json.dumps({"ev": "tts_status", "ready": True}) + "\n")
    sys.stdout.flush()

    loop = asyncio.get_running_loop()
    while True:
        line = await loop.run_in_executor(None, sys.stdin.readline)
        if not line:
            break
        line = line.strip()
        if not line or not line.startswith("{"):
            continue
        seq = 0
        try:
            req = json.loads(line)
            seq = int(req.get("seq", 0))
            text = str(req.get("text", "")).strip()
            voice = str(req.get("voice", "gemini:Zephyr")).strip()
            if not text:
                sys.stdout.write(json.dumps({"ev": "tts_audio", "seq": seq, "b64": "", "error": "empty"}) + "\n")
                sys.stdout.flush()
                continue
            t0 = time.perf_counter()
            mime, raw, used_voice = await synthesize(text[:420], voice)
            ms = round((time.perf_counter() - t0) * 1000.0, 1)
            out = {
                "ev": "tts_audio",
                "seq": seq,
                "mime": mime,
                "b64": base64.b64encode(raw).decode("ascii"),
                "voice": used_voice,
                "ms": ms,
            }
            sys.stdout.write(json.dumps(out) + "\n")
            sys.stdout.flush()
        except Exception as exc:
            sys.stdout.write(
                json.dumps({"ev": "tts_audio", "seq": seq, "b64": "", "error": str(exc)}) + "\n"
            )
            sys.stdout.flush()
    return 0


if __name__ == "__main__":
    raise SystemExit(asyncio.run(main_async()))
