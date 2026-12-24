import importlib
import sqlite3
import sys
import tempfile
import unittest
from contextlib import closing
from pathlib import Path
from unittest.mock import patch


WEB_ROOT = Path(__file__).resolve().parent


class HubDatabaseContractTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        sys.path.insert(0, str(WEB_ROOT))
        cls.hub_server = importlib.import_module("hub_server")

    @classmethod
    def tearDownClass(cls):
        if sys.path and sys.path[0] == str(WEB_ROOT):
            sys.path.pop(0)
        sys.modules.pop("hub_server", None)

    def setUp(self):
        directory = tempfile.TemporaryDirectory(prefix="lmreplacer-db-")
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name).resolve()
        self.assertTrue(self.root.name.startswith("lmreplacer-db-"))
        self.db_path = self.root / "hub.db"
        target = patch.object(self.hub_server, "DB_PATH", str(self.db_path))
        target.start()
        self.addCleanup(target.stop)

    def test_fresh_database_defaults_constraints_and_repeated_initialization(self):
        self.hub_server.init_db()
        with closing(sqlite3.connect(self.db_path)) as connection:
            connection.execute(
                "INSERT INTO shared_prompts (creator_id, prompt_id, title) VALUES (?, ?, ?)",
                ("creator", "prompt", "original"),
            )
            self.assertEqual(
                (1, 0, "Replace", 0.0, 0, 0, 0, 1, None),
                connection.execute(
                    "SELECT is_public, is_deleted, operation_method, post_action_delay_seconds, "
                    "post_action_hotkey, post_action_hotkey_modifiers, use_ai_following_action, "
                    "shared_use_model_default_temperature, enable_thinking FROM shared_prompts"
                ).fetchone(),
            )
            with self.assertRaises(sqlite3.IntegrityError):
                connection.execute(
                    "INSERT INTO shared_prompts (creator_id, prompt_id) VALUES ('creator', 'prompt')"
                )
            connection.execute(
                "INSERT INTO forum_posts (title, content, password) VALUES ('post', 'content', 'test hash')"
            )
            connection.execute(
                "INSERT INTO forum_comments (post_id, content, password) VALUES (1, 'comment', 'test hash')"
            )
            connection.execute(
                "INSERT INTO prompt_likes (creator_id, prompt_id, user_id) VALUES ('creator', 'prompt', 'user')"
            )
            connection.commit()
            schema = connection.execute(
                "SELECT type, name, tbl_name, sql FROM sqlite_master ORDER BY type, name"
            ).fetchall()

        self.hub_server.init_db()
        self.hub_server.init_db()
        with closing(sqlite3.connect(self.db_path)) as connection:
            self.assertEqual(schema, connection.execute(
                "SELECT type, name, tbl_name, sql FROM sqlite_master ORDER BY type, name"
            ).fetchall())
            self.assertEqual([("original",)], connection.execute("SELECT title FROM shared_prompts").fetchall())
            self.assertEqual([("익명", "test hash")], connection.execute("SELECT author_name, password FROM forum_posts").fetchall())
            self.assertEqual([("익명", "comment")], connection.execute("SELECT author_name, content FROM forum_comments").fetchall())
            self.assertEqual([("user",)], connection.execute("SELECT user_id FROM prompt_likes").fetchall())

    def test_legacy_columns_are_added_without_replacing_existing_rows_or_keys(self):
        with closing(sqlite3.connect(self.db_path)) as connection:
            connection.executescript("""
                CREATE TABLE shared_prompts (
                    creator_id TEXT NOT NULL, prompt_id TEXT NOT NULL,
                    parent_creator_id TEXT, parent_prompt_id TEXT, title TEXT,
                    description TEXT, prompt_content TEXT, arguments TEXT,
                    keywords TEXT, rag_content TEXT, department TEXT,
                    is_public BOOLEAN DEFAULT 1, is_deleted BOOLEAN DEFAULT 0,
                    created_at DATETIME, updated_at DATETIME,
                    PRIMARY KEY (creator_id, prompt_id)
                );
                INSERT INTO shared_prompts (creator_id, prompt_id, title, prompt_content)
                    VALUES ('legacy creator', 'legacy prompt', 'legacy title', 'legacy content');
                CREATE TABLE prompt_likes (
                    creator_id TEXT NOT NULL, prompt_id TEXT NOT NULL,
                    user_ip TEXT, created_at DATETIME,
                    PRIMARY KEY (creator_id, prompt_id)
                );
                INSERT INTO prompt_likes VALUES ('legacy creator', 'legacy prompt', '192.0.2.1', NULL);
            """)
            connection.commit()
        self.hub_server.init_db()
        self.hub_server.init_db()
        with closing(sqlite3.connect(self.db_path)) as connection:
            self.assertEqual(
                ("legacy title", "legacy content", None, "Replace", 0.0, 1, None),
                connection.execute(
                    "SELECT title, prompt_content, system_prompt, operation_method, "
                    "post_action_delay_seconds, shared_use_model_default_temperature, enable_thinking "
                    "FROM shared_prompts"
                ).fetchone(),
            )
            self.assertEqual(("192.0.2.1", None), connection.execute(
                "SELECT user_ip, user_id FROM prompt_likes"
            ).fetchone())
            primary_keys = [row[1] for row in connection.execute("PRAGMA table_info(prompt_likes)") if row[5]]
            self.assertEqual(["creator_id", "prompt_id"], primary_keys)
            connection.execute("UPDATE shared_prompts SET summary='new field' WHERE prompt_id='legacy prompt'")
            connection.commit()
            self.assertEqual(("new field",), connection.execute("SELECT summary FROM shared_prompts").fetchone())

    def test_invalid_path_is_visible_and_a_subsequent_valid_path_recovers(self):
        invalid = self.root / "missing" / "hub.db"
        with patch.object(self.hub_server, "DB_PATH", str(invalid)):
            with self.assertRaises(sqlite3.OperationalError):
                self.hub_server.init_db()
        self.assertFalse(invalid.exists())
        self.hub_server.init_db()
        with closing(sqlite3.connect(self.db_path)) as connection:
            self.assertEqual((0,), connection.execute("SELECT COUNT(*) FROM shared_prompts").fetchone())

    def test_locked_database_failure_closes_its_connection_and_recovers(self):
        self.hub_server.init_db()
        native_connect = sqlite3.connect
        opened = []

        def connect_with_short_timeout(path):
            connection = native_connect(path, timeout=0.05)
            opened.append(connection)
            return connection

        with closing(native_connect(self.db_path)) as blocker:
            blocker.execute("BEGIN EXCLUSIVE")
            try:
                with patch("sqlite3.connect", side_effect=connect_with_short_timeout):
                    with self.assertRaisesRegex(sqlite3.OperationalError, "locked"):
                        self.hub_server.init_db()
                self.assertEqual(1, len(opened))
                with self.assertRaises(sqlite3.ProgrammingError):
                    opened[0].execute("SELECT 1")
            finally:
                for connection in opened:
                    connection.close()
                blocker.rollback()
        opened.clear()
        with patch("sqlite3.connect", side_effect=connect_with_short_timeout):
            self.hub_server.init_db()
        self.assertEqual(1, len(opened))
        with self.assertRaises(sqlite3.ProgrammingError):
            opened[0].execute("SELECT 1")
        with closing(native_connect(self.db_path)) as connection:
            self.assertEqual((0,), connection.execute("SELECT COUNT(*) FROM shared_prompts").fetchone())


if __name__ == "__main__":
    unittest.main()
