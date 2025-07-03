#!/bin/bash
# Samay AI - Embedding Service Setup
# This script sets up a local embedding service using sentence-transformers

set -e  # Exit on error

# Load configuration
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
source "$SCRIPT_DIR/00-config.sh"

echo "🔤 Setting up Embedding Service"
echo "=============================="

# Verify SSD is mounted
if [ ! -d "$DATA_SSD" ]; then
    echo "❌ Error: SSD not found at $DATA_SSD"
    echo "Please ensure the SSD is mounted at $DATA_SSD"
    exit 1
fi

# Create required directories
echo "📁 Creating directories..."
mkdir -p "$EMBEDDING_DIR"
mkdir -p "$EMBEDDING_DIR/models"
mkdir -p "$EMBEDDING_DIR/logs"

# Create Python virtual environment if it doesn't exist
if [ ! -d "$EMBEDDING_DIR/venv" ]; then
    echo "🐍 Creating Python virtual environment..."
    python3 -m venv "$EMBEDDING_DIR/venv"
    source "$EMBEDDING_DIR/venv/bin/activate"
    
    # Upgrade pip and install required packages
    pip install --upgrade pip
    pip install --upgrade setuptools wheel
    
    # Install required Python packages with GPU support
    echo "📦 Installing Python dependencies with GPU support..."
    
    # Check if CUDA is available and install appropriate PyTorch version
    if command -v nvcc >/dev/null 2>&1 && [ -d "/usr/local/cuda" ]; then
        echo "✅ CUDA detected, installing PyTorch with CUDA support..."
        pip install torch torchvision torchaudio --index-url https://download.pytorch.org/whl/cu121
    else
        echo "⚠️  CUDA not detected, installing CPU-only PyTorch..."
        pip install torch torchvision torchaudio --index-url https://download.pytorch.org/whl/cpu
    fi
    
    # Install other ML and API dependencies
    pip install fastapi uvicorn[standard] python-multipart sentence-transformers python-jose[cryptography] passlib[bcrypt] python-multipart transformers accelerate optimum
    
    deactivate
else
    echo "✅ Python virtual environment already exists"
fi

# Create the embedding service application
echo "🛠️  Creating embedding service application..."
cat > "$EMBEDDING_DIR/app.py" << 'EOF'
import os
import json
import logging
from typing import List, Dict, Any, Optional
from fastapi import FastAPI, HTTPException, Depends, status, UploadFile, File
from fastapi.security import HTTPBasic, HTTPBasicCredentials
from fastapi.middleware.cors import CORSMiddleware
from pydantic import BaseModel, BaseSettings
from sentence_transformers import SentenceTransformer
import numpy as np
from pathlib import Path
import hashlib
import time

# Configuration
class Settings(BaseSettings):
    app_name: str = "Samay Embedding Service"
    app_version: str = "1.0.0"
    model_name: str = "all-MiniLM-L6-v2"
    cache_dir: str = str(Path(__file__).parent / "models")
    log_level: str = "INFO"
    api_key: Optional[str] = None
    
    class Config:
        env_file = ".env"

# Initialize settings
settings = Settings()

# Configure logging
logging.basicConfig(
    level=settings.log_level,
    format="%(asctime)s - %(name)s - %(levelname)s - %(message)s",
    handlers=[
        logging.StreamHandler(),
        logging.FileHandler(Path(__file__).parent / "logs" / "embedding_service.log")
    ]
)
logger = logging.getLogger(__name__)

# Initialize FastAPI
app = FastAPI(
    title=settings.app_name,
    version=settings.app_version,
    description="A fast and efficient embedding service for the Samay AI project",
    docs_url="/docs",
    redoc_url="/redoc",
)

# Add CORS middleware
app.add_middleware(
    CORSMiddleware,
    allow_origins=["*"],
    allow_credentials=True,
    allow_methods=["*"],
    allow_headers=["*"],
)

# Security
security = HTTPBasic()

def verify_credentials(credentials: HTTPBasicCredentials = Depends(security)):
    if settings.api_key and (credentials.username != "api" or credentials.password != settings.api_key):
        raise HTTPException(
            status_code=status.HTTP_401_UNAUTHORIZED,
            detail="Incorrect API key",
            headers={"WWW-Authenticate": "Basic"},
        )
    return credentials.username

# Load the embedding model with GPU optimization
import torch
logger.info(f"Loading model: {settings.model_name}")
logger.info(f"CUDA available: {torch.cuda.is_available()}")
if torch.cuda.is_available():
    logger.info(f"CUDA devices: {torch.cuda.device_count()}")
    logger.info(f"Current CUDA device: {torch.cuda.current_device()}")
    logger.info(f"CUDA device name: {torch.cuda.get_device_name()}")

