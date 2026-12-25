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
                new BrainStatsItem('Memories', this.stats.memories || 0, 'Stored in the Brain'),
                new BrainStatsItem('Project Index', this.stats.projectIndexed || 0, 'Files indexed'),
                new BrainStatsItem('Code Chunks', this.stats.projectChunks || 0, 'Large-file chunks indexed'),
                new BrainStatsItem('Workflows', this.stats.workflows || 0, 'Recorded solutions'),
                new BrainStatsItem('Failures', this.stats.failures || 0, 'Recorded failed attempts')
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