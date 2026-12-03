#!/usr/bin/env python3
"""Persistent faster-whisper transcription worker communicating via JSON lines."""

from __future__ import annotations

import os
os.environ.setdefault("HF_HUB_DISABLE_XET", "1")

import json
import sys
import traceback
import urllib.error
import urllib.request
from pathlib import Path
from typing import Any


REQUIRED_CORE_FILES = ("config.json", "model.bin", "tokenizer.json")
VOCAB_FILES = ("vocabulary.txt", "vocabulary.json")
OPTIONAL_FILES = ("preprocessor_config.json",)


def resolve_repo_id(model_name: str) -> str:
    try:
        import faster_whisper.utils as fw_utils
        models_map = getattr(fw_utils, "_MODELS", {})
        if model_name in models_map:
            return str(models_map[model_name])
    except Exception:
        pass
    if "/" in model_name:
        return model_name
    return f"Systran/faster-whisper-{model_name}"


def get_candidate_dirs(model_name: str, repo_id: str) -> list[Path]:
    dirs: list[Path] = []
    hf_hub = Path(os.environ.get("HF_HOME") or (Path.home() / ".cache" / "huggingface")) / "hub"
    hf_repo_dir = hf_hub / f"models--{repo_id.replace('/', '--')}" / "snapshots"
    if hf_repo_dir.is_dir():
        for snap in sorted(hf_repo_dir.iterdir(), key=lambda p: p.stat().st_mtime, reverse=True):
            if snap.is_dir():
                dirs.append(snap)

    env_dir = os.environ.get("RUNETERRAVAULT_MODEL_DIR")
    safe_name = repo_id.replace("/", "--")
    if env_dir:
        dirs.append(Path(env_dir) / safe_name)

    local_base = Path(os.environ.get("LOCALAPPDATA") or (Path.home() / ".cache")) / "RuneterraVault" / "models"
    dirs.append(local_base / safe_name)
    return dirs


def has_complete_model(model_dir: Path) -> bool:
    if not model_dir.is_dir():
        return False
    for f in REQUIRED_CORE_FILES:
        p = model_dir / f
        if not p.is_file() or p.stat().st_size == 0:
            return False
    return any((model_dir / vf).is_file() and (model_dir / vf).stat().st_size > 0 for vf in VOCAB_FILES)


def download_file_from_endpoints(repo_id: str, filename: str, dest: Path) -> bool:
    endpoints = [
        f"https://huggingface.co/{repo_id}/resolve/main/{filename}",
        f"https://hf-mirror.com/{repo_id}/resolve/main/{filename}",
    ]
    dest.parent.mkdir(parents=True, exist_ok=True)
    tmp_path = dest.with_name(dest.name + ".part")
    last_err: Exception | None = None
    for url in endpoints:
        try:
            req = urllib.request.Request(
                url,
                headers={
                    "User-Agent": "RuneterraVault/1.0 (faster-whisper-loader)",
                    "Accept": "*/*",
                },
            )
            with urllib.request.urlopen(req, timeout=180) as resp:
                with open(tmp_path, "wb") as out:
                    while True:
                        chunk = resp.read(1024 * 256)
                        if not chunk:
                            break
                        out.write(chunk)
            if tmp_path.stat().st_size == 0:
                raise RuntimeError(f"empty file downloaded from {url}")
            tmp_path.replace(dest)
            return True
        except urllib.error.HTTPError as http_err:
            last_err = http_err
            if tmp_path.exists():
                tmp_path.unlink(missing_ok=True)
            if http_err.code == 404:
                # Try next endpoint just in case, or signal missing optional file after loop
                continue
        except Exception as exc:
            last_err = exc
            if tmp_path.exists():
                tmp_path.unlink(missing_ok=True)
    if isinstance(last_err, urllib.error.HTTPError) and last_err.code == 404:
        return False
    raise RuntimeError(f"Failed to download {repo_id}/{filename}: {last_err}")


