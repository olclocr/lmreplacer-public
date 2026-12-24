import importlib
import sqlite3
import sys
import unittest
import uuid
from pathlib import Path

import httpx


WEB_ROOT = Path(__file__).resolve().parent


class PromptDescriptionContractTests(unittest.IsolatedAsyncioTestCase):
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
        self.db_path = WEB_ROOT / f".prompt_description_{uuid.uuid4().hex}.db"
        self.hub_server.DB_PATH = str(self.db_path)
        self.hub_server.init_db()
        self.client = httpx.AsyncClient(
            transport=httpx.ASGITransport(app=self.hub_server.app),
            base_url="http://test",
        )

    async def asyncTearDown(self):
        await self.client.aclose()
        if self.db_path.exists():
            self.db_path.unlink()

    @staticmethod
    def base_payload(prompt_id):
        return {
            "creator_id": "description-owner",
            "prompt_id": prompt_id,
            "title": "Description contract",
            "description": (
                "Description of input:\n"
                "  allof:\n"
                "    - \"{text} contains three numbers\"\n"
                "    - \"{blue} contains adrenal\"\n"
                "Selection guidance: prefer this title when eligible."
            ),
            "prompt_content": "Return a result.",
            "system_prompt": "Be concise.",
            "arguments": [],
            "keywords": [],
            "rag_content": "",
            "department": "일반",
            "is_public": True,
            "tools": [],
        }

    async def get_prompt(self, prompt_id):
        return await self.client.get(
            f"/api/prompts/description-owner/{prompt_id}",
        )

    async def test_description_round_trip_is_the_only_policy_contract(self):
        payload = self.base_payload("yaml-description")
        response = await self.client.post("/api/prompts", json=payload)
        self.assertEqual(200, response.status_code)

        detail = await self.get_prompt("yaml-description")
        self.assertEqual(200, detail.status_code)
        body = detail.json()
        self.assertEqual(payload["description"], body["description"])
        self.assertNotIn("input_descriptions", body)

        listed = await self.client.get("/api/prompts")
        self.assertEqual(200, listed.status_code)
        self.assertEqual(payload["description"], listed.json()[0]["description"])
        self.assertNotIn("input_descriptions", listed.json()[0])

    async def test_legacy_extra_field_is_ignored_without_leaking_to_api(self):
        payload = self.base_payload("legacy-extra")
        payload["input_descriptions"] = [
            {"input_type": "red", "description": "obsolete field"},
        ]

        response = await self.client.post("/api/prompts", json=payload)
        self.assertEqual(200, response.status_code)

        detail = await self.get_prompt("legacy-extra")
        self.assertEqual(200, detail.status_code)
        self.assertEqual(payload["description"], detail.json()["description"])
        self.assertNotIn("input_descriptions", detail.json())

    def test_new_database_does_not_create_input_descriptions_column(self):
        connection = sqlite3.connect(self.db_path)
        try:
            columns = {
                row[1]
                for row in connection.execute("PRAGMA table_info(shared_prompts)")
            }
        finally:
            connection.close()

        self.assertNotIn("input_descriptions", columns)


if __name__ == "__main__":
    unittest.main()
