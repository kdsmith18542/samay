#!/bin/bash
# Samay AI - Vector Database Setup (Standalone)
# This script sets up ChromaDB as a standalone Python service

set -e  # Exit on error

# Load configuration
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
source "$SCRIPT_DIR/00-config.sh"

echo "📊 Setting up Vector Database (ChromaDB Standalone)"
echo "================================================="

# Verify SSD is mounted
if [ ! -d "$DATA_SSD" ]; then
    echo "❌ Error: SSD not found at $DATA_SSD"
    echo "Please ensure the SSD is mounted at $DATA_SSD"
    exit 1
fi

# Create required directories
echo "📁 Creating directories..."
mkdir -p "$CHROMA_DIR/data"
mkdir -p "$CHROMA_DIR/logs"
mkdir -p "$CHROMA_DIR/config"

# Install ChromaDB via pip if not already installed
echo "📦 Installing ChromaDB..."

# Create Python virtual environment for ChromaDB if it doesn't exist
if [ ! -d "$CHROMA_DIR/venv" ]; then
    echo "🐍 Creating Python virtual environment for ChromaDB..."
    python3 -m venv "$CHROMA_DIR/venv"
    source "$CHROMA_DIR/venv/bin/activate"
    
    # Upgrade pip and install required packages
    pip install --upgrade pip
    pip install --upgrade setuptools wheel
    
    # Install ChromaDB and dependencies
    echo "📦 Installing ChromaDB and dependencies..."
    pip install chromadb fastapi uvicorn[standard] httpx
    
    deactivate
else
    echo "✅ Python virtual environment already exists"
    # Still activate and ensure ChromaDB is installed
    source "$CHROMA_DIR/venv/bin/activate"
    pip install --upgrade chromadb fastapi uvicorn[standard] httpx
    deactivate
fi

# Create ChromaDB configuration file
echo "🛠️ Creating ChromaDB configuration..."
cat > "$CHROMA_DIR/config/chromadb.conf" << EOF
# ChromaDB Configuration
chroma_server_host=0.0.0.0
chroma_server_http_port=8000
chroma_db_impl=chromadb.db.duckdb.DuckDB
persist_directory=$CHROMA_DIR/data
chroma_server_auth_credentials=admin:admin
chroma_server_auth_credentials_provider=chromadb.auth.basic.BasicAuthCredentialsProvider
chroma_server_auth_provider=chromadb.auth.basic.BasicAuthServerProvider
EOF

# Create ChromaDB startup script
echo "🛠️ Creating ChromaDB startup script..."
cat > "$CHROMA_DIR/start-chromadb.sh" << EOF
#!/bin/bash
# Script to start ChromaDB as a standalone service

export CHROMA_DIR="$CHROMA_DIR"
export CHROMA_HOST="0.0.0.0"
export CHROMA_PORT="8000"
export CHROMA_DB_IMPL="chromadb.db.duckdb.DuckDB"
export PERSIST_DIRECTORY="\$CHROMA_DIR/data"
export CHROMA_SERVER_AUTH_CREDENTIALS="admin:admin"
export CHROMA_SERVER_AUTH_CREDENTIALS_PROVIDER="chromadb.auth.basic.BasicAuthCredentialsProvider"
export CHROMA_SERVER_AUTH_PROVIDER="chromadb.auth.basic.BasicAuthServerProvider"

# Activate virtual environment
source "\$CHROMA_DIR/venv/bin/activate"

# Create data directory if it doesn't exist
mkdir -p "\$PERSIST_DIRECTORY"

# Start ChromaDB server
echo "Starting ChromaDB server on \$CHROMA_HOST:\$CHROMA_PORT"
echo "Data directory: \$PERSIST_DIRECTORY"
echo "Logs will be written to: $CHROMA_DIR/logs/chromadb.log"

cd "\$CHROMA_DIR"
chroma run --host "\$CHROMA_HOST" --port "\$CHROMA_PORT" --path "\$PERSIST_DIRECTORY" >> "$CHROMA_DIR/logs/chromadb.log" 2>&1
EOF

chmod +x "$CHROMA_DIR/start-chromadb.sh"

