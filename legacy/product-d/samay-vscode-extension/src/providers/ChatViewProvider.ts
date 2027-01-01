import * as vscode from 'vscode';
import { SamayBackendService } from '../services/backendService';

interface ChatMessage {
    role: string;
    content: string;
    timestamp: Date;
    hasCode?: boolean;
    codeLanguage?: string;
    messageId?: string;
    // Enhanced properties for agentic loop
    isProcessing?: boolean;
    requiresInput?: boolean;
    inputFields?: InputField[];
    toolUsed?: string;
    workflowStep?: number;
    totalSteps?: number;
    nextSteps?: string[];
}

interface InputField {
    name: string;
    label: string;
    type: 'text' | 'file_path' | 'directory_path' | 'number' | 'select';
    required: boolean;
    description: string;
    options?: string[];
    value?: string;
}

interface FileSystemOperation {
    type: 'list_directory' | 'read_file' | 'create_file' | 'append_file' | 'overwrite_file' | 'create_directory' | 'find_files' | 'move_file';
    path?: string;
    content?: string;
    pattern?: string;
    sourcePath?: string;
    destinationPath?: string;
}

export class ChatViewProvider implements vscode.WebviewViewProvider {
    public static readonly viewType = 'samay-chat';
    private _view?: vscode.WebviewView;
    private _conversation: ChatMessage[] = [];
    private _backendService: SamayBackendService;
    private _currentWorkflow: {
        sessionId: string;
        steps: string[];
        currentStep: number;
        context: any;
    } | null = null;

    constructor(private readonly _extensionUri: vscode.Uri, backendService: SamayBackendService) {
        this._backendService = backendService;
    }

    resolveWebviewView(
        webviewView: vscode.WebviewView,
        _context: vscode.WebviewViewResolveContext,
        _token: vscode.CancellationToken
    ): void {
        this._view = webviewView;
        webviewView.webview.options = { 
            enableScripts: true,
            localResourceRoots: [this._extensionUri]
        };
        webviewView.webview.html = this._getHtmlForWebview(webviewView.webview);
        
        webviewView.webview.onDidReceiveMessage(async (message) => {
            switch (message.command) {
                case 'sendMessage':
                    await this._handleSendMessage(message.message);
                    break;
                case 'sendInput':
                    await this._handleSendInput(message.inputs);
                    break;
                case 'executeFileSystemOperation':
                    await this._handleFileSystemOperation(message.operation);
                    break;
                case 'continueWorkflow':
                    await this._handleContinueWorkflow();
                    break;
                case 'copyCode':
                    await this._handleCopyCode(message.code);
                    break;
                case 'insertCode':
                    await this._handleInsertCode(message.code);
                    break;
                case 'sendFeedback':
                    await this._handleFeedback(message.messageIndex, message.feedbackType);
                    break;
                case 'showInfo':
                    vscode.window.showInformationMessage(message.message);
                    break;
                case 'openFile':
                    await this._handleOpenFile(message.filePath);
                    break;
                case 'showDiff':
                    await this._handleShowDiff(message.oldContent, message.newContent, message.filePath);
                    break;
            }
        });
        
        this._postMessage();
    }

