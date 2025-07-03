#!/bin/bash
# Samay AI - Configuration
# This file contains all the configuration variables for the setup scripts

# Base directories
export DATA_SSD="/home/samay/samay"
export SAMAY_HOME="$DATA_SSD"

# LLM Configuration
export LLM_DIR="$SAMAY_HOME/llm"
export MODEL_DIR="$SAMAY_HOME/models"

# Vector Database Configuration
export CHROMA_DIR="$SAMAY_HOME/vector-db"

# Embedding Service Configuration
export EMBEDDING_DIR="$SAMAY_HOME/embeddings"

# Theia IDE Configuration
export THEIA_DIR="$SAMAY_HOME/theia"

# Create all required directories
mkdir -p "$SAMAY_HOME"
mkdir -p "$MODEL_DIR"
mkdir -p "$LLM_DIR"
mkdir -p "$CHROMA_DIR/data"
mkdir -p "$EMBEDDING_DIR"
mkdir -p "$THEIA_DIR"
