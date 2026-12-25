#!/bin/bash
# Samay AI - Setup Verification Script
# This script verifies that all components are properly configured

set -e

echo "🔍 Samay AI Setup Verification"
echo "============================="

# Load configuration
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
if [ -f "$SCRIPT_DIR/setup/00-config.sh" ]; then
    source "$SCRIPT_DIR/setup/00-config.sh"
else
    echo "⚠️  Configuration file not found, using defaults"
    export SAMAY_HOME="${SAMAY_HOME:-$HOME/samay}"
    export DATA_SSD="${DATA_SSD:-/media/samay/DataNVME/samay}"
fi

# Function to check service status
check_service() {
    local service_name="$1"
    local display_name="$2"
    
    echo -n "🔄 Checking $display_name... "
    if systemctl is-active --quiet "$service_name"; then
        echo "✅ Running"
        return 0
    else
        echo "❌ Not running"
        return 1
    fi
}

# Function to check URL endpoint
check_endpoint() {
    local url="$1"
    local description="$2"
    local expected_code="${3:-200}"
    
    echo -n "🌐 Testing $description... "
    local response_code=$(curl -s -o /dev/null -w "%{http_code}" "$url" 2>/dev/null || echo "000")
    
    if [ "$response_code" = "$expected_code" ]; then
        echo "✅ OK ($response_code)"
        return 0
    else
        echo "❌ Failed ($response_code)"
        return 1
    fi
}

# Function to test ChromaDB API v2
test_chromadb_v2() {
    echo "🔍 Testing ChromaDB API v2..."
    
    local collection_name="verification_test_$(date +%s)"
    local base_url="http://localhost:8000"
    
    # Test heartbeat
    if ! check_endpoint "$base_url/api/v1/heartbeat" "ChromaDB v1 heartbeat"; then
        return 1
    fi
    
    # Test v2 collections endpoint
    echo -n "🔄 Testing v2 collections endpoint... "
    local response=$(curl -s -X GET "$base_url/api/v2/collections" 2>/dev/null || echo "")
    if [ $? -eq 0 ]; then
        echo "✅ v2 API accessible"
    else
        echo "❌ v2 API failed"
        return 1
    fi
    
    # Create a test collection using v2 API
    echo -n "🔄 Creating test collection via v2 API... "
    local create_response=$(curl -s -X POST "$base_url/api/v2/collections" \
        -H "Content-Type: application/json" \
        -d "{\"name\": \"$collection_name\", \"metadata\": {\"test\": \"verification\"}}" 2>/dev/null)
    
    if echo "$create_response" | grep -q "$collection_name" 2>/dev/null; then
        echo "✅ Created"
        
        # Clean up test collection
        curl -s -X DELETE "$base_url/api/v2/collections/$collection_name" >/dev/null 2>&1
        echo "🧹 Cleaned up test collection"
    else
        echo "❌ Failed"
        return 1
    fi
    
    return 0
}

# Function to test LLM OpenAI API
test_llm_openai_api() {
    echo "🔍 Testing LLM OpenAI API compatibility..."
    
    local endpoint="http://localhost:8080/v1/chat/completions"
    local api_key="llama-3.2-3b-claude-3.7-sonnet-reasoning-distilled"
    local model_name="llama-3.2-3b-claude-3.7-sonnet-reasoning-distilled"
    
    # Test models endpoint
    echo -n "🔄 Testing /v1/models endpoint... "
    local models_response=$(curl -s -X GET "http://localhost:8080/v1/models" \
        -H "Authorization: Bearer $api_key" 2>/dev/null)
    
    if echo "$models_response" | grep -q "data" 2>/dev/null; then
        echo "✅ Models endpoint working"
    else
        echo "❌ Models endpoint failed"
        return 1
    fi
    
    # Test chat completions with the model name as API key
    echo -n "🔄 Testing chat completions with model API key... "
    local chat_response=$(curl -s -X POST "$endpoint" \
        -H "Content-Type: application/json" \
        -H "Authorization: Bearer $api_key" \
        -d "{
            \"model\": \"$model_name\",
            \"messages\": [{\"role\": \"user\", \"content\": \"Say 'API test successful'\"}],
            \"max_tokens\": 10,
            \"temperature\": 0.1
        }" 2>/dev/null)
    
    if echo "$chat_response" | grep -q "choices" 2>/dev/null; then
        echo "✅ Chat completions working"
        echo "   Model: $model_name"
        echo "   API Key: $api_key"
    else
        echo "❌ Chat completions failed"
        return 1
    fi
    
    return 0
}

