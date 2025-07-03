#!/bin/bash
# Samay AI - Docker Cleanup Script
# This script removes Docker containers and optionally uninstalls Docker

set -e  # Exit on error

echo "🧹 Samay AI Docker Cleanup"
echo "=========================="

# Function to check if Docker is installed
check_docker() {
    if command -v docker &> /dev/null; then
        return 0
    else
        return 1
    fi
}

# Function to stop and remove Samay-related containers
cleanup_containers() {
    echo "🛑 Stopping and removing Samay-related Docker containers..."
    
    # Stop containers
    docker stop samay-chroma samay-embeddings 2>/dev/null || echo "Containers were not running"
    
    # Remove containers
    docker rm samay-chroma samay-embeddings 2>/dev/null || echo "Containers were already removed"
    
    # Remove any containers with samay in the name
    docker ps -a --filter "name=samay" --format "{{.Names}}" | xargs -r docker rm -f
    
    echo "✅ Samay containers cleaned up"
}

# Function to remove Docker images
cleanup_images() {
    echo "🗑️  Removing Samay-related Docker images..."
    
    # Remove ChromaDB image
    docker rmi chromadb/chroma:latest 2>/dev/null || echo "ChromaDB image not found"
    
    # Remove any samay-built images
    docker images --filter "reference=*samay*" --format "{{.Repository}}:{{.Tag}}" | xargs -r docker rmi -f
    
    echo "✅ Samay images cleaned up"
}

# Function to remove Docker networks
cleanup_networks() {
    echo "🌐 Removing Samay Docker networks..."
    
    docker network rm samay-network 2>/dev/null || echo "Samay network not found"
    
    echo "✅ Samay networks cleaned up"
}

# Function to remove Docker volumes
cleanup_volumes() {
    echo "📦 Removing Samay Docker volumes..."
    
    docker volume rm chroma_data 2>/dev/null || echo "ChromaDB volume not found"
    
    # Remove any volumes with samay in the name
    docker volume ls --filter "name=samay" --format "{{.Name}}" | xargs -r docker volume rm
    
    echo "✅ Samay volumes cleaned up"
}

# Function to completely uninstall Docker
uninstall_docker() {
    echo "⚠️  WARNING: This will completely remove Docker from your system!"
    read -p "Are you sure you want to uninstall Docker? (y/N): " -n 1 -r
    echo
    
    if [[ $REPLY =~ ^[Yy]$ ]]; then
        echo "🗑️  Uninstalling Docker..."
        
        # Stop Docker service
        sudo systemctl stop docker docker.socket containerd 2>/dev/null || true
        sudo systemctl disable docker docker.socket containerd 2>/dev/null || true
        
        # Remove Docker packages
        sudo apt-get purge -y docker-ce docker-ce-cli containerd.io docker-buildx-plugin docker-compose-plugin docker.io 2>/dev/null || true
        
        # Remove Docker group
        sudo groupdel docker 2>/dev/null || true
        
        # Remove Docker directories
        sudo rm -rf /var/lib/docker
        sudo rm -rf /var/lib/containerd
        sudo rm -rf /etc/docker
        
        # Remove Docker repository
        sudo rm -f /etc/apt/sources.list.d/docker.list
        sudo rm -f /etc/apt/keyrings/docker.gpg
        
        # Clean up packages
        sudo apt-get autoremove -y
        sudo apt-get autoclean
        
        echo "✅ Docker completely removed from system"
    else
        echo "ℹ️  Docker uninstall cancelled"
    fi
}

# Main menu
show_menu() {
    echo -e "\nWhat would you like to do?"
    echo "1. Clean up Samay Docker containers only (recommended)"
    echo "2. Clean up containers, images, networks, and volumes"
    echo "3. Completely uninstall Docker from system"
    echo "4. Exit"
    echo
    read -p "Choose an option (1-4): " choice
    
    case $choice in
        1)
            if check_docker; then
                cleanup_containers
                echo -e "\n✅ Samay Docker containers cleaned up successfully!"
                echo -e "You can now run the standalone setup scripts."
            else
                echo "ℹ️  Docker is not installed - nothing to clean up"
            fi
            ;;
        2)
            if check_docker; then
                cleanup_containers
                cleanup_images
                cleanup_networks
                cleanup_volumes
                echo -e "\n✅ All Samay Docker resources cleaned up successfully!"
                echo -e "You can now run the standalone setup scripts."
            else
                echo "ℹ️  Docker is not installed - nothing to clean up"
            fi
            ;;
        3)
            if check_docker; then
                cleanup_containers
                cleanup_images
                cleanup_networks
                cleanup_volumes
                uninstall_docker
                echo -e "\n✅ Docker completely removed from system!"
                echo -e "You can now run the Docker-free setup scripts."
            else
                echo "ℹ️  Docker is not installed - nothing to uninstall"
            fi
            ;;
        4)
            echo "👋 Goodbye!"
            exit 0
            ;;
        *)
            echo "❌ Invalid option. Please choose 1-4."
            show_menu
            ;;
    esac
}

# Check if Docker is installed
if check_docker; then
    echo "📋 Docker is installed on this system"
    echo "Current Docker containers:"
    docker ps -a --filter "name=samay" --format "table {{.Names}}\t{{.Status}}\t{{.Ports}}" 2>/dev/null || echo "No Samay containers found"
    echo
else
    echo "ℹ️  Docker is not installed on this system"
    echo "No cleanup needed - you can proceed with the standalone setup."
    exit 0
fi

# Show menu
show_menu

echo -e "\n🚀 Next steps:"
echo "1. Run the Docker-free prerequisites: ./scripts/setup/00-prerequisites.sh"
echo "2. Set up standalone ChromaDB: ./scripts/setup/02-vector-db.sh"
echo "3. Set up standalone embedding service: ./scripts/setup/03-embedding-service.sh" 