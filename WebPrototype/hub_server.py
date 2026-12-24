import aiosqlite
import json
import uuid
import os
import hashlib
import re
import shutil
import multiprocessing
import time
try:
    import resource
except ImportError:
    resource = None
from datetime import datetime, timezone
from collections import defaultdict, deque
from typing import Optional
from fastapi import FastAPI, HTTPException, Request, UploadFile, File, Form
from fastapi.responses import HTMLResponse, JSONResponse, FileResponse
from hub_database import initialize_database
from model_request_options import (
    MODEL_ADAPTERS,
    apply_model_specific_adaptation,
    get_enable_thinking,
    is_gpt_oss_model,
    is_qwen36_reasoning_model,
    normalized_model_name,
)
from tool_message_normalization import detect_and_fix_pseudo_tool_call
from prompt_serialization import serialize_prompt_row
from prompt_read_repository import (
    export_public_prompts,
    fetch_public_prompt_row,
    list_public_prompts,
)
from hub_models import (
    ForumCommentRequest,
    ForumCommentUpdateRequest,
    ForumDeleteRequest,
    ForumPostCreate,
    ForumPostUpdateRequest,
    LikeRequest,
    PromptLastRunUpdate,
    PromptShare,
    TestRequest,
    UsageRecord,
)
from pathlib import Path
import bcrypt

import httpx
app = FastAPI()

WEB_ROOT = Path(__file__).resolve().parent
PROJECT_ROOT = WEB_ROOT.parent
from runtime_profile import load_runtime_profile, profile_path_from_env
SERVER_RUNTIME_PROFILE_PATH = profile_path_from_env(PROJECT_ROOT)
PUBLIC_ASSETS = {
    "index.html": ("index.html", "text/html"),
    "style.css": ("style.css", "text/css"),
    "safe_rendering.js": ("safe_rendering.js", "application/javascript"),
    "prompt_filtering.js": ("prompt_filtering.js", "application/javascript"),
    "app_v2.js": ("app_v2.js", "application/javascript"),
}

@app.middleware("http")
async def add_no_cache_header(request, call_next):
    response = await call_next(request)
    if request.url.path.endswith((".js", ".css", ".html")) or request.url.path == "/":
        response.headers["Cache-Control"] = "no-cache, no-store, must-revalidate"
        response.headers["Pragma"] = "no-cache"
        response.headers["Expires"] = "0"
    return response

# Singleton AsyncClient for efficient proxying
# Initialized on startup, closed on shutdown
http_client: httpx.AsyncClient = None

DEFAULT_VLLM_MODEL = "google/gemma-4-26b"
PROMPT_SUMMARY_MAX_CHARS = 140
DEFAULT_SETTINGS_SCHEMA_VERSION = 1
DEFAULT_SETTINGS_VERSION = "2026.05.06"
DEFAULT_APP_UPDATE_VERSION = os.getenv("LMREPLACER_LATEST_VERSION", "1.0.0.0")
APP_UPDATE_REQUIRED_FILES = ("LMReplacer.exe", "LMReplacer.exe.config")

MANUAL_CACHE = {}

@app.on_event("startup")
async def startup_event():
    global http_client
    http_client = httpx.AsyncClient(timeout=120.0)
    init_db()
    
    # Load manual files at startup to enable instant frontend rendering
    base_dir = Path(__file__).resolve().parent.parent
    docs = ["PromptGuide.md", "ToolGuide.md"]
    for doc in docs:
        filepath = base_dir / doc
        if filepath.exists():
            try:
                MANUAL_CACHE[doc] = filepath.read_text(encoding="utf-8")
                print(f"[Manual Cache] Loaded {doc}")
            except Exception as e:
                print(f"[Manual Cache] Failed to load {doc}: {e}")

@app.get("/api/manual")
async def get_manual_data():
    return MANUAL_CACHE

@app.on_event("shutdown")
async def shutdown_event():
    await http_client.aclose()

# Execution / abuse protection defaults
MAX_SCRIPT_BODY_BYTES = 16_000
MAX_TOOL_ARGS_BYTES = 8_000
JS_WALL_TIMEOUT_SECONDS = float(os.getenv("JS_WALL_TIMEOUT_SECONDS", "1.5"))
JS_CPU_LIMIT_SECONDS = int(os.getenv("JS_CPU_LIMIT_SECONDS", "1"))
JS_PROCESS_MEMORY_LIMIT_BYTES = int(os.getenv("JS_PROCESS_MEMORY_LIMIT_BYTES", str(256 * 1024 * 1024)))
JS_CONTEXT_MEMORY_LIMIT_BYTES = int(os.getenv("JS_CONTEXT_MEMORY_LIMIT_BYTES", str(64 * 1024 * 1024)))
JS_INSTRUCTION_LIMIT = int(os.getenv("JS_INSTRUCTION_LIMIT", "100000"))

TEST_PROMPT_RATE_LIMIT_MAX_REQUESTS = int(os.getenv("TEST_PROMPT_RATE_LIMIT_MAX_REQUESTS", "15"))
TEST_PROMPT_RATE_LIMIT_WINDOW_SECONDS = int(os.getenv("TEST_PROMPT_RATE_LIMIT_WINDOW_SECONDS", "60"))
_test_prompt_rate_buckets = defaultdict(deque)

@app.get("/api/docs/{filename}")
async def serve_docs(filename: str):
    # Security: Only allow specific markdown files
    if filename not in ["PromptGuide.md", "ToolGuide.md"]:
        raise HTTPException(status_code=404, detail="File not found")
    
    # Try multiple base directory strategies
    base_dir = Path(__file__).resolve().parent.parent
    filepath = (base_dir / filename).resolve()
    
    if not filepath.exists():
        # Fallback to current working directory if parent strategy fails (depends on how it's launched)
        filepath = (Path.cwd() / ".." / filename).resolve()

    if not filepath.exists():
        print(f"DEBUG: Documentation file {filename} NOT FOUND at {filepath}")
        raise HTTPException(status_code=404, detail="File not found")
        
    return FileResponse(str(filepath), media_type="text/markdown")

# Database setup
DB_PATH = "hub_data.db"
UPLOAD_DIR = "uploads"
os.makedirs(UPLOAD_DIR, exist_ok=True)
UPLOAD_DIR_PATH = Path(UPLOAD_DIR).resolve()
ACTIVITY_LOG_PATH = Path("activity.log").resolve()

def log_activity(title: str, details: str):
    """Logs raw activity data to activity.log on the server."""
    try:
        now_str = datetime.now().strftime("%Y-%m-%d %H:%M:%S")
        entry = (
            f"--- {now_str} --- [ {title} ] ---\n"
            f"{details}\n"
            "------------------------------\n\n"
        )
        with open(ACTIVITY_LOG_PATH, "a", encoding="utf-8") as f:
            f.write(entry)
    except Exception as e:
        print(f"[Log Error] Failed to write to activity.log: {e}")


def init_db():
    initialize_database(DB_PATH)


# Models

def clip_text(value: Optional[str], limit: int) -> str:
    if not value:
        return ""
    normalized = re.sub(r"\s+", " ", value).strip()
    if len(normalized) <= limit:
        return normalized
    return normalized[: max(0, limit - 3)].rstrip() + "..."

async def resolve_target_model() -> str:
    try:
        model_resp = await http_client.get("http://localhost:8000/v1/models")
        if model_resp.status_code == 200:
            models_data = model_resp.json()
            if models_data.get("data"):
                return models_data["data"][0]["id"]
    except Exception:
        pass
    return DEFAULT_VLLM_MODEL

def normalize_prompt_summary(summary: Optional[str], fallback: str) -> str:
    normalized = re.sub(r"\s+", " ", (summary or "")).strip().strip("\"'")
    normalized = re.sub(r"^(summary|prompt summary|ai summary)\s*:\s*", "", normalized, flags=re.IGNORECASE)
    if not normalized:
        normalized = clip_text(fallback, PROMPT_SUMMARY_MAX_CHARS)
    if len(normalized) > PROMPT_SUMMARY_MAX_CHARS:
        normalized = normalized[: PROMPT_SUMMARY_MAX_CHARS - 3].rstrip() + "..."
    return normalized

