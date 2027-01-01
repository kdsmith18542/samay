// KnowledgeTreeProvider.ts
import * as vscode from 'vscode';

export class KnowledgeItem extends vscode.TreeItem {
  constructor(
    public readonly label: string,
    public readonly collapsibleState: vscode.TreeItemCollapsibleState,
    public readonly description?: string,
    public readonly category?: string,
    public readonly codeSnippet?: string,
    public readonly filePath?: string
  ) {
    super(label, collapsibleState);
    this.description = description;
    this.tooltip = category ? `${category}: ${label}` : label;
    
    // Set icon based on category
    if (category === 'Pattern') {
      this.iconPath = new vscode.ThemeIcon('symbol-class');
    } else if (category === 'Function') {
      this.iconPath = new vscode.ThemeIcon('symbol-method');
    } else if (category === 'Example') {
      this.iconPath = new vscode.ThemeIcon('file-code');
    } else {
      this.iconPath = new vscode.ThemeIcon('library');
    }

    // Set command to open file if path exists
    if (filePath) {
      this.command = {
        command: 'vscode.open',
        arguments: [vscode.Uri.file(filePath)],
        title: 'Open File'
      };
    } else if (codeSnippet) {
      // Create a command to show the code snippet in a temporary file
      this.command = {
        command: 'samay.showCodeSnippet',
        arguments: [label, codeSnippet],
        title: 'Show Code Snippet'
      };
    }
  }
}

export class KnowledgeTreeProvider implements vscode.TreeDataProvider<KnowledgeItem> {
  private _onDidChangeTreeData: vscode.EventEmitter<KnowledgeItem | undefined | void> = new vscode.EventEmitter<KnowledgeItem | undefined | void>();
  readonly onDidChangeTreeData: vscode.Event<KnowledgeItem | undefined | void> = this._onDidChangeTreeData.event;

  constructor(private knowledgeItems: KnowledgeItem[]) {}

  refresh(): void {
    this._onDidChangeTreeData.fire();
  }

  getTreeItem(element: KnowledgeItem): vscode.TreeItem {
    return element;
  }

  getChildren(element?: KnowledgeItem): Thenable<KnowledgeItem[]> {
    if (!element) {
      return Promise.resolve(this.knowledgeItems);
    }
    return Promise.resolve([]);
  }

  filterItems(query: string): KnowledgeItem[] {
    return this.knowledgeItems.filter(item => item.label.toLowerCase().includes(query.toLowerCase()));
  }

  getSyntaxHighlightedPreview(item: KnowledgeItem): string {
    // Logic for syntax highlighting
    return `<pre><code>${item.codeSnippet || item.label}</code></pre>`;
  }
}
