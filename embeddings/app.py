import os
import json
import logging
from typing import List, Dict, Any, Optional
from fastapi import FastAPI, HTTPException, Depends, status, UploadFile, File
from fastapi.security import HTTPBasic, HTTPBasicCredentials
from fastapi.middleware.cors import CORSMiddleware
from pydantic import BaseModel
from pydantic_settings import BaseSettings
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
    # Check GPU memory
    total_memory = torch.cuda.get_device_properties(0).total_memory
    reserved_memory = torch.cuda.memory_reserved(0)
    allocated_memory = torch.cuda.memory_allocated(0)
    free_memory = total_memory - reserved_memory
    logger.info(f"GPU Memory - Total: {total_memory/1024**3:.1f}GB, Reserved: {reserved_memory/1024**3:.1f}GB, Free: {free_memory/1024**3:.1f}GB")

# Explicitly use GPU if available, fallback to CPU
device = 'cuda' if torch.cuda.is_available() else 'cpu'
logger.info(f"Using device: {device}")

# Load model with safe GPU usage
try:
    # Clear any existing CUDA cache
    if torch.cuda.is_available():
        torch.cuda.empty_cache()
    
    # Load model directly on the target device
    model = SentenceTransformer(
        settings.model_name,
        cache_folder=settings.cache_dir,
        device=device
    )
    
    logger.info(f"Model {settings.model_name} loaded successfully on {device}")
    
    # For GPU models, log memory usage
    if device == 'cuda' and torch.cuda.is_available():
        allocated_memory = torch.cuda.memory_allocated(0)
        logger.info(f"GPU memory allocated after model load: {allocated_memory/1024**3:.1f}GB")
        
except Exception as e:
    logger.warning(f"Failed to load model on {device}: {e}")
    if device == 'cuda':
        logger.info("Falling back to CPU...")
        try:
            model = SentenceTransformer(
                settings.model_name,
                cache_folder=settings.cache_dir,
                device='cpu'
            )
            logger.info(f"Model {settings.model_name} loaded successfully on cpu (fallback)")
        except Exception as cpu_error:
            logger.error(f"Failed to load model on CPU as well: {cpu_error}")
            raise HTTPException(status_code=500, detail=f"Failed to load model: {cpu_error}")
    else:
        logger.error(f"Failed to load model: {e}")
        raise HTTPException(status_code=500, detail=f"Failed to load model: {e}")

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
        "model_version": str(model.get_sentence_embedding_dimension()),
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
        elif isinstance(embeddings, list) and len(embeddings) > 0 and hasattr(embeddings[0], 'tolist'):
            embeddings = [emb.tolist() if hasattr(emb, 'tolist') else emb for emb in embeddings]
        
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
        elif isinstance(embeddings, list) and len(embeddings) > 0 and hasattr(embeddings[0], 'tolist'):
            return [emb.tolist() if hasattr(emb, 'tolist') else emb for emb in embeddings]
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
        app,
        host="0.0.0.0",
        port=8003,  # Changed from 8001 to 8003 to match expected port
        reload=False,
        workers=1,
        log_level=settings.log_level.lower()
    )
