import * as vscode from 'vscode';
import { SamayBackendService, Issue } from '../services/backendService';

export class IssueTreeItem extends vscode.TreeItem {
    constructor(public readonly issue: Issue) {
        super(issue.title, vscode.TreeItemCollapsibleState.None);
        
        this.description = `#${issue.id} - ${issue.status}`;
        this.tooltip = issue.description;
        this.contextValue = 'issue';
        
        // Different icons for different statuses
        switch (issue.status) {
            case 'open':
                this.iconPath = new vscode.ThemeIcon('issue-opened', new vscode.ThemeColor('problemsErrorIcon.foreground'));
                break;
            case 'in-progress':
                this.iconPath = new vscode.ThemeIcon('sync', new vscode.ThemeColor('problemsWarningIcon.foreground'));
                break;
            case 'closed':
                this.iconPath = new vscode.ThemeIcon('issue-closed', new vscode.ThemeColor('testing.iconPassed'));
                break;
        }
    }
}

export class SamayIssuesProvider implements vscode.TreeDataProvider<IssueTreeItem> {
    private _onDidChangeTreeData: vscode.EventEmitter<IssueTreeItem | undefined | null | void> = new vscode.EventEmitter<IssueTreeItem | undefined | null | void>();
    readonly onDidChangeTreeData: vscode.Event<IssueTreeItem | undefined | null | void> = this._onDidChangeTreeData.event;

    private issues: Issue[] = [];

    constructor(
        private context: vscode.ExtensionContext,
        private backendService: SamayBackendService
    ) {
        this.loadIssues();
    }

    refresh(): void {
        this.loadIssues();
        this._onDidChangeTreeData.fire();
    }

    getTreeItem(element: IssueTreeItem): vscode.TreeItem {
        return element;
    }

    getChildren(element?: IssueTreeItem): Thenable<IssueTreeItem[]> {
        if (!element) {
            return Promise.resolve(
                this.issues.map(issue => new IssueTreeItem(issue))
            );
        }
        return Promise.resolve([]);
    }

    getParent(element: IssueTreeItem): IssueTreeItem | null {
        // Flat structure: no parent
        return null;
    }

    private async loadIssues(): Promise<void> {
        try {
            this.issues = await this.backendService.getIssues();
        } catch (error) {
            console.error('Failed to load issues:', error);
            this.issues = [];
        }
    }

    async updateIssueStatus(issueId: string, newStatus: 'open' | 'in-progress' | 'closed'): Promise<void> {
        try {
            const result = await this.backendService.updateIssue(issueId, { status: newStatus });
            if (result.success) {
                await this.refresh();
                vscode.window.showInformationMessage(`Issue #${issueId} status updated to ${newStatus}`);
            } else {
                vscode.window.showErrorMessage(`Failed to update issue: ${result.error}`);
            }
        } catch (error: any) {
            vscode.window.showErrorMessage(`Error updating issue: ${error.message}`);
        }
    }
}