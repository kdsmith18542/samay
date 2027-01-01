import * as vscode from 'vscode';
import axios from 'axios';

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
    backend: { healthy: boolean; url: string; latency?: number };
    provider: { kind: string; model: string; offline: boolean };
    authRequired: boolean;
    version?: string;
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

/**
 * Client for the modular Samay API (`samay serve`).
 *
 * Contract notes:
 *  - Chat goes through POST /api/agent/ask.
 *  - Code tasks use POST /api/code/{explain,refactor,review,generate,docstring}.
 *  - Static scanning uses POST /api/code/scan and indexing uses POST /api/code/index.
 *  - Brain stats come from GET /api/stats.
 *  - All requests send the configured API key via X-API-Key when set.
 *  - Legacy issue tracking and autonomous mode endpoints no longer exist on the server;
 *    those helpers degrade gracefully.
 */
export class SamayBackendService {
    private config: vscode.WorkspaceConfiguration;
    private axiosInstance: any;
    private autonomousMode = false;

    constructor() {
        this.config = vscode.workspace.getConfiguration('samay');
        this.axiosInstance = axios.create({
            timeout: 120000,
            headers: {
                'Content-Type': 'application/json'
            }
        });
    }

    private getBackendUrl(): string {
        const url = this.config.get<string>('backendUrl') || 'http://localhost:5000';
        return url.replace(/\/+$/, '');
    }

    private getApiKey(): string {
        return this.config.get<string>('apiKey') || '';
    }

    private authHeaders(): Record<string, string> {
        const key = this.getApiKey();
        return key ? { 'X-API-Key': key } : {};
    }

    private getProjectId(): string {
        return vscode.workspace.workspaceFolders?.[0]?.name || 'default';
    }

    private async request<T>(method: 'get' | 'post' | 'put' | 'delete', endpoint: string, data?: any): Promise<T> {
        const url = `${this.getBackendUrl()}${endpoint}`;
        try {
            const response = await this.axiosInstance.request({
                method,
                url,
                data,
                headers: this.authHeaders()
            });
            return response.data as T;
        } catch (error: any) {
            const status = error.response?.status;
            const body = error.response?.data;
            const message =
                (typeof body === 'string' ? body : body?.error || body?.message || body?.title) ||
                error.message ||
                'Backend request failed';
            const err: any = new Error(status ? `${status}: ${message}` : message);
            err.status = status;
            throw err;
        }
    }

    async testServices(): Promise<ServiceHealthResponse> {
        const url = this.getBackendUrl();
        const start = Date.now();
        try {
            const response = await this.axiosInstance.get(`${url}/health`, {
                timeout: 5000,
                headers: this.authHeaders()
            });
            const latency = Date.now() - start;
            const health = response.data || {};
            const healthy = health.status === 'ok';
            return {
                allHealthy: healthy,
                summary: healthy
                    ? `Backend healthy (${health.provider}/${health.model}${health.offline ? ', offline' : ''})`
                    : `Backend unhealthy: ${health.status || 'unknown status'}`,
                backend: { healthy, url, latency },
                provider: {
                    kind: health.provider || 'unknown',
                    model: health.model || 'unknown',
                    offline: !!health.offline
                },
                authRequired: !!health.authRequired,
                version: health.version
            };
        } catch (error) {
            console.error('Backend health check failed:', error);
            return {
                allHealthy: false,
                summary: 'Backend unreachable',
                backend: { healthy: false, url },
                provider: { kind: 'unknown', model: 'unknown', offline: false },
                authRequired: false
            };
        }
    }

    // ------------------------------------------------------------ code tasks

    private async codeTask(
        task: 'explain' | 'refactor' | 'review' | 'generate' | 'docstring',
        payload: Record<string, any>
    ): Promise<{ success: boolean; value?: string; error?: string }> {
        try {
            const response = await this.request<any>('post', `/api/code/${task}`, {
                ...payload,
                projectId: this.getProjectId()
            });
            return {
                success: !!response.succeeded,
                value: response.result,
                error: response.error || undefined
            };
        } catch (error: any) {
            return { success: false, error: error.message };
        }
    }

    async explainCode(filePath: string, code: string, language: string): Promise<CodeExplanationResponse> {
        const result = await this.codeTask('explain', { filePath, code, language });
        return { success: result.success, explanation: result.value, error: result.error };
    }

    async refactorCode(filePath: string, code: string, language: string): Promise<CodeRefactoringResponse> {
        const result = await this.codeTask('refactor', { filePath, code, language });
        return { success: result.success, refactoredCode: result.value, error: result.error };
    }

