#!/bin/bash
# Samay AI - LLM Setup Script
# This script sets up the local LLM service using llama.cpp

set -e  # Exit on error

# Load configuration
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
source "$SCRIPT_DIR/00-config.sh"

echo "🧠 Setting up Local LLM Service"
echo "=============================="

# Verify SSD is mounted
if [ ! -d "$DATA_SSD" ]; then
    echo "❌ Error: SSD not found at $DATA_SSD"
    echo "Please ensure the SSD is mounted at $DATA_SSD"
    exit 1
fi

echo "💾 Using SSD storage at: $DATA_SSD"

# Create required directories
echo "📁 Creating directories..."
mkdir -p "$LLM_DIR"
mkdir -p "$MODEL_DIR"

# Clone llama.cpp if it doesn't exist
if [ ! -d "$LLM_DIR/llama.cpp" ]; then
    echo "⬇️  Cloning llama.cpp repository..."
    git clone --depth 1 https://github.com/ggerganov/llama.cpp.git "$LLM_DIR/llama.cpp"
else
    echo "✅ llama.cpp already installed, updating..."
    cd "$LLM_DIR/llama.cpp"
    git pull
fi

# Build llama.cpp with CMake
echo "🔨 Building llama.cpp with CMake..."
cd "$LLM_DIR/llama.cpp"
# Clean any previous build
rm -rf build
# Create build directory
mkdir -p build && cd build

# Check for CUDA availability and build accordingly
if command -v nvcc >/dev/null 2>&1 && [ -d "/usr/local/cuda" ]; then
    echo "✅ CUDA detected, building with GPU support..."
    cmake .. \
        -DGGML_CUDA=ON \
        -DCMAKE_BUILD_TYPE=Release \
        -DLLAMA_CURL=ON \
        -DLLAMA_NATIVE=ON \
        -DLLAMA_CUDA_NVCC=/usr/local/cuda/bin/nvcc \
        -DCMAKE_CUDA_ARCHITECTURES=native \
        -DCMAKE_CUDA_COMPILER=/usr/local/cuda/bin/nvcc \
        -DCUDA_TOOLKIT_ROOT_DIR=/usr/local/cuda
else
    echo "⚠️  CUDA not available, building CPU-only version..."
    cmake .. \
        -DGGML_CUDA=OFF \
        -DCMAKE_BUILD_TYPE=Release \
        -DLLAMA_CURL=ON \
        -DLLAMA_NATIVE=ON
fi

# Build the server
cmake --build . --config Release -j$(nproc) --target llama-server

# Verify the server binary was built
if [ ! -f "$LLM_DIR/llama.cpp/build/bin/llama-server" ]; then
    # Try alternative location
    if [ ! -f "$LLM_DIR/llama.cpp/build/llama-server" ]; then
        echo "❌ Error: Failed to build llama.cpp server binary"
        echo "   Checked:"
        echo "   - $LLM_DIR/llama.cpp/build/bin/llama-server"
        echo "   - $LLM_DIR/llama.cpp/build/llama-server"
        exit 1
    else
        SERVER_BINARY="$LLM_DIR/llama.cpp/build/llama-server"
    fi
else
    SERVER_BINARY="$LLM_DIR/llama.cpp/build/bin/llama-server"
fi

echo "✅ Server binary found at: $SERVER_BINARY"

# Make the binary executable
chmod +x "$SERVER_BINARY"

# Verify available disk space on SSD
AVAILABLE_SPACE=$(df --output=avail -B 1G "$DATA_SSD" | tail -n 1 | tr -d ' ')
REQUIRED_SPACE=10  # 10GB minimum for model + working space

if [ "$AVAILABLE_SPACE" -lt "$REQUIRED_SPACE" ]; then
    echo "❌ Error: Not enough disk space on $DATA_SSD"
    echo "Required: ${REQUIRED_SPACE}GB, Available: ${AVAILABLE_SPACE}GB"
    exit 1
fi

# Use the specific model required for Samay (prefer Q4_K_M, fallback to Q4_0)
MODEL_NAME_Q4_K_M="llama-3.2-3b-claude-3.7-sonnet-reasoning-distilled.Q4_K_M.gguf"
MODEL_NAME_Q4_0="llama-3.2-3b-claude-3.7-sonnet-reasoning-distilled.Q4_0.gguf"

# Check which quantization is available (prefer Q4_K_M)
if [ -f "$MODEL_DIR/$MODEL_NAME_Q4_K_M" ]; then
    MODEL_NAME="$MODEL_NAME_Q4_K_M"
    echo "✅ Using Q4_K_M quantization for better quality"
elif [ -f "$MODEL_DIR/$MODEL_NAME_Q4_0" ]; then
    MODEL_NAME="$MODEL_NAME_Q4_0"
    echo "✅ Using Q4_0 quantization"
