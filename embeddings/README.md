# Samay Embedding Service

This service provides text embedding generation and management using ChromaDB as the vector store.

## Features

- Generate embeddings for single or batch texts
- Store and manage embeddings in ChromaDB collections
- Query similar texts using semantic search
- RESTful API for easy integration

## Prerequisites

- Python 3.10+
- Docker and Docker Compose (for containerized deployment)
- ChromaDB server (see [ChromaDB Setup](../docs/databases/chromadb.md))

## Local Development

1. Create and activate a virtual environment:
   ```bash
   python -m venv venv
   source venv/bin/activate  # On Windows: venv\Scripts\activate
   ```

2. Install dependencies:
   ```bash
   pip install -r requirements.txt
   ```

3. Create a `.env` file with your configuration:
   ```env
   # ChromaDB Configuration
   CHROMA_HOST=localhost
   CHROMA_PORT=8000
   CHROMA_AUTH_CREDENTIALS=admin:admin
   
   # Server Configuration
   HOST=0.0.0.0
   PORT=8001
   DEBUG=True
   
   # Embedding Model (default: all-MiniLM-L6-v2)
   EMBEDDING_MODEL=all-MiniLM-L6-v2
   ```

4. Run the development server:
   ```bash
   uvicorn app.main:app --reload --host 0.0.0.0 --port 8001
   ```

## API Endpoints

### Health Check
- `GET /health` - Check if the service is running

### Embedding Generation
- `POST /embed` - Generate embedding for a single text
- `POST /embed/batch` - Generate embeddings for multiple texts

### Collection Management
- `POST /collection/create?name={name}` - Create a new collection
- `POST /collection/{collection_name}/add` - Add texts to a collection
- `POST /query` - Query a collection with a text

## Example Usage

### Generate Embedding
```bash
curl -X POST http://localhost:8001/embed \
  -H "Content-Type: application/json" \
  -d '{"text": "This is a sample text"}'
```

### Add to Collection
```bash
curl -X POST http://localhost:8001/collection/documents/add \
  -H "Content-Type: application/json" \
  -d '{"texts": ["First document", "Second document"], "metadatas": [{"source": "test"}, {"source": "test"}]}'
```

### Query Collection
```bash
curl -X POST http://localhost:8001/query \
  -H "Content-Type: application/json" \
  -d '{"query": "Find similar documents", "collection_name": "documents", "n_results": 3}'
```

## Docker Deployment

1. Build the Docker image:
   ```bash
   docker build -t samay-embeddings .
   ```

2. Run the container:
   ```bash
   docker run -d \
     --name samay-embeddings \
     -p 8001:8001 \
     --env-file .env \
     samay-embeddings
   ```

## Environment Variables

| Variable | Default | Description |
|----------|---------|-------------|
| `CHROMA_HOST` | `localhost` | ChromaDB server host |
| `CHROMA_PORT` | `8000` | ChromaDB server port |
| `CHROMA_AUTH_CREDENTIALS` | `admin:admin` | ChromaDB basic auth credentials |
| `EMBEDDING_MODEL` | `all-MiniLM-L6-v2` | SentenceTransformer model name |
| `HOST` | `0.0.0.0` | Server host |
| `PORT` | `8001` | Server port |
| `DEBUG` | `False` | Enable debug mode |

## Testing

Run the test suite:
```bash
pytest tests/
```

## License

This project is licensed under the MIT License - see the [LICENSE](../LICENSE) file for details.
