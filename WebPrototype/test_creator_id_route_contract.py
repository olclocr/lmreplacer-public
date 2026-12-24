import importlib
import sqlite3
import sys
import unittest
import uuid
from contextlib import closing
from pathlib import Path

import httpx


WEB_ROOT = Path(__file__).resolve().parent


class CreatorIdRouteContractTests(unittest.IsolatedAsyncioTestCase):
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
        self.db_path = WEB_ROOT / f".creator_route_test_{uuid.uuid4().hex}.db"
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

    async def create_prompt(self, creator_id, prompt_id):
        response = await self.client.post(
            "/api/prompts",
            json={
                "creator_id": creator_id,
                "prompt_id": prompt_id,
                "title": "Creator route contract",
                "description": "Creator route contract description",
                "prompt_content": "Return text.",
                "system_prompt": "Be brief.",
                "arguments": [],
                "keywords": [],
                "rag_content": "",
                "department": "general",
                "is_public": True,
                "tools": [],
            },
        )
        self.assertEqual(200, response.status_code)

    def read_prompt_state(self, creator_id, prompt_id):
        with closing(sqlite3.connect(self.db_path)) as conn:
            return conn.execute(
                """
                SELECT is_public, is_deleted, last_run_prompt_content,
                       last_run_system_prompt
                FROM shared_prompts
                WHERE creator_id = ? AND prompt_id = ?
                """,
                (creator_id, prompt_id),
            ).fetchone()

    async def assert_creator_round_trips(self, creator_id):
        prompt_id = f"prompt-{uuid.uuid4().hex}"
        user_id = "route user/?#%&"
        await self.create_prompt(creator_id, prompt_id)

        fetched = await self.client.get(
            f"/api/prompts/by-id/{prompt_id}",
            params={"creator_id": creator_id},
        )
        self.assertEqual(200, fetched.status_code)
        self.assertEqual(creator_id, fetched.json()["creator_id"])
        self.assertEqual(prompt_id, fetched.json()["prompt_id"])

        last_run = await self.client.put(
            f"/api/prompts/by-id/{prompt_id}/lastrun",
            params={"creator_id": creator_id},
            json={
                "prompt_content": "last run prompt",
                "system_prompt": "last run system",
            },
        )
        self.assertEqual(200, last_run.status_code)
        self.assertEqual("success", last_run.json()["status"])
        self.assertEqual(
            (1, 0, "last run prompt", "last run system"),
            self.read_prompt_state(creator_id, prompt_id),
        )

        like = await self.client.post(
            "/api/prompts/like",
            json={
                "creator_id": creator_id,
                "prompt_id": prompt_id,
                "user_id": user_id,
                "is_liked": True,
            },
        )
        self.assertEqual(200, like.status_code)
        self.assertEqual("liked", like.json()["action"])

        like_state = await self.client.get(
            f"/api/prompts/by-id/{prompt_id}/like-state",
            params={"creator_id": creator_id, "user_id": user_id},
        )
        self.assertEqual(200, like_state.status_code)
        self.assertTrue(like_state.json()["is_liked"])
        self.assertEqual(1, like_state.json()["like_count"])

        unshare = await self.client.delete(
            f"/api/prompts/by-id/{prompt_id}",
            params={"creator_id": creator_id},
        )
        self.assertEqual(200, unshare.status_code)
        self.assertEqual("success", unshare.json()["status"])
        self.assertEqual(
            (0, 1, "last run prompt", "last run system"),
            self.read_prompt_state(creator_id, prompt_id),
        )

        hidden = await self.client.get(
            f"/api/prompts/by-id/{prompt_id}",
            params={"creator_id": creator_id},
        )
        self.assertEqual(404, hidden.status_code)

    async def test_query_route_round_trips_special_character_creator_ids(self):
        creator_ids = [
            "creator with spaces",
            "creator?query",
            "creator#fragment",
            "creator%percent",
            "creator&and",
            "creator/with/slash",
            "creator mix ?#%&/ value",
        ]

        for creator_id in creator_ids:
            with self.subTest(creator_id=creator_id):
                await self.assert_creator_round_trips(creator_id)


if __name__ == "__main__":
    unittest.main()