DEFAULT_OCR_SYSTEM_PROMPT = 'Transcribe all visible text in the image exactly as it appears, with one exception: omit any vertical bar characters (`|`) and vertical line separators.\n\n Do not replace omitted vertical bars with any other character.\n\nPreserve the original spelling, typos, grammar, capitalization, punctuation, spacing, and line breaks exactly.\nDo not correct, normalize, reinterpret, or infer the intended meaning.\n\nIf any character or word is unclear, write `[unclear]` in its place instead of guessing.\n\nReturn only the transcribed text.'

DEFAULT_STT_TRANSCRIPTION_OPTIONS = """segments, info = model.transcribe(
    audio,
    task="translate",
    beam_size=5,
    temperature=0.0,
    condition_on_previous_text=False,
    hotwords="liver GB gallbladder pancreas spleen lesion mass nodule hyperechoic isoechoic hypoechoic solid cyst bile duct cm mm severe mild moderate, rule out",
    initial_prompt="Ultrasound radiology report in English."
)"""

def build_default_settings_payload(request: Request) -> dict:
    hub_base_url = str(request.base_url).rstrip("/")
    chat_completion_url = f"{hub_base_url}/v1/chat/completions"
    runtime_profile = load_runtime_profile(SERVER_RUNTIME_PROFILE_PATH)

    return {
        "schema_version": DEFAULT_SETTINGS_SCHEMA_VERSION,
        "defaults_version": DEFAULT_SETTINGS_VERSION,
        "generated_at": "2026-05-06T00:00:00Z",
        "bootstrap_webhub_url": hub_base_url,
        "server_runtime": runtime_profile,
        "server_settings": {
            "base_url": chat_completion_url,
            "model_name": DEFAULT_VLLM_MODEL,
            "base_system_prompt": "",
            "extraction_regex": r"<\|FINAL\|>\s*([\s\S]*?)\s*<\|/FINAL\|>",
            "removal_regex": "",
            "ocr_api_url": chat_completion_url,
            "ocr_model_name": DEFAULT_VLLM_MODEL,
            "ocr_system_prompt": DEFAULT_OCR_SYSTEM_PROMPT,
            "max_model_len": runtime_profile.get("max_model_len"),
            "max_tokens": runtime_profile.get("max_model_len"),
            "log_payloads": True,
            "ocr_action_type": "AppendNewline",
            "prompt_hub_url": hub_base_url,
            "use_system_tools": True,
            "temperature": 0.7,
            "use_model_default_temperature": True,
        },
        "stt_settings": {
            "web_socket_url": "",
            "transcription_options_text": DEFAULT_STT_TRANSCRIPTION_OPTIONS,
            "last_prompt_id": "d3621d96-4694-464e-9401-ff87619a4874",
            "autorun_prompt": False,
            "autorun_prompt_id": "none",
            "manual_prompt_id": "d3621d96-4694-464e-9401-ff87619a4874",
            "mode": "Assist",
            "chunk_milliseconds": 100,
            "always_on_top": True,
        },
        "tools": [],
    }

def get_app_update_dir() -> Path:
    configured_dir = os.getenv("LMREPLACER_UPDATE_DIR")
    if configured_dir:
        return Path(configured_dir).expanduser().resolve()
    return (Path(__file__).resolve().parent / "updates" / "LMReplacer").resolve()

def read_app_update_manifest(update_dir: Path) -> dict:
    manifest_path = update_dir / "manifest.json"
    if not manifest_path.exists():
        return {}

    try:
        return json.loads(manifest_path.read_text(encoding="utf-8"))
    except Exception as e:
        print(f"[App Update] Failed to read manifest: {e}")
        return {}