    private async _handleSendMessage(text: string) {
        const userMsg: ChatMessage = { 
            role: 'user', 
            content: text, 
            timestamp: new Date(),
            messageId: `user_${Date.now()}`
        };
        this._conversation.push(userMsg);
        this._postMessage();

        // Show processing indicator immediately
        const processingMsg: ChatMessage = {
            role: 'assistant',
            content: '⏳ Processing your request...',
            timestamp: new Date(),
            messageId: `processing_${Date.now()}`,
            isProcessing: true
        };
        this._conversation.push(processingMsg);
        this._postMessage();

        try {
            console.log('Sending message to backend:', text);
            
            // Add timeout handling
            const timeoutPromise = new Promise((_, reject) => 
                setTimeout(() => reject(new Error('Request timed out after 60 seconds')), 60000)
            );
            
            const response = await Promise.race([
                this._backendService.sendChatMessage(text),
                timeoutPromise
            ]) as any;
            
            console.log('Backend response:', response);
            
            // Remove processing message
            this._conversation = this._conversation.filter(msg => msg.messageId !== processingMsg.messageId);
            
            // Parse the response to check for agentic loop features
            const responseData = response.data || response;
            const actions = responseData.actions || [];
            
            // Check if this is part of a workflow
            if (responseData.workflowStep || responseData.nextSteps) {
                this._currentWorkflow = {
                    sessionId: responseData.sessionId || `workflow_${Date.now()}`,
                    steps: responseData.nextSteps || [],
                    currentStep: responseData.workflowStep || 1,
                    context: responseData.context || {}
                };
            }
            
            // Check if input is required
            const requiresInput = actions.some((action: any) => action.type === 'RequireInput');
            const inputFields = requiresInput ? this._extractInputFields(actions) : undefined;
            
            const responseText = response.message || responseData.message || 'No reply from backend.';
            const assistantMsg: ChatMessage = {
                role: 'assistant',
                content: responseText,
                timestamp: new Date(),
                messageId: `assistant_${Date.now()}`,
                hasCode: this._containsCode(responseText),
                codeLanguage: this._detectCodeLanguage(responseText),
                requiresInput,
                inputFields,
                toolUsed: responseData.toolUsed,
                workflowStep: responseData.workflowStep,
                totalSteps: responseData.totalSteps,
                nextSteps: responseData.nextSteps
            };
            
            this._conversation.push(assistantMsg);
        } catch (e: any) {
            console.error('Backend error:', e);
            
            // Remove processing message
            this._conversation = this._conversation.filter(msg => msg.messageId !== processingMsg.messageId);
            
            let errorMessage = 'Error contacting backend';
            if (e.message?.includes('timeout')) {
                errorMessage = '⏰ Request timed out. The server may be busy. Please try again.';
            } else if (e.message?.includes('Network Error') || e.code === 'ECONNREFUSED') {
                errorMessage = '🔌 Cannot connect to the backend server. Please check if the server is running.';
            } else if (e.response?.status === 500) {
                errorMessage = '🔧 Server error occurred. Please try a simpler request.';
            } else {
                errorMessage = `❌ ${e.message || 'Unknown error occurred'}`;
            }
            
            const errorMsg: ChatMessage = {
                role: 'assistant',
                content: errorMessage,
                timestamp: new Date(),
                messageId: `error_${Date.now()}`
            };
            this._conversation.push(errorMsg);
        }

        // Hide processing indicator
        this._view?.webview.postMessage({
            command: 'setProcessing',
            isProcessing: false
        });
        
        this._postMessage();
    }

    private async _handleSendInput(inputs: Record<string, string>) {
        // Send the collected inputs back to continue the workflow
        const inputMsg: ChatMessage = {
            role: 'user',
            content: `Providing inputs: ${Object.entries(inputs).map(([k, v]) => `${k}=${v}`).join(', ')}`,
            timestamp: new Date(),
            messageId: `input_${Date.now()}`
        };
        this._conversation.push(inputMsg);
        this._postMessage();

        try {
            const response = await this._backendService.sendChatMessage(
                `Continue with inputs: ${JSON.stringify(inputs)}`
            );
            
            const responseData = response.data || response;
            const responseText = response.message || responseData.message || 'Processing inputs...';
            
            const assistantMsg: ChatMessage = {
                role: 'assistant',
                content: responseText,
                timestamp: new Date(),
                messageId: `assistant_${Date.now()}`,
                hasCode: this._containsCode(responseText),
                codeLanguage: this._detectCodeLanguage(responseText),
                toolUsed: responseData.toolUsed,
                workflowStep: responseData.workflowStep,
                totalSteps: responseData.totalSteps,
                nextSteps: responseData.nextSteps
            };
            
            this._conversation.push(assistantMsg);
        } catch (e) {
            console.error('Error processing inputs:', e);
            const errorMsg: ChatMessage = {
                role: 'assistant',
                content: `Error processing inputs: ${e}`,
                timestamp: new Date(),
                messageId: `error_${Date.now()}`
            };
            this._conversation.push(errorMsg);
        }
        
        this._postMessage();
    }

