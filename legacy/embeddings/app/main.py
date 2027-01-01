from fastapi import FastAPI, HTTPException, Depends
from fastapi.middleware.cors import CORSMiddleware
from pydantic import BaseModel
from typing import List, Optional
import httpx
from sentence_transformers import SentenceTransformer
import numpy as np
from loguru import logger
import os
import json

from app.config import settings

# Configure logging
logger.add("logs/embedding_service.log", rotation="10 MB", level="INFO")

# Initialize FastAPI app
app = FastAPI(
    title="Samay Embedding Service",
    description="Service for generating and managing document embeddings with ChromaDB",
    version="0.1.0"
)

# Add CORS middleware
app.add_middleware(
    CORSMiddleware,
    allow_origins=["*"],
    allow_credentials=True,
    allow_methods=["*"],
    allow_headers=["*"],
)

# ChromaDB HTTP client using direct requests (avoids tenant issues)
def get_chromadb_base_url():
    return f"http://{settings.CHROMA_HOST}:{settings.CHROMA_PORT}/api/v2"

async def create_chromadb_collection(name: str):
    """Create collection using direct HTTP request to ChromaDB"""
    try:
        async with httpx.AsyncClient() as client:
            response = await client.post(
                f"{get_chromadb_base_url()}/collections",
                json={"name": name}
            )
            if response.status_code == 200 or response.status_code == 409:  # 409 = already exists
                return {"status": "success", "collection": name}
            else:
                logger.error(f"ChromaDB collection creation failed: {response.status_code} {response.text}")
                return {"status": "error", "detail": response.text}
    except Exception as e:
        logger.error(f"Failed to create ChromaDB collection: {str(e)}")
        return {"status": "error", "detail": str(e)}

# Initialize SentenceTransformer model
model = None
def get_embedding_model():
    global model
    if model is None:
        try:
            # Use model_name from settings, fallback to env var for backward compatibility
            model_name = getattr(settings, 'model_name', None) or os.getenv('MODEL_NAME', 'all-MiniLM-L6-v2')
            model = SentenceTransformer(model_name)
            logger.info(f"Loaded embedding model: {model_name}")
        except Exception as e:
            logger.error(f"Failed to load embedding model: {str(e)}")
            raise HTTPException(
                status_code=500,
                detail=f"Failed to load embedding model: {str(e)}"
            )
    return model

# Pydantic models for request/response
class TextInput(BaseModel):
    text: str
    metadata: Optional[dict] = None

class BatchTextInput(BaseModel):
    texts: List[str]
    metadatas: Optional[List[dict]] = None

class QueryInput(BaseModel):
    query: str
    collection_name: str
    n_results: int = 5

# API Endpoints
@app.get("/health")
async def health_check():
    """Health check endpoint"""
    return {"status": "healthy"}

@app.post("/embed")
async def embed_text(data: TextInput):
    """Generate embedding for a single text"""
    try:
        model = get_embedding_model()
        embedding = model.encode(data.text, convert_to_numpy=True).tolist()
        return {"embedding": embedding, "text": data.text, "metadata": data.metadata}
    except Exception as e:
        logger.error(f"Error generating embedding: {str(e)}")
        raise HTTPException(status_code=500, detail=str(e))

@app.post("/embed/batch")
async def embed_batch(data: BatchTextInput):
    """Generate embeddings for multiple texts"""
    try:
        model = get_embedding_model()
        embeddings = model.encode(data.texts, convert_to_numpy=True).tolist()
        
        results = []
        for i, (text, embedding) in enumerate(zip(data.texts, embeddings)):
            metadata = data.metadatas[i] if data.metadatas and i < len(data.metadatas) else {}
            results.append({
                "text": text,
                "embedding": embedding,
                "metadata": metadata
            })
            
        return {"embeddings": results}
    except Exception as e:
        logger.error(f"Error generating batch embeddings: {str(e)}")
        raise HTTPException(status_code=500, detail=str(e))

@app.post("/collection/create")
async def create_collection(name: str):
    """Create a new collection in ChromaDB"""
    result = await create_chromadb_collection(name)
    if result["status"] == "success":
        return result
    else:
        raise HTTPException(status_code=500, detail=result["detail"])

@app.post("/collection/{collection_name}/add")
async def add_to_collection(collection_name: str, data: BatchTextInput):
    """Add embeddings to a collection"""
    try:
        chroma_client = get_chroma_client()
        collection = chroma_client.get_collection(name=collection_name)
        
        # Generate embeddings
        model = get_embedding_model()
        embeddings = model.encode(data.texts, convert_to_numpy=True).tolist()
        
        # Add to collection
        ids = [str(i) for i in range(len(data.texts))]
        metadatas = data.metadatas if data.metadatas else [{}] * len(data.texts)
        
        collection.add(
            documents=data.texts,
            embeddings=embeddings,
            metadatas=metadatas,
            ids=ids
        )
        
        return {"status": "success", "added": len(data.texts), "collection": collection_name}
    except Exception as e:
        logger.error(f"Error adding to collection {collection_name}: {str(e)}")
        raise HTTPException(status_code=500, detail=str(e))

@app.post("/query")
async def query_collection(query: QueryInput):
    """Query a collection with a text query"""
    try:
        chroma_client = get_chroma_client()
        collection = chroma_client.get_collection(name=query.collection_name)
        
        # Generate query embedding
        model = get_embedding_model()
        query_embedding = model.encode(query.query, convert_to_numpy=True).tolist()
        
        # Query the collection
        results = collection.query(
            query_embeddings=[query_embedding],
            n_results=query.n_results
        )
        
        # Format results
        formatted_results = []
        for i in range(len(results['ids'][0])):
            formatted_results.append({
                'id': results['ids'][0][i],
                'document': results['documents'][0][i],
                'distance': results['distances'][0][i],
                'metadata': results['metadatas'][0][i] if results['metadatas'] else {}
            })
        
        return {
            "query": query.query,
            "results": formatted_results,
            "collection": query.collection_name
        }
    except Exception as e:
        logger.error(f"Error querying collection {query.collection_name}: {str(e)}")
        raise HTTPException(status_code=500, detail=str(e))

if __name__ == "__main__":
    import uvicorn
    uvicorn.run("app.main:app", host=settings.HOST, port=settings.PORT, reload=True)
