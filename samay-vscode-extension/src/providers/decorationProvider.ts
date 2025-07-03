import * as vscode from 'vscode';
import { CodeIssue } from '../services/backendService';

export class SamayDecorationProvider {
    private warningDecorationType: vscode.TextEditorDecorationType;
    private errorDecorationType: vscode.TextEditorDecorationType;
    private infoDecorationType: vscode.TextEditorDecorationType;

    constructor() {
        this.warningDecorationType = vscode.window.createTextEditorDecorationType({
            backgroundColor: 'rgba(255, 193, 7, 0.2)',
            border: '1px solid rgba(255, 193, 7, 0.5)',
            gutterIconPath: vscode.Uri.file('$(warning)'),
            gutterIconSize: 'contain'
        });

        this.errorDecorationType = vscode.window.createTextEditorDecorationType({
            backgroundColor: 'rgba(220, 53, 69, 0.2)',
            border: '1px solid rgba(220, 53, 69, 0.5)',
            gutterIconPath: vscode.Uri.file('$(error)'),
            gutterIconSize: 'contain'
        });

        this.infoDecorationType = vscode.window.createTextEditorDecorationType({
            backgroundColor: 'rgba(13, 202, 240, 0.2)',
            border: '1px solid rgba(13, 202, 240, 0.5)',
            gutterIconPath: vscode.Uri.file('$(info)'),
            gutterIconSize: 'contain'
        });
    }

    activate(context: vscode.ExtensionContext): void {
        context.subscriptions.push(this.warningDecorationType);
        context.subscriptions.push(this.errorDecorationType);
        context.subscriptions.push(this.infoDecorationType);
    }

    updateDecorations(editor: vscode.TextEditor, issues: CodeIssue[]): void {
        const warnings: vscode.DecorationOptions[] = [];
        const errors: vscode.DecorationOptions[] = [];
        const infos: vscode.DecorationOptions[] = [];

        issues.forEach(issue => {
            const range = new vscode.Range(
                issue.line - 1, 
                issue.column || 0, 
                issue.line - 1, 
                editor.document.lineAt(issue.line - 1).text.length
            );

            const decoration: vscode.DecorationOptions = {
                range,
                hoverMessage: `**Samay AI**: ${issue.message}${issue.suggestion ? '\n\n**Suggestion**: ' + issue.suggestion : ''}`
            };

            switch (issue.type) {
                case 'warning':
                    warnings.push(decoration);
                    break;
                case 'error':
                    errors.push(decoration);
                    break;
                case 'info':
                    infos.push(decoration);
                    break;
            }
        });

        editor.setDecorations(this.warningDecorationType, warnings);
        editor.setDecorations(this.errorDecorationType, errors);
        editor.setDecorations(this.infoDecorationType, infos);
    }

    clearDecorations(editor: vscode.TextEditor): void {
        editor.setDecorations(this.warningDecorationType, []);
        editor.setDecorations(this.errorDecorationType, []);
        editor.setDecorations(this.infoDecorationType, []);
    }
} 