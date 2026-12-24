"""Read and write the LMReplacer server runtime profile."""

import json
import os
from datetime import datetime, timezone
from pathlib import Path
from typing import Mapping, Optional

SCHEMA_VERSION = 1
PROFILE_VERSION = "2026-06-21"


def profile_path_from_env(project_root: Optional[Path] = None) -> Path:
    configured_path = os.getenv("LMREPLACER_RUNTIME_PROFILE_PATH")
    if configured_path:
        return Path(configured_path).expanduser().resolve()

    if project_root is None:
        project_root = Path(__file__).resolve().parent.parent
    return (project_root / "server_runtime_profile.json").resolve()


def _int_env(env: Mapping[str, str], name: str):
    value = env.get(name, "")
    if value == "":
        return None
    try:
        return int(value)
    except ValueError:
        return value


def _float_value(value: str):
    if value == "":
        return None
    try:
        return float(value)
    except ValueError:
        return value


def _bool_env(env: Mapping[str, str], name: str) -> bool:
    return env.get(name, "0") == "1"


def build_runtime_profile(env: Optional[Mapping[str, str]] = None) -> dict:
    env = env or os.environ
    model_len = _int_env(env, "MODEL_LEN")

    return {
        "schema_version": SCHEMA_VERSION,
        "profile_version": PROFILE_VERSION,
        "generated_at": datetime.now(timezone.utc).isoformat(timespec="seconds").replace("+00:00", "Z"),
        "status": env.get("RUNTIME_PROFILE_STATUS") or "configured",
        "systemd_target": env.get("RUNTIME_PROFILE_TARGET") or None,
        "model_name": env.get("MODEL_NAME") or None,
        "model_path": env.get("MODEL_PATH") or None,
        "max_model_len": model_len,
        "model_len": model_len,
        "max_num_seqs": _int_env(env, "MAX_NUM_SEQS"),
        "gpu_memory_utilization": _float_value(env.get("RUNTIME_PROFILE_GPU_UTIL", "")),
        "gpu_memory_utilization_cache": env.get("GPU_UTIL_CACHE") or None,
        "use_stt": _bool_env(env, "USE_STT"),
        "use_mtp": _bool_env(env, "USE_MTP"),
        "mtp_num_speculative_tokens": _int_env(env, "MTP_NUM_SPECULATIVE_TOKENS"),
        "assistant_model_dir": env.get("ASSISTANT_MODEL_DIR") or None,
        "mm_image_limit": _int_env(env, "MM_IMAGE_LIMIT"),
        "mm_video_limit": _int_env(env, "MM_VIDEO_LIMIT"),
        "vllm_omp_num_threads": _int_env(env, "VLLM_OMP_NUM_THREADS"),
        "stt_omp_num_threads": _int_env(env, "STT_OMP_NUM_THREADS"),
        "vllm_attention_backend": env.get("VLLM_ATTENTION_BACKEND") or "auto",
        "speculative_config": env.get("SPECULATIVE_CONFIG") or None,
        "openai_api": {
            "base_url": "http://localhost:8000/v1",
            "chat_completions_url": "http://localhost:8000/v1/chat/completions",
        },
        "hub_api": {
            "server_runtime_path": "/api/server-runtime",
            "chat_completions_path": "/v1/chat/completions",
        },
    }


def write_runtime_profile(path: Optional[Path] = None, env: Optional[Mapping[str, str]] = None) -> dict:
    profile_path = Path(path).expanduser().resolve() if path else profile_path_from_env()
    payload = build_runtime_profile(env)
    profile_path.write_text(
        json.dumps(payload, ensure_ascii=False, indent=2) + chr(10),
        encoding="utf-8",
    )
    return payload


def load_runtime_profile(path: Optional[Path] = None) -> dict:
    profile_path = Path(path).expanduser().resolve() if path else profile_path_from_env()
    if not profile_path.exists():
        return {
            "schema_version": SCHEMA_VERSION,
            "available": False,
            "path": str(profile_path),
        }

    try:
        data = json.loads(profile_path.read_text(encoding="utf-8"))
        if not isinstance(data, dict):
            raise ValueError("runtime profile must be a JSON object")
        data.setdefault("schema_version", SCHEMA_VERSION)
        data["available"] = True
        data["path"] = str(profile_path)
        return data
    except Exception as exc:
        return {
            "schema_version": SCHEMA_VERSION,
            "available": False,
            "path": str(profile_path),
            "error": str(exc),
        }


def main() -> None:
    write_runtime_profile()


if __name__ == "__main__":
    main()
