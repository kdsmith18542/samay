# Samay

**Samay** is an advanced agentic development platform featuring a self-learning AI agent, tool registry, and multi-language support. It integrates F#/.NET, Python, Node.js, and modern LLM workflows for code generation, verification, and project management.

---

## Features
- **Agentic Chat System**: Advanced AI chat with tool-using capabilities
- **Tool Registry**: Formal registry for safe, extensible tool integration
- **Self-Learning**: Tracks successes/failures to improve over time
- **Multi-language**: F#, Python, Node.js, Rust, and more
- **VS Code & Theia Extensions**: Modern IDE integration
- **Secure Filesystem & Execution**: Sandboxed, auditable operations
- **CI/CD Ready**: GitLab pipeline for build, test, and packaging

---

## Directory Structure
```
├── src/                  # F#/.NET backend (Samay.Brain, API, CLI)
├── embeddings/           # Python embedding service
├── vector-db/            # ChromaDB vector database
├── llm/                  # LLM models and runners (llama.cpp, etc.)
├── samay-vscode-extension/  # VS Code extension
├── theia-samay-extension/   # Theia IDE extension
├── scripts/              # Setup, test, and utility scripts
├── tests/                # Automated tests (F#, Python)
├── models/               # Model binaries and cache
├── docs/                 # Documentation and blueprints
```

---

## Quick Start

### Prerequisites
- .NET 8 SDK
- Python 3.12
- Node.js 22
- (Optional) ChromaDB, llama.cpp, etc.

### Build & Test (F#/.NET)
```sh
# Restore and build all .NET projects
cd src/Samay.Brain && dotnet build
cd ../Samay.API && dotnet build
cd ../Samay.CLI && dotnet build

# Run tests
cd ../../tests/Samay.Brain.Tests && dotnet test
cd ../Samay.API.Tests && dotnet test
cd ../TaskEngine.Tests && dotnet test
```

### Python Embeddings
```sh
cd embeddings
python3 -m venv venv
source venv/bin/activate
pip install -r requirements.txt
python app.py  # or your entrypoint
```

### Node.js Extensions
```sh
cd samay-vscode-extension
nvm use 22
npm ci
npm run build
```

---

## GitLab CI/CD
- See `.gitlab-ci.yml` for pipeline stages: setup, build, test, package
- Node.js 22, Python 3.12, .NET 8 runners
- No Docker required

---

## Contributing
- Fork and create feature branches
- Use merge requests for review
- See `docs/` for architecture and contribution guidelines

## License
This project is private. For licensing, see `LICENSE` or contact the maintainers. 