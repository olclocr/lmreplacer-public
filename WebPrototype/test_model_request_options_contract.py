import asyncio
import copy
import hashlib
import importlib
import json
import os
import sys
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

import httpx


WEB_ROOT = Path(__file__).resolve().parent
MODELS = [("google/gemma-4-26b", "gemma"), (" GEMMA-4:test ", "gemma"), ("openai/gpt-oss-120b", "gpt"), ("gpt-oss-20b", "gpt"), ("proxy/GPT-OSS-20b", "gpt"), ("proxy/qwen3.6-27b-instruct", "qwen"), ("qwen3.6-27b-gemma-4", "qwen"), ("openai/gpt-oss-qwen3.6-27b", "gpt"), ("other", "unknown"), ("gpt-oss", "unknown"), ("gemma-3", "unknown"), ("", "unknown")]


class ModelRequestOptionsContractTests(unittest.IsolatedAsyncioTestCase):
    @classmethod
    def setUpClass(cls):
        test_root = WEB_ROOT.parent / ".review_tmp"
        test_root.mkdir(exist_ok=True)
        cls.sandbox = tempfile.TemporaryDirectory(prefix="hub-model-options-", dir=test_root)
        cls.root = Path(cls.sandbox.name).resolve()
        assert cls.root.is_relative_to(test_root.resolve())
        sys.path.insert(0, str(WEB_ROOT))
        previous = Path.cwd()
        try:
            os.chdir(cls.root)
            cls.hub = importlib.import_module("hub_server")
        finally:
            os.chdir(previous)
        cls.captures = []

    @classmethod
    def tearDownClass(cls):
        raw = json.dumps(cls.captures, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
        print("Hub model options captures SHA256=" + hashlib.sha256(raw).hexdigest())
        print("Hub model options canonical captures=" + str(len(cls.captures)))
        schema = json.dumps(cls.hub.app.openapi(), sort_keys=True, separators=(",", ":")).encode("utf-8")
        print("Hub model options OpenAPI SHA256=" + hashlib.sha256(schema).hexdigest())
        if sys.path and sys.path[0] == str(WEB_ROOT):
            sys.path.pop(0)
        sys.modules.pop("hub_server", None)
        cls.sandbox.cleanup()

    async def test_thinking_sampling_and_reference_contract(self):
        for target, kind in MODELS:
            for thinking in (None, False, True, 0, 1, "true", "", [], {}):
                with self.subTest(model=target, thinking=thinking):
                    messages = [{"role": "user", "content": "fixture 한글"}]
                    kwargs = {"enable_thinking": thinking, "keep": 7}
                    payload = {"model": target, "messages": messages, "chat_template_kwargs": kwargs, "reasoning_effort": "stale", "temperature": None, "top_p": None, "top_k": None, "other": "untouched"}
                    expected = copy.deepcopy(payload)
                    expected.pop("reasoning_effort")
                    if kind in ("gpt", "qwen"):
                        expected.pop("chat_template_kwargs")
                        expected["reasoning_effort"] = ("high" if thinking is True else "low") if kind == "gpt" else ("default" if thinking is True else "none")
                    elif kind == "gemma":
                        expected.update(temperature=1.0, top_p=0.95, top_k=64)
                        expected["chat_template_kwargs"] = {"enable_thinking": False if thinking is None else thinking}
                    else:
                        expected["chat_template_kwargs"] = {"keep": 7}
                    self.assertIsNone(self.hub.apply_model_specific_adaptation(payload, target))
                    self.assertEqual(expected, payload)
                    self.assertIs(messages, payload["messages"])
                    self.assertEqual({"keep": 7} if kind == "unknown" else {"enable_thinking": thinking, "keep": 7}, kwargs)
                    self.captures.append({"model": target, "thinking": thinking, "output": payload})
        for value in ("missing", None, 0, False, "explicit", 0.25):
            payload = {} if value == "missing" else {"temperature": value, "top_p": value, "top_k": value}
            self.hub.apply_model_specific_adaptation(payload, "gemma-4")
            for field, default in (("temperature", 1.0), ("top_p", 0.95), ("top_k", 64)):
                self.assertEqual(default if value in ("missing", None) else value, payload[field])
            self.assertEqual({"enable_thinking": False}, payload["chat_template_kwargs"])
            self.captures.append(payload)
        registry = self.hub.MODEL_ADAPTERS
        before = copy.deepcopy(registry)
        try:
            registry["fixture-special"] = {"temperature": 0.9, "top_p": None, "top_k": 0}
            registry["gemma"] = {"temperature": 8}
            payload = {}
            self.hub.apply_model_specific_adaptation(payload, "fixture-special")
            self.assertEqual({"temperature": 0.9, "top_k": 0, "chat_template_kwargs": {"enable_thinking": False}}, payload)
            self.captures.append(payload)
            payload = {}
            self.hub.apply_model_specific_adaptation(payload, "gemma-4")
            self.assertEqual(1.0, payload["temperature"])
            self.captures.append(payload)
        finally:
            registry.clear()
            registry.update(before)
        self.assertEqual(before, registry)

    async def test_malformed_inputs_and_partial_mutation(self):
        cases = [("other", {"chat_template_kwargs": None, "reasoning_effort": "stale"}, AttributeError, {"chat_template_kwargs": None}), ("other", {"chat_template_kwargs": [], "reasoning_effort": "stale"}, TypeError, {"chat_template_kwargs": []}), ("gemma-4", {"chat_template_kwargs": True, "reasoning_effort": "stale"}, AttributeError, {"chat_template_kwargs": True, "reasoning_effort": "stale"}), ("gpt-oss-20b", {"chat_template_kwargs": "yes", "reasoning_effort": "stale"}, AttributeError, {"chat_template_kwargs": "yes", "reasoning_effort": "stale"}), (None, {"reasoning_effort": "stale"}, AttributeError, {}), (42, {"reasoning_effort": "stale"}, AttributeError, {}), ("other", None, AttributeError, None), ("other", [], AttributeError, [])]
        for target, payload, error, after in cases:
            with self.subTest(model=target, payload=payload):
                with self.assertRaises(error) as observed:
                    self.hub.apply_model_specific_adaptation(payload, target)
                self.assertEqual(after, payload)
                self.captures.append({"model": target, "partial": payload, "error": str(observed.exception), "type": error.__name__})
        for target, expected in (("other", {}), ("gpt-oss-20b", {"reasoning_effort": "low"}), ("qwen3.6-27b", {"reasoning_effort": "none"})):
            payload = {}
            self.hub.apply_model_specific_adaptation(payload, target)
            self.assertEqual(expected, payload)
            self.captures.append(payload)
        self.assertEqual("model i", self.hub.normalized_model_name("  MODEL I  "))
        for value in (None, "", 0, False):
            self.assertEqual("", self.hub.normalized_model_name(value))

    async def test_proxy_payload_headers_errors_cancellation_and_recovery(self):
        activity = self.root / "proxy.log"
        async with httpx.AsyncClient(transport=httpx.ASGITransport(app=self.hub.app, raise_app_exceptions=False), base_url="http://fixture") as client:
            async def case(name, payload, resolved="fixture-model", mode="json", status=200, expected_status=None):
                requests = []
                model_requests = []
                async def upstream(request):
                    self.assertEqual("localhost", request.url.host)
                    if request.url.path == "/v1/models":
                        model_requests.append(str(request.url))
                        return httpx.Response(404) if resolved is None else httpx.Response(200, json={"data": [{"id": resolved}]})
                    self.assertEqual("/v1/chat/completions", request.url.path)
                    requests.append(json.loads(request.content))
                    self.assertEqual("Bearer fixture-only", request.headers["authorization"])
                    self.assertEqual("fixture header", request.headers["x-fixture"])
                    self.assertEqual("localhost:8000", request.headers["host"])
                    self.assertEqual(str(len(request.content)), request.headers["content-length"])
                    if mode == "offline":
                        raise httpx.ConnectError("fixture connection failure", request=request)
                    if mode == "text":
                        return httpx.Response(status, text="<fixture upstream text>")
                    return httpx.Response(status, json={"fixture": "reply", "unicode": "한글"})
                async with httpx.AsyncClient(transport=httpx.MockTransport(upstream)) as api:
                    with patch.object(self.hub, "http_client", api), patch.object(self.hub, "ACTIVITY_LOG_PATH", activity):
                        response = await client.post("/v1/chat/completions", json=payload, headers={"Authorization": "Bearer fixture-only", "X-Fixture": "fixture header"})
                self.assertEqual(expected_status if expected_status is not None else status, response.status_code)
                if requests:
                    self.assertEqual(payload["messages"], requests[0]["messages"])
                    self.assertEqual(payload.get("model") or resolved or self.hub.DEFAULT_VLLM_MODEL, requests[0]["model"])
                    self.assertEqual(bool(not payload.get("model")), bool(model_requests))
                body = response.json() if response.headers.get("content-type", "").startswith("application/json") else response.text
                if mode == "text":
                    self.assertEqual({"ok": False, "error": "vLLM_Non_JSON_Response", "message": "<fixture upstream text>"}, body)
                if mode == "offline":
                    self.assertEqual("vLLM_Connection_Failed", body["error"])
                self.captures.append({"case": name, "status": response.status_code, "response": body, "upstream": requests, "model_requests": model_requests})
            for target, kind in MODELS[:9]:
                for thinking in (False, True):
                    await case(kind + "/" + target + "/" + str(thinking), {"model": target, "messages": [{"role": "user", "content": " fixture 한글 \n"}], "chat_template_kwargs": {"enable_thinking": thinking, "keep": "fixture"}, "reasoning_effort": "stale"})
            for resolved in ("openai/gpt-oss-20b", "google/gemma-4-26b", None):
                await case("automatic model " + str(resolved), {"messages": [], "chat_template_kwargs": {"enable_thinking": True}}, resolved=resolved)
            for mode, status in (("json", 429), ("text", 502), ("offline", 502)):
                await case(mode, {"model": "other", "messages": []}, mode=mode, status=status)
            await case("invalid thinking", {"model": "other", "messages": [], "chat_template_kwargs": None}, expected_status=500)
            bad = await client.post("/v1/chat/completions", content=b"{", headers={"content-type": "application/json"})
            self.assertEqual(400, bad.status_code)
            self.assertEqual({"detail": "Invalid JSON payload"}, bad.json())
            self.captures.append(bad.json())
            for payload in (None, []):
                response = await client.post("/v1/chat/completions", content=json.dumps(payload), headers={"content-type": "application/json"})
                self.assertEqual(500, response.status_code)
            started = asyncio.Event()
            async def blocked(request):
                started.set()
                await asyncio.Event().wait()
            async with httpx.AsyncClient(transport=httpx.MockTransport(blocked)) as api:
                with patch.object(self.hub, "http_client", api):
                    pending = asyncio.create_task(client.post("/v1/chat/completions", json={"model": "other", "messages": []}))
                    await asyncio.wait_for(started.wait(), 2)
                    pending.cancel()
                    with self.assertRaises(asyncio.CancelledError):
                        await pending
            await case("after cancel recovery", {"model": "other", "messages": []})
        log = activity.read_text(encoding="utf-8")
        self.assertIn("API Proxy Communication", log)
        self.assertNotIn("fixture-only", log)


if __name__ == "__main__":
    unittest.main()