    async reviewCode(filePath: string, code: string, language: string): Promise<CodeReviewResponse> {
        const result = await this.codeTask('review', { filePath, code, language });
        return { success: result.success, summary: result.value, issues: [], error: result.error };
    }

    async generateCode(prompt: string, language: string): Promise<CodeGenerationResponse> {
        const result = await this.codeTask('generate', { prompt, language });
        return { success: result.success, code: result.value, error: result.error };
    }

    async generateDocstring(filePath: string, code: string, language: string): Promise<DocstringResponse> {
        const result = await this.codeTask('docstring', { filePath, code, language });
        return { success: result.success, docstring: result.value, error: result.error };
    }

    async workOnIssue(issueId: string): Promise<WorkOnIssueResponse> {
        try {
            const response = await this.request<any>('post', '/api/agent/ask', {
                projectId: this.getProjectId(),
                prompt: `Work on the following issue: ${issueId}. Inspect the relevant files with the available tools and fix it.`
            });
            return {
                success: !!response.succeeded,
                message: response.answer || response.error,
                error: response.succeeded ? undefined : (response.error || 'Agent run failed'),
                taskId: `work-on-${issueId}`
            };
        } catch (error: any) {
            return { success: false, error: error.message };
        }
    }

    async scanFile(filePath: string): Promise<ScanFileResponse> {
        try {
            const response = await this.request<any>('post', '/api/code/scan', { filePath });
            const issues: CodeIssue[] = (response.issues || []).map((issue: any) => ({
                type: issue.type || 'info',
                line: issue.line || 1,
                column: issue.column,
                message: issue.message || '',
                suggestion: issue.suggestion,
                severity: issue.severity || 'low'
            }));
            return { success: true, issues };
        } catch (error: any) {
            return { success: false, error: error.message };
        }
    }

    async indexProject(projectPath: string): Promise<IndexProjectResponse> {
        try {
            const response = await this.request<any>('post', '/api/code/index', {
                projectPath,
                projectId: this.getProjectId()
            });
            return {
                success: true,
                message: `Indexed ${response.filesIndexed} files (${response.chunksIndexed} chunks)`,
                filesIndexed: response.filesIndexed
            };
        } catch (error: any) {
            return { success: false, error: error.message };
        }
    }

    // ------------------------------------------------------------ chat

    async sendChatMessage(message: string): Promise<SamayResponse> {
        try {
            const response = await this.request<any>('post', '/api/agent/ask', {
                projectId: this.getProjectId(),
                prompt: message
            });
            const reply = response.answer || response.error || '';
            return {
                success: !!response.succeeded,
                message: reply,
                error: response.succeeded ? undefined : (response.error || 'Agent run failed'),
                data: { ...response, message: reply, actions: [] }
            };
        } catch (error: any) {
            return { success: false, error: error?.message || 'Unknown error occurred while sending chat message.' };
        }
    }

    // ------------------------------------------------------------ stats / issues

    async getIssues(): Promise<any[]> {
        // Issue tracking is not part of the modular API yet (see roadmap: issue workflows).
        return [];
    }

    async updateIssue(_issueId: string, _updates: any): Promise<{ success: boolean; error?: string }> {
        return { success: false, error: 'Issue tracking is not available in this Samay server version.' };
    }

    async getBrainStats(): Promise<any> {
        try {
            const stats = await this.request<any>('get', '/api/stats');
            const memories = stats.memories || 0;
            const workflows = stats.workflows || 0;
            const failures = stats.failures || 0;
            const projectIndexed = stats.projectIndexed || 0;
            const projectChunks = stats.projectChunks || 0;
            return {
                memories,
                workflows,
                failures,
                projectIndexed,
                projectChunks,
                // Legacy aliases kept for existing webview panels
                interactions: memories,
                curatedCode: projectChunks,
                trackedIssues: workflows,
                projectIndex: projectIndexed
            };
        } catch (error) {
            console.error('Failed to fetch brain stats:', error);
            return {
                memories: 0,
                workflows: 0,
                failures: 0,
                projectIndexed: 0,
                projectChunks: 0,
                interactions: 0,
                curatedCode: 0,
                trackedIssues: 0,
                projectIndex: 0
            };
        }
    }

    async getIssuesContext(): Promise<any> {
        return { issues: [], totalCount: 0, openCount: 0, inProgressCount: 0, closedCount: 0 };
    }

    // ------------------------------------------------------------ helpers

