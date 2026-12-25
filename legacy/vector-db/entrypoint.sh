#!/bin/sh
# Create a PID file to indicate the container is running
mkdir -p /tmp
echo "$$" > /tmp/chromadb.pid

# Execute the original command
exec "$@"
