import importlib
import os
import sys
import tempfile
import unittest
import zipfile
from pathlib import Path
from unittest.mock import patch

import httpx


WEB_ROOT = Path(__file__).resolve().parent
REPO_ROOT = WEB_ROOT.parent


class StaticAssetBoundaryTests(unittest.IsolatedAsyncioTestCase):
    @classmethod
    def setUpClass(cls):
        cls.original_cwd = Path.cwd()
        os.chdir(REPO_ROOT)
        sys.path.insert(0, str(WEB_ROOT))
        cls.hub_server = importlib.import_module("hub_server")

    @classmethod
    def tearDownClass(cls):
        os.chdir(cls.original_cwd)
        if sys.path and sys.path[0] == str(WEB_ROOT):
            sys.path.pop(0)
        sys.modules.pop("hub_server", None)

    def setUp(self):
        # Named downloads depend on deployment files absent from a clean checkout.
        # Exercise real file responses against test-owned files, without publishing artifacts.
        fixture = tempfile.TemporaryDirectory(prefix="lmreplacer-assets-")
        self.addCleanup(fixture.cleanup)
        fixture_root = Path(fixture.name).resolve()
        self.assertTrue(fixture_root.name.startswith("lmreplacer-assets-"))
        web_root = fixture_root / "WebPrototype"
        web_root.mkdir()
        (fixture_root / "PromptGuide.md").write_text("Prompt guide fixture", encoding="utf-8")
        update_dir = web_root / "updates" / "LMReplacer"
        update_dir.mkdir(parents=True)
        with zipfile.ZipFile(update_dir / "lmreplacer.zip", "w") as archive:
            archive.writestr("fixture.txt", "download contract")
        module_path = patch.object(self.hub_server, "__file__", str(web_root / "hub_server.py"))
        module_path.start()
        self.addCleanup(module_path.stop)
        update_path = patch.dict(os.environ, {"LMREPLACER_UPDATE_DIR": str(update_dir)})
        update_path.start()
        self.addCleanup(update_path.stop)

    async def request_from(self, working_directory: Path, path: str):
        previous_cwd = Path.cwd()
        os.chdir(working_directory)
        try:
            transport = httpx.ASGITransport(app=self.hub_server.app)
            async with httpx.AsyncClient(
                transport=transport,
                base_url="http://test",
            ) as client:
                return await client.get(path)
        finally:
            os.chdir(previous_cwd)

    async def test_public_assets_are_served_from_module_directory(self):
        for working_directory in (REPO_ROOT, WEB_ROOT):
            with self.subTest(working_directory=str(working_directory)):
                index = await self.request_from(working_directory, "/")
                index_file = await self.request_from(
                    working_directory,
                    "/index.html",
                )
                style = await self.request_from(working_directory, "/style.css")
                script = await self.request_from(
                    working_directory,
                    "/app_v2.js",
                )
                rendering_script = await self.request_from(
                    working_directory,
                    "/safe_rendering.js",
                )
                filtering_script = await self.request_from(
                    working_directory,
                    "/prompt_filtering.js",
                )

                self.assertEqual(200, index.status_code)
                self.assertEqual(index.content, index_file.content)
                self.assertIn(
                    b'<script src="safe_rendering.js"></script>',
                    index.content,
                )
                self.assertIn(b'<script src="app_v2.js"></script>', index.content)
                self.assertLess(
                    index.content.index(b'<script src="prompt_filtering.js"></script>'),
                    index.content.index(b'<script src="app_v2.js"></script>'),
                )
                self.assertEqual(200, filtering_script.status_code)
                self.assertTrue(filtering_script.headers["content-type"].startswith("application/javascript"))
                self.assertLess(
                    index.content.index(b"safe_rendering.js"),
                    index.content.index(b"app_v2.js"),
                )
                self.assertEqual(200, style.status_code)
                self.assertIn(b":root", style.content)
                self.assertEqual(200, rendering_script.status_code)
                self.assertIn(
                    b"LmrSafeRendering",
                    rendering_script.content,
                )
                self.assertEqual(200, script.status_code)
                self.assertIn(b"function renderPrompts", script.content)

    async def test_sensitive_and_unknown_files_are_not_public(self):
        sensitive_paths = [
            "/hub_server.py",
            "/hub_models.py",
            "/WebPrototype/hub_models.py",
            "/hub_database.py",
            "/WebPrototype/hub_database.py",
            "/prompt_serialization.py",
            "/WebPrototype/prompt_serialization.py",
            "/prompt_read_repository.py",
            "/WebPrototype/prompt_read_repository.py",
            "/tool_message_normalization.py",
            "/WebPrototype/tool_message_normalization.py",
            "/model_request_options.py",
            "/WebPrototype/model_request_options.py",
            "/hub_data.db",
            "/activity.log",
            "/check_db.py",
            "/requirements.txt",
            "/requirements-stt.txt",
            "/updates/LMReplacer/manifest_pending.json",
            "/updates/",
            "/static/banner.png",
            "/WebPrototype/hub_server.py",
            "/LMReplacer/SettingService.cs",
            "/../LMReplacer/SettingService.cs",
            "/%2e%2e/LMReplacer/SettingService.cs",
            "/static/../hub_server.py",
            "/ssh_debug.log",
            "/does-not-exist.txt",
        ]

        for working_directory in (REPO_ROOT, WEB_ROOT):
            for path in sensitive_paths:
                with self.subTest(
                    working_directory=str(working_directory),
                    path=path,
                ):
                    response = await self.request_from(working_directory, path)
                    self.assertEqual(404, response.status_code)

    async def test_named_routes_remain_reachable(self):
        for working_directory in (REPO_ROOT, WEB_ROOT):
            with self.subTest(working_directory=str(working_directory)):
                manual = await self.request_from(working_directory, "/api/manual")
                docs = await self.request_from(
                    working_directory,
                    "/api/docs/PromptGuide.md",
                )
                unshare = await self.request_from(
                    working_directory,
                    "/unshare_confirm.html",
                )
                missing_upload = await self.request_from(
                    working_directory,
                    "/uploads/not-found.png",
                )
                zip_upper = await self.request_from(
                    working_directory,
                    "/updates/LMReplacer/lmreplacer.zip",
                )
                zip_lower = await self.request_from(
                    working_directory,
                    "/updates/lmreplacer/lmreplacer.zip",
                )

                self.assertEqual(200, manual.status_code)
                self.assertEqual(200, docs.status_code)
                self.assertIn(b"Prompt", docs.content)
                self.assertEqual(200, unshare.status_code)
                self.assertIn("공유 취소 완료", unshare.text)
                self.assertEqual(404, missing_upload.status_code)
                self.assertEqual(200, zip_upper.status_code)
                self.assertEqual(200, zip_lower.status_code)
                self.assertEqual("application/zip", zip_upper.headers.get("content-type"))
                self.assertEqual("application/zip", zip_lower.headers.get("content-type"))


if __name__ == "__main__":
    unittest.main()
