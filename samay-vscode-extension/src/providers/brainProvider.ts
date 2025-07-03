import * as vscode from 'vscode';
import { SamayBackendService } from '../services/backendService';

export class BrainStatsItem extends vscode.TreeItem {
    constructor(label: string, value: number, description?: string) {
        super(`${label}: ${value}`, vscode.TreeItemCollapsibleState.None);
        this.description = description;
        this.iconPath = new vscode.ThemeIcon('database');
    }
}

export class SamayBrainProvider implements vscode.TreeDataProvider<BrainStatsItem> {
    private _onDidChangeTreeData: vscode.EventEmitter<BrainStatsItem | undefined | null | void> = new vscode.EventEmitter<BrainStatsItem | undefined | null | void>();
    readonly onDidChangeTreeData: vscode.Event<BrainStatsItem | undefined | null | void> = this._onDidChangeTreeData.event;

    private stats: any = {};

    constructor(
        private context: vscode.ExtensionContext,
        private backendService: SamayBackendService
    ) {
        this.loadStats();
    }

    refresh(): void {
        this.loadStats();
        this._onDidChangeTreeData.fire();
    }

    getTreeItem(element: BrainStatsItem): vscode.TreeItem {
        return element;
    }

    getChildren(element?: BrainStatsItem): Thenable<BrainStatsItem[]> {
        if (!element) {
            return Promise.resolve([
                new BrainStatsItem('Interactions', this.stats.interactions || 0, 'Chat messages stored'),
                new BrainStatsItem('Curated Code', this.stats.curatedCode || 0, 'Code snippets saved'),
                new BrainStatsItem('Tracked Issues', this.stats.trackedIssues || 0, 'Issues being monitored'),
                new BrainStatsItem('Project Index', this.stats.projectIndex || 0, 'Files indexed')
            ]);
        }
        return Promise.resolve([]);
    }

    getParent(element: BrainStatsItem): BrainStatsItem | null {
        // Flat structure: no parent
        return null;
    }

    private async loadStats(): Promise<void> {
        try {
            this.stats = await this.backendService.getBrainStats();
        } catch (error) {
            console.error('Failed to load brain stats:', error);
            this.stats = {};
        }
    }
}