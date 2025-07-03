#!/bin/bash
# Samay AI - Theia IDE Setup
# This script sets up the Theia IDE with the Samay extension

set -e  # Exit on error

# Load configuration
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
source "$SCRIPT_DIR/00-config.sh"

echo "💻 Setting up Theia IDE"
echo "======================"

# Verify SSD is mounted
if [ ! -d "$DATA_SSD" ]; then
    echo "❌ Error: SSD not found at $DATA_SSD"
    echo "Please ensure the SSD is mounted at $DATA_SSD"
    exit 1
fi

# Create required directories
echo "📁 Creating directories..."
mkdir -p "$THEIA_DIR"
mkdir -p "$THEIA_DIR/plugins"
mkdir -p "$THEIA_DIR/projects"
mkdir -p "$THEIA_DIR/logs"

# Install Node.js if not already installed
if ! command -v node &> /dev/null; then
    echo "⬇️  Installing Node.js..."
    curl -fsSL https://deb.nodesource.com/setup_18.x | sudo -E bash -
    sudo apt-get install -y nodejs
    
    # Install Yarn
    curl -sS https://dl.yarnpkg.com/debian/pubkey.gpg | sudo apt-key add -
    echo "deb https://dl.yarnpkg.com/debian/ stable main" | sudo tee /etc/apt/sources.list.d/yarn.list
    sudo apt-get update && sudo apt-get install -y yarn
else
    echo "✅ Node.js is already installed"
fi

# Clone Theia if it doesn't exist
if [ ! -d "$THEIA_DIR/theia" ]; then
    echo "⬇️  Cloning Theia repository..."
    git clone --depth 1 https://github.com/eclipse-theia/theia "$THEIA_DIR/theia"
else
    echo "✅ Theia already cloned, updating..."
    cd "$THEIA_DIR/theia"
    git pull
fi

# Install Theia dependencies
echo "📦 Installing Theia dependencies..."
cd "$THEIA_DIR/theia"
yarn

# Create Theia launch configuration
echo "🛠️  Configuring Theia..."
cat > "$THEIA_DIR/launch-theia.sh" << 'EOF'
#!/bin/bash
# Launch script for Theia IDE

# Load configuration
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
source "$SCRIPT_DIR/00-config.sh"

# Set environment variables
export THEIA_DEFAULT_PLUGINS=local-dir:${THEIA_DIR}/plugins
export THEIA_MINI_BROWSER_HOST_PATTERN="^((?!//).)*$|^//((127\.0\.0\.1)|(localhost)|(0\.0\.0\.0))"

# Create plugins directory if it doesn't exist
mkdir -p "${THEIA_DIR}/plugins"

# Start Theia
cd "$THEIA_DIR/theia"
yarn theia start \
    --plugins=local-dir="${THEIA_DIR}/plugins" \
    --hostname=0.0.0.0 \
    --port=3000 \
    --plugins=local-dir="${THEIA_DIR}/samay-extension" \
    --log-level=info \
    "${THEIA_DIR}/projects"
EOF

chmod +x "$THEIA_DIR/launch-theia.sh"

# Create systemd service file for Theia
echo "🛠️  Creating Theia service..."
cat > "/tmp/samay-theia.service" << EOF
[Unit]
Description=Samay Theia IDE
After=network.target

[Service]
Type=simple
User=$USER
WorkingDirectory=$THEIA_DIR
Environment="NODE_OPTIONS=--max_old_space_size=4096"
ExecStart=$THEIA_DIR/launch-theia.sh
Restart=always
RestartSec=10

# Security
NoNewPrivileges=true
ProtectSystem=full
PrivateTmp=true
ProtectHome=true
ReadWritePaths=$THEIA_DIR

# Logs
StandardOutput=append:$THEIA_DIR/logs/theia.log
StandardError=append:$THEIA_DIR/logs/theia.error.log

[Install]
WantedBy=multi-user.target
EOF

# Move the service file with sudo
sudo mv "/tmp/samay-theia.service" "/etc/systemd/system/samay-theia.service"
sudo chmod 644 "/etc/systemd/system/samay-theia.service"

