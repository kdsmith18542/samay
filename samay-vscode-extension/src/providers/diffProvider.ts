import * as vscode from 'vscode';
import { SamayBackendService } from '../services/backendService';

export class SamayDiffProvider implements vscode.TextDocumentContentProvider {
    private static readonly scheme = 'samay-diff';
    private static readonly authority = 'refactor';
    
    constructor(private backendService: SamayBackendService) {}
 
    provideTextDocumentContent(uri: vscode.Uri): string {
        const query = uri.query;
        return decodeURIComponent(query);
    }

    // Complete diff provider integration
    static async showRefactoringDiff(original: string, refactored: string, language: string = 'text'): Promise<void> {
        try {
            // Create temporary documents for the diff
            const originalDoc = await vscode.workspace.openTextDocument({
                content: original,
                language: language
            });
            
            const refactoredDoc = await vscode.workspace.openTextDocument({
                content: refactored,
                language: language
            });

            // Show the diff editor
            await vscode.commands.executeCommand('vscode.diff', 
                originalDoc.uri, 
                refactoredDoc.uri, 
                'Original Code ↔ Refactored Code',
                {
                    preview: true,
                    viewColumn: vscode.ViewColumn.Active
                }
            );

            vscode.window.showInformationMessage('Refactoring diff opened. Review and save to apply changes.');
        } catch (error) {
            console.error('Error showing refactoring diff:', error);
            vscode.window.showErrorMessage('Failed to show refactoring diff');
        }
    }

    // Create diff URI for refactoring
    static createRefactoringDiffUri(original: string, refactored: string): vscode.Uri {
        const query = encodeURIComponent(`Original:\n${original}\n\nRefactored:\n${refactored}`);
        return vscode.Uri.parse(`${this.scheme}://${this.authority}/refactor?${query}`);
    }
} 