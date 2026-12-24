import asyncio
import copy
import hashlib
import importlib
import json
import sqlite3
import sys
import tempfile
import unittest
from contextlib import closing
from datetime import datetime
from pathlib import Path
from unittest.mock import patch

import httpx


WEB_ROOT = Path(__file__).resolve().parent


class GatedSqliteCursor:
    """Pause the external SQL boundary while retaining a real SQLite cursor."""

    def __init__(self, cursor, started, release):
        self.cursor = cursor
        self.started = started
        self.release = release

    async def execute(self, *args, **kwargs):
        self.started.set()
        await self.release.wait()
        return await self.cursor.execute(*args, **kwargs)

    def __getattr__(self, name):
        return getattr(self.cursor, name)


class GatedSqliteConnection:
    def __init__(self, connection, started, release):
        self.connection = connection
        self.started = started
        self.release = release
        self.closed = False

    async def __aenter__(self):
        await self.connection.__aenter__()
        return self

    async def __aexit__(self, *exception):
        result = await self.connection.__aexit__(*exception)
        self.closed = True
        return result

    @property
    def row_factory(self):
        return self.connection.row_factory

    @row_factory.setter
    def row_factory(self, value):
        self.connection.row_factory = value

    async def cursor(self):
        return GatedSqliteCursor(await self.connection.cursor(), self.started, self.release)


class PromptRowSerializationTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        sys.path.insert(0, str(WEB_ROOT))
        cls.hub = importlib.import_module("hub_server")

    @classmethod
    def tearDownClass(cls):
        if sys.path and sys.path[0] == str(WEB_ROOT):
            sys.path.pop(0)
        sys.modules.pop("hub_server", None)

    def test_json_values_and_optional_field_keep_existing_semantics(self):
        for raw, expected in [
            (None, []), ("", []), ("[]", []), ("null", None),
            ('["text", "한글"]', ["text", "한글"]),
            ('{"future":1}', {"future": 1}), ("false", False), ("7", 7),
        ]:
            with self.subTest(raw=raw):
                row = {"arguments": raw, "keywords": raw, "tools": raw, "following_action_presets": raw, "future": "retained"}
                before = copy.deepcopy(row)
                projected = self.hub.serialize_prompt_row(row)
                self.assertEqual(before, row)
                self.assertIsNot(projected, row)
                for field in ("arguments", "keywords", "tools", "following_action_presets"):
                    self.assertEqual(expected, projected[field])
                self.assertEqual("retained", projected["future"])
        self.assertEqual([], self.hub.serialize_prompt_row({"arguments": None, "keywords": None, "tools": None})["following_action_presets"])

    def test_invalid_or_missing_values_are_not_silently_defaulted(self):
        for field in ("arguments", "keywords", "tools", "following_action_presets"):
            for value, error in [("not JSON", json.JSONDecodeError), (["already decoded"], TypeError)]:
                with self.subTest(field=field, value=value):
                    row = {"arguments": "[]", "keywords": "[]", "tools": "[]", "following_action_presets": "[]"}
                    row[field] = value
                    before = copy.deepcopy(row)
                    with self.assertRaises(error):
                        self.hub.serialize_prompt_row(row)
                    self.assertEqual(before, row)
        for field in ("arguments", "keywords", "tools"):
            row = {"arguments": None, "keywords": None, "tools": None}
            del row[field]
            with self.subTest(missing=field), self.assertRaises(KeyError):
                self.hub.serialize_prompt_row(row)


