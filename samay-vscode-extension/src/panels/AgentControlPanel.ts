// Enhance AgentControlPanel with autonomous mode controls
import * as vscode from 'vscode';

export class AgentControlPanel {
  private panel: vscode.WebviewPanel | undefined;

  constructor(private readonly extensionUri: vscode.Uri) {}

  public show(): void {
    if (this.panel) {
      this.panel.reveal(vscode.ViewColumn.One);
    } else {
      this.panel = vscode.window.createWebviewPanel(
        'samayAgentControl',
        'Agent Control',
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
        <title>Agent Control</title>
      </head>
      <body>
        <h1>Control Samay AI Agent</h1>
        <button id="suggest-mode">Suggest Mode</button>
        <button id="act-mode">Act Mode</button>
        <button id="learning-mode">Learning Mode</button>
        <script>
          document.getElementById('suggest-mode').addEventListener('click', () => {
            vscode.postMessage({ command: 'setMode', mode: 'suggest' });
          });

          document.getElementById('act-mode').addEventListener('click', () => {
            vscode.postMessage({ command: 'setMode', mode: 'act' });
          });

          document.getElementById('learning-mode').addEventListener('click', () => {
            vscode.postMessage({ command: 'setMode', mode: 'learning' });
          });
        </script>
      </body>
      </html>`;
  }
}