import * as vscode from 'vscode';
import { SamayBackendService, ChatMessage } from '../services/backendService';

export class ChatTreeItem extends vscode.TreeItem {
    constructor(
        public readonly message: ChatMessage,
        public readonly index: number
    ) {
        super(
            message.role === 'user' ? '👤 You' : '🤖 Samay',
            vscode.TreeItemCollapsibleState.None
        );

        this.description = message.content.length > 50 
            ? message.content.substring(0, 50) + '...'
            : message.content;
        
        this.tooltip = message.content;
        this.contextValue = 'chatMessage';
        
        if (message.role === 'user') {
            this.iconPath = new vscode.ThemeIcon('person');
        } else {
            this.iconPath = new vscode.ThemeIcon('robot');
        }
    }
}

export class SamayChatProvider implements vscode.TreeDataProvider<ChatTreeItem> {
    private _onDidChangeTreeData: vscode.EventEmitter<ChatTreeItem | undefined | null | void> = new vscode.EventEmitter<ChatTreeItem | undefined | null | void>();
    readonly onDidChangeTreeData: vscode.Event<ChatTreeItem | undefined | null | void> = this._onDidChangeTreeData.event;

    private chatHistory: ChatMessage[] = [];

    constructor(
        private context: vscode.ExtensionContext,
        private backendService: SamayBackendService
    ) {
        // Load chat history from workspace state
        this.loadChatHistory();
    }

    refresh(): void {
        this._onDidChangeTreeData.fire();
    }

    getTreeItem(element: ChatTreeItem): vscode.TreeItem {
        return element;
    }

    getChildren(element?: ChatTreeItem): Thenable<ChatTreeItem[]> {
        if (!element) {
            // Return root items (chat messages)
            return Promise.resolve(
                this.chatHistory.map((message, index) => new ChatTreeItem(message, index))
            );
        }
        return Promise.resolve([]);
    }

    async sendMessage(content: string): Promise<void> {
        // Add user message
        const userMessage: ChatMessage = {
            role: 'user',
            content: content,
            timestamp: new Date()
        };
        
        this.chatHistory.push(userMessage);
        this.saveChatHistory();
        this.refresh();

        try {
            // Show typing indicator
            vscode.window.withProgress({
                location: vscode.ProgressLocation.Notification,
                title: "Samay is thinking...",
                cancellable: false
            }, async () => {
                // Send to backend
                const response = await this.backendService.sendChatMessage(content);
                
                if (response.success && response.message) {
                    const assistantMessage: ChatMessage = {
                        role: 'assistant',
                        content: response.message,
                        timestamp: new Date()
                    };
                    
                    this.chatHistory.push(assistantMessage);
                    this.saveChatHistory();
                    this.refresh();
                } else {
                    vscode.window.showErrorMessage(`Chat failed: ${response.error || 'Unknown error'}`);
                }
            });
        } catch (error: any) {
            vscode.window.showErrorMessage(`Chat error: ${error.message}`);
        }
    }

    async addAssistantMessage(content: string): Promise<void> {
        const assistantMessage: ChatMessage = {
            role: 'assistant',
            content: content,
            timestamp: new Date()
        };
        
        this.chatHistory.push(assistantMessage);
        this.saveChatHistory();
        this.refresh();
    }

    getLastMessage(): ChatTreeItem | undefined {
        if (this.chatHistory.length === 0) {
            return undefined;
        }
        
        const lastMessage = this.chatHistory[this.chatHistory.length - 1];
        return new ChatTreeItem(lastMessage, this.chatHistory.length - 1);
    }

    clearChat(): void {
        this.chatHistory = [];
        this.saveChatHistory();
        this.refresh();
        vscode.window.showInformationMessage('Chat history cleared');
    }

    exportChat(): void {
        if (this.chatHistory.length === 0) {
            vscode.window.showInformationMessage('No chat history to export');
            return;
        }

        const chatText = this.chatHistory.map(msg => 
            `[${msg.timestamp.toLocaleString()}] ${msg.role.toUpperCase()}: ${msg.content}`
        ).join('\n\n');

        vscode.workspace.openTextDocument({
            content: chatText,
            language: 'plaintext'
        }).then(doc => {
            vscode.window.showTextDocument(doc);
        });
    }

    private loadChatHistory(): void {
        const stored = this.context.workspaceState.get<ChatMessage[]>('samay.chatHistory');
        if (stored) {
            this.chatHistory = stored.map(msg => ({
                ...msg,
                timestamp: new Date(msg.timestamp)
            }));
        }
    }

    private saveChatHistory(): void {
        // Keep only last 100 messages to prevent excessive storage
        const toSave = this.chatHistory.slice(-100);
        this.context.workspaceState.update('samay.chatHistory', toSave);
    }

    getParent(element: ChatTreeItem): ChatTreeItem | null {
        // Flat structure: no parent
        return null;
    }
}