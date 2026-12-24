import importlib
import sqlite3
import sys
import unittest
import uuid
from contextlib import closing
from pathlib import Path

import httpx


WEB_ROOT = Path(__file__).resolve().parent


class ForumLinkedPromptVisibilityTests(unittest.IsolatedAsyncioTestCase):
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
        self.db_path = WEB_ROOT / f".forum_link_visibility_test_{uuid.uuid4().hex}.db"
        self.hub_server.DB_PATH = str(self.db_path)
        self.hub_server.init_db()
        self.transport = httpx.ASGITransport(app=self.hub_server.app)
        self.client = httpx.AsyncClient(
            transport=self.transport,
            base_url="http://test",
        )

        self.creator_id = "linked-owner"
        self.prompt_id = "linked-prompt"
        self.prompt_content = "PRIVATE PROMPT CONTENT"
        self.system_prompt = "PRIVATE SYSTEM CONTENT"
        self.tool_script = "return WorkspaceFileIO('read', 'secret.txt');"

        await self.create_prompt()
        self.post_id = await self.create_forum_post()
        self.comment_id = await self.create_comment()

    async def asyncTearDown(self):
        await self.client.aclose()
        if self.db_path.exists():
            self.db_path.unlink()

    async def create_prompt(self):
        response = await self.client.post(
            "/api/prompts",
            json={
                "creator_id": self.creator_id,
                "prompt_id": self.prompt_id,
                "title": "Linked visibility prompt",
                "description": "Linked visibility description",
                "prompt_content": self.prompt_content,
                "system_prompt": self.system_prompt,
                "arguments": [],
                "keywords": [],
                "rag_content": "",
                "department": "일반",
                "is_public": True,
                "tools": [
                    {
                        "name": "private-tool",
                        "description": "Sensitive linked tool",
                        "parameters_json": "{}",
                        "script_body": self.tool_script,
                    },
                ],
            },
        )
        self.assertEqual(200, response.status_code)

    async def create_forum_post(self):
        response = await self.client.post(
            "/api/forum",
            json={
                "title": "Forum post remains visible",
                "content": "Forum content remains visible",
                "author_name": "forum-author",
                "password": "forum-password",
                "prompt_creator_id": self.creator_id,
                "prompt_prompt_id": self.prompt_id,
            },
        )
        self.assertEqual(200, response.status_code)
        return response.json()["post_id"]

    async def create_comment(self):
        response = await self.client.post(
            f"/api/forum/{self.post_id}/comments",
            json={
                "content": "Comment remains visible",
                "author_name": "comment-author",
                "password": "comment-password",
            },
        )
        self.assertEqual(200, response.status_code)
        return response.json()["comment_id"]

    def set_visibility(self, is_public, is_deleted):
        with closing(sqlite3.connect(self.db_path)) as conn:
            conn.execute(
                """
                UPDATE shared_prompts
                SET is_public = ?, is_deleted = ?
                WHERE creator_id = ? AND prompt_id = ?
                """,
                (
                    is_public,
                    is_deleted,
                    self.creator_id,
                    self.prompt_id,
                ),
            )
            conn.commit()

    async def get_forum_detail(self):
        response = await self.client.get(f"/api/forum/{self.post_id}")
        self.assertEqual(200, response.status_code)
        detail = response.json()
        self.assertEqual("Forum post remains visible", detail["title"])
        self.assertEqual("Forum content remains visible", detail["content"])
        self.assertEqual(1, len(detail["comments"]))
        self.assertEqual(self.comment_id, detail["comments"][0]["id"])
        self.assertEqual(
            "Comment remains visible",
            detail["comments"][0]["content"],
        )
        return detail

    def assert_sensitive_linked_prompt(self, linked_prompt):
        self.assertIsNotNone(linked_prompt)
        self.assertEqual(self.prompt_content, linked_prompt["prompt_content"])
        self.assertEqual(self.system_prompt, linked_prompt["system_prompt"])
        self.assertEqual(
            self.tool_script,
            linked_prompt["tools"][0]["script_body"],
        )

    async def test_linked_prompt_requires_each_visibility_flag(self):
        for is_public, is_deleted, should_link in (
            (1, 0, True),
            (0, 0, False),
            (1, 1, False),
            (0, 1, False),
        ):
            with self.subTest(
                is_public=is_public,
                is_deleted=is_deleted,
            ):
                self.set_visibility(is_public, is_deleted)
                detail = await self.get_forum_detail()
                if should_link:
                    self.assert_sensitive_linked_prompt(detail["linked_prompt"])
                else:
                    self.assertIsNone(detail["linked_prompt"])

    async def test_unshare_hides_linked_prompt_without_hiding_forum(self):
        before = await self.get_forum_detail()
        self.assert_sensitive_linked_prompt(before["linked_prompt"])

        unshare = await self.client.delete(
            f"/api/prompts/{self.creator_id}/{self.prompt_id}",
        )
        self.assertEqual(200, unshare.status_code)

        after = await self.get_forum_detail()
        self.assertIsNone(after["linked_prompt"])


if __name__ == "__main__":
    unittest.main()
