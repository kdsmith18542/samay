// MemoryTableProvider.ts
import * as vscode from 'vscode';

export class MemoryItem extends vscode.TreeItem {
  constructor(
    public readonly label: string,
    public readonly collapsibleState: vscode.TreeItemCollapsibleState,
    public readonly description?: string,
    public readonly timestamp?: Date,
    public readonly context?: string,
    public readonly importance?: 'high' | 'medium' | 'low'
  ) {
    super(label, collapsibleState);
    this.description = description || (timestamp ? timestamp.toLocaleString() : '');
    
    // Set icon based on importance
    if (importance === 'high') {
      this.iconPath = new vscode.ThemeIcon('star-full', new vscode.ThemeColor('charts.yellow'));
    } else if (importance === 'medium') {
      this.iconPath = new vscode.ThemeIcon('star-half', new vscode.ThemeColor('charts.blue'));
    } else {
      this.iconPath = new vscode.ThemeIcon('database');
    }

    // Add tooltip with context
    if (context) {
      this.tooltip = context;
    }
  }
}

export class MemoryTableProvider implements vscode.TreeDataProvider<MemoryItem> {
  private _onDidChangeTreeData: vscode.EventEmitter<MemoryItem | undefined | void> = new vscode.EventEmitter<MemoryItem | undefined | void>();
  readonly onDidChangeTreeData: vscode.Event<MemoryItem | undefined | void> = this._onDidChangeTreeData.event;

  constructor(private memoryItems: MemoryItem[]) {}

  refresh(): void {
    this._onDidChangeTreeData.fire();
  }

  getTreeItem(element: MemoryItem): vscode.TreeItem {
    return element;
  }

  getChildren(element?: MemoryItem): Thenable<MemoryItem[]> {
    if (!element) {
      return Promise.resolve(this.memoryItems);
    }
    return Promise.resolve([]);
  }

  addMemoryItem(item: MemoryItem): void {
    this.memoryItems.push(item);
    this.refresh();
  }

  clearMemory(): void {
    this.memoryItems = [];
    this.refresh();
  }
}
