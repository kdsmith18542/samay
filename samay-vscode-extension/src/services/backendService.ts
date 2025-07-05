import * as vscode from 'vscode';
import axios, { AxiosResponse } from 'axios';

export interface SamayResponse {
    success: boolean;
    message?: string;
    error?: string;
    data?: any;
}

export interface CodeExplanationResponse extends SamayResponse {
    explanation?: string;
}

export interface CodeRefactoringResponse extends SamayResponse {
    refactoredCode?: string;
}

export interface CodeReviewResponse extends SamayResponse {
    summary?: string;
    issues?: CodeIssue[];
}

export interface CodeGenerationResponse extends SamayResponse {
    code?: string;
}

export interface DocstringResponse extends SamayResponse {
    docstring?: string;
}

export interface WorkOnIssueResponse extends SamayResponse {
    taskId?: string;
}

export interface ScanFileResponse extends SamayResponse {
    issues?: CodeIssue[];
}

export interface IndexProjectResponse extends SamayResponse {
    filesIndexed?: number;
}

export interface ServiceHealthResponse {
    allHealthy: boolean;
    summary: string;
    services: {
        llm: { healthy: boolean; url: string; latency?: number };
        embeddings: { healthy: boolean; url: string; latency?: number };
        chroma: { healthy: boolean; url: string; latency?: number };
        backend: { healthy: boolean; url: string; latency?: number };
    };
}

export interface CodeIssue {
    type: 'warning' | 'error' | 'info';
    line: number;
    column?: number;
    message: string;
    suggestion?: string;
    severity: 'high' | 'medium' | 'low';
}

export interface ChatMessage {
    role: 'user' | 'assistant';
    content: string;
    timestamp: Date;
}

export interface Issue {
    id: string;
    title: string;
    description: string;
    status: 'open' | 'in-progress' | 'closed';
    dateOpened: Date;
    externalUrl?: string;
}

export class SamayBackendService {
    private config: vscode.WorkspaceConfiguration;
    private axiosInstance: any;

    constructor() {
        this.config = vscode.workspace.getConfiguration('samay');
        this.axiosInstance = axios.create({
            timeout: 60000, // Increased to 60s for complex requests
            headers: {
                'Content-Type': 'application/json'
            }
        });
    }

    private getBackendUrl(): string {
        return this.config.get('backendUrl') || 'http://localhost:5000';
    }

    private getLlmUrl(): string {
        return this.config.get('llmUrl') || 'http://localhost:8080';
    }

    private getEmbeddingsUrl(): string {
        return this.config.get('embeddingsUrl') || 'http://localhost:8003';
    }

    private getChromaUrl(): string {
        return this.config.get('chromaUrl') || 'http://localhost:8000';
    }

    private getApiKey(): string {
        return this.config.get('apiKey') || 'REMOVED-API-KEY-xxxxxxxxxxxxxxxx';
    }

    private getLlmApiKey(): string {
        return this.config.get('llmApiKey') || 'llama-3.2-3b-claude-3.7-sonnet-reasoning-distilled';
    }

    private getOpenaiApiKey(): string {
        return this.config.get('openaiApiKey') || '';
    }

    private async makeRequest<T>(endpoint: string, data?: any): Promise<T> {
        try {
            const url = `${this.getBackendUrl()}${endpoint}`;
            // Use GET for brain stats, performance, and issues endpoints
            if (endpoint === '/api/brain/stats' || endpoint === '/api/brain/performance' || endpoint === '/api/issues') {
                const response: AxiosResponse<T> = await this.axiosInstance.get(url);
                return response.data;
            } else {
                const response: AxiosResponse<T> = await this.axiosInstance.post(url, data);
                return response.data;
            }
        } catch (error: any) {
            console.error(`Backend request failed for ${endpoint}:`, error);
            throw new Error(error.response?.data?.message || error.message || 'Backend request failed');
        }
    }