# Create ChromaDB stop script
cat > "$CHROMA_DIR/stop-chromadb.sh" << EOF
#!/bin/bash
# Script to stop ChromaDB service

echo "Stopping ChromaDB..."
pkill -f "chroma run" || echo "ChromaDB was not running"
echo "ChromaDB stopped"
EOF

chmod +x "$CHROMA_DIR/stop-chromadb.sh"

# Create systemd service file
echo "🛠️ Creating ChromaDB systemd service..."
cat > "/tmp/samay-chromadb.service" << EOF
[Unit]
Description=Samay ChromaDB Standalone Service
After=network.target

[Service]
Type=simple
User=$USER
Group=$USER
WorkingDirectory=$CHROMA_DIR
Environment=CHROMA_DIR=$CHROMA_DIR
Environment=CHROMA_HOST=0.0.0.0
Environment=CHROMA_PORT=8000
Environment=CHROMA_DB_IMPL=chromadb.db.duckdb.DuckDB
Environment=PERSIST_DIRECTORY=$CHROMA_DIR/data
Environment=CHROMA_SERVER_AUTH_CREDENTIALS=admin:admin
Environment=CHROMA_SERVER_AUTH_CREDENTIALS_PROVIDER=chromadb.auth.basic.BasicAuthCredentialsProvider
Environment=CHROMA_SERVER_AUTH_PROVIDER=chromadb.auth.basic.BasicAuthServerProvider
ExecStart=$CHROMA_DIR/start-chromadb.sh
ExecStop=$CHROMA_DIR/stop-chromadb.sh
Restart=always
RestartSec=5
StandardOutput=append:$CHROMA_DIR/logs/chromadb.log
StandardError=append:$CHROMA_DIR/logs/chromadb.log

[Install]
WantedBy=multi-user.target
EOF

# Move the service file with sudo
sudo mv "/tmp/samay-chromadb.service" "/etc/systemd/system/samay-chromadb.service"
sudo chmod 644 "/etc/systemd/system/samay-chromadb.service"