def ensure_local_model(model_name: str, local_files_only: bool = False) -> str:
    direct = Path(model_name)
    if direct.is_dir() and has_complete_model(direct):
        return str(direct)

    repo_id = resolve_repo_id(model_name)
    candidates = get_candidate_dirs(model_name, repo_id)

    for candidate in candidates:
        if has_complete_model(candidate):
            return str(candidate)

    if local_files_only:
        raise FileNotFoundError(f"Local faster-whisper model not found for '{model_name}' ({repo_id}).")

    # Prefer an existing snapshot that already holds model.bin to avoid duplicating large weights
    target_dir = next((c for c in candidates if (c / "model.bin").is_file() and (c / "model.bin").stat().st_size > 0), candidates[-1])
    target_dir.mkdir(parents=True, exist_ok=True)

    for fname in REQUIRED_CORE_FILES:
        p = target_dir / fname
        if not p.is_file() or p.stat().st_size == 0:
            ok = download_file_from_endpoints(repo_id, fname, p)
            if not ok:
                raise FileNotFoundError(f"Required model file {fname} missing (404) in {repo_id}")

    if not any((target_dir / vf).is_file() and (target_dir / vf).stat().st_size > 0 for vf in VOCAB_FILES):
        vocab_ok = False
        for vf in VOCAB_FILES:
            if download_file_from_endpoints(repo_id, vf, target_dir / vf):
                vocab_ok = True
                break
        if not vocab_ok:
            raise FileNotFoundError(f"Neither vocabulary.txt nor vocabulary.json found in {repo_id}")

    for opt in OPTIONAL_FILES:
        p = target_dir / opt
        if not p.is_file():
            try:
                download_file_from_endpoints(repo_id, opt, p)
            except Exception:
                pass

    return str(target_dir)


def register_cuda_dll_dirs() -> None:
    if sys.platform != "win32" or not hasattr(os, "add_dll_directory"):
        return
    try:
        import site
        roots = list(site.getsitepackages()) + [site.getusersitepackages()]
    except Exception:
        roots = []
    for root in roots:
        if not root:
            continue
        p = Path(root)
        for cand in [p / "torch" / "lib", *(p / "nvidia").glob("*/bin")] if (p / "nvidia").is_dir() else [p / "torch" / "lib"]:
            if cand.is_dir():
                try:
                    os.add_dll_directory(str(cand))
                    os.environ["PATH"] = str(cand) + os.pathsep + os.environ.get("PATH", "")
                except Exception:
                    pass


def can_load_cublas12() -> bool:
    if sys.platform != "win32":
        return True
    register_cuda_dll_dirs()
    import ctypes
    try:
        ctypes.WinDLL("cublas64_12.dll")
        return True
    except OSError:
        return False


def detect_device() -> tuple[str, str]:
    try:
        import ctranslate2
        if ctranslate2.get_cuda_device_count() > 0 and can_load_cublas12():
            return "cuda", "float16"
    except Exception:
        pass
    return "cpu", "int8"


def run_transcribe_once(model: Any, req_id: Any, audio_path: Path, lang: str | None, prompt: str | None, vad_filter: bool, beam_size: int) -> dict[str, Any]:
    segments_iter, info = model.transcribe(
        str(audio_path),
        language=lang,
        initial_prompt=prompt,
        vad_filter=vad_filter,
        beam_size=beam_size,
    )
    segs = []
    texts = []
    for s in segments_iter:
        t = (s.text or "").strip()
        if t:
            texts.append(t)
            segs.append({
                "start": round(float(s.start), 3),
                "end": round(float(s.end), 3),
                "text": t,
            })
    return {
        "id": req_id,
        "ok": True,
        "language": getattr(info, "language", lang or ""),
        "language_probability": round(float(getattr(info, "language_probability", 0.0)), 4),
        "duration": round(float(getattr(info, "duration", 0.0)), 3),
        "text": " ".join(texts).strip(),
        "segments": segs,
    }


def emit(obj: dict[str, Any]) -> None:
    sys.stdout.write(json.dumps(obj, ensure_ascii=False) + "\n")
    sys.stdout.flush()


