import aiosqlite

from prompt_serialization import serialize_prompt_row


async def list_public_prompts(db_path, user_id=None):
    async with aiosqlite.connect(db_path) as conn:
        conn.row_factory = aiosqlite.Row
        cursor = await conn.cursor()

        await cursor.execute("""
            SELECT p.*,
                   COUNT(DISTINCT u.id) as usage_count,
                   COUNT(DISTINCT l.user_id) as like_count,
                   MAX(CASE WHEN l.user_id = ? THEN 1 ELSE 0 END) as user_liked
            FROM shared_prompts p
            LEFT JOIN prompt_usage u ON p.prompt_id = u.prompt_id AND p.creator_id = u.creator_id
            LEFT JOIN prompt_likes l ON p.prompt_id = l.prompt_id AND p.creator_id = l.creator_id
            WHERE p.is_public = 1 AND p.is_deleted = 0
            GROUP BY p.creator_id, p.prompt_id
            ORDER BY p.updated_at DESC
        """, (user_id,))
        rows = await cursor.fetchall()

        prompts = [serialize_prompt_row(row) for row in rows]

    return prompts


async def export_public_prompts(db_path):
    async with aiosqlite.connect(db_path) as conn:
        conn.row_factory = aiosqlite.Row
        cursor = await conn.cursor()

        await cursor.execute("""
            SELECT p.*,
                   COUNT(DISTINCT u.id) as usage_count,
                   COUNT(DISTINCT l.user_id) as like_count
            FROM shared_prompts p
            LEFT JOIN prompt_usage u ON p.prompt_id = u.prompt_id AND p.creator_id = u.creator_id
            LEFT JOIN prompt_likes l ON p.prompt_id = l.prompt_id AND p.creator_id = l.creator_id
            WHERE p.is_public = 1 AND p.is_deleted = 0
            GROUP BY p.creator_id, p.prompt_id
            ORDER BY p.updated_at DESC
        """)
        rows = await cursor.fetchall()

        prompts = [serialize_prompt_row(row) for row in rows]

    return prompts


async def fetch_public_prompt_row(db_path, creator_id, prompt_id):
    async with aiosqlite.connect(db_path) as conn:
        conn.row_factory = aiosqlite.Row
        cursor = await conn.cursor()
        await cursor.execute(
            """
            SELECT *
            FROM shared_prompts
            WHERE creator_id = ?
              AND prompt_id = ?
              AND is_public = 1
              AND is_deleted = 0
            """,
            (creator_id, prompt_id),
        )
        row = await cursor.fetchone()

    return row