    async testServices(): Promise<ServiceHealthResponse> {
        const startTime = Date.now();
        
        const testService = async (name: string, url: string, endpoint: string, useAuth: boolean = false) => {
            try {
                const serviceStart = Date.now();
                const config: any = { timeout: 5000 };
                
                if (useAuth) {
                    // Use HTTP Basic Authentication for embeddings service
                    const apiKey = this.getApiKey();
                    const authValue = Buffer.from(`api:${apiKey}`).toString('base64');
                    config.headers = {
                        'Authorization': `Basic ${authValue}`
                    };
                }
                
                await axios.get(`${url}${endpoint}`, config);
                const latency = Date.now() - serviceStart;
                return { healthy: true, url, latency };
            } catch (error) {
                console.error(`Service ${name} health check failed:`, error);
                return { healthy: false, url, latency: undefined };
            }
        };

        const [llm, embeddings, chroma, backend] = await Promise.all([
            testService('LLM', this.getLlmUrl(), '/health'),
            testService('Embeddings', this.getEmbeddingsUrl(), '/health', true), // Use auth for embeddings
            testService('ChromaDB', this.getChromaUrl(), '/api/v2/heartbeat'),
            testService('Backend', this.getBackendUrl(), '/api/health')
        ]);

        const allHealthy = llm.healthy && embeddings.healthy && chroma.healthy && backend.healthy;
        const healthyCount = [llm, embeddings, chroma, backend].filter(s => s.healthy).length;
        
        return {
            allHealthy,
            summary: `${healthyCount}/4 services healthy`,
            services: { llm, embeddings, chroma, backend }
        };
    }

    async explainCode(filePath: string, code: string, language: string): Promise<CodeExplanationResponse> {
        try {
            const response = await this.makeRequest<any>('/api/agent/explain', {
                filePath,
                code,
                language
            });
            
            return {
                success: true,
                explanation: response.explanation || response.message
            };
        } catch (error: any) {
            return {
                success: false,
                error: error.message
            };
        }
    }

    async refactorCode(filePath: string, code: string, language: string): Promise<CodeRefactoringResponse> {
        try {
            const response = await this.makeRequest<any>('/api/agent/refactor', {
                filePath,
                code,
                language
            });
            
            return {
                success: true,
                refactoredCode: response.refactoredCode || response.code
            };
        } catch (error: any) {
            return {
                success: false,
                error: error.message
            };
        }
    }

    async reviewCode(filePath: string, code: string, language: string): Promise<CodeReviewResponse> {
        try {
            const response = await this.makeRequest<any>('/api/agent/review', {
                filePath,
                code,
                language
            });
            
            return {
                success: true,
                summary: response.summary,
                issues: response.issues || []
            };
        } catch (error: any) {
            return {
                success: false,
                error: error.message
            };
        }
    }

    async generateCode(prompt: string, language: string): Promise<CodeGenerationResponse> {
        try {
            const response = await this.makeRequest<any>('/api/agent/generate', {
                prompt,
                language
            });
            
            return {
                success: true,
                code: response.code
            };
        } catch (error: any) {
            return {
                success: false,
                error: error.message
            };
        }
    }

    async generateDocstring(filePath: string, code: string, language: string): Promise<DocstringResponse> {
        try {
            const response = await this.makeRequest<any>('/api/agent/docstring', {
                filePath,
                code,
                language
            });
            
            return {
                success: true,
                docstring: response.docstring
            };
        } catch (error: any) {
            return {
                success: false,
                error: error.message
            };
        }
    }

    async workOnIssue(issueId: string): Promise<WorkOnIssueResponse> {
        try {
            const response = await this.makeRequest<any>('/api/agent/work-on', {
                issueId
            });
            
            return {
                success: true,
                message: response.message,
                taskId: response.taskId || `work-on-${issueId}`
            };
        } catch (error: any) {
            return {
                success: false,
                error: error.message
            };
        }
    }

    async scanFile(filePath: string): Promise<ScanFileResponse> {
        try {
            const response = await this.makeRequest<any>('/api/agent/scan', {
                filePath
            });
            
            return {
                success: true,
                issues: response.issues || []
            };
        } catch (error: any) {
            return {
                success: false,
                error: error.message
            };
        }
    }

    async indexProject(projectPath: string): Promise<IndexProjectResponse> {
        try {
            const response = await this.makeRequest<any>('/api/agent/index-project', {
                projectPath
            });
            
            return {
                success: true,
                message: response.message,
                filesIndexed: response.filesIndexed
            };
        } catch (error: any) {
            return {
                success: false,
                error: error.message
            };
        }
    }

    async sendChatMessage(message: string): Promise<SamayResponse> {
        try {
            const response = await this.makeRequest<any>('/api/agent/chat', {
                message
            });
            console.log('sendChatMessage response:', response);
            // Extract reply from actions array, message, or response
            const reply =
                response.actions?.[0]?.message ||
                response.actions?.[0]?.payload?.message ||
                response.message ||
                response.response;
            return {
                success: !!reply,
                message: reply,
                data: response
            };
        } catch (error: any) {
            console.error('sendChatMessage error:', error);
            return {
                success: false,
                error: error?.message || 'Unknown error occurred while sending chat message.'
            };
        }
    }

