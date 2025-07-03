// Enhance MemoryPanel with conversation history and debugging tools
import * as vscode from 'vscode';

export class MemoryPanel {
  private panel: vscode.WebviewPanel | undefined;

  constructor(private readonly extensionUri: vscode.Uri) {}

  public show(): void {
    if (this.panel) {
      this.panel.reveal(vscode.ViewColumn.One);
    } else {
      this.panel = vscode.window.createWebviewPanel(
        'samayMemory',
        'Memory & Debugging',
        vscode.ViewColumn.One,
        {
          enableScripts: true,
        }
      );

      this.panel.webview.html = this.getHtmlContent();

      this.panel.onDidDispose(() => {
        this.panel = undefined;
      });
    }
  }

  private getHtmlContent(): string {
    return `<!DOCTYPE html>
      <html lang="en">
      <head>
        <meta charset="UTF-8">
        <meta name="viewport" content="width=device-width, initial-scale=1.0">
        <title>Memory & Debugging</title>
      </head>
      <body>
        <h1>Memory & Debugging Tools</h1>
        <div id="conversation-history">
          <h2>Conversation History</h2>
          <ul id="history-list"></ul>
        </div>
        <div id="debug-tools">
          <h2>Debug Tools</h2>
          <button id="semantic-search">Test Semantic Search</button>
          <button id="context-visualization">Context Visualization</button>
          <button id="performance-metrics">Performance Metrics</button>
        </div>
        <script>
          document.getElementById('semantic-search').addEventListener('click', () => {
            vscode.postMessage({ command: 'testSemanticSearch' });
          });

          document.getElementById('context-visualization').addEventListener('click', () => {
            vscode.postMessage({ command: 'visualizeContext' });
          });

          document.getElementById('performance-metrics').addEventListener('click', () => {
            vscode.postMessage({ command: 'showPerformanceMetrics' });
          });
        </script>
      </body>
      </html>`;
  }
}