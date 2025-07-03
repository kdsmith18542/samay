// IssuesTreeProvider.ts
import * as vscode from 'vscode';
import { SamayBackendService } from '../services/backendService';

export class IssueItem extends vscode.TreeItem {
  constructor(
    public readonly label: string,
    public readonly collapsibleState: vscode.TreeItemCollapsibleState,
    public readonly description?: string,
    public readonly severity: 'error' | 'warning' | 'info' = 'info',
    public readonly filePath?: string,
    public readonly lineNumber?: number,
    public readonly issueId?: string,
    public readonly fullDescription?: string,
    public readonly dateOpened?: Date
  ) {
    super(label, collapsibleState);
    this.description = description;
    this.tooltip = this._buildTooltip();
    
    // Set appropriate icon based on severity
    if (severity === 'error') {
      this.iconPath = new vscode.ThemeIcon('error', new vscode.ThemeColor('errorForeground'));
    } else if (severity === 'warning') {
      this.iconPath = new vscode.ThemeIcon('warning', new vscode.ThemeColor('editorWarning.foreground'));
    } else {
      this.iconPath = new vscode.ThemeIcon('info', new vscode.ThemeColor('editorInfo.foreground'));
    }

    // Set a command to open the file when the issue is clicked
    if (filePath && lineNumber !== undefined) {
      this.command = {
        command: 'vscode.open',
        arguments: [
          vscode.Uri.file(filePath),
          { selection: new vscode.Range(lineNumber, 0, lineNumber, 0) }
        ],
        title: 'Open File'
      };
    }

    // Set context value for context menu
    this.contextValue = 'issue';
  }

  private _buildTooltip(): string {
    let tooltip = `**${this.label}**\n\n`;
    
    if (this.fullDescription) {
      tooltip += `${this.fullDescription}\n\n`;
    }
    
    if (this.filePath) {
      tooltip += `**File:** ${this.filePath}`;
      if (this.lineNumber !== undefined) {
        tooltip += `:${this.lineNumber}`;
      }
      tooltip += '\n';
    }
    
    if (this.dateOpened) {
      tooltip += `**Opened:** ${this.dateOpened.toLocaleDateString()}\n`;
    }
    
    tooltip += `**Severity:** ${this.severity.toUpperCase()}`;
    
    return tooltip;
  }
}

export class IssuesTreeProvider implements vscode.TreeDataProvider<IssueItem> {
  private _onDidChangeTreeData: vscode.EventEmitter<IssueItem | undefined | void> = new vscode.EventEmitter<IssueItem | undefined | void>();
  readonly onDidChangeTreeData: vscode.Event<IssueItem | undefined | void> = this._onDidChangeTreeData.event;

  private _issues: IssueItem[] = [];
  private _filteredIssues: IssueItem[] = [];
  private _filterText: string = '';
  private _backendService: SamayBackendService;

  constructor(backendService: SamayBackendService) {
    this._backendService = backendService;
  }

  refresh(): void {
    this._onDidChangeTreeData.fire();
  }

  async loadIssues(): Promise<void> {
    try {
      console.log('IssuesTreeProvider: Loading issues from backend...');
      const issues = await this._backendService.getIssues();
      console.log('IssuesTreeProvider: Received issues from backend:', issues);
      
      this._issues = issues.map((issue: any) => new IssueItem(
        issue.title || 'Untitled Issue',
        vscode.TreeItemCollapsibleState.None,
        issue.status || 'Open',
        issue.severity || 'info',
        issue.filePath,
        issue.lineNumber,
        issue.id,
        issue.description,
        issue.dateOpened ? new Date(issue.dateOpened) : undefined
      ));
      console.log('IssuesTreeProvider: Created issue items:', this._issues.length);
      
      this._applyFilter();
      this.refresh();
      console.log('IssuesTreeProvider: Issues loaded and refreshed');
    } catch (error) {
      console.error('IssuesTreeProvider: Failed to load issues:', error);
      vscode.window.showErrorMessage('Failed to load issues');
    }
  }

  setFilter(filterText: string): void {
    this._filterText = filterText.toLowerCase();
    this._applyFilter();
    this.refresh();
  }

  private _applyFilter(): void {
    if (!this._filterText) {
      this._filteredIssues = this._issues;
    } else {
      this._filteredIssues = this._issues.filter(issue => 
        issue.label.toLowerCase().includes(this._filterText) ||
        (issue.fullDescription && issue.fullDescription.toLowerCase().includes(this._filterText)) ||
        (issue.filePath && issue.filePath.toLowerCase().includes(this._filterText))
      );
    }
  }

  getTreeItem(element: IssueItem): vscode.TreeItem {
    return element;
  }

  getChildren(element?: IssueItem): Thenable<IssueItem[]> {
    if (!element) {
      return Promise.resolve(this._filteredIssues);
    }
    return Promise.resolve([]);
  }

  async workOnIssue(issueId: string): Promise<void> {
    try {
      const result = await this._backendService.workOnIssue(issueId);
      if (result.success) {
        vscode.window.showInformationMessage(`Started working on issue ${issueId}`);
      } else {
        vscode.window.showErrorMessage(`Failed to work on issue: ${result.error}`);
      }
    } catch (error) {
      console.error('Error working on issue:', error);
      vscode.window.showErrorMessage('Failed to work on issue');
    }
  }

  async closeIssue(issueId: string): Promise<void> {
    try {
      const result = await this._backendService.updateIssue(issueId, { status: 'closed' });
      if (result.success) {
        vscode.window.showInformationMessage(`Closed issue ${issueId}`);
        await this.loadIssues(); // Reload issues
      } else {
        vscode.window.showErrorMessage(`Failed to close issue: ${result.error}`);
      }
    } catch (error) {
      console.error('Error closing issue:', error);
      vscode.window.showErrorMessage('Failed to close issue');
    }
  }

  async syncToGitLab(issueId: string): Promise<void> {
    try {
      // This would integrate with GitLab API
      vscode.window.showInformationMessage(`Syncing issue ${issueId} to GitLab...`);
      // Implementation would go here
    } catch (error) {
      console.error('Error syncing to GitLab:', error);
      vscode.window.showErrorMessage('Failed to sync to GitLab');
    }
  }
}