# Explicitly use GPU if available, fallback to CPU
device = 'cuda' if torch.cuda.is_available() else 'cpu'
logger.info(f"Using device: {device}")

model = SentenceTransformer(
    settings.model_name,
    cache_folder=settings.cache_dir,
    device=device,
    trust_remote_code=True
)
logger.info(f"Model {settings.model_name} loaded successfully on {model.device}")

# Request/Response models
class EmbeddingRequest(BaseModel):
    texts: List[str]
    normalize_embeddings: bool = True

class EmbeddingResponse(BaseModel):
    embeddings: List[List[float]]
    model: str
    model_version: str
    dimensions: int
    text_count: int

class HealthCheckResponse(BaseModel):
    status: str
    model: str
    model_version: str
    device: str
    max_sequence_length: int
    embedding_dimensions: int

# API Endpoints
@app.get("/health", response_model=HealthCheckResponse)
async def health_check():
    """Health check endpoint"""
    return {
        "status": "healthy",
        "model": settings.model_name,
        "model_version": model.get_sentence_embedding_dimension(),
        "device": str(model.device),
        "max_sequence_length": model.max_seq_length,
        "embedding_dimensions": model.get_sentence_embedding_dimension(),
    }

@app.post("/embed", response_model=EmbeddingResponse)
async def create_embeddings(
    request: EmbeddingRequest,
    _: str = Depends(verify_credentials)
):
    """Generate embeddings for the input texts"""
    try:
        start_time = time.time()
        
        # Generate embeddings
        embeddings = model.encode(
            request.texts,
            convert_to_numpy=True,
            normalize_embeddings=request.normalize_embeddings,
            show_progress_bar=False
        )
        
        # Convert numpy arrays to lists for JSON serialization
        if hasattr(embeddings, 'tolist'):
            embeddings = embeddings.tolist()
        
        duration = time.time() - start_time
        logger.info(f"Generated {len(embeddings)} embeddings in {duration:.4f} seconds")
        
        return {
            "embeddings": embeddings,
            "model": settings.model_name,
            "model_version": str(model.get_sentence_embedding_dimension()),
            "dimensions": model.get_sentence_embedding_dimension(),
            "text_count": len(embeddings)
        }
        
    except Exception as e:
        logger.error(f"Error generating embeddings: {str(e)}", exc_info=True)
        raise HTTPException(
            status_code=500,
            detail=f"Error generating embeddings: {str(e)}"
        )

@app.post("/batch-embed", response_model=List[List[float]])
async def batch_embed(
    request: EmbeddingRequest,
    _: str = Depends(verify_credentials)
):
    """Simple batch embedding endpoint that returns just the embeddings"""
    try:
        embeddings = model.encode(
            request.texts,
            convert_to_numpy=True,
            normalize_embeddings=request.normalize_embeddings,
            show_progress_bar=False
        )
        
        if hasattr(embeddings, 'tolist'):
            return embeddings.tolist()
        return embeddings
        
    except Exception as e:
        logger.error(f"Error in batch embedding: {str(e)}", exc_info=True)
        raise HTTPException(
            status_code=500,
            detail=f"Error generating embeddings: {str(e)}"
        )

if __name__ == "__main__":
    import uvicorn
    uvicorn.run(
        "app:app",
        host="0.0.0.0",
        port=5001,
        reload=False,
        workers=1,
        log_level=settings.log_level.lower()
    )
EOF

# Create environment file
echo "📝 Creating environment configuration..."
cat > "$EMBEDDING_DIR/.env" << EOF
# Embedding Service Configuration
MODEL_NAME=all-MiniLM-L6-v2
LOG_LEVEL=INFO
API_KEY=$(openssl rand -hex 16)
EOF

# Create systemd service file
echo "🛠️  Creating embedding service..."
cat > "/tmp/samay-embedding.service" << EOF
[Unit]
Description=Samay Embedding Service
After=network.target

[Service]
Type=simple
User=$USER
WorkingDirectory=$EMBEDDING_DIR
Environment="PYTHONPATH=$EMBEDDING_DIR"
Environment="CUDA_VISIBLE_DEVICES=0"
Environment="PYTORCH_CUDA_ALLOC_CONF=expandable_segments:True"
Environment="TOKENIZERS_PARALLELISM=false"
ExecStart=$EMBEDDING_DIR/venv/bin/uvicorn app:app --host 0.0.0.0 --port 5001
Restart=always
RestartSec=5s

# Security
NoNewPrivileges=true
ProtectSystem=full
PrivateTmp=true
ProtectHome=true
ReadWritePaths=$EMBEDDING_DIR

# Logs
StandardOutput=append:$EMBEDDING_DIR/logs/embedding-service.log
StandardError=append:$EMBEDDING_DIR/logs/embedding-service.error.log