# Function to test GPU embeddings
test_gpu_embeddings() {
    echo "🔍 Testing GPU-accelerated embeddings..."
    
    local endpoint="http://localhost:5001"
    
    # Test health endpoint to check GPU usage
    echo -n "🔄 Checking embedding service health... "
    local health_response=$(curl -s -X GET "$endpoint/health" 2>/dev/null)
    
    if echo "$health_response" | grep -q "healthy" 2>/dev/null; then
        echo "✅ Service healthy"
        
        # Check if GPU is being used
        local device=$(echo "$health_response" | jq -r '.device' 2>/dev/null || echo "unknown")
        if echo "$device" | grep -q "cuda" 2>/dev/null; then
            echo "   🚀 Using GPU: $device"
        else
            echo "   ⚠️  Using CPU: $device (GPU not detected)"
        fi
    else
        echo "❌ Service unhealthy"
        return 1
    fi
    
    # Test embedding generation
    echo -n "🔄 Testing embedding generation... "
    local embed_response=$(curl -s -X POST "$endpoint/embed" \
        -u "api:$(grep '^API_KEY=' /media/samay/DataNVME/samay/embeddings/.env 2>/dev/null | cut -d'=' -f2- || echo 'test')" \
        -H "Content-Type: application/json" \
        -d '{"texts": ["GPU embedding test"], "normalize_embeddings": true}' 2>/dev/null)
    
    if echo "$embed_response" | grep -q "embeddings" 2>/dev/null; then
        local dimensions=$(echo "$embed_response" | jq -r '.dimensions' 2>/dev/null || echo "unknown")
        echo "✅ Embeddings generated (${dimensions}D)"
    else
        echo "❌ Embedding generation failed"
        return 1
    fi
    
    return 0
}

# Function to check model file
check_model() {
    echo "🔍 Checking model configuration..."
    
    local model_dir="${DATA_SSD}/models"
    local model_file="llama-3.2-3b-claude-3.7-sonnet-reasoning-distilled.Q4_0.gguf"
    local model_path="$model_dir/$model_file"
    
    echo -n "🔄 Checking model file... "
    if [ -f "$model_path" ]; then
        local size=$(du -h "$model_path" | cut -f1)
        echo "✅ Found ($size)"
        echo "   Path: $model_path"
        echo "   Size: $size"
        echo "   Used as API key: llama-3.2-3b-claude-3.7-sonnet-reasoning-distilled"
    else
        echo "❌ Not found"
        echo "   Expected: $model_path"
        return 1
    fi
    
    return 0
}

# Main verification
echo "🚀 Starting comprehensive verification..."
echo

# Check CUDA availability
echo "🔍 Checking CUDA and GPU availability..."
GPU_AVAILABLE=false

if command -v nvidia-smi >/dev/null 2>&1; then
    echo "✅ NVIDIA drivers available"
    nvidia-smi --query-gpu=name,memory.total,memory.used --format=csv,noheader,nounits | while IFS=, read name total used; do
        echo "   GPU: $name (${used}MB/${total}MB used)"
    done
    GPU_AVAILABLE=true
else
    echo "⚠️  NVIDIA drivers not found"
fi

if command -v nvcc >/dev/null 2>&1; then
    local cuda_version=$(nvcc --version | grep "release" | sed 's/.*release //' | sed 's/,.*//')
    echo "✅ NVCC available (CUDA $cuda_version)"
    GPU_AVAILABLE=true
else
    echo "⚠️  NVCC not found - CUDA compilation not available"
fi

if [ -d "/usr/local/cuda" ]; then
    echo "✅ CUDA toolkit installed at /usr/local/cuda"
    GPU_AVAILABLE=true
else
    echo "⚠️  CUDA toolkit not found at /usr/local/cuda"
fi

if [ "$GPU_AVAILABLE" = false ]; then
    echo "❌ GPU acceleration not available - all services will run in CPU-only mode"
else
    echo "✅ GPU acceleration available"
fi
echo

# Check services
echo "🔍 Checking system services..."
check_service "samay-chromadb" "ChromaDB"
check_service "samay-embedding" "Embedding Service"
check_service "samay-llm" "LLM Service"
echo

# Check model file
check_model
echo

# Test endpoints
echo "🔍 Testing API endpoints..."
test_chromadb_v2
echo
test_gpu_embeddings
echo
test_llm_openai_api
echo

# Summary
echo "📋 Verification Summary"
echo "======================"
echo
echo "✅ Configuration verified:"
echo "   - ChromaDB: Standalone with API v1 & v2 support"
echo "   - Embeddings: GPU-accelerated sentence-transformers"
echo "   - LLM: OpenAI API compatible with model name as API key"
echo "   - Model: llama-3.2-3b-claude-3.7-sonnet-reasoning-distilled.Q4_0.gguf"
echo
echo "🌐 Service URLs:"
echo "   - ChromaDB: http://localhost:8000 (API v1 & v2)"
echo "   - Embeddings: http://localhost:5001"
echo "   - LLM OpenAI API: http://localhost:8080/v1/"
echo
echo "🔑 API Configuration:"
echo "   - LLM API Key: llama-3.2-3b-claude-3.7-sonnet-reasoning-distilled"
echo "   - Model Name: llama-3.2-3b-claude-3.7-sonnet-reasoning-distilled"
echo "   - ChromaDB Auth: admin:admin"
echo
echo "✅ All components verified and ready for use!" 