from pydantic_settings import BaseSettings, SettingsConfigDict
from typing import Optional

class Settings(BaseSettings):
    # ChromaDB Configuration
    CHROMA_HOST: str = "localhost"
    CHROMA_PORT: int = 8000
    CHROMA_AUTH_CREDENTIALS: str = "admin:admin"
    
    # Embedding Model Configuration
    model_name: str = "all-MiniLM-L6-v2"  # Default model
    model_version: Optional[str] = None
    
    # Server Configuration
    HOST: str = "0.0.0.0"
    PORT: int = 8001
    DEBUG: bool = False
    
    # Logging Configuration
    LOG_LEVEL: str = "INFO"
    
    # API Configuration
    API_KEY: str = ""
    
    # Model Config - allow extra fields and ignore case, and fix protected_namespaces warning
    model_config = SettingsConfigDict(
        env_file=".env", 
        env_file_encoding='utf-8',
        extra='ignore',  # Allow extra fields
        protected_namespaces=()  # Disable protected namespace warnings
    )

# Create settings instance
settings = Settings()