else
    echo "❌ Error: No supported model quantization found"
    echo "Please ensure one of these models is available in the models directory:"
    echo "  - $MODEL_DIR/$MODEL_NAME_Q4_K_M (preferred)"
    echo "  - $MODEL_DIR/$MODEL_NAME_Q4_0 (fallback)"
    exit 1
fi

MODEL_PATH="$MODEL_DIR/$MODEL_NAME"

if [ ! -f "$MODEL_PATH" ]; then
    echo "❌ Error: Required model not found at $MODEL_PATH"
    echo "Please ensure the model 'llama-3.2-3b-claude-3.7-sonnet-reasoning-distilled.Q4_0.gguf' is available in the models directory."
    echo "Expected location: $MODEL_PATH"
    exit 1
else
    echo "✅ Model found: $MODEL_PATH"
    echo "   Size: $(du -h "$MODEL_PATH" | cut -f1)"
fi

# Create systemd service file for llama server
echo "🛠️  Creating LLM service..."

# Create logs directory
mkdir -p "$LLM_DIR/logs"

# Create service file with proper permissions
SERVICE_FILE="/etc/systemd/system/samay-llm.service"
TEMP_SERVICE_FILE="$(mktemp)"

# Determine the server binary path
SERVER_BINARY="$LLM_DIR/llama.cpp/build/bin/llama-server"
if [ ! -f "$SERVER_BINARY" ]; then
    # Try alternative paths
    SERVER_BINARY="$LLM_DIR/llama.cpp/build/server"
    if [ ! -f "$SERVER_BINARY" ]; then
        SERVER_BINARY="$LLM_DIR/llama.cpp/build/bin/server"
        if [ ! -f "$SERVER_BINARY" ]; then
            echo "❌ Error: Could not find llama.cpp server binary"
            echo "   Tried:"
            echo "   - $LLM_DIR/llama.cpp/build/bin/llama-server"
            echo "   - $LLM_DIR/llama.cpp/build/server"
            echo "   - $LLM_DIR/llama.cpp/build/bin/server"
            exit 1
        fi
    fi
fi
echo "✅ Found server binary at: $SERVER_BINARY"

# Determine GPU layers based on CUDA availability
if command -v nvcc >/dev/null 2>&1 && [ -d "/usr/local/cuda" ]; then
    GPU_LAYERS="--n-gpu-layers 26"
    CUDA_ENV="Environment=\"CUDA_VISIBLE_DEVICES=0\"
Environment=\"LD_LIBRARY_PATH=/usr/local/cuda/lib64:\$LD_LIBRARY_PATH\"
Environment=\"CUDA_HOME=/usr/local/cuda\""
    echo "✅ GPU acceleration enabled (26 layers)"
else
    GPU_LAYERS="--n-gpu-layers 0"
    CUDA_ENV=""
    echo "⚠️  CPU-only mode (no GPU acceleration)"
fi

cat << EOF > "$TEMP_SERVICE_FILE"
[Unit]
Description=Samay LLM Service
After=network.target
StartLimitIntervalSec=500
StartLimitBurst=5

[Service]
Type=simple
User=$USER
WorkingDirectory=$LLM_DIR/llama.cpp
Environment="PATH=/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin:/usr/local/cuda/bin"
Environment="HOME=/home/$USER"
$CUDA_ENV
ExecStart=$SERVER_BINARY \
    -m "$MODEL_PATH" \
    -c 3000 \
    --port 8080 \
    --host 0.0.0.0 \
    --log-dir "$LLM_DIR/logs" \
    --log-new \
    --flash-attn \
    --api-key "llama-3.2-3b-claude-3.7-sonnet-reasoning-distilled" \
    --chat-template chatml \
    $GPU_LAYERS \
    --metrics \
    --embedding
Restart=on-failure
RestartSec=5s
StandardOutput=append:$LLM_DIR/logs/llm-service.log
StandardError=append:$LLM_DIR/logs/llm-service.error.log

# Security hardening
NoNewPrivileges=true
ProtectSystem=full
PrivateTmp=true
ProtectHome=true
ReadWritePaths=$LLM_DIR

[Install]
WantedBy=multi-user.target
EOF

# Move the service file with sudo
sudo mv "$TEMP_SERVICE_FILE" "$SERVICE_FILE"
sudo chmod 644 "$SERVICE_FILE"