[Install]
WantedBy=multi-user.target
EOF

# Move the service file with sudo
sudo mv "/tmp/samay-embedding.service" "/etc/systemd/system/samay-embedding.service"
sudo chmod 644 "/etc/systemd/system/samay-embedding.service"

# Create logrotate configuration
echo "📝 Configuring log rotation..."
cat | sudo tee /etc/logrotate.d/samay-embedding << EOF
$EMBEDDING_DIR/logs/*.log {
    daily
    rotate 7
    compress
    delaycompress
    missingok
    notifempty
    create 0640 $USER $USER
    sharedscripts
    postrotate
        systemctl try-reload-or-restart samay-embedding >/dev/null 2>&1 || true
    endscript
}
EOF

# Create a test script
echo "📝 Creating test script..."
cat > "$TEST_SCRIPTS_DIR/test-embedding.sh" << 'EOF'
#!/bin/bash
# Test script for Samay Embedding Service

# Configuration
EMBEDDING_URL="http://localhost:5001"
API_KEY=$(grep '^API_KEY=' "$EMBEDDING_DIR/.env" | cut -d'=' -f2-)
LOG_FILE="$SAMAY_HOME/logs/embedding-test-$(date +%Y%m%d).log"

# Create logs directory if it doesn't exist
mkdir -p "$(dirname "$LOG_FILE")"

# Function to log messages
log() {
    local message="[$(date '+%Y-%m-%d %H:%M:%S')] $1"
    echo -e "$message"
    echo "$message" >> "$LOG_FILE"
}

# Function to check service status
check_service() {
    log "Checking embedding service status..."
    local response=$(curl -s -w "\n%{http_code}" "$EMBEDDING_URL/health" 2>/dev/null)
    local status_code=$(echo "$response" | tail -n1)
    local body=$(echo "$response" | sed '$d')
    
    if [ "$status_code" -eq 200 ]; then
        log "✅ Service is running"
        echo "$body" | jq .
        return 0
    else
        log "❌ Service is not running (Status: $status_code)"
        return 1
    fi
}

# Function to test embedding generation
test_embedding() {
    local text="${1:-This is a test sentence to embed.}"
    
    log "\n🔍 Testing embedding generation..."
    log "Input text: $text"
    
    local response=$(curl -s -u "api:$API_KEY" \
        -X POST "$EMBEDDING_URL/embed" \
        -H "Content-Type: application/json" \
        -d "{\"texts\": [\"$text\"], \"normalize_embeddings\": true}")
    
    if [ $? -eq 0 ]; then
        local dims=$(echo "$response" | jq '.embeddings[0] | length')
        log "✅ Success! Generated embedding with $dims dimensions"
        echo "$response" | jq '{"text": .texts[0], "embedding_length": (.embeddings[0] | length), "embedding_preview": [.embeddings[0][0:3] + ["..."]]}'
    else
        log "❌ Failed to generate embedding"
        echo "$response" | jq .
        return 1
    fi
}

# Main execution
main() {
    log "Starting embedding service test at $(date)"
    
    if check_service; then
        test_embedding "$1"
    fi
    
    log "Test completed. See $LOG_FILE for details"
}

main "$@"
EOF

chmod +x "$TEST_SCRIPTS_DIR/test-embedding.sh"
ln -sf "$TEST_SCRIPTS_DIR/test-embedding.sh" "$HOME/.local/bin/test-samay-embedding"

# Enable and start the service
echo "🚀 Starting embedding service..."
sudo systemctl daemon-reload
sudo systemctl enable samay-embedding
sudo systemctl start samay-embedding

# Check service status
echo -n "🔄 Checking embedding service status... "
if systemctl is-active --quiet samay-embedding; then
    echo "✅ Running!"
    echo "   Embedding Service URL: http://localhost:5001"
    echo "   API Key: $(grep '^API_KEY=' "$EMBEDDING_DIR/.env" | cut -d'=' -f2-)"
    echo "   Logs: $EMBEDDING_DIR/logs/"
    
    echo -e "\n✅ Embedding service setup complete!"
    echo -e "\n🔍 Test the service with:"
    echo "  $ test-samay-embedding \"Your text to embed\""
    
    echo -e "\n📝 Next Steps:"
    echo "   - Run the Theia IDE setup:"
    echo "     $ ./scripts/setup/04-theia-ide.sh"
    
    echo -e "\n💡 Tip: You can view the API documentation at http://localhost:5001/docs"
    
else
    echo "❌ Service failed to start."
    echo "   Check logs with: journalctl -u samay-embedding -f --no-pager"
    echo "   Or view log files in: $EMBEDDING_DIR/logs/"
    exit 1
fi