# Create logrotate configuration
echo "📝 Configuring log rotation..."
cat | sudo tee /etc/logrotate.d/samay-chromadb << EOF
$CHROMA_DIR/logs/*.log {
    daily
    rotate 7
    compress
    delaycompress
    missingok
    notifempty
    create 0640 $USER $USER
    sharedscripts
    postrotate
        systemctl try-reload-or-restart samay-chromadb >/dev/null 2>&1 || true
    endscript
}
EOF

# Enable and start the service
echo "🚀 Starting ChromaDB service..."
sudo systemctl daemon-reload
sudo systemctl enable samay-chromadb

# Start the service
sudo systemctl start samay-chromadb

# Wait for ChromaDB to be ready
echo "🔄 Waiting for ChromaDB to start..."
MAX_RETRIES=30
COUNTER=0

while [ $COUNTER -lt $MAX_RETRIES ]; do
    if curl -s -o /dev/null -w "%{http_code}" http://localhost:8000/api/v1/heartbeat | grep -q "200"; then
        echo -e "\n✅ ChromaDB is ready!"
        echo "   - URL: http://localhost:8000"
        echo "   - API v1: http://localhost:8000/api/v1/"
        echo "   - API v2: http://localhost:8000/api/v2/"
        echo "   - Data directory: $CHROMA_DIR/data"
        echo "   - Logs: $CHROMA_DIR/logs/chromadb.log"
        echo "   - Service status: systemctl status samay-chromadb"
        echo "   - View logs: journalctl -u samay-chromadb -f"
        break
    fi
    
    echo -n "."
    sleep 2
    COUNTER=$((COUNTER + 1))
done

if [ $COUNTER -eq $MAX_RETRIES ]; then
    echo -e "\n❌ Failed to start ChromaDB. Checking logs..."
    echo "Service status:"
    sudo systemctl status samay-chromadb
    echo -e "\nLast 20 lines of logs:"
    tail -20 "$CHROMA_DIR/logs/chromadb.log" 2>/dev/null || echo "No logs found"
    exit 1
fi

# Create a test script
echo "🧪 Creating test script..."
mkdir -p "$TEST_SCRIPTS_DIR"
cat > "$TEST_SCRIPTS_DIR/test-chromadb.sh" << 'EOF'
#!/bin/bash
# Test script for ChromaDB

# Configuration
CHROMA_URL="http://localhost:8000"
COLLECTION_NAME="test_collection_$(date +%s)"
LOG_FILE="$SAMAY_HOME/logs/chromadb-test-$(date +%Y%m%d).log"

# Create logs directory if it doesn't exist
mkdir -p "$(dirname "$LOG_FILE")"

# Function to log messages
log() {
    local message="[$(date '+%Y-%m-%d %H:%M:%S')] $1"
    echo -e "$message"
    echo "$message" >> "$LOG_FILE"
}

# Function to check if ChromaDB is running
check_chromadb() {
    log "Checking ChromaDB status..."
    local status_code=$(curl -s -o /dev/null -w "%{http_code}" "$CHROMA_URL/api/v1/heartbeat")
    
    if [ "$status_code" -eq 200 ]; then
        log "✅ ChromaDB is running"
        return 0
    else
        log "❌ ChromaDB is not running (Status: $status_code)"
        return 1
    fi
}

# Function to test basic operations
test_chromadb() {
    log "\n🔍 Testing ChromaDB basic operations..."
    
    # Test creating a collection
    log "Creating test collection: $COLLECTION_NAME"
    create_response=$(curl -s -X POST "$CHROMA_URL/api/v1/collections" \
        -H "Content-Type: application/json" \
        -d "{\"name\": \"$COLLECTION_NAME\", \"metadata\": {\"description\": \"Test collection\"}}")
    
    if echo "$create_response" | grep -q "$COLLECTION_NAME"; then
        log "✅ Collection created successfully"
    else
        log "❌ Failed to create collection: $create_response"
        return 1
    fi
    
    # Test adding documents
    log "Adding test documents..."
    add_response=$(curl -s -X POST "$CHROMA_URL/api/v1/collections/$COLLECTION_NAME/add" \
        -H "Content-Type: application/json" \
        -d '{
            "documents": ["This is a test document", "Another test document"],
            "metadatas": [{"source": "test"}, {"source": "test"}],
            "ids": ["test_1", "test_2"]
        }')
    
    if [ $? -eq 0 ]; then
        log "✅ Documents added successfully"
    else
        log "❌ Failed to add documents: $add_response"
        return 1
    fi
    
    # Test querying
    log "Querying documents..."
    query_response=$(curl -s -X POST "$CHROMA_URL/api/v1/collections/$COLLECTION_NAME/query" \
        -H "Content-Type: application/json" \
        -d '{
            "query_texts": ["test document"],
            "n_results": 2
        }')
    
    if echo "$query_response" | grep -q "test_1"; then
        log "✅ Query successful"
    else
        log "❌ Query failed: $query_response"
        return 1
    fi
    
    # Clean up test collection
    log "Cleaning up test collection..."
    delete_response=$(curl -s -X DELETE "$CHROMA_URL/api/v1/collections/$COLLECTION_NAME")
    
    if [ $? -eq 0 ]; then
        log "✅ Test collection deleted"
    else
        log "⚠️  Warning: Failed to delete test collection"
    fi
    
    log "\n🎉 All ChromaDB tests passed!"
    return 0
}

# Main test execution
log "🚀 Starting ChromaDB test..."

if check_chromadb; then
    if test_chromadb; then
        log "\n✅ ChromaDB test completed successfully!"
        exit 0
    else
        log "\n❌ ChromaDB test failed!"
        exit 1
    fi
else
    log "\n❌ ChromaDB is not accessible!"
    exit 1
fi
EOF

chmod +x "$TEST_SCRIPTS_DIR/test-chromadb.sh"

echo -e "\n✅ ChromaDB setup completed successfully!"
echo "   - Service: systemctl status samay-chromadb"
echo "   - Logs: journalctl -u samay-chromadb -f"
echo "   - Test: $TEST_SCRIPTS_DIR/test-chromadb.sh"
echo "   - Start: sudo systemctl start samay-chromadb"
echo "   - Stop: sudo systemctl stop samay-chromadb"
echo "   - Data: $CHROMA_DIR/data"
echo "   - Config: $CHROMA_DIR/config/chromadb.conf"
