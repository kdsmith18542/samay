#!/bin/bash
# Samay AI - Complete Setup Script
# This script runs all setup scripts in the correct order

set -e  # Exit on error

# Get the directory where this script is located
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
SETUP_DIR="$SCRIPT_DIR/setup"

# Make sure we're in the correct directory
cd "$SCRIPT_DIR/.."

# Check if running as root
if [ "$EUID" -eq 0 ]; then
    echo "❌ Error: Do not run this script as root. Run as a regular user with sudo privileges."
    exit 1
fi

# Check if the setup directory exists
if [ ! -d "$SETUP_DIR" ]; then
    echo "❌ Error: Setup directory not found at $SETUP_DIR"
    exit 1
fi

# Make sure all scripts are executable
chmod +x "$SETUP_DIR/"*.sh

# Define the setup steps in order
SETUP_STEPS=(
    "00-prerequisites.sh"
    "01-llm-setup.sh"
    "02-vector-db.sh"
    "03-embedding-service.sh"
    "04-theia-ide.sh"
)

# Function to display a header
print_header() {
    echo -e "\n\033[1;34m$1\033[0m"
    echo -e "$(printf '=%.0s' $(seq 1 ${#1}))\n"
}

# Function to run a setup step
run_step() {
    local step="$1"
    local step_path="$SETUP_DIR/$step"
    
    if [ ! -f "$step_path" ]; then
        echo "❌ Error: Setup step '$step' not found at $step_path"
        return 1
    fi
    
    print_header "Running: $step"
    
    # Run the step in a subshell to avoid environment variable pollution
    (source "$step_path")
    
    local exit_code=$?
    
    if [ $exit_code -ne 0 ]; then
        echo -e "\n❌ Error: Failed to run $step (exit code: $exit_code)"
        echo "Please fix the issue and run this script again."
        exit $exit_code
    fi
    
    echo -e "\n✅ $step completed successfully!"
    return 0
}

# Print welcome message
print_header "🚀 Samay AI - Development Environment Setup"
echo "This script will set up your Samay AI development environment."
echo "It will install and configure the following components:"
echo "  - System dependencies and prerequisites"
echo "  - Local LLM service (llama.cpp)"
echo "  - Vector database (ChromaDB)"
echo "  - Embedding service"
echo "  - Theia IDE with Samay extension"
echo -e "\nThis process may take a while depending on your internet connection and system performance.\n"

# Confirm before proceeding
read -p "Do you want to continue? [y/N] " -n 1 -r
echo
if [[ ! $REPLY =~ ^[Yy]$ ]]; then
    echo "Setup cancelled by user."
    exit 0
fi

# Create a log directory
LOG_DIR="$SCRIPT_DIR/../logs/setup"
mkdir -p "$LOG_DIR"
TIMESTAMP=$(date +%Y%m%d_%H%M%S)
LOG_FILE="$LOG_DIR/setup_${TIMESTAMP}.log"

# Function to log output
execute_with_logging() {
    local command="$1"
    local log_file="$2"
    
    echo -e "\nExecuting: $command"
    echo "==================================================" >> "$log_file"
    echo "[$(date '+%Y-%m-%d %H:%M:%S')] Executing: $command" >> "$log_file"
    echo "==================================================" >> "$log_file"
    
    # Execute the command, showing output and logging to file
    eval "$command" 2>&1 | tee -a "$log_file"
    
    local exit_code=${PIPESTATUS[0]}
    
    echo "==================================================" >> "$log_file"
    echo "[$(date '+%Y-%m-%d %H:%M:%S')] Exit code: $exit_code" >> "$log_file"
    echo -e "==================================================\n" >> "$log_file"
    
    return $exit_code
}

# Run each setup step
for step in "${SETUP_STEPS[@]}"; do
    step_name=$(basename "$step")
    step_log="$LOG_DIR/${step_name%.sh}_${TIMESTAMP}.log"
    
    echo -e "\n🚀 Starting setup step: $step_name"
    echo "Log file: $step_log"
    
    # Run the step with logging
    if execute_with_logging "source \"$SETUP_DIR/$step\"" "$step_log"; then
        echo -e "\n✅ $step_name completed successfully!"
    else
        echo -e "\n❌ Error: $step_name failed with exit code $?"
        echo "Please check the log file for details: $step_log"
        echo -e "\nTo resume setup, run:\n  $0 --resume"
        exit 1
    fi
done

# Print completion message
print_header "🎉 Setup Complete!"
cat << EOF
Your Samay AI development environment is now set up and ready to use!

📋 Next Steps:
  1. Open the Theia IDE in your browser:
     $ open-samay-ide
     Or visit: http://localhost:3000

  2. Start developing your Samay AI project in the IDE

🔧 Service Management:
   - Start all services:    sudo systemctl start samay-\*
   - Stop all services:     sudo systemctl stop samay-\*
   - Check service status:  systemctl list-units 'samay-*' --no-pager

📚 Documentation:
   - Theia IDE: https://theia-ide.org/docs/
   - ChromaDB: https://docs.trychroma.com/
   - llama.cpp: https://github.com/ggerganov/llama.cpp

📝 Logs are available in: $LOG_DIR

Happy coding with Samay AI! 🚀
EOF
