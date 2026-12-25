#!/bin/bash

# Set environment variables
export PATH="/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin:/usr/local/cuda/bin"
export HOME="/home/samay"
export CUDA_VISIBLE_DEVICES=0
export LD_LIBRARY_PATH="/usr/local/cuda/lib64:$LD_LIBRARY_PATH"
export CUDA_HOME="/usr/local/cuda"

# Change to the working directory
cd /home/samay/samay/llm/llama.cpp

# Start the LLM server
exec /home/samay/samay/llm/llama.cpp/build/bin/llama-server \
    -m "/home/samay/samay/models/llama-3.2-3b-claude-3.7-sonnet-reasoning-distilled.Q4_0.gguf" \
    -c 3000 \
    --port 8080 \
    --host 0.0.0.0 \
    --flash-attn \
    --api-key "llama-3.2-3b-claude-3.7-sonnet-reasoning-distilled" \
    --n-gpu-layers 26 \
    --embedding 