class PromptReadProjectionTests(unittest.IsolatedAsyncioTestCase):
    @classmethod
    def setUpClass(cls):
        sys.path.insert(0, str(WEB_ROOT))
        cls.hub = importlib.import_module("hub_server")

    @classmethod
    def tearDownClass(cls):
        if sys.path and sys.path[0] == str(WEB_ROOT):
            sys.path.pop(0)
        sys.modules.pop("hub_server", None)

    async def asyncSetUp(self):
        test_root = WEB_ROOT.parent / ".review_tmp"
        test_root.mkdir(exist_ok=True)
        self.sandbox = tempfile.TemporaryDirectory(prefix="hub-read-projection-", dir=test_root)
        self.assertTrue(Path(self.sandbox.name).resolve().is_relative_to(test_root.resolve()))
        self.db_path = Path(self.sandbox.name) / "fixture.db"
        self.original_db_path = self.hub.DB_PATH
        self.hub.DB_PATH = str(self.db_path)
        self.hub.init_db()
        self.client = httpx.AsyncClient(transport=httpx.ASGITransport(app=self.hub.app, raise_app_exceptions=False), base_url="http://fixture")
        self.owner = "owner space/?#한글"
        with closing(sqlite3.connect(self.db_path)) as conn:
            for creator, prompt_id, public, deleted, updated in [
                (self.owner, "shared-id", 1, 0, "2026-10-31T10:00:00"),
                ("other-owner", "shared-id", 1, 0, "2026-10-31T09:00:00"),
                ("private-owner", "private", 0, 0, "2026-10-31T12:00:00"),
                ("deleted-owner", "deleted", 1, 1, "2026-10-31T13:00:00"),
            ]:
                conn.execute(
                    """INSERT INTO shared_prompts
                       (creator_id,prompt_id,title,description,prompt_content,arguments,keywords,tools,following_action_presets,is_public,is_deleted,created_at,updated_at)
                       VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?)""",
                    (creator, prompt_id, "title " + creator, "description", "body {text}", '["text"]', '["keyword"]', '[{"name":"tool"}]', '[{"name":"preset","popup_skip":true}]', public, deleted, "2026-10-30T08:00:00", updated),
                )
            for user in ("one", "two", "three"):
                conn.execute("INSERT INTO prompt_usage (creator_id,prompt_id,user_id) VALUES (?,?,?)", (self.owner, "shared-id", user))
            conn.execute("INSERT INTO prompt_usage (creator_id,prompt_id,user_id) VALUES (?,?,?)", ("other-owner", "shared-id", "one"))
            for user in ("fan-a", "fan-b"):
                conn.execute("INSERT INTO prompt_likes (creator_id,prompt_id,user_id) VALUES (?,?,?)", (self.owner, "shared-id", user))
            conn.execute("UPDATE shared_prompts SET tools='malformed private JSON' WHERE is_public=0 OR is_deleted=1")
            conn.commit()

    async def asyncTearDown(self):
        await self.client.aclose()
        self.hub.DB_PATH = self.original_db_path
        self.sandbox.cleanup()

    async def direct(self, owner=None, prompt_id="shared-id"):
        return await self.client.get("/api/prompts/by-id/" + prompt_id, params={"creator_id": self.owner if owner is None else owner})

    async def test_list_export_direct_keep_current_projection(self):
        listed = await self.client.get("/api/prompts", params={"user_id": "fan-a"})
        exported = await self.client.get("/api/prompts/export")
        direct = await self.direct()
        self.assertEqual([200, 200, 200], [listed.status_code, exported.status_code, direct.status_code])
        rows = listed.json()
        self.assertEqual([self.owner, "other-owner"], [row["creator_id"] for row in rows])
        self.assertEqual([3, 1], [row["usage_count"] for row in rows])
        self.assertEqual([2, 0], [row["like_count"] for row in rows])
        self.assertEqual([1, 0], [row["user_liked"] for row in rows])
        for row in rows + exported.json()["prompts"] + [direct.json()]:
            self.assertEqual(["text"], row["arguments"])
            self.assertEqual(["keyword"], row["keywords"])
            self.assertEqual([{"name": "tool"}], row["tools"])
            self.assertEqual([{"name": "preset", "popup_skip": True}], row["following_action_presets"])
        self.assertEqual(2, exported.json()["total_count"])
        self.assertTrue(exported.json()["explanation"].startswith("## 허브 프롬프트 데이터베이스 참고 자료"))
        datetime.fromisoformat(exported.json()["exported_at"])
        self.assertNotIn("user_liked", exported.json()["prompts"][0])
        self.assertNotIn("usage_count", direct.json())
        for owner, prompt_id in [("private-owner", "private"), ("deleted-owner", "deleted"), ("missing", "missing")]:
            self.assertEqual(404, (await self.direct(owner, prompt_id)).status_code)
        for _ in range(3):
            self.assertEqual(rows, (await self.client.get("/api/prompts", params={"user_id": "fan-a"})).json())
        self.assertEqual([0, 0], [row["user_liked"] for row in (await self.client.get("/api/prompts")).json()])
        with closing(sqlite3.connect(self.db_path)) as conn:
            self.assertEqual(4, conn.execute("SELECT COUNT(*) FROM prompt_usage").fetchone()[0])
            self.assertEqual(2, conn.execute("SELECT COUNT(*) FROM prompt_likes").fetchone()[0])
        export_snapshot = exported.json()
        del export_snapshot["exported_at"]
        snapshot = {"list": rows, "export": export_snapshot, "direct": direct.json()}
        encoded = json.dumps(snapshot, ensure_ascii=False, sort_keys=True, separators=(",", ":")).encode()
        openapi = json.dumps(self.hub.app.openapi(), ensure_ascii=False, sort_keys=True, separators=(",", ":")).encode()
        print("CATALOGUE_RESPONSE_SHA256=" + hashlib.sha256(encoded).hexdigest())
        print("CATALOGUE_OPENAPI_SHA256=" + hashlib.sha256(openapi).hexdigest())

    async def test_database_open_and_schema_failures_remain_visible_and_recover(self):
        for bad_path in (Path(self.sandbox.name) / "missing" / "database.db", Path(self.sandbox.name) / "empty.db"):
            with self.subTest(path=bad_path):
                self.hub.DB_PATH = str(bad_path)
                try:
                    self.assertEqual(500, (await self.client.get("/api/prompts")).status_code)
                    self.assertEqual(500, (await self.client.get("/api/prompts/export")).status_code)
                    self.assertEqual(500, (await self.direct()).status_code)
                finally:
                    self.hub.DB_PATH = str(self.db_path)
                self.assertEqual(200, (await self.client.get("/api/prompts")).status_code)
                self.assertEqual(200, (await self.client.get("/api/prompts/export")).status_code)
                self.assertEqual(200, (await self.direct()).status_code)

    async def test_locked_database_failure_is_visible_then_recovers(self):
        original_connect = self.hub.aiosqlite.connect
        with closing(sqlite3.connect(self.db_path)) as lock:
            lock.execute("BEGIN EXCLUSIVE")
            with patch.object(self.hub.aiosqlite, "connect", side_effect=lambda path: original_connect(path, timeout=0.01)):
                for path in ("/api/prompts", "/api/prompts/export", "/api/prompts/by-id/shared-id?creator_id=other-owner"):
                    with self.subTest(path=path):
                        self.assertEqual(500, (await self.client.get(path)).status_code)
            lock.rollback()
        self.assertEqual(200, (await self.client.get("/api/prompts")).status_code)
        self.assertEqual(200, (await self.client.get("/api/prompts/export")).status_code)
        self.assertEqual(200, (await self.direct()).status_code)

    async def test_cancelled_read_closes_real_connection_and_recovers(self):
        original_connect = self.hub.aiosqlite.connect
        for operation in ("list", "export", "direct"):
            with self.subTest(operation=operation):
                started, release = asyncio.Event(), asyncio.Event()
                connections = []

                def connect(path):
                    connection = GatedSqliteConnection(original_connect(path), started, release)
                    connections.append(connection)
                    return connection

                with patch.object(self.hub.aiosqlite, "connect", side_effect=connect):
                    if operation == "list":
                        request = self.hub.list_prompts(None, "fan-a")
                    elif operation == "export":
                        request = self.hub.export_prompts()
                    else:
                        request = self.hub.get_prompt_by_identity(self.owner, "shared-id")
                    task = asyncio.create_task(request)
                    await asyncio.wait_for(started.wait(), timeout=2)
                    task.cancel()
                    with self.assertRaises(asyncio.CancelledError):
                        await asyncio.wait_for(task, timeout=2)
                self.assertEqual(1, len(connections))
                self.assertTrue(connections[0].closed)
                with closing(sqlite3.connect(self.db_path, timeout=0)) as conn:
                    conn.execute("BEGIN EXCLUSIVE")
                    conn.rollback()
                self.assertEqual(200, (await self.client.get("/api/prompts")).status_code)
                self.assertEqual(200, (await self.direct()).status_code)

    async def test_malformed_public_json_fails_then_recovers_without_connection_leak(self):
        for field in ("arguments", "keywords", "tools", "following_action_presets"):
            with self.subTest(field=field):
                with closing(sqlite3.connect(self.db_path)) as conn:
                    # Field names are a fixed test-owned tuple, never request input.
                    conn.execute(f"UPDATE shared_prompts SET {field}=? WHERE creator_id=? AND prompt_id=?", ("malformed JSON", self.owner, "shared-id"))
                    conn.commit()
                self.assertEqual(500, (await self.client.get("/api/prompts")).status_code)
                self.assertEqual(500, (await self.client.get("/api/prompts/export")).status_code)
                self.assertEqual(500, (await self.direct()).status_code)
                self.assertEqual(200, (await self.direct("other-owner")).status_code)
                self.assertEqual(404, (await self.direct("private-owner", "private")).status_code)
                with closing(sqlite3.connect(self.db_path, timeout=0)) as conn:
                    conn.execute("BEGIN EXCLUSIVE")
                    conn.execute(f"UPDATE shared_prompts SET {field}=? WHERE creator_id=? AND prompt_id=?", ("[]", self.owner, "shared-id"))
                    conn.commit()
                self.assertEqual(200, (await self.client.get("/api/prompts")).status_code)
                self.assertEqual(200, (await self.client.get("/api/prompts/export")).status_code)
                self.assertEqual(200, (await self.direct()).status_code)


if __name__ == "__main__":
    unittest.main()
