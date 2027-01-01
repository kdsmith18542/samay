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

# Load the embedding model
import torch
device = 'cuda' if torch.cuda.is_available() else 'cpu'
logger.info(f"Loading model: {settings.model_name} on device: {device}")
model = SentenceTransformer(
    settings.model_name,
    cache_folder=settings.cache_dir,
    device=device
)
logger.info(f"Model {settings.model_name} loaded successfully on {device}")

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
        "model_version": model.get_sentence_embedding_dimension(),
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
        "app:app",
        host="0.0.0.0",
        port=5001,
        reload=False,
        workers=1,
        log_level=settings.log_level.lower()
    )