# Create logrotate configuration
echo "📝 Configuring log rotation..."
cat << EOF | sudo tee /etc/logrotate.d/samay-llm > /dev/null
$LLM_DIR/logs/*.log {
    daily
    rotate 7
    compress
    delaycompress
    missingok
    notifempty
    create 0640 $USER $USER
    sharedscripts
    postrotate
        systemctl try-reload-or-restart samay-llm >/dev/null 2>&1 || true
    endscript
}
EOF

# Ensure proper permissions
sudo chown -R $USER:$USER "$LLM_DIR"

# Enable and start the service
echo "🚀 Starting LLM service..."
sudo systemctl daemon-reload
sudo systemctl enable samay-llm
sudo systemctl restart samay-llm

# Check service status
echo -n "🔄 Checking LLM service status... "
if systemctl is-active --quiet samay-llm; then
    echo "✅ Running!"
    echo "   LLM Server URL: http://localhost:8080"
    echo "   Logs: $LLM_DIR/logs/llm-service.log"
    echo "   Errors: $LLM_DIR/logs/llm-service.error.log"
else
    echo "❌ Service failed to start."
    echo "   Check logs with: journalctl -u samay-llm -f --no-pager"
    echo "   Or view log files in: $LLM_DIR/logs/"
    exit 1
fi

# Create a test script directory
TEST_SCRIPTS_DIR="$SAMAY_HOME/scripts/test"
mkdir -p "$TEST_SCRIPTS_DIR"

# Create a comprehensive test script
echo -e '\n📝 Creating test script: test-llm.sh'
cat > "$TEST_SCRIPTS_DIR/test-llm.sh" << 'EOL'
#!/bin/bash
# Test script for Samay LLM Service

# Configuration
LLM_ENDPOINT="http://localhost:8080/v1/chat/completions"
API_KEY="llama-3.2-3b-claude-3.7-sonnet-reasoning-distilled"
MODEL_NAME="llama-3.2-3b-claude-3.7-sonnet-reasoning-distilled"
LOG_FILE="$SAMAY_HOME/logs/llm-test-$(date +%Y%m%d).log"

# Create logs directory if it doesn't exist
mkdir -p "$(dirname "$LOG_FILE")"

# Function to log messages
log() {
    local message="[$(date '+%Y-%m-%d %H:%M:%S')] $1"
    echo -e "$message"
    echo "$message" >> "$LOG_FILE"
}

# Function to test LLM service
test_llm() {
    local prompt="${1:-Say hello and tell me about yourself in one sentence.}"
    
    log "Testing LLM service with prompt: $prompt"
    
    local start_time=$(date +%s.%N)
    
    curl -s -X POST "$LLM_ENDPOINT" \
        -H "Content-Type: application/json" \
        -H "Authorization: Bearer $API_KEY" \
        -d '{
            "model": "'"$MODEL_NAME"'",
            "messages": [
                {
                    "role": "system",
                    "content": "You are a helpful AI assistant for the Samay project. Keep responses concise and technical."
                },
                {
                    "role": "user",
                    "content": "'"$prompt"'"
                }
            ],
            "temperature": 0.7,
            "max_tokens": 500,
            "stream": false
        }' | jq .
    
    local exit_code=$?
    local end_time=$(date +%s.%N)
    local duration=$(echo "$end_time - $start_time" | bc)
    
    if [ $exit_code -eq 0 ]; then
        log "✅ Test completed in ${duration}s"
    else
        log "❌ Test failed with exit code $exit_code"
    fi
}

# Main execution
if [ "$1" = "--help" ] || [ "$1" = "-h" ]; then
    echo "Usage: $0 [prompt]"
    echo "  If no prompt is provided, a default test prompt will be used."
    exit 0
fi

# Run the test
test_llm "$1"
EOL

# Make the test script executable
chmod +x "$TEST_SCRIPTS_DIR/test-llm.sh"

# Create a symlink in the bin directory for easy access
mkdir -p "$HOME/.local/bin"
ln -sf "$TEST_SCRIPTS_DIR/test-llm.sh" "$HOME/.local/bin/test-samay-llm"

# Print completion message
cat << EOF

✅ LLM Setup Complete!
====================

🔍 Service Information:
   - Status:       $(systemctl is-active samay-llm)
   - Model:        $(basename "$MODEL_PATH")
   - Model Size:   $(du -h "$MODEL_PATH" | cut -f1)
   - Server URL:   http://localhost:8080
   - Logs:         $LLM_DIR/logs/llm-service.log
   - Test Script:  $TEST_SCRIPTS_DIR/test-llm.sh

🚀 Quick Start:
   1. Test the LLM service:
      $ test-samay-llm "Explain quantum computing in simple terms"

   2. View service logs:
      $ journalctl -u samay-llm -f --no-pager

   3. Manage the service:
      $ sudo systemctl status samay-llm
      $ sudo systemctl restart samay-llm
      $ sudo systemctl stop samay-llm

📝 Next Steps:
   - Run the vector database setup:
     $ ./scripts/setup/02-vector-db.sh

💡 Tip: Add $HOME/.local/bin to your PATH if it's not already there:
   echo 'export PATH="$HOME/.local/bin:$PATH"' >> ~/.bashrc
   source ~/.bashrc

EOF