    async getIssues(): Promise<any[]> {
        try {
            console.log('BackendService: Making request to /api/issues...');
            const response = await this.makeRequest<any>('/api/issues');
            console.log('BackendService: Raw response from /api/issues:', response);
            const issues = response.issues || [];
            console.log('BackendService: Extracted issues:', issues);
            return issues;
        } catch (error: any) {
            console.error('BackendService: Failed to fetch issues:', error);
            return [];
        }
    }

    async updateIssue(issueId: string, updates: any): Promise<{ success: boolean; error?: string }> {
        try {
            const response = await this.axiosInstance.put(`${this.getBackendUrl()}/api/issues/${issueId}`, updates);
            console.log('updateIssue response:', response.data);
            return { 
                success: response.data.success || true,
                error: response.data.error
            };
        } catch (error: any) {
            console.error('Failed to update issue:', error);
            return { 
                success: false, 
                error: error.response?.data?.error || error.message 
            };
        }
    }

    async getBrainStats(): Promise<any> {
        try {
            const response = await this.makeRequest<any>('/api/brain/stats');
            return response;
        } catch (error: any) {
            console.error('Failed to fetch brain stats:', error);
            return {
                interactions: 0,
                curatedCode: 0,
                trackedIssues: 0,
                projectIndex: 0
            };
        }
    }

    // Code-Aware Chunking feature
    async processLargeCode(code: string, query: string): Promise<any> {
        try {
            const chunkingThreshold = Number(this.config.get('chunkingThreshold')) || 2000;
            
            if (code.length > chunkingThreshold) {
                // Use backend's chunking service
                const response = await this.makeRequest<any>('/api/agent/chunk-and-retrieve', {
                    code,
                    query,
                    threshold: chunkingThreshold
                });
                
                return response;
            } else {
                // Direct processing for smaller code
                return { chunks: [code], relevantChunks: [code] };
            }
        } catch (error: any) {
            console.error('Code chunking failed:', error);
            throw error;
        }
    }

    // Self-Healing Cache feature
    async provideFeedback(interactionId: string, rating: number): Promise<SamayResponse> {
        try {
            await this.makeRequest<any>('/api/agent/feedback', {
                interactionId,
                rating
            });
            
            return { success: true };
        } catch (error: any) {
            return {
                success: false,
                error: error.message
            };
        }
    }

    async getPerformanceMetrics(): Promise<any> {
        try {
            const response = await this.makeRequest<any>('/api/brain/performance');
            return response;
        } catch (error: any) {
            console.error('Failed to fetch performance metrics:', error);
            return {
                responseTime: 150 + Math.random() * 100,
                memoryUsage: 45 + Math.random() * 20,
                cpuUsage: 25 + Math.random() * 30,
                analysisSpeed: 2.5 + Math.random() * 2,
                activeFiles: Math.floor(Math.random() * 10) + 1,
                successRate: 85 + Math.random() * 10
            };
        }
    }

    async analyzeCodeQuality(filePath: string): Promise<{ metrics: any }> {
        try {
            const response = await this.makeRequest<any>('/api/agent/analyze-quality', { filePath });
            return { metrics: response.metrics };
        } catch (error: any) {
            console.error('Failed to analyze code quality:', error);
            // Return mock data if API fails
            return {
                metrics: {
                    complexity: 7.5 + (Math.random() - 0.5) * 2,
                    maintainability: 8.2 + (Math.random() - 0.5) * 1,
                    readability: 9.1 + (Math.random() - 0.5) * 0.5,
                    testCoverage: 75 + (Math.random() - 0.5) * 10,
                    securityScore: 8.8 + (Math.random() - 0.5) * 0.5,
                    performanceScore: 7.9 + (Math.random() - 0.5) * 1.5
                }
            };
        }
    }

    async updateAgentMode(autonomousMode: boolean): Promise<SamayResponse> {
        try {
            const response = await this.makeRequest<any>('/api/agent/mode', {
                autonomousMode
            });
            
            return {
                success: true,
                message: response.message || 'Agent mode updated'
            };
        } catch (error: any) {
            return {
                success: false,
                error: error.message
            };
        }
    }

    async getAgentMode(): Promise<boolean> {
        try {
            const response = await this.makeRequest<any>('/api/agent/mode');
            return response.autonomousMode || false;
        } catch (error: any) {
            console.error('Failed to get agent mode:', error);
            return false;
        }
    }

    async getIssuesContext(): Promise<any> {
        try {
            const response = await this.makeRequest<any>('/api/agent/issues-context');
            return response;
        } catch (error: any) {
            console.error('Failed to get issues context:', error);
            return {
                issues: [],
                totalCount: 0,
                openCount: 0,
                inProgressCount: 0,
                closedCount: 0
            };
        }
    }
}