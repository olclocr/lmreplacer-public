import asyncio
import copy
import hashlib
import importlib
import io
import json
import os
import re
import sqlite3
import sys
import tempfile
import unittest
import uuid
from contextlib import closing, redirect_stdout
from pathlib import Path
from unittest.mock import patch

import httpx


WEB_ROOT = Path(__file__).resolve().parent
FIXED_UUID = uuid.UUID("01234567-89ab-cdef-0123-456789abcdef")
RAW_TOOL = {"name": "calculate", "parameters_json": '{"required":["expression"]}'}
OPENAI_TOOL = {"type": "function", "function": {"name": "calculate", "parameters": {"required": ["expression"]}}}


class ToolMessageContractTests(unittest.IsolatedAsyncioTestCase):
    @classmethod
    def setUpClass(cls):
        test_root = WEB_ROOT.parent / ".review_tmp"
        test_root.mkdir(exist_ok=True)
        cls.sandbox = tempfile.TemporaryDirectory(prefix="hub-tool-message-", dir=test_root)
        cls.root = Path(cls.sandbox.name).resolve()
        assert cls.root.is_relative_to(test_root.resolve())
        sys.path.insert(0, str(WEB_ROOT))
        previous = Path.cwd()
        try:
            os.chdir(cls.root)  # Import-time upload-directory creation stays in the fixture.
            cls.hub = importlib.import_module("hub_server")
        finally:
            os.chdir(previous)
        cls.captures = []

    @classmethod
    def tearDownClass(cls):
        raw = json.dumps(cls.captures, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
        print("Hub tool message captures SHA256=" + hashlib.sha256(raw).hexdigest())
        print("Hub tool message canonical captures=" + str(len(cls.captures)))
        if sys.path and sys.path[0] == str(WEB_ROOT):
            sys.path.pop(0)
        sys.modules.pop("hub_server", None)
        cls.sandbox.cleanup()

    def normalized(self, content, tools, expected_name=None, expected_arguments=None, expected_diagnostic=""):
        message = {"role": "assistant", "content": content, "other": ["retained"]}
        before = copy.deepcopy(message)
        tools_before = copy.deepcopy(tools)
        output = io.StringIO()
        with patch("uuid.uuid4", return_value=FIXED_UUID), redirect_stdout(output):
            result = self.hub.detect_and_fix_pseudo_tool_call(message, tools)
        self.assertIsNone(result)
        expected = copy.deepcopy(before)
        if expected_name is not None:
            expected["content"] = ""
            expected["tool_calls"] = [{"id": "pseudo_01234567", "type": "function", "function": {"name": expected_name, "arguments": expected_arguments}}]
        self.assertEqual(expected, message)
        self.assertEqual(tools_before, tools)
        self.assertIn(expected_diagnostic, output.getvalue())
        if not expected_diagnostic:
            self.assertEqual("", output.getvalue())
        self.captures.append({"input": before, "tools": tools, "output": message, "diagnostic": output.getvalue()})

    async def test_message_shapes_matching_and_diagnostics(self):
        for content in (None, "", " \n\t", "plain", "{", "{}", '{"other":1}', '{"Expression":"1+2"}', '{"expression":', '{"expression":"1+2"} trailing }'):
            with self.subTest(content=content):
                self.normalized(content, [RAW_TOOL])
        for tool in (RAW_TOOL, OPENAI_TOOL, {"name": "calculate", "parameters_json": {"required": ["expression"]}}):
            self.normalized(' \n{"expression": "1+2"}\t ', [tool], "calculate", '{"expression": "1+2"}')
        self.normalized('prefix {"expression":"1+2"} suffix', [RAW_TOOL], "calculate", '{"expression":"1+2"}')
        self.normalized('{"expression":"outer","nested":{"x":1}}', [RAW_TOOL])  # Last opening brace is deliberately retained.
        self.normalized('[{"expression":"1+2"}]', [RAW_TOOL], "calculate", '{"expression":"1+2"}')
        self.normalized('{"calculate":3}', [{"name": "calculate", "parameters_json": "{}"}], "calculate", '{"calculate":3}')
        self.normalized('{"Calculate":3}', [{"name": "calculate", "parameters_json": "{}"}])
        self.normalized('{"a":1}', [{"name": "first", "parameters_json": {"required": ["a"]}}, {"name": "second", "parameters_json": {"required": ["a"]}}], "first", '{"a":1}')
        self.normalized('{"a":1}', [{"name": "all", "parameters_json": {"required": ["a", "b"]}}])
        self.normalized('{"a":1,"b":2}', [{"name": "chars", "parameters_json": {"required": "ab"}}], "chars", '{"a":1,"b":2}')
        self.normalized('{"expression":"1+2"}', [{"name": ""}, RAW_TOOL], "calculate", '{"expression":"1+2"}')
        for invalid in (None, 1, {"function": None}, {"name": "bad", "parameters_json": "not JSON"}, {"name": "bad", "parameters_json": "null"}, {"name": "bad", "parameters_json": {"required": True}}):
            with self.subTest(invalid=invalid):
                self.normalized('{"expression":"1+2"}', [invalid, RAW_TOOL], "calculate", '{"expression":"1+2"}', "Error checking tool match:")
        self.normalized('{"expression":"1+2"}', None, expected_diagnostic="Pseudo-tool detection exception:")
        self.normalized('{"expression":"1+2"}', [])
        for existing in ([{"native": True}], "opaque", {"retained": True}):
            message = {"content": '{"expression":"1+2"}', "tool_calls": existing}
            before = copy.deepcopy(message)
            self.hub.detect_and_fix_pseudo_tool_call(message, None)
            self.assertEqual(before, message)
            self.captures.append(message)
        for empty_calls in (None, [], ""):
            message = {"content": '{"expression":"1+2"}', "tool_calls": empty_calls}
            with patch("uuid.uuid4", return_value=FIXED_UUID):
                self.hub.detect_and_fix_pseudo_tool_call(message, [RAW_TOOL])
            self.assertEqual("pseudo_01234567", message["tool_calls"][0]["id"])
            self.captures.append(message)
        ids = []
        for _ in range(2):
            message = {"content": '{"expression":"1+2"}'}
            self.hub.detect_and_fix_pseudo_tool_call(message, [RAW_TOOL])
            ids.append(message["tool_calls"][0]["id"])
            self.assertRegex(ids[-1], r"^pseudo_[0-9a-f]{8}$")
        self.assertNotEqual(*ids)

    async def test_outer_input_exceptions_stay_visible(self):
        for message in (None, [], "text", {"content": 42}, {"content": {"nonempty": True}}, {"content": [1]}):
            before = copy.deepcopy(message)
            with self.subTest(message=message), self.assertRaises(AttributeError):
                self.hub.detect_and_fix_pseudo_tool_call(message, [RAW_TOOL])
            self.assertEqual(before, message)
        for content in (0, False, [], {}):
            self.normalized(content, [RAW_TOOL])

    async def test_route_turns_failures_cancellation_and_recovery(self):
        database = self.root / "route.db"
        activity = self.root / "activity.log"
        with patch.object(self.hub, "DB_PATH", str(database)), patch.object(self.hub, "ACTIVITY_LOG_PATH", activity):
            self.hub.init_db()
            with closing(sqlite3.connect(database)) as conn:
                conn.execute("INSERT INTO shared_prompts (creator_id,prompt_id,prompt_content,system_prompt,tools,enable_thinking) VALUES (?,?,?,?,?,?)", ("fixture-owner", "fixture-id", "input {text}", "fixture system", json.dumps([RAW_TOOL]), 0))
                conn.commit()
            async with httpx.AsyncClient(transport=httpx.ASGITransport(app=self.hub.app, raise_app_exceptions=False), base_url="http://fixture") as client:
                pseudo = {"role": "assistant", "content": '{"expression":"1+2"}'}
                native = {"role": "assistant", "content": None, "tool_calls": [{"id": "native-fixture", "type": "function", "function": {"name": "calculate", "arguments": '{"expression":"1+2"}'}}]}
                cases = [("raw pseudo", [RAW_TOOL], [pseudo, {"role": "assistant", "content": "final fixture"}], 200), ("OpenAI pseudo", [OPENAI_TOOL], [pseudo, {"role": "assistant", "content": "final fixture"}], 200), ("native bypass", [RAW_TOOL], [native, {"role": "assistant", "content": "final fixture"}], 200), ("unmatched", [RAW_TOOL], [{"role": "assistant", "content": '{"other":1}'}], 200), ("upstream status", [RAW_TOOL], [502], 502), ("upstream offline", [RAW_TOOL], ["offline"], 503), ("malformed response", [RAW_TOOL], [{}], 500), ("loop limit", [RAW_TOOL], [pseudo] * 5, 200), ("recovery", [RAW_TOOL], [{"role": "assistant", "content": "recovered"}], 200)]
                for name, tools, replies, status in cases:
                    with self.subTest(case=name):
                        with closing(sqlite3.connect(database)) as conn:
                            conn.execute("UPDATE shared_prompts SET tools=?", (json.dumps(tools),)); conn.commit()
                        requests = []
                        async def upstream(request):
                            self.assertEqual("localhost", request.url.host)
                            if request.url.path == "/v1/models":
                                return httpx.Response(200, json={"data": [{"id": "fixture-model"}]})
                            self.assertEqual("/v1/chat/completions", request.url.path)
                            requests.append(json.loads(request.content))
                            reply = copy.deepcopy(replies[len(requests) - 1])
                            if reply == "offline":
                                raise httpx.ConnectError("fixture offline", request=request)
                            if isinstance(reply, int):
                                return httpx.Response(reply, text="fixture upstream failure")
                            body = {} if reply == {} else {"choices": [{"message": reply}], "usage": {"prompt_tokens": 2, "completion_tokens": 3}}
                            return httpx.Response(200, json=body)
                        async with httpx.AsyncClient(transport=httpx.MockTransport(upstream)) as api:
                            with patch.object(self.hub, "http_client", api), patch("uuid.uuid4", return_value=FIXED_UUID):
                                response = await client.post("/api/prompts/test", json={"creator_id": "fixture-owner", "prompt_id": "fixture-id", "input_text": "fixture input"})
                        self.assertEqual(status, response.status_code)
                        self.assertEqual([{"role": "system", "content": "fixture system"}, {"role": "user", "content": "input fixture input"}], requests[0]["messages"])
                        if len(requests) > 1:
                            self.assertEqual("3", requests[1]["messages"][-1]["content"])
                            self.assertEqual("tool", requests[1]["messages"][-1]["role"])
                        body = response.json()
                        if name in ("raw pseudo", "OpenAI pseudo", "native bypass"):
                            self.assertIn("final fixture", body["result"])
                            self.assertIn("사용 토큰: 10 (P: 4, C: 6)", body["result"])
                            self.assertIn("[Tool] calculate", body["result"])
                        if name == "loop limit":
                            self.assertEqual({"result": "(Loop limit reached)"}, body)
                            self.assertIn("Test Prompt Execution", activity.read_text(encoding="utf-8"))
                        canonical = re.sub(r"소요 시간: \d+\.\d{2}초", "소요 시간: <elapsed>초", json.dumps(body, ensure_ascii=False))
                        self.captures.append({"case": name, "status": status, "response": canonical, "requests": requests})
                started = asyncio.Event()
                async def blocked(request):
                    if request.url.path == "/v1/models":
                        return httpx.Response(200, json={"data": [{"id": "fixture-model"}]})
                    started.set()
                    await asyncio.Event().wait()
                async with httpx.AsyncClient(transport=httpx.MockTransport(blocked)) as api:
                    with patch.object(self.hub, "http_client", api):
                        pending = asyncio.create_task(client.post("/api/prompts/test", json={"creator_id": "fixture-owner", "prompt_id": "fixture-id", "input_text": "canceled fixture"}))
                        await asyncio.wait_for(started.wait(), 2)
                        pending.cancel()
                        with self.assertRaises(asyncio.CancelledError):
                            await pending
                after_cancel_requests = []
                async def recovered(request):
                    if request.url.path == "/v1/models":
                        return httpx.Response(200, json={"data": [{"id": "fixture-model"}]})
                    after_cancel_requests.append(json.loads(request.content))
                    return httpx.Response(200, json={"choices": [{"message": {"role": "assistant", "content": "after cancel"}}]})
                async with httpx.AsyncClient(transport=httpx.MockTransport(recovered)) as api:
                    with patch.object(self.hub, "http_client", api):
                        response = await client.post("/api/prompts/test", json={"creator_id": "fixture-owner", "prompt_id": "fixture-id", "input_text": "after cancel input"})
                self.assertEqual(200, response.status_code)
                self.assertIn("after cancel", response.json()["result"])
                self.assertEqual(2, len(after_cancel_requests[0]["messages"]))
                canonical = re.sub(r"소요 시간: \d+\.\d{2}초", "소요 시간: <elapsed>초", json.dumps(response.json(), ensure_ascii=False))
                self.captures.append({"case": "after cancellation recovery", "response": canonical, "requests": after_cancel_requests})


if __name__ == "__main__":
    unittest.main()
