import importlib
import sys
import unittest
import uuid
from pathlib import Path

import httpx


WEB_ROOT = Path(__file__).resolve().parent


class ForumPasswordAuthorizationTests(unittest.IsolatedAsyncioTestCase):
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
        self.db_path = WEB_ROOT / f".forum_auth_test_{uuid.uuid4().hex}.db"
        self.hub_server.DB_PATH = str(self.db_path)
        self.hub_server.init_db()
        self.transport = httpx.ASGITransport(
            app=self.hub_server.app,
            client=("203.0.113.5", 4567),
        )
        self.client = httpx.AsyncClient(
            transport=self.transport,
            base_url="http://test",
        )

    async def asyncTearDown(self):
        await self.client.aclose()
        if self.db_path.exists():
            self.db_path.unlink()

    async def create_post(self):
        response = await self.client.post(
            "/api/forum",
            json={
                "title": "original title",
                "content": "original content",
                "author_name": "author",
                "password": "post-password",
            },
        )
        self.assertEqual(200, response.status_code)
        return response.json()["post_id"]

    async def create_comment(self, post_id):
        response = await self.client.post(
            f"/api/forum/{post_id}/comments",
            json={
                "content": "original comment",
                "author_name": "commenter",
                "password": "comment-password",
            },
        )
        self.assertEqual(200, response.status_code)
        return response.json()["comment_id"]

    async def assert_wrong_password_is_forbidden(
        self,
        method,
        path,
        payload,
    ):
        request_contexts = [
            (self.client, {}),
            (self.client, {"X-Forwarded-For": "127.0.0.1"}),
        ]
        local_transport = httpx.ASGITransport(
            app=self.hub_server.app,
            client=("127.0.0.1", 4567),
        )
        async with httpx.AsyncClient(
            transport=local_transport,
            base_url="http://test",
        ) as local_client:
            request_contexts.append((local_client, {}))
            for client, headers in request_contexts:
                response = await client.request(
                    method,
                    path,
                    headers=headers,
                    json=payload,
                )
                self.assertEqual(403, response.status_code)

    async def test_post_update_requires_password_for_every_client_address(self):
        post_id = await self.create_post()
        path = f"/api/forum/{post_id}"

        await self.assert_wrong_password_is_forbidden(
            "PUT",
            path,
            {
                "title": "forged title",
                "content": "forged content",
                "password": "wrong-password",
            },
        )
        success = await self.client.put(
            path,
            json={
                "title": "updated title",
                "content": "updated content",
                "password": "post-password",
            },
        )
        self.assertEqual(200, success.status_code)
        post = await self.client.get(path)
        self.assertEqual("updated title", post.json()["title"])

    async def test_post_delete_requires_password_for_every_client_address(self):
        post_id = await self.create_post()
        path = f"/api/forum/{post_id}"

        await self.assert_wrong_password_is_forbidden(
            "DELETE",
            path,
            {"password": "wrong-password"},
        )
        self.assertEqual(200, (await self.client.get(path)).status_code)
        success = await self.client.request(
            "DELETE",
            path,
            json={"password": "post-password"},
        )
        self.assertEqual(200, success.status_code)
        self.assertEqual(404, (await self.client.get(path)).status_code)

    async def test_comment_update_requires_password_for_every_client_address(self):
        post_id = await self.create_post()
        comment_id = await self.create_comment(post_id)
        path = f"/api/forum/{post_id}/comments/{comment_id}"

        await self.assert_wrong_password_is_forbidden(
            "PUT",
            path,
            {
                "content": "forged comment",
                "password": "wrong-password",
            },
        )
        success = await self.client.put(
            path,
            json={
                "content": "updated comment",
                "password": "comment-password",
            },
        )
        self.assertEqual(200, success.status_code)
        post = await self.client.get(f"/api/forum/{post_id}")
        self.assertEqual("updated comment", post.json()["comments"][0]["content"])

    async def test_comment_delete_requires_password_for_every_client_address(self):
        post_id = await self.create_post()
        comment_id = await self.create_comment(post_id)
        path = f"/api/forum/{post_id}/comments/{comment_id}"

        await self.assert_wrong_password_is_forbidden(
            "DELETE",
            path,
            {"password": "wrong-password"},
        )
        post = await self.client.get(f"/api/forum/{post_id}")
        self.assertEqual(1, len(post.json()["comments"]))
        success = await self.client.request(
            "DELETE",
            path,
            json={"password": "comment-password"},
        )
        self.assertEqual(200, success.status_code)
        post = await self.client.get(f"/api/forum/{post_id}")
        self.assertEqual([], post.json()["comments"])


if __name__ == "__main__":
    unittest.main()
