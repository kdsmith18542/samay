// Enhance IssuesPanel with lifecycle integration
import * as vscode from 'vscode';

export class IssuesPanel {
  private panel: vscode.WebviewPanel | undefined;

  constructor(private readonly extensionUri: vscode.Uri) {}

  public show(): void {
    if (this.panel) {
      this.panel.reveal(vscode.ViewColumn.One);
    } else {
      this.panel = vscode.window.createWebviewPanel(
        'samayIssues',
        'Issues Management',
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
        <title>Issues Management</title>
      </head>
      <body>
        <h1>Manage Issues</h1>
        <ul id="issues-list"></ul>
        <button id="work-on-issue">Work On This Issue</button>
        <button id="close-issue">Close Issue</button>
        <button id="sync-issue">Sync to External Tools</button>
        <button id="view-history">View Learning History</button>
        <script>
          const issuesList = document.getElementById('issues-list');

          document.getElementById('work-on-issue').addEventListener('click', () => {
            vscode.postMessage({ command: 'workOnIssue' });
          });

          document.getElementById('close-issue').addEventListener('click', () => {
            vscode.postMessage({ command: 'closeIssue' });
          });

          document.getElementById('sync-issue').addEventListener('click', () => {
            vscode.postMessage({ command: 'syncIssue' });
          });

          document.getElementById('view-history').addEventListener('click', () => {
            vscode.postMessage({ command: 'viewLearningHistory' });
          });
        </script>
      </body>
      </html>`;
  }
}