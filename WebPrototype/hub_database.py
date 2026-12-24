import sqlite3
from contextlib import closing


def initialize_database(db_path: str) -> None:
    with closing(sqlite3.connect(db_path)) as connection:
        _initialize_schema(connection)


def _initialize_schema(conn: sqlite3.Connection) -> None:
    cursor = conn.cursor()
    cursor.execute("""
    CREATE TABLE IF NOT EXISTS shared_prompts (
        creator_id TEXT NOT NULL,
        prompt_id TEXT NOT NULL,
        parent_creator_id TEXT,
        parent_prompt_id TEXT,
        title TEXT,
        description TEXT,
        summary TEXT,
        prompt_content TEXT,
        system_prompt TEXT,
        arguments TEXT,
        keywords TEXT,
        rag_content TEXT,
        department TEXT,
        is_public BOOLEAN DEFAULT 1,
        is_deleted BOOLEAN DEFAULT 0,
        created_at DATETIME,
        updated_at DATETIME,
        example_input TEXT,
        reasoning_effort TEXT,
        operation_method TEXT DEFAULT 'Replace',
        post_action_delay_seconds REAL DEFAULT 0,
        post_action_hotkey INTEGER DEFAULT 0,
        post_action_hotkey_modifiers INTEGER DEFAULT 0,
        following_action_presets TEXT,
        use_ai_following_action BOOLEAN DEFAULT 0,
        selected_following_action_preset_id TEXT,
        tools TEXT,
        PRIMARY KEY (creator_id, prompt_id)
    )
    """)
    # Migration for existing DB
    try:
        cursor.execute("ALTER TABLE shared_prompts ADD COLUMN system_prompt TEXT")
    except sqlite3.OperationalError:
        pass # Column already exists

    # Migration: Add new fields
    for column, default_value in [
        ("example_input", "TEXT"),
        ("reasoning_effort", "TEXT"),
        ("operation_method", "TEXT DEFAULT 'Replace'"),
        ("post_action_delay_seconds", "REAL DEFAULT 0"),
        ("post_action_hotkey", "INTEGER DEFAULT 0"),
        ("post_action_hotkey_modifiers", "INTEGER DEFAULT 0"),
        ("following_action_presets", "TEXT"),
        ("use_ai_following_action", "BOOLEAN DEFAULT 0"),
        ("selected_following_action_preset_id", "TEXT"),
        ("tools", "TEXT"),
        ("summary", "TEXT"),
        ("enable_thinking", "BOOLEAN")
    ]:
        try:
            cursor.execute(f"ALTER TABLE shared_prompts ADD COLUMN {column} {default_value}")
        except sqlite3.OperationalError:
            pass # Column already exists

    cursor.execute("""
    CREATE TABLE IF NOT EXISTS prompt_usage (
        id INTEGER PRIMARY KEY AUTOINCREMENT,
        creator_id TEXT,
        prompt_id TEXT,
        user_id TEXT,
        used_at DATETIME
    )
    """)

    # [New] Likes table - UserID-based tracking
    try:
        cursor.execute("ALTER TABLE prompt_likes ADD COLUMN user_id TEXT")
    except sqlite3.OperationalError:
        pass  # already exists

    cursor.execute("""
    CREATE TABLE IF NOT EXISTS prompt_likes (
        creator_id TEXT NOT NULL,
        prompt_id TEXT NOT NULL,
        user_id TEXT NOT NULL,
        user_ip TEXT,
        created_at DATETIME,
        PRIMARY KEY (creator_id, prompt_id, user_id)
    )
    """)

    # [New] Forum tables
    cursor.execute("""
    CREATE TABLE IF NOT EXISTS forum_posts (
        id INTEGER PRIMARY KEY AUTOINCREMENT,
        title TEXT NOT NULL,
        content TEXT NOT NULL,
        author_name TEXT NOT NULL DEFAULT '익명',
        password TEXT NOT NULL,
        prompt_creator_id TEXT,
        prompt_prompt_id TEXT,
        created_at DATETIME,
        updated_at DATETIME
    )
    """)

    cursor.execute("""
    CREATE TABLE IF NOT EXISTS forum_images (
        id INTEGER PRIMARY KEY AUTOINCREMENT,
        post_id INTEGER NOT NULL,
        filename TEXT NOT NULL,
        original_name TEXT,
        created_at DATETIME,
        FOREIGN KEY (post_id) REFERENCES forum_posts(id) ON DELETE CASCADE
    )
    """)

    cursor.execute("""
    CREATE TABLE IF NOT EXISTS forum_comments (
        id INTEGER PRIMARY KEY AUTOINCREMENT,
        post_id INTEGER NOT NULL,
        content TEXT NOT NULL,
        author_name TEXT NOT NULL DEFAULT '익명',
        password TEXT NOT NULL,
        created_at DATETIME,
        FOREIGN KEY (post_id) REFERENCES forum_posts(id) ON DELETE CASCADE
    )
    """)

    # Migration: Forum Author IP
    for table in ["forum_posts", "forum_comments"]:
        try:
            cursor.execute(f"ALTER TABLE {table} ADD COLUMN author_ip TEXT")
        except sqlite3.OperationalError:
            pass

    # Migration: Last Saved fields in shared_prompts
    for column, col_type in [
        ("last_run_prompt_content", "TEXT"),
        ("last_run_system_prompt", "TEXT"),
        ("last_run_at", "DATETIME")
    ]:
        try:
            cursor.execute(f"ALTER TABLE shared_prompts ADD COLUMN {column} {col_type}")
        except sqlite3.OperationalError:
            pass

    # Migration: Snapshot fields
    for column, col_type in [
        ("shared_model_name", "TEXT"),
        ("shared_temperature", "REAL"),
        ("shared_use_model_default_temperature", "BOOLEAN DEFAULT 1")
    ]:
        try:
            cursor.execute(f"ALTER TABLE shared_prompts ADD COLUMN {column} {col_type}")
        except sqlite3.OperationalError:
            pass

    conn.commit()