    private async _handleFileSystemOperation(operation: FileSystemOperation) {
        try {
            let message = '';
            switch (operation.type) {
                case 'list_directory':
                    message = `List directory: ${operation.path}`;
                    break;
                case 'read_file':
                    message = `Read file: ${operation.path}`;
                    break;
                case 'create_file':
                    message = `Create file: ${operation.path}`;
                    break;
                case 'append_file':
                    message = `Append to file: ${operation.path}`;
                    break;
                case 'overwrite_file':
                    message = `Overwrite file: ${operation.path}`;
                    break;
                case 'create_directory':
                    message = `Create directory: ${operation.path}`;
                    break;
                case 'find_files':
                    message = `Find files: ${operation.pattern}`;
                    break;
                case 'move_file':
                    message = `Move file from ${operation.sourcePath} to ${operation.destinationPath}`;
                    break;
            }
            
            await this._handleSendMessage(message);
        } catch (e) {
            console.error('Error executing filesystem operation:', e);
            vscode.window.showErrorMessage(`Filesystem operation failed: ${e}`);
        }
    }

    private async _handleContinueWorkflow() {
        if (this._currentWorkflow) {
            await this._handleSendMessage('Continue with the next step in the workflow');
        }
    }

    private async _handleOpenFile(filePath: string) {
        try {
            const uri = vscode.Uri.file(filePath);
            const document = await vscode.workspace.openTextDocument(uri);
            await vscode.window.showTextDocument(document);
            vscode.window.showInformationMessage(`Opened file: ${filePath}`);
        } catch (e) {
            console.error('Error opening file:', e);
            vscode.window.showErrorMessage(`Failed to open file: ${e}`);
        }
    }

    private async _handleShowDiff(oldContent: string, newContent: string, filePath: string) {
        try {
            const oldUri = vscode.Uri.parse(`untitled:${filePath}.old`);
            const newUri = vscode.Uri.parse(`untitled:${filePath}.new`);
            
            const oldDoc = await vscode.workspace.openTextDocument(oldUri);
            const newDoc = await vscode.workspace.openTextDocument(newUri);
            
            const oldEdit = new vscode.WorkspaceEdit();
            oldEdit.replace(oldUri, new vscode.Range(0, 0, 0, 0), oldContent);
            await vscode.workspace.applyEdit(oldEdit);
            
            const newEdit = new vscode.WorkspaceEdit();
            newEdit.replace(newUri, new vscode.Range(0, 0, 0, 0), newContent);
            await vscode.workspace.applyEdit(newEdit);
            
            await vscode.commands.executeCommand('vscode.diff', oldUri, newUri, `Changes to ${filePath}`);
        } catch (e) {
            console.error('Error showing diff:', e);
            vscode.window.showErrorMessage(`Failed to show diff: ${e}`);
        }
    }

    private _extractInputFields(actions: any[]): InputField[] {
        const inputFields: InputField[] = [];
        
        for (const action of actions) {
            if (action.type === 'RequireInput' && action.fields) {
                for (const field of action.fields) {
                    inputFields.push({
                        name: field.name,
                        label: field.label || field.name,
                        type: field.type || 'text',
                        required: field.required || false,
                        description: field.description || '',
                        options: field.options,
                        value: field.value
                    });
                }
            }
        }
        
        return inputFields;
    }

    private async _handleCopyCode(code: string) {
        await vscode.env.clipboard.writeText(code);
        vscode.window.showInformationMessage('Code copied to clipboard');
    }

    private async _handleInsertCode(code: string) {
        const editor = vscode.window.activeTextEditor;
        if (editor) {
            await editor.edit(editBuilder => {
                editBuilder.insert(editor.selection.active, code);
            });
            vscode.window.showInformationMessage('Code inserted into editor');
        } else {
            vscode.window.showErrorMessage('No active editor found');
        }
    }

