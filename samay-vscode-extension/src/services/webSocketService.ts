import * as vscode from 'vscode';
import { HubConnection, HubConnectionBuilder, LogLevel } from '@microsoft/signalr';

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

export class SamayWebSocketService {
    private connection: HubConnection | null = null;
    private reconnectAttempts = 0;
    private maxReconnectAttempts = 5;
    private reconnectDelay = 1000;
    private listeners: Map<string, ((message: WebSocketMessage) => void)[]> = new Map();
    private config: vscode.WorkspaceConfiguration;

    constructor() {
        this.config = vscode.workspace.getConfiguration('samay');
    }

    private getSignalRUrl(): string {
        const backendUrl = this.config.get<string>('backendUrl') || 'http://localhost:5000';
        return `${backendUrl}/hubs/tasks`;
    }

    async connect(): Promise<void> {
        console.log('WebSocketService.connect() called');
        
        if (!this.config.get<boolean>('enableRealTimeMonitoring')) {
            console.log('Real-time monitoring is disabled');
            return;
        }

        console.log('Real-time monitoring is enabled, proceeding with connection');

        try {
            const hubUrl = this.getSignalRUrl();
            console.log('Connecting to SignalR Hub:', hubUrl);
            
            this.connection = new HubConnectionBuilder()
                .withUrl(hubUrl)
                .withAutomaticReconnect()
                .configureLogging(LogLevel.Information)
                .build();

            console.log('Starting SignalR connection...');
            await this.connection.start();
            console.log('SignalR connected successfully');
            this.reconnectAttempts = 0;
            vscode.window.showInformationMessage('Samay real-time monitoring connected');
            
            // Subscribe to all task events
            await this.subscribeToTaskEvents();
            
            // Set up event handlers
            this.setupEventHandlers();
            
        } catch (error) {
            console.error('Failed to start SignalR connection:', error);
            console.error('Error details:', error);
            if (this.reconnectAttempts === 0) {
                vscode.window.showWarningMessage('Failed to connect to Samay monitoring service');
            }
            this.attemptReconnect();
        }
    }

    private setupEventHandlers(): void {
        if (!this.connection) return;

        // Handle incoming messages
        this.connection.on('TaskCreated', (task: any) => {
            this.handleMessage({
                eventType: 'StatusUpdate',
                payload: {
                    taskId: task.id,
                    status: 'running',
                    phase: 'created',
                    message: `Task created: ${task.title}`
                }
            });
        });

        this.connection.on('TaskUpdated', (task: any) => {
            this.handleMessage({
                eventType: 'StatusUpdate',
                payload: {
                    taskId: task.id,
                    status: 'running',
                    phase: 'updated',
                    message: `Task updated: ${task.title}`
                }
            });
        });

        this.connection.on('TaskStatusChanged', (taskId: string, status: string) => {
            this.handleMessage({
                eventType: 'StatusUpdate',
                payload: {
                    taskId: taskId,
                    status: status as any,
                    phase: 'status_change',
                    message: `Task status changed to: ${status}`
                }
            });
        });

        this.connection.on('TaskCompleted', (taskId: string, result: any) => {
            this.handleMessage({
                eventType: 'StatusUpdate',
                payload: {
                    taskId: taskId,
                    status: 'completed',
                    phase: 'completed',
                    message: `Task completed successfully`
                }
            });
        });

        this.connection.on('TaskFailed', (taskId: string, error: string) => {
            this.handleMessage({
                eventType: 'StatusUpdate',
                payload: {
                    taskId: taskId,
                    status: 'error',
                    phase: 'failed',
                    message: `Task failed: ${error}`
                }
            });
        });

        this.connection.on('receivestatusupdate', (status: any) => {
            this.handleMessage({
                eventType: 'StatusUpdate',
                payload: {
                    taskId: status.taskId || 'unknown',
                    status: status.status || 'unknown',
                    phase: status.phase || 'update',
                    message: status.message || 'Status update received'
                }
            });
        });

        this.connection.onclose((error) => {
            console.log('SignalR connection closed:', error);
            this.connection = null;
            this.attemptReconnect();
        });
    }

    private async subscribeToTaskEvents(): Promise<void> {
        if (this.connection && this.connection.state === 'Connected') {
            try {
                // Subscribe to general task events
                await this.connection.invoke('SubscribeToAllTasks');
                console.log('Subscribed to all task events');
            } catch (error) {
                console.error('Failed to subscribe to task events:', error);
            }
        }
    }

    private attemptReconnect(): void {
        if (this.reconnectAttempts >= this.maxReconnectAttempts) {
            console.log('Max reconnection attempts reached');
            return;
        }

        this.reconnectAttempts++;
        const delay = this.reconnectDelay * this.reconnectAttempts;
        
        console.log(`Attempting to reconnect in ${delay}ms (attempt ${this.reconnectAttempts})`);
        
        setTimeout(() => {
            this.connect();
        }, delay);
    }

    private handleMessage(message: WebSocketMessage): void {
        console.log('Received WebSocket message:', message);

        // Notify all listeners for this event type
        const listeners = this.listeners.get(message.eventType) || [];
        listeners.forEach(listener => {
            try {
                listener(message);
            } catch (error) {
                console.error('Error in WebSocket message listener:', error);
            }
        });

        // Handle specific message types
        switch (message.eventType) {
            case 'StatusUpdate':
                this.handleStatusUpdate(message);
                break;
            case 'ScanResult':
                this.handleScanResult(message);
                break;
        }
    }

    private handleStatusUpdate(message: StatusUpdate): void {
        const { taskId, status, phase, message: statusMessage } = message.payload;
        
        // Show progress notification for long-running tasks
        if (status === 'running') {
            vscode.window.showInformationMessage(`Samay: ${phase} - ${statusMessage}`, { modal: false });
        } else if (status === 'completed') {
            vscode.window.showInformationMessage(`✅ Task ${taskId} completed: ${statusMessage}`);
        } else if (status === 'error') {
            vscode.window.showErrorMessage(`❌ Task ${taskId} failed: ${statusMessage}`);
        }
    }

    private handleScanResult(message: ScanResult): void {
        const { filePath, findings } = message.payload;
        
        if (findings.length > 0) {
            // Update editor decorations for the scanned file
            const activeEditor = vscode.window.activeTextEditor;
            if (activeEditor && activeEditor.document.fileName === filePath) {
                // This would trigger decoration updates
                vscode.commands.executeCommand('samay.updateDecorations', findings);
            }
            
            vscode.window.showInformationMessage(
                `Found ${findings.length} issue(s) in ${filePath}`,
                'View Issues'
            ).then(selection => {
                if (selection === 'View Issues') {
                    vscode.commands.executeCommand('samay.showIssues');
                }
            });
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

    async sendMessage(message: any): Promise<void> {
        if (this.connection && this.connection.state === 'Connected') {
            try {
                await this.connection.invoke('SendMessage', message);
            } catch (error) {
                console.error('Failed to send message via SignalR:', error);
            }
        } else {
            console.warn('SignalR is not connected, cannot send message');
        }
    }

    async disconnect(): Promise<void> {
        if (this.connection) {
            try {
                await this.connection.stop();
            } catch (error) {
                console.error('Error disconnecting SignalR:', error);
            }
            this.connection = null;
        }
        this.listeners.clear();
        this.reconnectAttempts = this.maxReconnectAttempts; // Prevent reconnection
    }

    isConnected(): boolean {
        return this.connection !== null && this.connection.state === 'Connected';
    }
}