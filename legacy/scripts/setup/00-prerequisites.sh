#!/bin/bash
# Samay AI Development Environment Setup - Prerequisites (No Docker)
# This script installs system dependencies and configures the environment

set -e  # Exit on error
echo "🚀 Starting Samay AI Development Environment Setup (Linux - No Docker)"
echo "=================================================================="

# Check if running as root
if [ "$EUID" -ne 0 ]; then
    echo "🔒 Requesting sudo privileges for system setup..."
    sudo -v
fi

# Update package lists
echo "🔄 Updating package lists..."
sudo apt-get update -qq

# Install essential build tools and dependencies
echo "📦 Installing system dependencies..."
sudo DEBIAN_FRONTEND=noninteractive apt-get install -y -qq \
    build-essential \
    cmake \
    git \
    curl \
    wget \
    python3-pip \
    python3-venv \
    python3-dev \
    pkg-config \
    libssl-dev \
    libffi-dev \
    libsqlite3-dev \
    sqlite3 \
    jq \
    unzip \
    htop \
    tmux \
    net-tools \
    lsof \
    nodejs \
    npm \
    yarn \
    ca-certificates \
    gnupg \
    software-properties-common \
    apt-transport-https \
    bc

# Check for NVIDIA GPU and install CUDA if available
echo "🔍 Checking for NVIDIA GPU..."
if lspci | grep -i nvidia > /dev/null; then
    echo "✅ NVIDIA GPU detected, installing CUDA dependencies..."
    
    # Add NVIDIA package repositories
    wget -q https://developer.download.nvidia.com/compute/cuda/repos/ubuntu$(lsb_release -rs | tr -d .)/x86_64/cuda-keyring_1.1-1_all.deb
    sudo dpkg -i cuda-keyring_1.1-1_all.deb > /dev/null 2>&1
    rm cuda-keyring_1.1-1_all.deb
    sudo apt-get update -qq
    
    # Install CUDA toolkit and development libraries
    echo "🚀 Installing CUDA toolkit..."
    sudo DEBIAN_FRONTEND=noninteractive apt-get install -y -qq \
        cuda-toolkit-12-3 \
        nvidia-driver-535 \
        nvidia-cuda-dev \
        nvidia-cuda-toolkit \
        libcudnn8 \
        libcudnn8-dev \
        libnccl2 \
        libnccl-dev
    
    # Add CUDA to PATH and LD_LIBRARY_PATH
    if ! grep -q "# CUDA Environment" ~/.bashrc; then
        echo -e "\n# CUDA Environment" >> ~/.bashrc
        echo 'export PATH=/usr/local/cuda/bin:$PATH' >> ~/.bashrc
        echo 'export LD_LIBRARY_PATH=/usr/local/cuda/lib64:$LD_LIBRARY_PATH' >> ~/.bashrc
        echo 'export CUDA_HOME=/usr/local/cuda' >> ~/.bashrc
    fi
    
    echo "✅ CUDA installation complete"
else
    echo "⚠️  No NVIDIA GPU detected - CPU-only mode will be used"
    echo "   GPU acceleration will not be available for embeddings and LLM"
fi

# Install .NET 8.0 SDK (LTS)
echo "⬇️  Installing .NET 8.0 SDK (LTS)..."
wget -q https://packages.microsoft.com/config/ubuntu/$(lsb_release -rs)/packages-microsoft-prod.deb -O packages-microsoft-prod.deb
sudo dpkg -i packages-microsoft-prod.deb > /dev/null
rm packages-microsoft-prod.deb
sudo apt-get update -qq
sudo apt-get install -y -qq dotnet-sdk-8.0

# Install Python dependencies
echo "🐍 Setting up Python environment..."
# Install python3-venv if not already installed
sudo apt-get install -y -qq python3-venv
# Create a virtual environment
python3 -m venv ~/samay/venv
# Activate the virtual environment and upgrade pip
source ~/samay/venv/bin/activate && \
python -m pip install --upgrade pip setuptools wheel && \
deactivate

# Add virtual environment activation to .bashrc if not already present
if ! grep -q "# Activate Python virtual environment" ~/.bashrc; then
    echo -e "\n# Activate Python virtual environment" >> ~/.bashrc
    echo 'if [ -f ~/samay/venv/bin/activate ]; then' >> ~/.bashrc
    echo '    source ~/samay/venv/bin/activate' >> ~/.bashrc
    echo 'fi' >> ~/.bashrc
fi

# Create project directories
echo "📁 Creating project directories..."
mkdir -p ~/samay/{data,models,logs,config}

# Add environment variables to bashrc if not already present
if ! grep -q "# Samay AI Environment" ~/.bashrc; then
    echo -e "\n# Samay AI Environment" >> ~/.bashrc
    echo 'export SAMAY_HOME=~/samay' >> ~/.bashrc
    echo 'export PATH=$PATH:$SAMAY_HOME/scripts' >> ~/.bashrc
    echo 'export PATH=$PATH:$SAMAY_HOME/llama.cpp' >> ~/.bashrc
    echo 'export PATH=$PATH:$SAMAY_HOME/theia' >> ~/.bashrc
    echo 'export PATH=$PATH:$HOME/.dotnet/tools' >> ~/.bashrc
    echo 'export DOTNET_CLI_TELEMETRY_OPTOUT=1' >> ~/.bashrc
fi

# Source the updated .bashrc
source ~/.bashrc

echo "✅ Prerequisites installation complete (Docker-free)!"
echo "Please log out and back in or run 'source ~/.bashrc' to update your environment."

echo -e "\nNote: This setup does not include Docker. All services will run as standalone processes."
echo -e "This provides better compatibility and avoids Docker-related environment issues."

echo -e "\nNext steps:"
echo "1. Log out and back in or run: source ~/.bashrc"
echo "2. Run: ./scripts/setup/01-llm-setup.sh"
