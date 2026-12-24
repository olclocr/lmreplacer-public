import os
import sqlite3
from datetime import datetime

DB_PATH = "WebPrototype/hub_data.db"


def reset() -> None:
    if not os.path.exists(DB_PATH):
        print(f"Error: {DB_PATH} not found.")
        return

    conn = sqlite3.connect(DB_PATH)
    cursor = conn.cursor()

    print("Clearing tables...")
    cursor.execute("DELETE FROM shared_prompts")
    cursor.execute("DELETE FROM prompt_likes")
    cursor.execute("DELETE FROM forum_posts")
    cursor.execute("DELETE FROM forum_images")
    cursor.execute("DELETE FROM forum_comments")

    now = datetime.now().strftime("%Y-%m-%d %H:%M:%S")

    cursor.execute(
        """
        INSERT INTO shared_prompts (
            creator_id, prompt_id, title, department, description,
            prompt_content, arguments, example_input, reasoning_effort,
            operation_method, created_at, updated_at
        ) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
        """,
        (
            "Antigravity",
            "scribe-v1",
            "Clinical Scribe & Structuring",
            "일반",
            "비정형 메모를 구조화된 SOAP 노트 형식으로 정리합니다.",
            "You are an expert clinical scribe. Transform the following raw medical notes into a structured SOAP note format (Subjective, Objective, Assessment, Plan).\n\nRAW NOTES:\n{text}\n\nSTRUCTURED NOTE:",
            "[]",
            "54세 남성. 어지럼증과 발열로 내원. 기침과 인후통 호소. 혈압 140/90.",
            "medium",
            "Replace",
            now,
            now,
        ),
    )

    cursor.execute(
        """
        INSERT INTO shared_prompts (
            creator_id, prompt_id, title, department, description,
            prompt_content, arguments, example_input, reasoning_effort,
            operation_method, created_at, updated_at
        ) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?)
        """,
        (
            "Antigravity",
            "vision-rad-test",
            "Multimodal Radiology Insight",
            "흉부계",
            "이미지와 임상 정보를 함께 분석해 흉부 이상 소견을 간단히 요약합니다.",
            "Based on the provided image and clinical context, describe any abnormal findings in the chest area.\n\nCLINICAL CONTEXT:\n{text}\n\nFINDINGS:",
            "[]",
            "[Image Attached] Patient shows persistent cough for 2 weeks. CXR requested.",
            "high",
            "Append",
            now,
            now,
        ),
    )

    conn.commit()
    conn.close()
    print("Database reset complete with 2 sample prompts.")


if __name__ == "__main__":
    reset()
