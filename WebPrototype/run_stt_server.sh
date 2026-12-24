#!/bin/bash

# STT 서버 실행 스크립트 (Ubuntu/Linux 환경용)

# 1. 환경 변수 설정 (필요에 따라 수정하세요)
# 모델이 저장된 경로를 지정해야 합니다.
export MOONSHINE_MODEL_PATH=${MOONSHINE_MODEL_PATH:-"$HOME/.cache/moonshine_voice/models/moonshine/tiny/v2"}
export MOONSHINE_MODEL_ARCH=${MOONSHINE_MODEL_ARCH:-"tiny"}
export MOONSHINE_UPDATE_INTERVAL=0.5

echo "Starting STT Server..."
echo "Model Path: $MOONSHINE_MODEL_PATH"
echo "Model Arch: $MOONSHINE_MODEL_ARCH"

# 2. 서버 실행
# --host 0.0.0.0 으로 설정해야 외부(클라이언트)에서 접속 가능합니다.
uvicorn stt_server:app --host 0.0.0.0 --port 8011 --log-level info
