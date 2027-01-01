import * as vscode from 'vscode';
import axios from 'axios';

export interface StatusUpdate {
    eventType: 'StatusUpdate';
    payload: {
        taskId: string;
        status: 'running' | 'completed' | 'error';
        phase: string;
        message: string;
    };
}

export interface ScanResult {
    eventType: 'ScanResult';
    payload: {
        filePath: string;
        findings: Array<{
            type: string;
            line: number;
            functionName?: string;
            message: string;
        }>;
    };
}

export type WebSocketMessage = StatusUpdate | ScanResult;

/**
 * Backend connectivity monitor.
 *
 * The legacy SignalR task hub is gone in the modular Samay server, so this service
 * polls the `/health` endpoint and emits StatusUpdate events when connectivity changes.
 * The public API (connect / disconnect / addEventListener / isConnected) is unchanged
 * so existing providers keep working.
 */
export class SamayWebSocketService {
    private listeners: Map<string, ((message: WebSocketMessage) => void)[]> = new Map();
    private timer: NodeJS.Timeout | null = null;
    private connected = false;
    private running = false;
    private config: vscode.WorkspaceConfiguration;

    constructor() {
        this.config = vscode.workspace.getConfiguration('samay');
    }

    private getBackendUrl(): string {
        const backendUrl = this.config.get<string>('backendUrl') || 'http://localhost:5000';
        return backendUrl.replace(/\/+$/, '');
    }

    private getHeaders(): Record<string, string> {
        const key = this.config.get<string>('apiKey') || '';
        return key ? { 'X-API-Key': key } : {};
    }

    async connect(): Promise<void> {
        if (!this.config.get<boolean>('enableRealTimeMonitoring', true)) {
            return;
        }
        this.running = true;
        await this.poll();
        if (this.timer) {
            clearInterval(this.timer);
        }
        this.timer = setInterval(() => {
            void this.poll();
        }, 10000);
    }

    private async poll(): Promise<void> {
        if (!this.running) {
            return;
        }
        const wasConnected = this.connected;
        try {
            const response = await axios.get(`${this.getBackendUrl()}/health`, {
                timeout: 4000,
                headers: this.getHeaders()
            });
            this.connected = response.status === 200 && response.data?.status === 'ok';
            if (this.connected && !wasConnected) {
                this.emit({
                    eventType: 'StatusUpdate',
                    payload: {
                        taskId: 'backend',
                        status: 'completed',
                        phase: 'connected',
                        message: 'Connected to Samay backend'
                    }
                });
            }
        } catch {
            this.connected = false;
            if (wasConnected) {
                this.emit({
                    eventType: 'StatusUpdate',
                    payload: {
                        taskId: 'backend',
                        status: 'error',
                        phase: 'disconnected',
                        message: 'Lost connection to Samay backend'
                    }
                });
            }
        }
    }

    private emit(message: WebSocketMessage): void {
        const handlers = this.listeners.get(message.eventType) || [];
        for (const handler of handlers) {
            try {
                handler(message);
            } catch (error) {
                console.error('Monitoring listener failed:', error);
            }
        }
    }

    addEventListener(eventType: string, listener: (message: WebSocketMessage) => void): void {
        if (!this.listeners.has(eventType)) {
            this.listeners.set(eventType, []);
        }
        this.listeners.get(eventType)!.push(listener);
    }

    removeEventListener(eventType: string, listener: (message: WebSocketMessage) => void): void {
        const listeners = this.listeners.get(eventType);
        if (listeners) {
            const index = listeners.indexOf(listener);
            if (index > -1) {
                listeners.splice(index, 1);
            }
        }
    }

    async sendMessage(_message: any): Promise<void> {
        // The modular API is request/response only; kept for backwards compatibility.
    }

    async disconnect(): Promise<void> {
        this.running = false;
        if (this.timer) {
            clearInterval(this.timer);
            this.timer = null;
        }
        this.connected = false;
        this.listeners.clear();
    }

    isConnected(): boolean {
        return this.connected;
    }
}
