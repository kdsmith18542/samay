import * as vscode from 'vscode';
import { SamayBackendService } from '../services/backendService';

export interface AgentControlItem {
    label: string;
    description?: string;
    status: 'active' | 'inactive' | 'error';
    collapsibleState?: vscode.TreeItemCollapsibleState;
    children?: AgentControlItem[];
    command?: vscode.Command;
    contextValue?: string;
}

export interface ActivityLogEntry {
    timestamp: Date;
    message: string;
    type: 'info' | 'warning' | 'error' | 'success';
}

export class AgentControlProvider implements vscode.TreeDataProvider<AgentControlItem> {
    private _onDidChangeTreeData: vscode.EventEmitter<AgentControlItem | undefined | null | void> = new vscode.EventEmitter<AgentControlItem | undefined | null | void>();
    readonly onDidChangeTreeData: vscode.Event<AgentControlItem | undefined | null | void> = this._onDidChangeTreeData.event;

    private items: AgentControlItem[] = [];
    private activityLog: ActivityLogEntry[] = [];
    private autonomousMode: boolean = false;
    private backendService: SamayBackendService;

    constructor(backendService: SamayBackendService) {
        this.backendService = backendService;
        this.items = this.getDefaultItems();
    }

    private getDefaultItems(): AgentControlItem[] {
        return [
            {
                label: 'Autonomous Mode',
                description: this.autonomousMode ? 'Full Autonomous (Act)' : 'Suggest Mode (Suggest)',
                status: this.autonomousMode ? 'active' : 'inactive',
                collapsibleState: vscode.TreeItemCollapsibleState.None,
                command: {
                    command: 'samay.toggleAutonomousMode',
                    title: 'Toggle Autonomous Mode',
                    arguments: []
                },
                contextValue: 'autonomousToggle'
            },
            {
                label: 'Agent Status',
                description: 'Active',
                status: 'active',
                collapsibleState: vscode.TreeItemCollapsibleState.Expanded,
                children: [
                    { 
                        label: 'Mode', 
                        description: this.autonomousMode ? 'Full Autonomous' : 'Suggest Mode', 
                        status: 'active' 
                    },
                    { label: 'Learning', description: 'Enabled', status: 'active' },
                    { label: 'Real-time Updates', description: 'Connected', status: 'active' }
                ]
            },
            {
                label: 'Activity Log',
                description: `${this.activityLog.length} recent activities`,
                status: 'active',
                collapsibleState: vscode.TreeItemCollapsibleState.Collapsed,
                children: this.getActivityLogItems()
            },
            {
                label: 'Controls',
                description: 'Agent Management',
                status: 'active',
                collapsibleState: vscode.TreeItemCollapsibleState.Expanded,
                children: [
                    { 
                        label: 'Start Learning', 
                        description: 'Begin pattern analysis', 
                        status: 'active',
                        command: {
                            command: 'samay.startLearning',
                            title: 'Start Learning'
                        }
                    },
                    { 
                        label: 'Pause Agent', 
                        description: 'Temporarily disable', 
                        status: 'inactive',
                        command: {
                            command: 'samay.pauseAgent',
                            title: 'Pause Agent'
                        }
                    },
                    { 
                        label: 'Reset Session', 
                        description: 'Clear current context', 
                        status: 'active',
                        command: {
                            command: 'samay.resetSession',
                            title: 'Reset Session'
                        }
                    }
                ]
            }
        ];
    }

    private getActivityLogItems(): AgentControlItem[] {
        const recentActivities = this.activityLog.slice(-10).reverse(); // Show last 10 activities
        return recentActivities.map(entry => ({
            label: entry.message,
            description: this.formatTimestamp(entry.timestamp),
            status: entry.type === 'error' ? 'error' : 
                   entry.type === 'warning' ? 'inactive' : 'active'
        }));
    }

    private formatTimestamp(timestamp: Date): string {
        const now = new Date();
        const diff = now.getTime() - timestamp.getTime();
        const minutes = Math.floor(diff / 60000);
        const hours = Math.floor(diff / 3600000);
        
        if (minutes < 1) return 'Just now';
        if (minutes < 60) return `${minutes} min ago`;
        if (hours < 24) return `${hours} hour${hours > 1 ? 's' : ''} ago`;
        return timestamp.toLocaleDateString();
    }

    async toggleAutonomousMode(): Promise<void> {
        try {
            this.autonomousMode = !this.autonomousMode;
            
            // Update backend mode
            await this.backendService.updateAgentMode(this.autonomousMode);
            
            this.addActivityLogEntry(
                `Autonomous mode ${this.autonomousMode ? 'enabled' : 'disabled'}`,
                'info'
            );
            
            // Show user feedback
            if (this.autonomousMode) {
                vscode.window.showInformationMessage('Samay autonomous mode enabled. Agent will automatically work on new issues.');
            } else {
                vscode.window.showInformationMessage('Samay autonomous mode disabled. Manual review required for new issues.');
            }
            
            this.refresh();
        } catch (error: any) {
            console.error('Failed to update agent mode:', error);
            vscode.window.showErrorMessage('Failed to update agent mode');
            // Revert the toggle if backend update failed
            this.autonomousMode = !this.autonomousMode;
            this.refresh();
        }
    }

    addActivityLogEntry(message: string, type: ActivityLogEntry['type'] = 'info'): void {
        const entry: ActivityLogEntry = {
            timestamp: new Date(),
            message,
            type
        };
        
        this.activityLog.push(entry);
        
        // Keep only last 100 entries
        if (this.activityLog.length > 100) {
            this.activityLog = this.activityLog.slice(-100);
        }
        
        this.refresh();
    }

    refresh(): void {
        this.items = this.getDefaultItems();
        this._onDidChangeTreeData.fire();
    }

    updateItems(newItems: AgentControlItem[]): void {
        this.items = newItems;
        this.refresh();
    }

    getTreeItem(element: AgentControlItem): vscode.TreeItem {
        const treeItem = new vscode.TreeItem(element.label, element.collapsibleState);
        treeItem.description = element.description;
        treeItem.command = element.command;
        treeItem.contextValue = element.contextValue;
        
        // Set icon based on status
        switch (element.status) {
            case 'active':
                treeItem.iconPath = new vscode.ThemeIcon('check-all', new vscode.ThemeColor('charts.green'));
                break;
            case 'inactive':
                treeItem.iconPath = new vscode.ThemeIcon('circle-outline');
                break;
            case 'error':
                treeItem.iconPath = new vscode.ThemeIcon('error', new vscode.ThemeColor('charts.red'));
                break;
        }
        
        return treeItem;
    }

    getChildren(element?: AgentControlItem): Thenable<AgentControlItem[]> {
        if (!element) {
            return Promise.resolve(this.items);
        }
        return Promise.resolve(element.children || []);
    }

    getParent(element: AgentControlItem): vscode.ProviderResult<AgentControlItem> {
        // Find parent by searching through the tree
        for (const item of this.items) {
            if (item.children?.includes(element)) {
                return item;
            }
        }
        return null;
    }

    isAutonomousMode(): boolean {
        return this.autonomousMode;
    }
}