def main() -> int:
    if hasattr(sys.stdout, "reconfigure"):
        sys.stdout.reconfigure(encoding="utf-8")
    if hasattr(sys.stdin, "reconfigure"):
        sys.stdin.reconfigure(encoding="utf-8")

    try:
        from faster_whisper import WhisperModel
    except Exception as exc:
        emit({"ready": False, "error": f"faster-whisper not available: {exc}"})
        return 1

    model = None
    loaded_key = None
    loaded_path = None
    emit({"ready": True})

    for raw_line in sys.stdin:
        line = raw_line.lstrip("\ufeff").strip()
        if not line:
            continue
        try:
            req = json.loads(line)
        except Exception as exc:
            emit({"ok": False, "error": f"invalid json: {exc}"})
            continue

        cmd = req.get("cmd", "")
        req_id = req.get("id")

        if cmd == "quit":
            emit({"id": req_id, "ok": True})
            break

        if cmd == "ping":
            dev, comp = detect_device()
            emit({"id": req_id, "ok": True, "device": dev, "compute_type": comp})
            continue

        if cmd == "init":
            model_name = str(req.get("model") or "base")
            device = str(req.get("device") or "auto")
            compute_type = str(req.get("compute_type") or "auto")
            local_files_only = bool(req.get("local_files_only", False))
            if device == "auto" or compute_type == "auto":
                auto_dev, auto_comp = detect_device()
                if device == "auto":
                    device = auto_dev
                if compute_type == "auto":
                    compute_type = auto_comp
            key = (model_name, device, compute_type, local_files_only)
            if model is not None and loaded_key == key:
                emit({"id": req_id, "ok": True, "model": model_name, "device": device, "compute_type": compute_type, "model_path": loaded_path})
                continue
            try:
                model_path = ensure_local_model(model_name, local_files_only=local_files_only)
                model = WhisperModel(model_path, device=device, compute_type=compute_type, local_files_only=True)
                loaded_key = key
                loaded_path = model_path
                emit({"id": req_id, "ok": True, "model": model_name, "device": device, "compute_type": compute_type, "model_path": model_path})
            except Exception as exc:
                if device == "cuda":
                    try:
                        model_path = ensure_local_model(model_name, local_files_only=local_files_only)
                        model = WhisperModel(model_path, device="cpu", compute_type="int8", local_files_only=True)
                        loaded_key = (model_name, "cpu", "int8", local_files_only)
                        loaded_path = model_path
                        emit({"id": req_id, "ok": True, "model": model_name, "device": "cpu", "compute_type": "int8", "model_path": model_path, "fallback": str(exc)})
                        continue
                    except Exception as cpu_exc:
                        exc = cpu_exc
                emit({"id": req_id, "ok": False, "error": str(exc)})
            continue

        if cmd == "transcribe":
            if model is None:
                model_name = str(req.get("model") or "base")
                device, compute_type = detect_device()
                try:
                    model_path = ensure_local_model(model_name, local_files_only=False)
                except Exception as exc:
                    emit({"id": req_id, "ok": False, "error": str(exc)})
                    continue
                try:
                    model = WhisperModel(model_path, device=device, compute_type=compute_type, local_files_only=True)
                    loaded_key = (model_name, device, compute_type, False)
                    loaded_path = model_path
                except Exception:
                    try:
                        model = WhisperModel(model_path, device="cpu", compute_type="int8", local_files_only=True)
                        loaded_key = (model_name, "cpu", "int8", False)
                        loaded_path = model_path
                    except Exception as cpu_exc:
                        emit({"id": req_id, "ok": False, "error": str(cpu_exc)})
                        continue

            audio_path = Path(str(req.get("audio_path") or ""))
            if not audio_path.is_file():
                emit({"id": req_id, "ok": False, "error": f"audio file not found: {audio_path}"})
                continue

            lang = req.get("language")
            if lang in ("", "auto", None):
                lang = None
            prompt = req.get("initial_prompt") or None
            if lang == "zh" and not prompt:
                prompt = "以下是英雄联盟的简体中文英雄语音台词。"
            vad_filter = bool(req.get("vad_filter", True))
            beam_size = int(req.get("beam_size", 5))

            try:
                res = run_transcribe_once(model, req_id, audio_path, lang, prompt, vad_filter, beam_size)
                emit(res)
            except Exception as exc:
                if loaded_key and loaded_key[1] == "cuda" and loaded_path:
                    try:
                        model = WhisperModel(loaded_path, device="cpu", compute_type="int8", local_files_only=True)
                        loaded_key = (loaded_key[0], "cpu", "int8", loaded_key[3])
                        res = run_transcribe_once(model, req_id, audio_path, lang, prompt, vad_filter, beam_size)
                        res["fallback"] = str(exc)
                        emit(res)
                        continue
                    except Exception as cpu_exc:
                        exc = cpu_exc
                emit({"id": req_id, "ok": False, "error": f"{exc}\n{traceback.format_exc()}"})
            continue

        emit({"id": req_id, "ok": False, "error": f"unknown cmd: {cmd}"})

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
