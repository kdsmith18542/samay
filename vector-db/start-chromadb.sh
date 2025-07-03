#!/bin/bash
# Script to start ChromaDB as a standalone service

export CHROMA_DIR="/home/samay/samay/vector-db"
export CHROMA_HOST="0.0.0.0"
export CHROMA_PORT="8000"
export CHROMA_DB_IMPL="chromadb.db.duckdb.DuckDB"
export PERSIST_DIRECTORY="$CHROMA_DIR/data"
export CHROMA_SERVER_AUTH_CREDENTIALS="admin:admin"
export CHROMA_SERVER_AUTH_CREDENTIALS_PROVIDER="chromadb.auth.basic.BasicAuthCredentialsProvider"
export CHROMA_SERVER_AUTH_PROVIDER="chromadb.auth.basic.BasicAuthServerProvider"

# Activate virtual environment
source "$CHROMA_DIR/venv/bin/activate"

# Create data directory if it doesn't exist
mkdir -p "$PERSIST_DIRECTORY"

# Start ChromaDB server
echo "Starting ChromaDB server on $CHROMA_HOST:$CHROMA_PORT"
echo "Data directory: $PERSIST_DIRECTORY"
echo "Logs will be written to: /home/samay/samay/vector-db/logs/chromadb.log"

cd "$CHROMA_DIR"
chroma run --host "$CHROMA_HOST" --port "$CHROMA_PORT" --path "$PERSIST_DIRECTORY" >> "/home/samay/samay/vector-db/logs/chromadb.log" 2>&1