# Create logrotate configuration
echo "📝 Configuring log rotation..."
cat | sudo tee /etc/logrotate.d/samay-theia << EOF
$THEIA_DIR/logs/*.log {
    daily
    rotate 7
    compress
    delaycompress
    missingok
    notifempty
    create 0640 $USER $USER
    sharedscripts
    postrotate
        systemctl try-reload-or-restart samay-theia >/dev/null 2>&1 || true
    endscript
}
EOF

# Create a test script
echo "📝 Creating test script..."
cat > "$TEST_SCRIPTS_DIR/test-theia.sh" << 'EOF'
#!/bin/bash
# Test script for Samay Theia IDE

# Configuration
THEIA_URL="http://localhost:3000"
LOG_FILE="$SAMAY_HOME/logs/theia-test-$(date +%Y%m%d).log"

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
    log "Checking Theia IDE status..."
    
    if curl -s -f -m 5 "$THEIA_URL" > /dev/null; then
        log "✅ Theia IDE is running at $THEIA_URL"
        return 0
    else
        log "❌ Theia IDE is not responding at $THEIA_URL"
        return 1
    fi
}

# Main execution
main() {
    log "Starting Theia IDE test at $(date)"
    
    if check_service; then
        log "\n🔍 Theia IDE is accessible at: $THEIA_URL"
        log "   - Username: $(whoami)"
        log "   - Project directory: $THEIA_DIR/projects"
        log "   - Logs: $THEIA_DIR/logs/"
    else
        log "\n❌ Theia IDE is not running. Please check the logs:"
        log "   $ journalctl -u samay-theia -f --no-pager"
        return 1
    fi
    
    log "\nTest completed. See $LOG_FILE for details"
}

main "$@"
EOF

chmod +x "$TEST_SCRIPTS_DIR/test-theia.sh"
ln -sf "$TEST_SCRIPTS_DIR/test-theia.sh" "$HOME/.local/bin/test-samay-theia"

# Create a script to open the browser
echo "📝 Creating browser launcher..."
cat > "$HOME/.local/bin/open-samay-ide" << 'EOF'
#!/bin/bash
# Open Samay IDE in the default browser

# Detect the default browser
if command -v xdg-open &> /dev/null; then
    xdg-open "http://localhost:3000"
elif command -v open &> /dev/null; then
    open "http://localhost:3000"
else
    echo "Could not detect the default browser. Please open http://localhost:3000 manually."
fi
EOF

chmod +x "$HOME/.local/bin/open-samay-ide"

# Create a README file
echo "📝 Creating README..."
cat > "$THEIA_DIR/README.md" << 'EOF'
# Samay AI Development Environment

Welcome to your Samay AI development environment! This setup includes:

- **Theia IDE** - A modern, extensible IDE
- **LLM Service** - Local language model for code completion and generation
- **Vector Database** - ChromaDB for semantic search and code indexing
- **Embedding Service** - For generating text embeddings

## Quick Start

1. Start all services:
   ```bash
   sudo systemctl start samay-llm samay-chromadb samay-embedding samay-theia
   ```

2. Open the IDE in your browser:
   ```bash
   open-samay-ide
   ```
   Or visit: http://localhost:3000

## Services

| Service | Status | URL |
|---------|--------|-----|
| Theia IDE | `systemctl status samay-theia` | http://localhost:3000 |
| LLM Service | `systemctl status samay-llm` | http://localhost:8080 |
| ChromaDB | `systemctl status samay-chromadb` | http://localhost:8000 |
| Embedding Service | `systemctl status samay-embedding` | http://localhost:5001 |

## Directory Structure

```
$THEIA_DIR/
├── projects/      # Your project files
├── plugins/       # Theia plugins
├── logs/          # Log files
└── theia/         # Theia source code
```

## Managing Services

- Start all services:
  ```bash
  sudo systemctl start samay-\*
  ```

- Stop all services:
  ```bash
  sudo systemctl stop samay-\*
  ```

- Check status:
  ```bash
  systemctl list-units 'samay-*' --no-pager
  ```

## Getting Help

For support, please refer to the project documentation or open an issue in the repository.
EOF

# Enable and start the service
echo "🚀 Starting Theia IDE..."
sudo systemctl daemon-reload
sudo systemctl enable samay-theia
sudo systemctl start samay-theia

# Check service status
echo -n "🔄 Checking Theia IDE status... "
if systemctl is-active --quiet samay-theia; then
    echo "✅ Running!"
    echo "   Theia IDE URL: http://localhost:3000"
    echo "   Projects directory: $THEIA_DIR/projects"
    echo "   Logs: $THEIA_DIR/logs/"
    
    echo -e "\n✅ Theia IDE setup complete!"
    echo -e "\n🔍 Open the IDE in your browser with:"
    echo "  $ open-samay-ide"
    echo -e "\n   Or visit: http://localhost:3000"
    
    echo -e "\n📝 Next Steps:"
    echo "   - Place your projects in: $THEIA_DIR/projects"
    echo "   - Install additional Theia extensions in: $THEIA_DIR/plugins"
    
    echo -e "\n💡 Tip: You can manage the IDE service with:"
    echo "  sudo systemctl status|start|stop|restart samay-theia"
    
else
    echo "❌ Service failed to start."
    echo "   Check logs with: journalctl -u samay-theia -f --no-pager"
    echo "   Or view log files in: $THEIA_DIR/logs/"
    exit 1
fi