    async processLargeCode(code: string, query: string): Promise<any> {
        const chunkingThreshold = Number(this.config.get('chunkingThreshold')) || 2000;
        if (code.length <= chunkingThreshold) {
            return { chunks: [code], relevantChunks: [code] };
        }
        const lines = code.split('\n');
        const chunks: string[] = [];
        let current: string[] = [];
        let size = 0;
        const maxChunk = Math.max(chunkingThreshold, 1000);
        for (const line of lines) {
            if (size + line.length > maxChunk && current.length > 0) {
                chunks.push(current.join('\n'));
                current = [];
                size = 0;
            }
            current.push(line);
            size += line.length + 1;
        }
        if (current.length > 0) {
            chunks.push(current.join('\n'));
        }
        const terms = query.toLowerCase().split(/\W+/).filter(t => t.length > 2);
        const scored = chunks
            .map((chunk, index) => {
                const lower = chunk.toLowerCase();
                const score = terms.reduce((acc, term) => acc + (lower.includes(term) ? 1 : 0), 0);
                return { chunk, index, score };
            })
            .sort((a, b) => b.score - a.score || a.index - b.index);
        const relevant = scored.filter(s => s.score > 0).slice(0, 5).map(s => s.chunk);
        return { chunks, relevantChunks: relevant.length > 0 ? relevant : chunks.slice(0, 1) };
    }

    async provideFeedback(interactionId: string, rating: number): Promise<SamayResponse> {
        try {
            await this.request<any>('post', '/api/memory', {
                projectId: this.getProjectId(),
                kind: 'feedback',
                title: `Feedback on interaction ${interactionId || 'unknown'}`,
                content: `Rating: ${rating}/5`,
                importance: 0.3
            });
            return { success: true };
        } catch (error: any) {
            return { success: false, error: error.message };
        }
    }

    async getPerformanceMetrics(): Promise<any> {
        const start = Date.now();
        try {
            const [health, stats] = await Promise.all([
                this.axiosInstance.get(`${this.getBackendUrl()}/health`, {
                    timeout: 5000,
                    headers: this.authHeaders()
                }),
                this.request<any>('get', '/api/stats')
            ]);
            return {
                responseTime: Date.now() - start,
                memoryUsage: 0,
                cpuUsage: 0,
                analysisSpeed: 0,
                activeFiles: stats.projectIndexed || 0,
                successRate: health.status === 200 ? 100 : 0,
                memories: stats.memories || 0,
                workflows: stats.workflows || 0,
                failures: stats.failures || 0
            };
        } catch (error) {
            console.error('Failed to fetch performance metrics:', error);
            return {
                responseTime: 0,
                memoryUsage: 0,
                cpuUsage: 0,
                analysisSpeed: 0,
                activeFiles: 0,
                successRate: 0
            };
        }
    }

    async analyzeCodeQuality(filePath: string): Promise<{ metrics: any }> {
        try {
            const document = await vscode.workspace.openTextDocument(filePath);
            const text = document.getText();
            const lines = text.split('\n');
            const codeLines = lines.filter(l => {
                const trimmed = l.trim();
                return trimmed.length > 0 && !trimmed.startsWith('//') && !trimmed.startsWith('#');
            });
            let issueCount = 0;
            try {
                const scan = await this.request<any>('post', '/api/code/scan', { filePath });
                issueCount = scan.count || 0;
            } catch {
                // Static scan is optional for quality metrics
            }
            const avgLineLength = codeLines.length > 0
                ? codeLines.reduce((acc, line) => acc + line.length, 0) / codeLines.length
                : 0;
            const readability = Math.max(1, Math.min(10, 10 - issueCount * 0.5 - Math.max(0, avgLineLength - 80) / 20));
            const securityScore = Math.max(1, Math.min(10, 10 - issueCount * 0.7));
            const round = (n: number) => Math.round(n * 10) / 10;
            return {
                metrics: {
                    complexity: round(codeLines.length / 25 + 1),
                    maintainability: round(readability),
                    readability: round(readability),
                    testCoverage: 0,
                    securityScore: round(securityScore),
                    performanceScore: round(readability),
                    issues: issueCount
                }
            };
        } catch (error) {
            console.error('Failed to analyze code quality:', error);
            return {
                metrics: {
                    complexity: 0,
                    maintainability: 0,
                    readability: 0,
                    testCoverage: 0,
                    securityScore: 0,
                    performanceScore: 0,
                    issues: 0
                }
            };
        }
    }

    async updateAgentMode(autonomousMode: boolean): Promise<SamayResponse> {
        this.autonomousMode = autonomousMode;
        return {
            success: true,
            message: autonomousMode ? 'Autonomous mode enabled' : 'Autonomous mode disabled'
        };
    }

    async getAgentMode(): Promise<boolean> {
        return this.autonomousMode;
    }
}
