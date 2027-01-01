#!/bin/bash
# Script to stop ChromaDB service

echo "Stopping ChromaDB..."
pkill -f "chroma run" || echo "ChromaDB was not running"
echo "ChromaDB stopped"
