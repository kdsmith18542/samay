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
