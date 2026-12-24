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


class DefaultsDesktopContractTests(unittest.IsolatedAsyncioTestCase):
    async def test_actual_defaults_runtime_shapes_and_origins(self):
        test_root = WEB_ROOT.parent / ".review_tmp"
        test_root.mkdir(exist_ok=True)
        captures, fixtures = [], []
        with tempfile.TemporaryDirectory(prefix="hub-default-contract-", dir=test_root) as directory:
            root = Path(directory).resolve()
            self.assertTrue(root.is_relative_to(test_root.resolve()))
            previous = Path.cwd()
            sys.path.insert(0, str(WEB_ROOT))
            try:
                os.chdir(root)
                hub = importlib.import_module("hub_server")
            finally:
                os.chdir(previous)
            try:
                profile = root / "runtime.json"
                cases = [("missing", None, None), ("invalid JSON", "{ malformed", None), ("null root", "null", None), ("array root", "[]", None), ("empty profile", "{}", None)]
                for value, expected in [(None, None), (0, None), (-1, None), (8192, 8192), ("16384", 16384), (16384.0, 16384), (8192.5, None), ("bad", None), (True, None), ([1], None), ({"x": 1}, None), (9223372036854775807, 9223372036854775807), (9223372036854775808, None)]:
                    cases.append(("max length " + repr(value), json.dumps({"max_model_len": value, "future": {"retained": [1, "fixture"]}}), expected))
                cases.extend([("legacy length fallback", json.dumps({"max_model_len": None, "model_len": "2048"}), 2048), ("invalid maximum legacy fallback", json.dumps({"max_model_len": "bad", "model_len": 4096}), 4096)])
                for origin, mount in [("http://fixture.invalid:8080", ""), ("https://proxy.fixture.invalid", ""), ("https://proxy.fixture.invalid/mounted", "/mounted")]:
                    async with httpx.AsyncClient(transport=httpx.ASGITransport(app=hub.app, root_path=mount), base_url=origin) as client:
                        for name, raw, maximum in cases:
                            with self.subTest(origin=origin, profile=name), patch.object(hub, "SERVER_RUNTIME_PROFILE_PATH", profile):
                                if profile.exists():
                                    profile.unlink()
                                if raw is not None:
                                    profile.write_text(raw, encoding="utf-8")
                                before = profile.read_bytes() if profile.exists() else None
                                response = await client.get("/api/defaults")
                                self.assertEqual(200, response.status_code)
                                body = response.json()
                                self.assertEqual({"schema_version", "defaults_version", "generated_at", "bootstrap_webhub_url", "server_runtime", "server_settings", "stt_settings", "tools"}, set(body))
                                self.assertEqual((1, "2026.05.06", "2026-05-06T00:00:00Z"), (body["schema_version"], body["defaults_version"], body["generated_at"]))
                                self.assertEqual(origin, body["bootstrap_webhub_url"])
                                server = body["server_settings"]
                                self.assertEqual(origin + "/v1/chat/completions", server["base_url"])
                                self.assertEqual(server["base_url"], server["ocr_api_url"])
                                self.assertEqual("google/gemma-4-26b", server["model_name"])
                                self.assertEqual(server["model_name"], server["ocr_model_name"])
                                self.assertEqual(body["server_runtime"].get("max_model_len"), server["max_tokens"])
                                self.assertEqual(server["max_tokens"], server["max_model_len"])
                                self.assertEqual([], body["tools"])
                                self.assertFalse(body["stt_settings"]["autorun_prompt"])
                                self.assertEqual("none", body["stt_settings"]["autorun_prompt_id"])
                                self.assertEqual(str(profile), body["server_runtime"]["path"])
                                self.assertEqual(name not in ("missing", "invalid JSON", "null root", "array root"), body["server_runtime"]["available"])
                                self.assertEqual(name in ("invalid JSON", "null root", "array root"), "error" in body["server_runtime"])
                                self.assertEqual(body, (await client.get("/api/defaults")).json())
                                for alias in ("/api/server-runtime", "/api/vllm-runtime"):
                                    self.assertEqual(body["server_runtime"], (await client.get(alias)).json())
                                self.assertEqual(before, profile.read_bytes() if profile.exists() else None)
                                canonical = copy.deepcopy(body)
                                canonical["server_runtime"]["path"] = "<fixture-runtime-path>"
                                captures.append({"case": name, "body": canonical})
                                fixtures.append({"case": origin + "/" + name, "body": body, "raw_json": response.text, "expected_max_tokens": maximum})
                schema = json.dumps(hub.app.openapi(), sort_keys=True, separators=(",", ":")).encode("utf-8")
                print("Defaults OpenAPI SHA256=" + hashlib.sha256(schema).hexdigest())
            finally:
                if sys.path and sys.path[0] == str(WEB_ROOT):
                    sys.path.pop(0)
                sys.modules.pop("hub_server", None)
        output = os.getenv("LMR_DEFAULT_CONTRACT_OUTPUT")
        if output:
            path = Path(output).resolve()
            self.assertTrue(path.is_relative_to(test_root.resolve()), "fixture export must stay under review temp")
            path.write_text(json.dumps(fixtures, ensure_ascii=False), encoding="utf-8")
        raw = json.dumps(captures, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
        print("Hub defaults captures SHA256=" + hashlib.sha256(raw).hexdigest())
        print("Hub defaults canonical captures=" + str(len(captures)))


if __name__ == "__main__":
    unittest.main()