    private async _handleFeedback(messageIndex: number, feedbackType: string) {
        // Send feedback to backend
        try {
            const message = this._conversation[messageIndex];
            if (message && message.messageId) {
                const rating = feedbackType === 'helpful' ? 1 : feedbackType === 'not-helpful' ? 0 : -1;
                await this._backendService.provideFeedback(message.messageId, rating);
                vscode.window.showInformationMessage(`Feedback sent: ${feedbackType}`);
            }
        } catch (error) {
            console.error('Error sending feedback:', error);
            vscode.window.showErrorMessage('Failed to send feedback');
        }
    }

    private _containsCode(text: string): boolean {
        return text.includes('```') || text.includes('`');
    }

    private _detectCodeLanguage(text: string): string {
        const codeBlockMatch = text.match(/```(\w+)/);
        return codeBlockMatch ? codeBlockMatch[1] : 'text';
    }

    private _postMessage() {
        if (this._view) {
            this._view.webview.postMessage({
                command: 'updateMessages',
                messages: this._conversation,
                currentWorkflow: this._currentWorkflow
            });
        }
    }

    private _getHtmlForWebview(webview: vscode.Webview): string {
        return `<!DOCTYPE html>
<html lang="en">
<head>
    <meta charset="UTF-8">
    <meta name="viewport" content="width=device-width, initial-scale=1.0">
    <title>Samay Chat</title>
    <style>
        body {
            font-family: var(--vscode-font-family);
            font-size: var(--vscode-font-size);
            color: var(--vscode-foreground);
            background-color: var(--vscode-editor-background);
            margin: 0;
            padding: 10px;
            line-height: 1.5;
        }
        .chat-container {
            max-width: 100%;
            margin: 0 auto;
        }
        .message {
            margin-bottom: 20px;
            padding: 10px;
            border-radius: 8px;
            border-left: 4px solid;
        }
        .user-message {
            background-color: var(--vscode-input-background);
            border-left-color: var(--vscode-button-background);
        }
        .assistant-message {
            background-color: var(--vscode-editor-inactiveSelectionBackground);
            border-left-color: var(--vscode-textLink-foreground);
        }
        .message-header {
            display: flex;
            justify-content: space-between;
            align-items: center;
            margin-bottom: 8px;
            font-size: 0.9em;
            color: var(--vscode-descriptionForeground);
        }
        .workflow-indicator {
            display: inline-flex;
            align-items: center;
            gap: 5px;
            padding: 2px 8px;
            background-color: var(--vscode-badge-background);
            color: var(--vscode-badge-foreground);
            border-radius: 12px;
            font-size: 0.8em;
        }
        .tool-used {
            display: inline-flex;
            align-items: center;
            gap: 3px;
            padding: 2px 6px;
            background-color: var(--vscode-textBlockQuote-background);
            border-radius: 4px;
            font-size: 0.8em;
            font-family: var(--vscode-editor-font-family);
        }
        .input-form {
            margin-top: 10px;
            padding: 10px;
            background-color: var(--vscode-input-background);
            border-radius: 6px;
            border: 1px solid var(--vscode-input-border);
        }
        .input-field {
            margin-bottom: 10px;
        }
        .input-field label {
            display: block;
            margin-bottom: 5px;
            font-weight: 500;
        }
        .input-field input, .input-field select {
            width: 100%;
            padding: 6px 8px;
            border: 1px solid var(--vscode-input-border);
            border-radius: 4px;
            background-color: var(--vscode-input-background);
            color: var(--vscode-input-foreground);
            font-family: var(--vscode-font-family);
        }
        .input-field .description {
            font-size: 0.8em;
            color: var(--vscode-descriptionForeground);
            margin-top: 2px;
        }
        .input-actions {
            display: flex;
            gap: 8px;
            margin-top: 10px;
        }
        .btn {
            padding: 6px 12px;
            border: none;
            border-radius: 4px;
            cursor: pointer;
            font-family: var(--vscode-font-family);
            font-size: var(--vscode-font-size);
        }
        .btn-primary {
            background-color: var(--vscode-button-background);
            color: var(--vscode-button-foreground);
        }
        .btn-secondary {
            background-color: var(--vscode-button-secondaryBackground);
            color: var(--vscode-button-secondaryForeground);
        }
        .btn:hover {
            opacity: 0.8;
        }
        .filesystem-actions {
            display: flex;
            gap: 5px;
            margin-top: 8px;
            flex-wrap: wrap;
        }
        .fs-btn {
            padding: 4px 8px;
            border: 1px solid var(--vscode-button-border);
            border-radius: 3px;
            background-color: var(--vscode-button-secondaryBackground);
            color: var(--vscode-button-secondaryForeground);
            cursor: pointer;
            font-size: 0.8em;
        }
        .fs-btn:hover {
            background-color: var(--vscode-button-hoverBackground);
        }
        .next-steps {
            margin-top: 10px;
            padding: 8px;
            background-color: var(--vscode-textBlockQuote-background);
            border-radius: 4px;
            border-left: 3px solid var(--vscode-textLink-foreground);
        }
        .next-steps h4 {
            margin: 0 0 5px 0;
            font-size: 0.9em;
        }
        .next-steps ul {
            margin: 0;
            padding-left: 20px;
        }
        .next-steps li {
            margin-bottom: 2px;
        }
        .processing {
            display: flex;
            align-items: center;
            gap: 8px;
            padding: 8px;
            background-color: var(--vscode-progressBar-background);
            border-radius: 4px;
            margin-bottom: 10px;
        }
        .spinner {
            width: 16px;
            height: 16px;
            border: 2px solid var(--vscode-progressBar-background);
            border-top: 2px solid var(--vscode-progressBar-foreground);
            border-radius: 50%;
            animation: spin 1s linear infinite;
        }
        @keyframes spin {
            0% { transform: rotate(0deg); }
            100% { transform: rotate(360deg); }
        }
        .code-block {
            background-color: var(--vscode-textCodeBlock-background);
            border: 1px solid var(--vscode-textCodeBlock-border);
            border-radius: 4px;
            padding: 10px;
            margin: 8px 0;
            font-family: var(--vscode-editor-font-family);
            font-size: var(--vscode-editor-font-size);
            overflow-x: auto;
        }
        .message-content {
            white-space: pre-wrap;
            word-wrap: break-word;
        }
        .message-actions {
            display: flex;
            gap: 5px;
            margin-top: 8px;
        }
        .action-btn {
            padding: 3px 6px;
            border: 1px solid var(--vscode-button-border);
            border-radius: 3px;
            background-color: var(--vscode-button-secondaryBackground);
            color: var(--vscode-button-secondaryForeground);
            cursor: pointer;
            font-size: 0.7em;
        }
        .action-btn:hover {
            background-color: var(--vscode-button-hoverBackground);
        }
        .input-container {
            position: sticky;
            bottom: 0;
            background-color: var(--vscode-editor-background);
            padding: 10px 0;
            border-top: 1px solid var(--vscode-input-border);
        }
        .input-container input {
            width: 100%;
            padding: 8px 12px;
            border: 1px solid var(--vscode-input-border);
            border-radius: 4px;
            background-color: var(--vscode-input-background);
            color: var(--vscode-input-foreground);
            font-family: var(--vscode-font-family);
        }
        .input-container input:focus {
            outline: none;
            border-color: var(--vscode-focusBorder);
        }
    </style>
</head>
<body>
    <div class="chat-container">
        <div id="messages"></div>
        <div class="input-container">
            <input type="text" id="messageInput" placeholder="Type your message..." />
        </div>
    </div>

    <script>
        const vscode = acquireVsCodeApi();
        let messages = [];
        let currentWorkflow = null;
        let isProcessing = false;

        // Initialize
        document.addEventListener('DOMContentLoaded', () => {
            const messageInput = document.getElementById('messageInput');
            messageInput.addEventListener('keypress', (e) => {
                if (e.key === 'Enter' && !e.shiftKey) {
                    e.preventDefault();
                    sendMessage();
                }
            });
        });

        // Handle messages from extension
        window.addEventListener('message', event => {
            const message = event.data;
            switch (message.command) {
                case 'updateMessages':
                    messages = message.messages;
                    currentWorkflow = message.currentWorkflow;
                    renderMessages();
                    break;
                case 'setProcessing':
                    isProcessing = message.isProcessing;
                    renderProcessing();
                    break;
            }
        });

        function sendMessage() {
            const input = document.getElementById('messageInput');
            const message = input.value.trim();
            if (message) {
                vscode.postMessage({
                    command: 'sendMessage',
                    message: message
                });
                input.value = '';
            }
        }

        function sendInput(inputs) {
            vscode.postMessage({
                command: 'sendInput',
                inputs: inputs
            });
        }

        function executeFileSystemOperation(operation) {
            vscode.postMessage({
                command: 'executeFileSystemOperation',
                operation: operation
            });
        }

        function continueWorkflow() {
            vscode.postMessage({
                command: 'continueWorkflow'
            });
        }

        function copyCode(code) {
            vscode.postMessage({
                command: 'copyCode',
                code: code
            });
        }

        function insertCode(code) {
            vscode.postMessage({
                command: 'insertCode',
                code: code
            });
        }

        function openFile(filePath) {
            vscode.postMessage({
                command: 'openFile',
                filePath: filePath
            });
        }

        function showDiff(oldContent, newContent, filePath) {
            vscode.postMessage({
                command: 'showDiff',
                oldContent: oldContent,
                newContent: newContent,
                filePath: filePath
            });
        }

        function renderMessages() {
            const container = document.getElementById('messages');
            container.innerHTML = '';
            
            messages.forEach((message, index) => {
                const messageDiv = document.createElement('div');
                messageDiv.className = \`message \${message.role}-message\`;
                
                const header = document.createElement('div');
                header.className = 'message-header';
                
                const timestamp = new Date(message.timestamp).toLocaleTimeString();
                header.innerHTML = \`
                    <span>\${message.role === 'user' ? 'You' : 'Samay'} - \${timestamp}</span>
                    <div style="display: flex; gap: 5px; align-items: center;">
                        \${message.toolUsed ? \`<span class="tool-used">🔧 \${message.toolUsed}</span>\` : ''}
                        \${message.workflowStep ? \`<span class="workflow-indicator">Step \${message.workflowStep}\${message.totalSteps ? '/' + message.totalSteps : ''}</span>\` : ''}
                    </div>
                \`;
                
                const content = document.createElement('div');
                content.className = 'message-content';
                content.textContent = message.content;
                
                messageDiv.appendChild(header);
                messageDiv.appendChild(content);
                
                // Add input form if required
                if (message.requiresInput && message.inputFields) {
                    const inputForm = createInputForm(message.inputFields, index);
                    messageDiv.appendChild(inputForm);
                }

                // Add next steps if available
                if (message.nextSteps && message.nextSteps.length > 0) {
                    const nextStepsDiv = document.createElement('div');
                    nextStepsDiv.className = 'next-steps';
                    nextStepsDiv.innerHTML = \`
                        <h4>Next Steps Available:</h4>
                        <ul>
                            \${message.nextSteps.map(step => \`<li>\${step}</li>\`).join('')}
                        </ul>
                        <button class="btn btn-primary" onclick="continueWorkflow()">Continue Workflow</button>
                    \`;
                    messageDiv.appendChild(nextStepsDiv);
                }

                // Add action buttons
                if (message.hasCode) {
                    const actions = document.createElement('div');
                    actions.className = 'message-actions';
                    
                    const codeBlocks = extractCodeBlocks(message.content);
                    codeBlocks.forEach((block, blockIndex) => {
                        actions.innerHTML += \`
                            <button class="action-btn" onclick="copyCode('\${block.code.replace(/'/g, "\\\\'")}')">Copy</button>
                            <button class="action-btn" onclick="insertCode('\${block.code.replace(/'/g, "\\\\'")}')">Insert</button>
                        \`;
                    });
                    
                    messageDiv.appendChild(actions);
                }

                // Add filesystem action buttons for relevant messages
                if (message.content.includes('file') || message.content.includes('directory')) {
                    const fsActions = document.createElement('div');
                    fsActions.className = 'filesystem-actions';
                    fsActions.innerHTML = \`
                        <button class="fs-btn" onclick="executeFileSystemOperation({type: 'list_directory', path: '.'})">List Dir</button>
                        <button class="fs-btn" onclick="executeFileSystemOperation({type: 'find_files', pattern: '*'})">Find Files</button>
                    \`;
                    messageDiv.appendChild(fsActions);
                }
                
                container.appendChild(messageDiv);
            });
            
            // Scroll to bottom
            container.scrollTop = container.scrollHeight;
        }

        function createInputForm(inputFields, messageIndex) {
            const form = document.createElement('div');
            form.className = 'input-form';
            
            const fieldsHtml = inputFields.map(field => \`
                <div class="input-field">
                    <label for="\${field.name}">\${field.label}\${field.required ? ' *' : ''}</label>
                    \${field.type === 'select' ? 
                        \`<select id="\${field.name}" \${field.required ? 'required' : ''}>
                            <option value="">Select...</option>
                            \${field.options ? field.options.map(opt => \`<option value="\${opt}">\${opt}</option>\`).join('') : ''}
                        </select>\` :
                        \`<input type="\${field.type === 'number' ? 'number' : 'text'}" 
                                id="\${field.name}" 
                                placeholder="\${field.description}"
                                \${field.required ? 'required' : ''}
                                \${field.value ? \`value="\${field.value}"\` : ''}>\`
                    }
                    <div class="description">\${field.description}</div>
                        </div>
            \`).join('');
            
            form.innerHTML = \`
                \${fieldsHtml}
                <div class="input-actions">
                    <button class="btn btn-primary" onclick="submitInputs(\${messageIndex})">Submit</button>
                    <button class="btn btn-secondary" onclick="cancelInputs(\${messageIndex})">Cancel</button>
                    </div>
                \`;

            return form;
        }

        function submitInputs(messageIndex) {
            const message = messages[messageIndex];
            if (!message.inputFields) return;
            
            const inputs = {};
            let isValid = true;
            
            message.inputFields.forEach(field => {
                const element = document.getElementById(field.name);
                const value = element.value.trim();
                
                if (field.required && !value) {
                    isValid = false;
                    element.style.borderColor = 'var(--vscode-errorForeground)';
                } else {
                    element.style.borderColor = '';
                    inputs[field.name] = value;
                }
            });
            
            if (isValid) {
                sendInput(inputs);
            } else {
                            vscode.postMessage({
                                command: 'showInfo',
                    message: 'Please fill in all required fields'
                            });
            }
        }

        function cancelInputs(messageIndex) {
            // Remove the input form
            const messageDiv = document.querySelector(\`[data-message-index="\${messageIndex}"]\`);
            const inputForm = messageDiv?.querySelector('.input-form');
            if (inputForm) {
                inputForm.remove();
            }
        }

        function extractCodeBlocks(content) {
            const codeBlocks = [];
            const regex = /\`\`\`(\w+)?\\n([\\s\\S]*?)\`\`\`/g;
            let match;
            
            while ((match = regex.exec(content)) !== null) {
                codeBlocks.push({
                    language: match[1] || 'text',
                    code: match[2].trim()
                });
            }
            
            return codeBlocks;
        }

        function renderProcessing() {
            const container = document.getElementById('messages');
            let processingDiv = container.querySelector('.processing');
            
            if (isProcessing) {
                if (!processingDiv) {
                    processingDiv = document.createElement('div');
                    processingDiv.className = 'processing';
                    processingDiv.innerHTML = \`
                        <div class="spinner"></div>
                        <span>Processing your request...</span>
                    \`;
                    container.appendChild(processingDiv);
                }
            } else {
                if (processingDiv) {
                    processingDiv.remove();
                }
            }
        }
    </script>
</body>
</html>`;
    }
}

// Function to generate a nonce for CSP
function getNonce() {
    let text = '';
    const possible = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789';
    for (let i = 0; i < 32; i++) {
        text += possible.charAt(Math.floor(Math.random() * possible.length));
    }
    return text;
}
