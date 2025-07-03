#!/bin/bash
# Start Samay LLM Server with GPU Embeddings
cd /home/samay/samay/llm/llama.cpp/build
./bin/llama-server \
    -m /home/samay/samay/models/llama-3.2-3b-claude-3.7-sonnet-reasoning-distilled.Q4_0.gguf \
    --port 8080 \
    --host 0.0.0.0 \
    --flash-attn \
    --n-gpu-layers 26 \
    --embedding \
    --api-key "llama-3.2-3b-claude-3.7-sonnet-reasoning-distilled" \
    --chat-template chatml \
    -c 3000 \
    --metrics

