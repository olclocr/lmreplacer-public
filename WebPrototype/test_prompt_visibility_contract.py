import importlib
import sqlite3
import sys
import unittest
import uuid
from contextlib import closing
from pathlib import Path

import httpx


WEB_ROOT = Path(__file__).resolve().parent


class PromptVisibilityContractTests(unittest.IsolatedAsyncioTestCase):
    @classmethod
    def setUpClass(cls):
        sys.path.insert(0, str(WEB_ROOT))
        cls.hub_server = importlib.import_module("hub_server")

    @classmethod
    def tearDownClass(cls):
        if sys.path and sys.path[0] == str(WEB_ROOT):
            sys.path.pop(0)
        sys.modules.pop("hub_server", None)

    async def asyncSetUp(self):
        self.db_path = WEB_ROOT / f".prompt_visibility_test_{uuid.uuid4().hex}.db"
        self.hub_server.DB_PATH = str(self.db_path)
        self.hub_server.init_db()
        self.transport = httpx.ASGITransport(app=self.hub_server.app)
        self.client = httpx.AsyncClient(
            transport=self.transport,
            base_url="http://test",
        )

    async def asyncTearDown(self):
        await self.client.aclose()
        if self.db_path.exists():
            self.db_path.unlink()

    async def create_prompt(self, creator_id="visibility-owner", prompt_id="visible-prompt"):
        response = await self.client.post(
            "/api/prompts",
            json={
                "creator_id": creator_id,
                "prompt_id": prompt_id,
                "title": "Visibility contract prompt",
                "description": "Visibility contract description",
                "prompt_content": "Return the selected text.",
                "system_prompt": "Be concise.",
                "arguments": [],
                "keywords": [],
                "rag_content": "",
                "department": "일반",
                "is_public": True,
                "tools": [],
            },
        )
        self.assertEqual(200, response.status_code)
        return creator_id, prompt_id

    async def get_prompt(self, creator_id, prompt_id):
        return await self.client.get(
            f"/api/prompts/{creator_id}/{prompt_id}",
        )

    async def assert_prompt_not_listed(self, creator_id, prompt_id):
        response = await self.client.get("/api/prompts")
        self.assertEqual(200, response.status_code)
        identities = {
            (prompt["creator_id"], prompt["prompt_id"])
            for prompt in response.json()
        }
        self.assertNotIn((creator_id, prompt_id), identities)

    def set_visibility(self, creator_id, prompt_id, is_public, is_deleted):
        with closing(sqlite3.connect(self.db_path)) as conn:
            conn.execute(
                """
                UPDATE shared_prompts
                SET is_public = ?, is_deleted = ?
                WHERE creator_id = ? AND prompt_id = ?
                """,
                (is_public, is_deleted, creator_id, prompt_id),
            )
            conn.commit()

    async def test_unshare_removes_list_and_direct_import_visibility(self):
        creator_id, prompt_id = await self.create_prompt()

        listed = await self.client.get("/api/prompts")
        self.assertEqual(200, listed.status_code)
        self.assertIn(
            (creator_id, prompt_id),
            {
                (prompt["creator_id"], prompt["prompt_id"])
                for prompt in listed.json()
            },
        )

        direct = await self.get_prompt(creator_id, prompt_id)
        self.assertEqual(200, direct.status_code)
        self.assertEqual(prompt_id, direct.json()["prompt_id"])

        unshare = await self.client.delete(
            f"/api/prompts/{creator_id}/{prompt_id}",
        )
        self.assertEqual(200, unshare.status_code)
        self.assertEqual("success", unshare.json()["status"])

        await self.assert_prompt_not_listed(creator_id, prompt_id)
        direct_after_unshare = await self.get_prompt(creator_id, prompt_id)
        self.assertEqual(404, direct_after_unshare.status_code)

        with closing(sqlite3.connect(self.db_path)) as conn:
            state = conn.execute(
                """
                SELECT is_public, is_deleted
                FROM shared_prompts
                WHERE creator_id = ? AND prompt_id = ?
                """,
                (creator_id, prompt_id),
            ).fetchone()
        self.assertEqual((0, 1), state)

    async def test_direct_read_requires_each_visibility_flag(self):
        creator_id, prompt_id = await self.create_prompt(
            prompt_id="visibility-matrix",
        )

        for is_public, is_deleted, expected_status in (
            (1, 0, 200),
            (0, 0, 404),
            (1, 1, 404),
            (0, 1, 404),
        ):
            with self.subTest(
                is_public=is_public,
                is_deleted=is_deleted,
            ):
                self.set_visibility(
                    creator_id,
                    prompt_id,
                    is_public,
                    is_deleted,
                )
                response = await self.get_prompt(creator_id, prompt_id)
                self.assertEqual(expected_status, response.status_code)


if __name__ == "__main__":
    unittest.main()
