import * as vscode from 'vscode';
import { SamayWebSocketService } from '../services/webSocketService';
import { ServiceHealthResponse } from '../services/backendService';

export class StatusItem extends vscode.TreeItem {
    constructor(
        label: string,
        status: 'healthy' | 'unhealthy' | 'unknown',
        description?: string
    ) {
        super(label, vscode.TreeItemCollapsibleState.None);
        this.description = description;
        
        switch (status) {
            case 'healthy':
                this.iconPath = new vscode.ThemeIcon('check', new vscode.ThemeColor('testing.iconPassed'));
                break;
            case 'unhealthy':
                this.iconPath = new vscode.ThemeIcon('error', new vscode.ThemeColor('problemsErrorIcon.foreground'));
                break;
            default:
                this.iconPath = new vscode.ThemeIcon('question', new vscode.ThemeColor('problemsWarningIcon.foreground'));
        }
    }
}

export class SamayStatusProvider implements vscode.TreeDataProvider<StatusItem> {
    private _onDidChangeTreeData: vscode.EventEmitter<StatusItem | undefined | null | void> = new vscode.EventEmitter<StatusItem | undefined | null | void>();
    readonly onDidChangeTreeData: vscode.Event<StatusItem | undefined | null | void> = this._onDidChangeTreeData.event;

    private serviceStatus: ServiceHealthResponse | null = null;
    private activeTasks: Map<string, string> = new Map();

    constructor(
        private context: vscode.ExtensionContext,
        private webSocketService: SamayWebSocketService
    ) {
        // Listen for status updates
        this.webSocketService.addEventListener('StatusUpdate', (message) => {
            if (message.eventType === 'StatusUpdate') {
                const { taskId, status, phase } = message.payload;
                if (status === 'running') {
                    this.activeTasks.set(taskId, phase);
                } else {
                    this.activeTasks.delete(taskId);
                }
                this.refresh();
            }
        });
    }

    refresh(): void {
        this._onDidChangeTreeData.fire();
    }

    getTreeItem(element: StatusItem): vscode.TreeItem {
        return element;
    }

    getChildren(element?: StatusItem): Thenable<StatusItem[]> {
        if (!element) {
            const items: StatusItem[] = [];

            // Service status
            if (this.serviceStatus) {
                items.push(new StatusItem(
                    'Backend Bridge',
                    this.serviceStatus.services.backend.healthy ? 'healthy' : 'unhealthy',
                    this.serviceStatus.services.backend.url
                ));
                items.push(new StatusItem(
                    'LLM Service',
                    this.serviceStatus.services.llm.healthy ? 'healthy' : 'unhealthy',
                    `${this.serviceStatus.services.llm.url} (${this.serviceStatus.services.llm.latency}ms)`
                ));
                items.push(new StatusItem(
                    'Embeddings Service',
                    this.serviceStatus.services.embeddings.healthy ? 'healthy' : 'unhealthy',
                    `${this.serviceStatus.services.embeddings.url} (${this.serviceStatus.services.embeddings.latency}ms)`
                ));
                items.push(new StatusItem(
                    'ChromaDB',
                    this.serviceStatus.services.chroma.healthy ? 'healthy' : 'unhealthy',
                    `${this.serviceStatus.services.chroma.url} (${this.serviceStatus.services.chroma.latency}ms)`
                ));
            }

            // Active tasks
            if (this.activeTasks.size > 0) {
                items.push(new StatusItem('--- Active Tasks ---', 'unknown'));
                for (const [taskId, phase] of this.activeTasks) {
                    items.push(new StatusItem(
                        taskId,
                        'unknown',
                        `Phase: ${phase}`
                    ));
                }
            }

            // WebSocket connection status
            items.push(new StatusItem(
                'Real-time Monitoring',
                this.webSocketService.isConnected() ? 'healthy' : 'unhealthy',
                this.webSocketService.isConnected() ? 'Connected' : 'Disconnected'
            ));

            return Promise.resolve(items);
        }
        return Promise.resolve([]);
    }

    getParent(element: StatusItem): StatusItem | null {
        // Flat structure: no parent
        return null;
    }

    updateServiceStatus(status: ServiceHealthResponse): void {
        this.serviceStatus = status;
        this.refresh();
    }

    monitorTask(taskId: string): void {
        this.activeTasks.set(taskId, 'Starting...');
        this.refresh();
    }
}