def sha256_file(file_path: Path) -> str:
    digest = hashlib.sha256()
    with file_path.open("rb") as f:
        for chunk in iter(lambda: f.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()

def get_app_update_build_date(update_dir: Path, manifest: dict) -> Optional[str]:
    manifest_build_date = manifest.get("build_date")
    if manifest_build_date:
        return str(manifest_build_date)

    exe_path = (update_dir / "LMReplacer.exe").resolve()
    try:
        exe_path.relative_to(update_dir)
    except ValueError:
        return None

    if not exe_path.exists() or not exe_path.is_file():
        return None

    return datetime.fromtimestamp(
        exe_path.stat().st_mtime,
        timezone.utc).isoformat(timespec="seconds").replace("+00:00", "Z")

def build_app_update_manifest(request: Request) -> dict:
    update_dir = get_app_update_dir()
    manifest = read_app_update_manifest(update_dir)
    base_url = str(request.base_url).rstrip("/")
    required_files = manifest.get("required_files") or list(APP_UPDATE_REQUIRED_FILES)
    required_files = [name for name in required_files if name in APP_UPDATE_REQUIRED_FILES]

    file_entries = []
    for file_name in required_files:
        file_path = (update_dir / file_name).resolve()
        try:
            file_path.relative_to(update_dir)
        except ValueError:
            continue

        if not file_path.exists() or not file_path.is_file():
            continue

        file_entries.append({
            "name": file_name,
            "url": f"{base_url}/api/app-update/files/{file_name}",
            "sha256": sha256_file(file_path),
            "size": file_path.stat().st_size,
        })

    return {
        "app_name": "LMReplacer",
        "latest_version": str(manifest.get("latest_version") or DEFAULT_APP_UPDATE_VERSION),
        "published_at": manifest.get("published_at") or datetime.utcnow().isoformat(timespec="seconds") + "Z",
        "build_date": get_app_update_build_date(update_dir, manifest),
        "release_notes": manifest.get("release_notes") or "",
        "mandatory": bool(manifest.get("mandatory", False)),
        "required_files": required_files,
        "files": file_entries,
    }

@app.get("/api/defaults")
async def get_default_settings(request: Request):
    """Expose versioned LM Replacer default settings for desktop bootstrap."""
    return build_default_settings_payload(request)

@app.get("/api/server-runtime")
async def get_server_runtime():
    """Expose the vLLM runtime profile published by run_vllm.sh."""
    return load_runtime_profile(SERVER_RUNTIME_PROFILE_PATH)

@app.get("/api/vllm-runtime")
async def get_vllm_runtime():
    """Compatibility alias for clients looking for vLLM runtime settings."""
    return load_runtime_profile(SERVER_RUNTIME_PROFILE_PATH)

@app.get("/api/app-update")
async def get_app_update(request: Request):
    """Expose desktop app update metadata and file hashes."""
    return build_app_update_manifest(request)

@app.get("/api/app-update/files/{filename}")
async def download_app_update_file(filename: str):
    if filename not in APP_UPDATE_REQUIRED_FILES:
        raise HTTPException(status_code=404, detail="File not found")

    update_dir = get_app_update_dir()
    file_path = (update_dir / filename).resolve()
    try:
        file_path.relative_to(update_dir)
    except ValueError:
        raise HTTPException(status_code=404, detail="File not found")

    if not file_path.exists() or not file_path.is_file():
        raise HTTPException(status_code=404, detail="File not found")

    return FileResponse(
        str(file_path),
        media_type="application/octet-stream",
        filename=filename,
    )


@app.get("/updates/lmreplacer/lmreplacer.zip", include_in_schema=False)
@app.get("/updates/LMReplacer/lmreplacer.zip", include_in_schema=False)
async def download_lmreplacer_zip():
    """Serve the lmreplacer.zip update archive directly."""
    update_dir = get_app_update_dir()
    file_path = (update_dir / "lmreplacer.zip").resolve()
    try:
        file_path.relative_to(update_dir)
    except ValueError:
        raise HTTPException(status_code=404, detail="File not found")

    if not file_path.exists() or not file_path.is_file():
        raise HTTPException(status_code=404, detail="File not found")

    return FileResponse(
        str(file_path),
        media_type="application/zip",
        filename="lmreplacer.zip",
    )


@app.get("/api/config")
async def get_hub_config():
    """Expose model adaptation registry and settings to the frontend UI."""
    return {
        "model_adapters": MODEL_ADAPTERS,
        "default_model": DEFAULT_VLLM_MODEL,
        "server_runtime": load_runtime_profile(SERVER_RUNTIME_PROFILE_PATH),
    }

@app.get("/api/models")
async def get_active_models():
    """Proxy to fetch active models from the local vLLM server."""
    try:
        resp = await http_client.get("http://localhost:8000/v1/models")
        if resp.status_code == 200:
            return resp.json()
        return {"data": [{"id": DEFAULT_VLLM_MODEL}]}
    except Exception as e:
        return {"data": [{"id": DEFAULT_VLLM_MODEL}], "error": str(e)}

async def generate_prompt_summary(prompt: PromptShare) -> str:
    tool_names = []
    for tool in prompt.tools or []:
        if isinstance(tool, dict):
            tool_name = tool.get("name") or tool.get("function", {}).get("name")
            if tool_name:
                tool_names.append(tool_name)
        elif isinstance(tool, str):
            tool_names.append(tool)

    target_model = await resolve_target_model()
    payload = {
        "model": target_model,
        "messages": [
            {
                "role": "system",
                "content": (
                    "You write short catalog summaries for shared prompts. "
                    "Return exactly one concise sentence in Korean. "
                    "Do not use markdown, bullets, quotes, labels, or line breaks."
                ),
            },
            {
                "role": "user",
                "content": (
                    f"Title: {clip_text(prompt.title, 200)}\n"
                    f"Original input text description: {clip_text(prompt.description, 300)}\n"
                    f"Arguments: {', '.join(prompt.arguments) if prompt.arguments else 'None'}\n"
                    f"Example input: {clip_text(prompt.example_input, 500)}\n"
                    f"Operation method: {prompt.operation_method or 'Replace'}\n"
                    f"Tools: {', '.join(tool_names) if tool_names else 'None'}\n"
                    "Prompt content:\n"
                    f"{clip_text(prompt.prompt_content, 4000)}\n"
                    "System prompt:\n"
                    f"{clip_text(prompt.system_prompt, 1000)}"
                ),
            },
        ],
        "temperature": 0.2,
        "max_tokens": 120,
    }
    apply_model_specific_adaptation(payload, target_model)

    try:
        response = await http_client.post("http://localhost:8000/v1/chat/completions", json=payload)
        if response.status_code != 200:
            return normalize_prompt_summary(prompt.description or prompt.title, prompt.title)

        data = response.json()
        message = data.get("choices", [{}])[0].get("message", {})
        return normalize_prompt_summary(message.get("content", ""), prompt.description or prompt.title)
    except Exception:
        return normalize_prompt_summary(prompt.description or prompt.title, prompt.title)

# Helper to get client IP
def get_client_ip(request: Request) -> str:
    forwarded = request.headers.get("x-forwarded-for")
    if forwarded:
        return forwarded.split(",")[0].strip()
    return request.client.host

def hash_password(password: str) -> str:
    return bcrypt.hashpw(password.encode('utf-8'), bcrypt.gensalt()).decode('utf-8')

def verify_password(plain_password: str, hashed_password: str) -> bool:
    try:
        # Check if it's a bcrypt hash
        if hashed_password.startswith('$2b$'):
            return bcrypt.checkpw(plain_password.encode('utf-8'), hashed_password.encode('utf-8'))
        else:
            # Fallback for old plaintext passwords
            return plain_password == hashed_password
    except Exception:
        return False

def detect_raster_image_type(content: bytes) -> Optional[tuple[str, str]]:
    if len(content) < 12:
        return None

    # JPEG
    if content.startswith(b"\xFF\xD8\xFF"):
        return ("image/jpeg", ".jpg")

    # PNG
    if content.startswith(b"\x89PNG\r\n\x1a\n"):
        return ("image/png", ".png")

    # GIF
    if content.startswith(b"GIF87a") or content.startswith(b"GIF89a"):
        return ("image/gif", ".gif")

    # WebP (RIFF container + WEBP marker)
    if content.startswith(b"RIFF") and content[8:12] == b"WEBP":
        return ("image/webp", ".webp")

    return None

def looks_like_svg(content: bytes) -> bool:
    sample = content[:1024].lstrip().lower()
    return sample.startswith(b"<svg") or (sample.startswith(b"<?xml") and b"<svg" in sample)

@app.post("/api/prompts")
async def share_prompt(prompt: PromptShare):
    now = datetime.now()
    summary = await generate_prompt_summary(prompt)
    async with aiosqlite.connect(DB_PATH) as conn:
        cursor = await conn.cursor()
        
        # Check if exists
        await cursor.execute("SELECT created_at FROM shared_prompts WHERE creator_id = ? AND prompt_id = ?", 
                       (prompt.creator_id, prompt.prompt_id))
        row = await cursor.fetchone()
        
        if row:
            # Update
            await cursor.execute("""
                UPDATE shared_prompts SET
                    title = ?, description = ?, summary = ?, prompt_content = ?, system_prompt = ?, arguments = ?,
                    keywords = ?, rag_content = ?, department = ?, is_public = ?, 
                    example_input = ?, reasoning_effort = ?, enable_thinking = ?, operation_method = ?,
                    post_action_delay_seconds = ?, post_action_hotkey = ?, post_action_hotkey_modifiers = ?,
                    following_action_presets = ?, use_ai_following_action = ?, selected_following_action_preset_id = ?,
                    tools = ?,
                    last_run_prompt_content = ?, last_run_system_prompt = ?, last_run_at = ?,
                    shared_model_name = ?, shared_temperature = ?, shared_use_model_default_temperature = ?,
                    is_deleted = 0, updated_at = ?
                WHERE creator_id = ? AND prompt_id = ?
            """, (
                prompt.title, prompt.description, summary,
                prompt.prompt_content, prompt.system_prompt,
                json.dumps(prompt.arguments), json.dumps(prompt.keywords),
                prompt.rag_content, prompt.department, 1 if prompt.is_public else 0,
                prompt.example_input, prompt.reasoning_effort, prompt.enable_thinking, prompt.operation_method,
                prompt.post_action_delay_seconds, prompt.post_action_hotkey, prompt.post_action_hotkey_modifiers,
                json.dumps(prompt.following_action_presets), 1 if prompt.use_ai_following_action else 0,
                prompt.selected_following_action_preset_id,
                json.dumps(prompt.tools), 
                prompt.last_run_prompt_content, prompt.last_run_system_prompt,
                prompt.last_run_at,
                prompt.shared_model_name, prompt.shared_temperature, 1 if prompt.shared_use_model_default_temperature else 0,
                now, prompt.creator_id, prompt.prompt_id
            ))
        else:
            # Insert
            await cursor.execute("""
                INSERT INTO shared_prompts (
                    creator_id, prompt_id, parent_creator_id, parent_prompt_id,
                    title, description, summary, prompt_content, system_prompt, arguments, keywords,
                    rag_content, department, is_public, created_at, updated_at,
                    example_input, reasoning_effort, enable_thinking, operation_method,
                    post_action_delay_seconds,
                    post_action_hotkey,
                    post_action_hotkey_modifiers,
                    following_action_presets,
                    use_ai_following_action,
                    selected_following_action_preset_id,
                    tools,
                    last_run_prompt_content,
                    last_run_system_prompt,
                    last_run_at,
                    shared_model_name,
                    shared_temperature,
                    shared_use_model_default_temperature
                ) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
            """, (
                prompt.creator_id, prompt.prompt_id, prompt.parent_creator_id, prompt.parent_prompt_id,
                prompt.title, prompt.description, summary,
                prompt.prompt_content, prompt.system_prompt,
                json.dumps(prompt.arguments), json.dumps(prompt.keywords),
                prompt.rag_content, prompt.department, 1 if prompt.is_public else 0,
                now, now,
                prompt.example_input, prompt.reasoning_effort, prompt.enable_thinking, prompt.operation_method,
                prompt.post_action_delay_seconds,
                prompt.post_action_hotkey,
                prompt.post_action_hotkey_modifiers,
                json.dumps(prompt.following_action_presets),
                1 if prompt.use_ai_following_action else 0,
                prompt.selected_following_action_preset_id,
                json.dumps(prompt.tools),
                prompt.last_run_prompt_content,
                prompt.last_run_system_prompt,
                prompt.last_run_at,
                prompt.shared_model_name,
                prompt.shared_temperature,
                1 if prompt.shared_use_model_default_temperature else 0
            ))
        
        await conn.commit()
    return {"status": "success"}

async def update_last_run_by_identity(
    creator_id: str,
    prompt_id: str,
    data: PromptLastRunUpdate,
):
    async with aiosqlite.connect(DB_PATH) as conn:
        cursor = await conn.cursor()
        now = datetime.now()
        await cursor.execute("""
            UPDATE shared_prompts 
            SET last_run_prompt_content = ?, 
                last_run_system_prompt = ?, 
                last_run_at = ?
            WHERE creator_id = ? AND prompt_id = ?
        """, (data.prompt_content, data.system_prompt, now, creator_id, prompt_id))
        
        if cursor.rowcount == 0:
            raise HTTPException(status_code=404, detail="Prompt not found")
            
        await conn.commit()
    return {"status": "success"}


@app.put("/api/prompts/by-id/{prompt_id}/lastrun")
async def update_last_run_by_id(
    prompt_id: str,
    creator_id: str,
    data: PromptLastRunUpdate,
):
    return await update_last_run_by_identity(creator_id, prompt_id, data)


@app.put("/api/prompts/{creator_id}/{prompt_id}/lastrun")
async def update_last_run(
    creator_id: str,
    prompt_id: str,
    data: PromptLastRunUpdate,
):
    return await update_last_run_by_identity(creator_id, prompt_id, data)


@app.get("/api/prompts")
async def list_prompts(request: Request, user_id: Optional[str] = None):
    return await list_public_prompts(DB_PATH, user_id)

@app.get("/api/prompts/export")
async def export_prompts():
    """전체 프롬프트 데이터를 LLM이 참고할 수 있는 형태로 내보내기"""
    prompts = await export_public_prompts(DB_PATH)

    # 설명 텍스트 생성
    explanation = (
        "## 허브 프롬프트 데이터베이스 참고 자료\n\n"
        "아래는 LM Replacer 웹 허브에 공유된 모든 프롬프트 카드의 데이터입니다.\n"
        "각 프롬프트에는 다음 지표가 포함되어 있습니다:\n\n"
        "- **usage_count (사용 횟수)**: 이 프롬프트가 실제로 사용자들에 의해 실행된 총 횟수입니다. "
        "높을수록 실무에서 자주 활용되는 프롬프트입니다.\n"
        "- **like_count (좋아요 수)**: 사용자들이 이 프롬프트에 '좋아요'를 표시한 횟수입니다. "
        "높을수록 사용자 만족도가 높은 프롬프트입니다.\n\n"
        "이 데이터를 활용하여 프롬프트 개선 시 다음을 참고하세요:\n"
        "1. usage_count가 높은 프롬프트는 검증된 프롬프트이므로 그 패턴을 참고하세요.\n"
        "2. like_count가 높은 프롬프트는 결과 품질이 좋은 프롬프트이므로 스타일을 참고하세요.\n"
        "3. usage_count 대비 like_count가 낮은 프롬프트는 개선이 필요할 수 있습니다.\n"
    )
    
    return {
        "explanation": explanation,
        "prompts": prompts,
        "total_count": len(prompts),
        "exported_at": datetime.now().isoformat()
    }

async def get_prompt_by_identity(creator_id: str, prompt_id: str):
    row = await fetch_public_prompt_row(DB_PATH, creator_id, prompt_id)

    if not row:
        raise HTTPException(status_code=404, detail="Prompt not found")

    return serialize_prompt_row(row)


@app.get("/api/prompts/by-id/{prompt_id}")
async def get_prompt_by_id(prompt_id: str, creator_id: str):
    return await get_prompt_by_identity(creator_id, prompt_id)


@app.get("/api/prompts/{creator_id}/{prompt_id}")
async def get_prompt(creator_id: str, prompt_id: str):
    return await get_prompt_by_identity(creator_id, prompt_id)

# [New] Like sync API (UserID-based)
@app.post("/api/prompts/like")
async def toggle_like(like: LikeRequest, request: Request):
    user_ip = get_client_ip(request)
    async with aiosqlite.connect(DB_PATH) as conn:
        cursor = await conn.cursor()
        
        # Check if like exists for this UserID
        await cursor.execute(
            "SELECT 1 FROM prompt_likes WHERE creator_id = ? AND prompt_id = ? AND user_id = ?",
            (like.creator_id, like.prompt_id, like.user_id)
        )
        exists = await cursor.fetchone()

        desired_is_liked = like.is_liked
        if desired_is_liked is None:
            desired_is_liked = not bool(exists)

        if desired_is_liked:
            if not exists:
                await cursor.execute(
                    "INSERT INTO prompt_likes (creator_id, prompt_id, user_id, user_ip, created_at) VALUES (?, ?, ?, ?, ?)",
                    (like.creator_id, like.prompt_id, like.user_id, user_ip, datetime.now())
                )
            action = "liked"
        else:
            if exists:
                await cursor.execute(
                    "DELETE FROM prompt_likes WHERE creator_id = ? AND prompt_id = ? AND user_id = ?",
                    (like.creator_id, like.prompt_id, like.user_id)
                )
            action = "unliked"
        
        # Get new count
        await cursor.execute(
            "SELECT COUNT(*) FROM prompt_likes WHERE creator_id = ? AND prompt_id = ?",
            (like.creator_id, like.prompt_id)
        )
        count = (await cursor.fetchone())[0]
        
        await conn.commit()
    return {"status": "success", "action": action, "like_count": count}

async def get_like_state_by_identity(
    creator_id: str,
    prompt_id: str,
    user_id: str,
):
    async with aiosqlite.connect(DB_PATH) as conn:
        cursor = await conn.cursor()
        await cursor.execute(
            "SELECT COUNT(*) FROM prompt_likes WHERE creator_id = ? AND prompt_id = ?",
            (creator_id, prompt_id)
        )
        like_count = (await cursor.fetchone())[0]
        await cursor.execute(
            "SELECT 1 FROM prompt_likes WHERE creator_id = ? AND prompt_id = ? AND user_id = ?",
            (creator_id, prompt_id, user_id)
        )
        is_liked = await cursor.fetchone() is not None

    return {"status": "success", "is_liked": is_liked, "like_count": like_count}


@app.get("/api/prompts/by-id/{prompt_id}/like-state")
async def get_like_state_by_id(
    prompt_id: str,
    creator_id: str,
    user_id: str,
):
    return await get_like_state_by_identity(creator_id, prompt_id, user_id)


@app.get("/api/prompts/{creator_id}/{prompt_id}/like-state")
async def get_like_state(creator_id: str, prompt_id: str, user_id: str):
    return await get_like_state_by_identity(creator_id, prompt_id, user_id)


def evaluate_math(expression: str) -> str:
    """Safely evaluates math expression, supporting powers and scientific notation."""
    try:
        # ^ 를 Python에서 쓰는 ** 로 변환
        expr = expression.replace("^", "**")
        
        # [허용 문자 보강] 과학적 표기법(e, E) 및 제곱 연산(*) 추가
        # Strict Regex check to prevent RCE before eval
        import re
        if not re.match(r"^[0-9+\-*/(). eE*]+$", expr):
            return "Error: Invalid characters in expression"

        allowed_chars = "0123456789+-*/(). eE"
        clean_expr = "".join(c for c in expr if c in allowed_chars)
        
        # eval 사용 (제한된 환경 - __builtins__ 제거)
        result = eval(clean_expr, {"__builtins__": None}, {})
        return f"{result:.10f}".rstrip('0').rstrip('.')
    except Exception as e:
        return f"Error: {str(e)}"

def _validate_untrusted_script_body(script_body) -> str:
    if not isinstance(script_body, str):
        raise ValueError("Tool script_body must be a string")
    encoded_len = len(script_body.encode("utf-8"))
    if encoded_len == 0:
        raise ValueError("Tool script_body is empty")
    if encoded_len > MAX_SCRIPT_BODY_BYTES:
        raise ValueError("Tool script_body exceeds maximum size")
    return script_body

def _run_js_tool_worker(script: str, args_json: str, result_conn):
    try:
        import quickjs

        # Hard process-level limits (POSIX)
        if resource:
            try:
                resource.setrlimit(resource.RLIMIT_CPU, (JS_CPU_LIMIT_SECONDS, JS_CPU_LIMIT_SECONDS + 1))
                resource.setrlimit(resource.RLIMIT_AS, (JS_PROCESS_MEMORY_LIMIT_BYTES, JS_PROCESS_MEMORY_LIMIT_BYTES))
            except Exception as res_err:
                print(f"Failed to set POSIX resource limits: {res_err}")

        ctx = quickjs.Context()
        if hasattr(ctx, "set_memory_limit"):
            ctx.set_memory_limit(JS_CONTEXT_MEMORY_LIMIT_BYTES)
        if hasattr(ctx, "set_time_limit"):
            ctx.set_time_limit(JS_INSTRUCTION_LIMIT)
        if hasattr(ctx, "set_max_stack_size"):
            ctx.set_max_stack_size(256 * 1024)

        # Match the desktop client and tool guide: ArgsJson must be a JSON string.
        ctx.eval(f"var ArgsJson = {json.dumps(args_json)};")
        result = ctx.eval(script)
        result_conn.send({"ok": True, "result": str(result)})
    except Exception as e:
        try:
            result_conn.send({"ok": False, "error": str(e)})
        except Exception as send_err:
            print(f"Failed to send worker error payload: {send_err}; original error: {e}")
    finally:
        try:
            result_conn.close()
        except Exception:
            pass

def run_js_tool_sandboxed(script: str, args_json: str) -> str:
    script = _validate_untrusted_script_body(script)
    if not isinstance(args_json, str):
        raise ValueError("Tool arguments must be a string")
    if len(args_json.encode("utf-8")) > MAX_TOOL_ARGS_BYTES:
        raise ValueError("Tool arguments exceed maximum size")

    ctx = multiprocessing.get_context("spawn")
    parent_conn, child_conn = ctx.Pipe(duplex=False)
    process = ctx.Process(target=_run_js_tool_worker, args=(script, args_json, child_conn), daemon=True)
    process.start()
    child_conn.close()
    process.join(JS_WALL_TIMEOUT_SECONDS)

    if process.is_alive():
        process.kill()
        process.join(0.5)
        parent_conn.close()
        raise TimeoutError("Javascript execution timed out")

    if process.exitcode is None:
        parent_conn.close()
        raise RuntimeError("Javascript worker exited unexpectedly")

    if not parent_conn.poll():
        parent_conn.close()
        raise RuntimeError(f"Javascript worker failed (exit code {process.exitcode})")

    payload = parent_conn.recv()
    parent_conn.close()
    if payload.get("ok"):
        return payload.get("result", "")
    raise RuntimeError(payload.get("error", "Unknown Javascript execution error"))

def _enforce_test_prompt_rate_limit(request: Request):
    ip = get_client_ip(request)
    now = time.monotonic()
    bucket = _test_prompt_rate_buckets[ip]
    cutoff = now - TEST_PROMPT_RATE_LIMIT_WINDOW_SECONDS
    while bucket and bucket[0] < cutoff:
        bucket.popleft()
    if len(bucket) >= TEST_PROMPT_RATE_LIMIT_MAX_REQUESTS:
        raise HTTPException(status_code=429, detail="Rate limit exceeded for /api/prompts/test")
    bucket.append(now)

@app.get("/api/departments")
async def get_departments():
    """[Phase 3] 프론트엔드 동적 렌더링을 위한 판독계 메타데이터 제공"""
    departments = [
        {"id": "일반",     "label": "일반",     "css_class": "general",  "icon": "fa-hospital"},
        {"id": "신경계",   "label": "신경계",   "css_class": "neuro",    "icon": "fa-brain"},
        {"id": "복부계",   "label": "복부계",   "css_class": "abdomen",  "icon": "fa-circle-dot"},
        {"id": "소아계",   "label": "소아계",   "css_class": "pedia",    "icon": "fa-child"},
        {"id": "흉부계",   "label": "흉부계",   "css_class": "chest",    "icon": "fa-heart-pulse"},
        {"id": "근골격계", "label": "근골격계", "css_class": "bone",     "icon": "fa-bone"},
        {"id": "유방계",   "label": "유방계",   "css_class": "breast",   "icon": "fa-ribbon"},
        {"id": "비뇨생식계", "label": "비뇨생식계", "css_class": "urinary", "icon": "fa-venus-mars"},
        {"id": "인터벤션", "label": "인터벤션", "css_class": "interven", "icon": "fa-syringe"},
    ]
    return departments

@app.post("/api/prompts/test")
async def test_prompt(test: TestRequest, request: Request):
    try:
        _enforce_test_prompt_rate_limit(request)
        async with aiosqlite.connect(DB_PATH) as conn:
            conn.row_factory = aiosqlite.Row
            cursor = await conn.cursor()
            await cursor.execute("SELECT prompt_content, system_prompt, tools, enable_thinking FROM shared_prompts WHERE creator_id = ? AND prompt_id = ?",
                           (test.creator_id, test.prompt_id))
            row = await cursor.fetchone()
        
        if not row:
            return JSONResponse(status_code=404, content={"ok": False, "error": "Prompt_Not_Found", "message": "요청하신 프롬프트를 데이터베이스에서 찾을 수 없습니다."})
        
        # 1. Automatic Model Resolution
        try:
            target_model = await resolve_target_model()
        except:
            target_model = DEFAULT_VLLM_MODEL

        prompt_content = row["prompt_content"]
        system_prompt = row["system_prompt"] or ""
        user_prompt = re.sub(
            r"\{\s*text\s*\}",
            test.input_text or "",
            prompt_content or "",
            flags=re.IGNORECASE,
        )
        enable_thinking = bool(row["enable_thinking"])
        db_tools = json.loads(row["tools"]) if row["tools"] else []

        messages = [
            {"role": "system", "content": system_prompt},
            {"role": "user", "content": user_prompt}
        ]

        # 2. Adaptation logic
        final_payload = {
            "model": target_model,
            "messages": messages,
            "temperature": None, # Unspecified; will trigger Registry Smart Default in adaptation
            "max_tokens": 4096,
            "chat_template_kwargs": {"enable_thinking": enable_thinking},
        }

        # This will override temperature with 1.0/Registry value and apply Gemma defaults
        apply_model_specific_adaptation(final_payload, target_model)

        # 3. Format Tools
        formatted_tools = []
        for t in db_tools:
            if "function" in t:
                formatted_tools.append(t)
            else:
                try:
                    params = t.get("parameters_json")
                    if isinstance(params, str): params = json.loads(params)
                    formatted_tools.append({
                        "type": "function",
                        "function": {
                            "name": t.get("name"),
                            "description": t.get("description"),
                            "parameters": params or {"type": "object", "properties": {}}
                        }
                    })
                except: pass
        
        if formatted_tools:
            final_payload["tools"] = formatted_tools
            final_payload["tool_choice"] = "auto"

        # 4. Turn Loop
        turn_count = 0 
        total_prompt_tokens = 0
        total_completion_tokens = 0
        tool_logs = []
        start_time = time.perf_counter()
        
        while turn_count < 5:
            turn_count += 1
            try:
                response = await http_client.post("http://localhost:8000/v1/chat/completions", json=final_payload)
                if response.status_code != 200:
                    return JSONResponse(status_code=response.status_code, content={
                        "ok": False, 
                        "error": "vLLM_Error", 
                        "message": f"vLLM 서버 에러 ({response.status_code}): {response.text}"
                    })
                data = response.json()
            except httpx.ConnectError:
                return JSONResponse(status_code=503, content={
                    "ok": False, 
                    "error": "vLLM_Offline", 
                    "message": "vLLM 서버에 연결할 수 없습니다. 서버가 실행 중인지 확인하세요. (127.0.0.1:8000)"
                })
            except Exception as e:
                return JSONResponse(status_code=500, content={
                    "ok": False, 
                    "error": "Proxy_Execution_Error", 
                    "message": f"실행 중 예외 상황이 발생했습니다: {str(e)}"
                })

            # Accumulate usage
            usage = data.get("usage", {})
            total_prompt_tokens += usage.get("prompt_tokens", 0)
            total_completion_tokens += usage.get("completion_tokens", 0)

            msg = data["choices"][0]["message"]
            detect_and_fix_pseudo_tool_call(msg, db_tools)
            
            tool_calls = msg.get("tool_calls")
            if not tool_calls:
                elapsed = time.perf_counter() - start_time
                content = msg.get("content", "")
                
                # Append metrics footer similar to PopupForm panel1
                metrics_footer = (
                    "\n\n"
                    "--------------------------------------------------\n"
                    f"모델: {target_model} | 소요 시간: {elapsed:.2f}초\n"
                    f"사용 토큰: {total_prompt_tokens + total_completion_tokens} "
                    f"(P: {total_prompt_tokens}, C: {total_completion_tokens})\n"
                    f"Temperature: {final_payload.get('temperature', 'Default')}\n"
                    f"Reasoning: {enable_thinking}\n"
                    f"System: {system_prompt if system_prompt.strip() else '(blank)'}\n"
                )
                
                if tool_logs:
                    metrics_footer += "\n[Tool Execution Logs]\n" + "\n".join(tool_logs)
                else:
                    metrics_footer += "\n(No tool execution records)"
                
                return {"result": content + metrics_footer}
            
            messages.append(msg)
            for tool_call in tool_calls:
                tool_id = tool_call.get("id")
                tool_name = tool_call["function"]["name"]
                args_json = tool_call["function"]["arguments"]
                td = next((t for t in db_tools if t.get("name") == tool_name or t.get("function", {}).get("name") == tool_name), None)
                
                try:
                    if tool_name == "calculate":
                        result = evaluate_math(json.loads(args_json).get("expression", ""))
                    elif td and "script_body" in td:
                        result = run_js_tool_sandboxed(td.get("script_body"), args_json)
                    else:
                        result = f"Error: Tool '{tool_name}' not available on server."

                    messages.append({"role": "tool", "tool_call_id": tool_id, "name": tool_name, "content": result})
                    
                    # Record tool log
                    res_short = result[:200] + "..." if len(result) > 200 else result
                    tool_logs.append(f"[Tool] {tool_name}\n - Args: {args_json}\n - Res: {res_short}\n")

                except Exception as e:
                    err_msg = f"Error: {str(e)}"
                    messages.append({"role": "tool", "tool_call_id": tool_id, "name": tool_name, "content": err_msg})
                    tool_logs.append(f"[Tool] {tool_name} (FAILED)\n - Args: {args_json}\n - Res: {err_msg}\n")
        
        # Log Test Prompt activity
        try:
            transcript = (
                ">>> [TEST REQUEST] >>>\n"
                f"Model: {target_model}\n"
                f"Input: {test.input_text}\n"
                f"Payload: {json.dumps(final_payload, indent=2, ensure_ascii=False)}\n"
                "<<< [FINAL RESULT] <<<\n"
                f"{msg.get('content', '')}"
            )
            log_activity("Test Prompt Execution", transcript)
        except: pass
        
        return {"result": "(Loop limit reached)"}


    except Exception as outer_e:
        return JSONResponse(status_code=500, content={
            "ok": False, 
            "error": "Internal_Server_Error", 
            "message": f"서버 내부 오류: {str(outer_e)}"
        })

async def unshare_prompt_by_identity(creator_id: str, prompt_id: str):
    async with aiosqlite.connect(DB_PATH) as conn:
        cursor = await conn.cursor()
        await cursor.execute("UPDATE shared_prompts SET is_public = 0, is_deleted = 1, updated_at = ? WHERE creator_id = ? AND prompt_id = ?", 
                       (datetime.now(), creator_id, prompt_id))
        await conn.commit()
    return {"status": "success"}


@app.delete("/api/prompts/by-id/{prompt_id}")
async def unshare_prompt_by_id(prompt_id: str, creator_id: str):
    return await unshare_prompt_by_identity(creator_id, prompt_id)


@app.delete("/api/prompts/{creator_id}/{prompt_id}")
async def unshare_prompt(creator_id: str, prompt_id: str):
    return await unshare_prompt_by_identity(creator_id, prompt_id)


@app.post("/api/prompts/usage")
async def record_usage(usage: UsageRecord):
    async with aiosqlite.connect(DB_PATH) as conn:
        cursor = await conn.cursor()
        await cursor.execute("INSERT INTO prompt_usage (creator_id, prompt_id, user_id, used_at) VALUES (?, ?, ?, ?)",
                       (usage.creator_id, usage.prompt_id, usage.user_id, datetime.now()))
        await conn.commit()
    return {"status": "success"}

@app.post("/v1/chat/completions")
async def proxy_chat_completions(request: Request):
    """
    [Phase 3] AI Gateway Proxy
    - Routes client requests to local vLLM.
    - Resolves model if empty.
    - Adapts Gemma-4 Thinking mode.
    """
    try:
        payload = await request.json()
    except Exception:
        raise HTTPException(status_code=400, detail="Invalid JSON payload")

    target_model = payload.get("model")
    
    # 1. Automatic Model Resolution
    if not target_model:
        try:
            model_resp = await http_client.get("http://localhost:8000/v1/models")
            if model_resp.status_code == 200:
                models_data = model_resp.json()
                if models_data.get("data"):
                    target_model = models_data["data"][0]["id"]
        except Exception: pass
        
        if not target_model:
            target_model = DEFAULT_VLLM_MODEL
        
        payload["model"] = target_model

    # 2. Model-Specific Adaptation (Gemma-4, etc.)
    apply_model_specific_adaptation(payload, target_model)

    # 3. Forward to vLLM
    try:
        headers = {
            key: value
            for key, value in request.headers.items()
            if key.lower() not in ["host", "content-length"]
        }
        resp = await http_client.post(
            "http://localhost:8000/v1/chat/completions",
            json=payload,
            headers=headers
        )
        
        # Log Communication
        try:
            transcript = (
                ">>> [REQUEST] >>>\n"
                f"{json.dumps(payload, indent=2, ensure_ascii=False)}\n"
                "<<< [RESPONSE] <<<\n"
                f"{resp.text}"
            )
            log_activity("API Proxy Communication", transcript)
        except: pass

        try:
            return JSONResponse(status_code=resp.status_code, content=resp.json())
        except:
            # Fallback if vLLM returns non-JSON (like an error page)
            return JSONResponse(status_code=resp.status_code, content={
                "ok": False,
                "error": "vLLM_Non_JSON_Response",
                "message": resp.text
            })
    except Exception as e:
        return JSONResponse(status_code=502, content={
            "ok": False,
            "error": "vLLM_Connection_Failed",
            "message": f"vLLM 서버에 접근할 수 없습니다: {str(e)}"
        })


# ==================== Forum API ====================

@app.post("/api/forum")
async def create_forum_post(post: ForumPostCreate, request: Request):
    if not post.author_ip:
        post.author_ip = get_client_ip(request)
    now = datetime.now()
    async with aiosqlite.connect(DB_PATH) as conn:
        cursor = await conn.cursor()
        
        await cursor.execute("""
            INSERT INTO forum_posts (title, content, author_name, password, 
                                     prompt_creator_id, prompt_prompt_id, author_ip, created_at, updated_at)
            VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?)
        """, (
            post.title, post.content, post.author_name or "익명", hash_password(post.password),
            post.prompt_creator_id, post.prompt_prompt_id, post.author_ip, now, now
        ))
        
        post_id = cursor.lastrowid
        await conn.commit()
    return {"status": "success", "post_id": post_id}

@app.get("/api/forum")
async def list_forum_posts(
    page: int = 1, 
    limit: int = 15,
    title: Optional[str] = None,
    author: Optional[str] = None,
    prompt_title: Optional[str] = None,
    prompt_creator: Optional[str] = None,
    prompt_department: Optional[str] = None
):
    offset = (page - 1) * limit
    async with aiosqlite.connect(DB_PATH) as conn:
        conn.row_factory = aiosqlite.Row
        cursor = await conn.cursor()
        
        # Build filter query
        where_clauses = ["1=1"]
        params = []
        
        if title:
            where_clauses.append("f.title LIKE ?")
            params.append(f"%{title}%")
        if author:
            where_clauses.append("f.author_name LIKE ?")
            params.append(f"%{author}%")
        if prompt_title:
            where_clauses.append("sp.title LIKE ?")
            params.append(f"%{prompt_title}%")
        if prompt_creator:
            where_clauses.append("f.prompt_creator_id LIKE ?")
            params.append(f"%{prompt_creator}%")
        if prompt_department:
            if prompt_department.lower() == "none":
                where_clauses.append("sp.creator_id IS NULL")
            else:
                where_clauses.append("sp.department = ?")
                params.append(prompt_department)
            
        where_sql = " AND ".join(where_clauses)
        
        # Get total count
        count_query = f"""
            SELECT COUNT(*) as cnt 
            FROM forum_posts f
            LEFT JOIN shared_prompts sp 
                ON f.prompt_creator_id = sp.creator_id AND f.prompt_prompt_id = sp.prompt_id
                AND sp.is_public = 1 AND sp.is_deleted = 0
            WHERE {where_sql}
        """
        await cursor.execute(count_query, params)
        total = (await cursor.fetchone())["cnt"]
        
        # Get posts
        query = f"""
            SELECT f.id, f.title, f.author_name, f.created_at, f.updated_at,
                   f.prompt_creator_id, f.prompt_prompt_id,
                   sp.title as prompt_title,
                   (SELECT COUNT(*) FROM forum_images fi WHERE fi.post_id = f.id) as image_count,
                   (SELECT COUNT(*) FROM forum_comments fc WHERE fc.post_id = f.id) as comment_count
            FROM forum_posts f
            LEFT JOIN shared_prompts sp 
                ON f.prompt_creator_id = sp.creator_id AND f.prompt_prompt_id = sp.prompt_id
                AND sp.is_public = 1 AND sp.is_deleted = 0
            WHERE {where_sql}
            ORDER BY f.created_at DESC
            LIMIT ? OFFSET ?
        """
        await cursor.execute(query, params + [limit, offset])
        
        posts = [dict(row) for row in await cursor.fetchall()]
        
    return {
        "posts": posts,
        "total": total,
        "page": page,
        "total_pages": (total + limit - 1) // limit if total > 0 else 1
    }

@app.get("/api/forum/{post_id}")
async def get_forum_post(post_id: int):
    async with aiosqlite.connect(DB_PATH) as conn:
        conn.row_factory = aiosqlite.Row
        cursor = await conn.cursor()
        
        await cursor.execute("SELECT * FROM forum_posts WHERE id = ?", (post_id,))
        row = await cursor.fetchone()
        if not row:
            raise HTTPException(status_code=404, detail="Post not found")
        
        post = dict(row)
        # Remove password from response
        post.pop("password", None)
        
        # Get images
        await cursor.execute("SELECT id, filename, original_name, created_at FROM forum_images WHERE post_id = ?", (post_id,))
        post["images"] = [dict(img) for img in await cursor.fetchall()]
        
        # Get linked prompt data if exists
        if post.get("prompt_creator_id") and post.get("prompt_prompt_id"):
            await cursor.execute("""
                SELECT title, description, prompt_content, system_prompt, arguments, keywords,
                       department, reasoning_effort, operation_method, tools, creator_id, prompt_id,
                       post_action_delay_seconds, post_action_hotkey, post_action_hotkey_modifiers,
                       following_action_presets, use_ai_following_action, selected_following_action_preset_id,
                       last_run_prompt_content, last_run_system_prompt, last_run_at
                FROM shared_prompts 
                WHERE creator_id = ?
                  AND prompt_id = ?
                  AND is_public = 1
                  AND is_deleted = 0
            """, (post["prompt_creator_id"], post["prompt_prompt_id"]))
            prompt_row = await cursor.fetchone()
            if prompt_row:
                prompt_data = dict(prompt_row)
                prompt_data["arguments"] = json.loads(prompt_data["arguments"]) if prompt_data["arguments"] else []
                prompt_data["keywords"] = json.loads(prompt_data["keywords"]) if prompt_data["keywords"] else []
                prompt_data["tools"] = json.loads(prompt_data["tools"]) if prompt_data["tools"] else []
                prompt_data["following_action_presets"] = json.loads(prompt_data["following_action_presets"]) if prompt_data.get("following_action_presets") else []
                post["linked_prompt"] = prompt_data
            else:
                post["linked_prompt"] = None
        else:
            post["linked_prompt"] = None
        
        # Get comments
        await cursor.execute("SELECT id, content, author_name, author_ip, created_at FROM forum_comments WHERE post_id = ? ORDER BY created_at ASC", (post_id,))
        post["comments"] = [dict(comment) for comment in await cursor.fetchall()]
    return post

@app.delete("/api/forum/{post_id}")
async def delete_forum_post(post_id: int, req: ForumDeleteRequest):
    async with aiosqlite.connect(DB_PATH) as conn:
        conn.row_factory = aiosqlite.Row
        cursor = await conn.cursor()
        
        await cursor.execute("SELECT password FROM forum_posts WHERE id = ?", (post_id,))
        row = await cursor.fetchone()
        if not row:
            raise HTTPException(status_code=404, detail="Post not found")
        
        if not verify_password(req.password, row["password"]):
            raise HTTPException(status_code=403, detail="비밀번호가 일치하지 않습니다.")
        
        # Delete images from disk
        await cursor.execute("SELECT filename FROM forum_images WHERE post_id = ?", (post_id,))
        for img in await cursor.fetchall():
            filepath = UPLOAD_DIR_PATH / img["filename"]
            if filepath.exists():
                filepath.unlink()
        
        # Delete from DB (cascade should handle forum_images)
        await cursor.execute("DELETE FROM forum_images WHERE post_id = ?", (post_id,))
        await cursor.execute("DELETE FROM forum_posts WHERE id = ?", (post_id,))
        
        await conn.commit()
    return {"status": "success"}

@app.put("/api/forum/{post_id}")
async def update_forum_post(post_id: int, req: ForumPostUpdateRequest):
    async with aiosqlite.connect(DB_PATH) as conn:
        conn.row_factory = aiosqlite.Row
        cursor = await conn.cursor()

        await cursor.execute("SELECT password FROM forum_posts WHERE id = ?", (post_id,))
        row = await cursor.fetchone()
        if not row:
            raise HTTPException(status_code=404, detail="Post not found")

        if not verify_password(req.password, row["password"]):
            raise HTTPException(status_code=403, detail="비밀번호가 일치하지 않습니다.")

        title = req.title.strip()
        content = req.content.strip()
        if not title:
            raise HTTPException(status_code=400, detail="제목을 입력하세요.")
        if not content:
            raise HTTPException(status_code=400, detail="내용을 입력하세요.")

        await cursor.execute(
            "UPDATE forum_posts SET title = ?, content = ?, updated_at = ? WHERE id = ?",
            (title, content, datetime.now(), post_id)
        )
        await conn.commit()

    return {"status": "success"}

@app.post("/api/forum/{post_id}/comments")
async def create_forum_comment(post_id: int, req: ForumCommentRequest, request: Request):
    async with aiosqlite.connect(DB_PATH) as conn:
        cursor = await conn.cursor()
        
        # Verify post exists
        await cursor.execute("SELECT id FROM forum_posts WHERE id = ?", (post_id,))
        if not await cursor.fetchone():
            raise HTTPException(status_code=404, detail="Post not found")
            
        await cursor.execute(
            "INSERT INTO forum_comments (post_id, content, author_name, password, author_ip, created_at) VALUES (?, ?, ?, ?, ?, ?)",
            (post_id, req.content.strip(), req.author_name.strip() or "익명", hash_password(req.password), get_client_ip(request), datetime.now())
        )
        comment_id = cursor.lastrowid
        await conn.commit()
        
    return {"status": "success", "comment_id": comment_id}

@app.delete("/api/forum/{post_id}/comments/{comment_id}")
async def delete_forum_comment(post_id: int, comment_id: int, req: ForumDeleteRequest):
    async with aiosqlite.connect(DB_PATH) as conn:
        conn.row_factory = aiosqlite.Row
        cursor = await conn.cursor()
        
        await cursor.execute("SELECT password FROM forum_comments WHERE id = ? AND post_id = ?", (comment_id, post_id))
        row = await cursor.fetchone()
        if not row:
            raise HTTPException(status_code=404, detail="Comment not found")
            
        if not verify_password(req.password, row["password"]):
            raise HTTPException(status_code=403, detail="비밀번호가 일치하지 않습니다.")
            
        await cursor.execute("DELETE FROM forum_comments WHERE id = ? AND post_id = ?", (comment_id, post_id))
        await conn.commit()
        
    return {"status": "success"}

@app.put("/api/forum/{post_id}/comments/{comment_id}")
async def update_forum_comment(post_id: int, comment_id: int, req: ForumCommentUpdateRequest):
    async with aiosqlite.connect(DB_PATH) as conn:
        conn.row_factory = aiosqlite.Row
        cursor = await conn.cursor()

        await cursor.execute("SELECT password FROM forum_comments WHERE id = ? AND post_id = ?", (comment_id, post_id))
        row = await cursor.fetchone()
        if not row:
            raise HTTPException(status_code=404, detail="Comment not found")

        if not verify_password(req.password, row["password"]):
            raise HTTPException(status_code=403, detail="비밀번호가 일치하지 않습니다.")

        content = req.content.strip()
        if not content:
            raise HTTPException(status_code=400, detail="댓글 내용을 입력하세요.")

        await cursor.execute(
            "UPDATE forum_comments SET content = ? WHERE id = ? AND post_id = ?",
            (content, comment_id, post_id)
        )
        await conn.commit()

    return {"status": "success"}

@app.post("/api/forum/{post_id}/images")
async def upload_forum_image(post_id: int, file: UploadFile = File(...)):
    async with aiosqlite.connect(DB_PATH) as conn:
        cursor = await conn.cursor()
        
        # 1. Preliminary integrity check: avoid processing file if post doesn't exist
        await cursor.execute("SELECT 1 FROM forum_posts WHERE id = ?", (post_id,))
        if not await cursor.fetchone():
            raise HTTPException(status_code=404, detail="대상 게시물을 찾을 수 없습니다.")

        # 2. File validation & temporary storage
        # Note: We read the file only after confirming the post ID is initially valid.
        MAX_SIZE = 5 * 1024 * 1024
        content = await file.read()
        if len(content) > MAX_SIZE:
            raise HTTPException(status_code=413, detail="파일 크기가 5MB를 초과합니다.")
        
        if looks_like_svg(content):
            raise HTTPException(status_code=400, detail="SVG 이미지는 허용되지 않습니다.")

        detected_type = detect_raster_image_type(content)
        if detected_type is None:
            raise HTTPException(status_code=400, detail="지원하지 않는 이미지 형식입니다. (JPEG, PNG, GIF, WebP)")

        _, ext = detected_type
        filename = f"{uuid.uuid4().hex}{ext}"
        filepath = UPLOAD_DIR_PATH / filename
        
        # Write to disk
        with open(filepath, "wb") as f:
            f.write(content)
        
        # 3. Defensive audit: final check before committing to DB to prevent orphaned files
        # Handles cases where the post might have been deleted between the initial check and now.
        await cursor.execute("SELECT 1 FROM forum_posts WHERE id = ?", (post_id,))
        if not await cursor.fetchone():
            try:
                if filepath.exists():
                    filepath.unlink()
            except Exception as cleanup_err:
                print(f"[Defensive Fix] Failed to delete orphaned file {filepath}: {cleanup_err}")
            raise HTTPException(status_code=404, detail="업로드 처리 중 대상 게시물이 삭제되었습니다.")

        # 4. Finalize DB entry
        await cursor.execute(
            "INSERT INTO forum_images (post_id, filename, original_name, created_at) VALUES (?, ?, ?, ?)",
            (post_id, filename, file.filename, datetime.now())
        )
        image_id = cursor.lastrowid
        await conn.commit()
        
    return {"status": "success", "image_id": image_id, "filename": filename, "url": f"/uploads/{filename}"}

@app.get("/uploads/{filename}")
async def serve_upload(filename: str):
    safe_name = os.path.basename(filename)
    filepath = (UPLOAD_DIR_PATH / safe_name).resolve()
    if not filepath.is_file() or filepath.parent != UPLOAD_DIR_PATH:
        raise HTTPException(status_code=404, detail="File not found")

    media_type_by_ext = {
        ".jpg": "image/jpeg",
        ".png": "image/png",
        ".gif": "image/gif",
        ".webp": "image/webp",
    }
    ext = filepath.suffix.lower()
    media_type = media_type_by_ext.get(ext)
    if media_type is None:
        raise HTTPException(status_code=404, detail="File not found")

    return FileResponse(
        path=str(filepath),
        media_type=media_type,
        headers={"X-Content-Type-Options": "nosniff"},
    )

@app.get("/unshare_confirm.html")
async def unshare_confirm():
    return HTMLResponse(content="""
    <html>
        <body>
            <h1>공유 취소 완료</h1>
            <p>선택하신 프롬프트가 허브에서 성공적으로 제거되었습니다.</p>
            <button onclick="window.location.href='/'">홈으로 이동</button>
        </body>
    </html>
    """)

def public_asset_response(asset_name: str) -> FileResponse:
    relative_path, media_type = PUBLIC_ASSETS[asset_name]
    return FileResponse(WEB_ROOT / relative_path, media_type=media_type)


@app.get("/", include_in_schema=False)
async def serve_index():
    return public_asset_response("index.html")


@app.get("/index.html", include_in_schema=False)
async def serve_index_file():
    return public_asset_response("index.html")


@app.get("/style.css", include_in_schema=False)
async def serve_style():
    return public_asset_response("style.css")


@app.get("/app_v2.js", include_in_schema=False)
async def serve_app_script():
    return public_asset_response("app_v2.js")


@app.get("/safe_rendering.js", include_in_schema=False)
async def serve_safe_rendering_script():
    return public_asset_response("safe_rendering.js")


@app.get("/prompt_filtering.js", include_in_schema=False)
async def serve_prompt_filtering_script():
    return public_asset_response("prompt_filtering.js")


if __name__ == "__main__":
    import uvicorn
    uvicorn.run(app, host="0.0.0.0", port=5000)
