import * as vscode from 'vscode';

export class SamayCodeLensProvider implements vscode.CodeLensProvider {
    onDidChangeCodeLenses?: vscode.Event<void>;

    provideCodeLenses(document: vscode.TextDocument): vscode.CodeLens[] {
        const codeLenses: vscode.CodeLens[] = [];
        
        // Add CodeLens for functions and classes
        for (let i = 0; i < document.lineCount; i++) {
            const line = document.lineAt(i);
            const text = line.text;
            
            // Detect function/method definitions (basic patterns)
            const functionMatch = text.match(/^[\s]*(?:function|def|class|interface|type)\s+(\w+)/);
            if (functionMatch) {
                const range = new vscode.Range(i, 0, i, text.length);
                
                // Add explain CodeLens
                codeLenses.push(new vscode.CodeLens(range, {
                    title: "$(info) Explain",
                    command: "samay.explain",
                    arguments: []
                }));
                
                // Add generate docstring CodeLens
                codeLenses.push(new vscode.CodeLens(range, {
                    title: "$(note) Add Docstring",
                    command: "samay.docstring",
                    arguments: []
                }));
            }
            
            // Detect TODO/FIXME comments
            const todoMatch = text.match(/(\/\/|#)\s*(TODO|FIXME):?\s*(.*)/i);
            if (todoMatch) {
                const range = new vscode.Range(i, 0, i, text.length);
                
                codeLenses.push(new vscode.CodeLens(range, {
                    title: "$(tools) Work on this",
                    command: "samay.workOnTodo",
                    arguments: [todoMatch[3], i + 1]
                }));
            }
        }
        
        return codeLenses;
    }
} 