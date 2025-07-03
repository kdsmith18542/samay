import * as vscode from 'vscode';
import { SamayBackendService } from '../services/backendService';

interface ChatMessage {
    role: string;
    content: string;
    timestamp: Date;
    hasCode?: boolean;
    codeLanguage?: string;
    messageId?: string;
}

export class ChatViewProvider implements vscode.WebviewViewProvider {
    public static readonly viewType = 'samay-chat';
    private _view?: vscode.WebviewView;
    private _conversation: ChatMessage[] = [];
    private _backendService: SamayBackendService;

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

        // Show processing indicator
        this._view?.webview.postMessage({
            command: 'setProcessing',
            isProcessing: true
        });

        try {
            console.log('Sending message to backend:', text);
            const response = await this._backendService.sendChatMessage(text);
            console.log('Backend response:', response);
            
            const responseText = response.message || response.data || 'No reply from backend.';
            const assistantMsg: ChatMessage = {
                role: 'assistant',
                content: responseText,
                timestamp: new Date(),
                messageId: `assistant_${Date.now()}`,
                hasCode: this._containsCode(responseText),
                codeLanguage: this._detectCodeLanguage(responseText)
            };
            
            this._conversation.push(assistantMsg);
        } catch (e) {
            console.error('Backend error:', e);
            const errorMsg: ChatMessage = {
                role: 'assistant',
                content: `Error contacting backend: ${e}`,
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
                messages: this._conversation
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
            opacity: 0.8;
        }
        .message-content {
            white-space: pre-wrap;
            word-wrap: break-word;
        }
        .code-block {
            background-color: var(--vscode-textCodeBlock-background);
            border: 1px solid var(--vscode-textCodeBlock-border);
            border-radius: 4px;
            padding: 10px;
            margin: 10px 0;
            font-family: var(--vscode-editor-font-family);
            font-size: var(--vscode-editor-font-size);
            overflow-x: auto;
        }
        .code-header {
            display: flex;
            justify-content: space-between;
            align-items: center;
            margin-bottom: 8px;
            font-size: 0.8em;
            opacity: 0.7;
        }
        .copy-button {
            background: var(--vscode-button-background);
            color: var(--vscode-button-foreground);
            border: none;
            padding: 4px 8px;
            border-radius: 3px;
            cursor: pointer;
            font-size: 0.8em;
        }
        .copy-button:hover {
            background: var(--vscode-button-hoverBackground);
        }
        .feedback-buttons {
            display: flex;
            gap: 8px;
            margin-top: 8px;
        }
        .feedback-button {
            background: var(--vscode-button-secondaryBackground);
            color: var(--vscode-button-secondaryForeground);
            border: 1px solid var(--vscode-button-border);
            padding: 4px 8px;
            border-radius: 3px;
            cursor: pointer;
            font-size: 0.8em;
        }
        .feedback-button:hover {
            background: var(--vscode-button-secondaryHoverBackground);
        }
        .input-container {
            position: sticky;
            bottom: 0;
            background: var(--vscode-editor-background);
            padding: 10px 0;
            border-top: 1px solid var(--vscode-panel-border);
        }
        .input-row {
            display: flex;
            gap: 8px;
            align-items: flex-end;
        }
        .message-input {
            flex: 1;
            background: var(--vscode-input-background);
            color: var(--vscode-input-foreground);
            border: 1px solid var(--vscode-input-border);
            border-radius: 4px;
            padding: 8px;
            font-family: var(--vscode-font-family);
            font-size: var(--vscode-font-size);
            resize: vertical;
            min-height: 60px;
        }
        .send-button {
            background: var(--vscode-button-background);
            color: var(--vscode-button-foreground);
            border: none;
            padding: 8px 16px;
            border-radius: 4px;
            cursor: pointer;
            font-size: var(--vscode-font-size);
        }
        .send-button:hover {
            background: var(--vscode-button-hoverBackground);
        }
        .send-button:disabled {
            opacity: 0.5;
            cursor: not-allowed;
        }
        .loading {
            display: none;
            text-align: center;
            padding: 20px;
            color: var(--vscode-descriptionForeground);
        }
        .loading.show {
            display: block;
        }
        .spinner {
            border: 2px solid var(--vscode-progressBar-background);
            border-top: 2px solid var(--vscode-progressBar-foreground);
            border-radius: 50%;
            width: 20px;
            height: 20px;
            animation: spin 1s linear infinite;
            margin: 0 auto 10px;
        }
        @keyframes spin {
            0% { transform: rotate(0deg); }
            100% { transform: rotate(360deg); }
        }
    </style>
</head>
<body>
    <div class="chat-container">
        <div id="messages"></div>
        <div id="loading" class="loading">
            <div class="spinner"></div>
            <div>Samay is thinking...</div>
        </div>
        <div class="input-container">
            <div class="input-row">
                <textarea 
                    id="messageInput" 
                    class="message-input" 
                    placeholder="Ask Samay anything..."
                    rows="3"
                ></textarea>
                <button id="sendButton" class="send-button">Send</button>
            </div>
        </div>
    </div>

    <script>
        const vscode = acquireVsCodeApi();
        let messages = [];
        let isProcessing = false;

        // Initialize messages from extension
        window.addEventListener('message', event => {
            const message = event.data;
            switch (message.command) {
                case 'updateMessages':
                    messages = message.messages || [];
                    renderMessages();
                    break;
                case 'addMessage':
                    messages.push(message.message);
                    renderMessages();
                    break;
                case 'setProcessing':
                    isProcessing = message.isProcessing;
                    updateUI();
                    break;
            }
        });

        function renderMessages() {
            const container = document.getElementById('messages');
            container.innerHTML = '';
            
            messages.forEach((msg, index) => {
                const messageDiv = document.createElement('div');
                messageDiv.className = \`message \${msg.role}-message\`;
                
                const header = document.createElement('div');
                header.className = 'message-header';
                header.innerHTML = \`<span>\${msg.role === 'user' ? 'You' : 'Samay'}</span><span>\${formatTimestamp(msg.timestamp)}</span>\`;
                
                const content = document.createElement('div');
                content.className = 'message-content';
                
                // Process content for code blocks
                const processedContent = processCodeBlocks(msg.content, index);
                content.innerHTML = processedContent;
                
                messageDiv.appendChild(header);
                messageDiv.appendChild(content);
                
                // Add feedback buttons for assistant messages
                if (msg.role === 'assistant') {
                    const feedbackDiv = document.createElement('div');
                    feedbackDiv.className = 'feedback-buttons';
                    feedbackDiv.innerHTML = \`
                        <button class="feedback-button" onclick="sendFeedback(\${index}, 'helpful')">👍 Helpful</button>
                        <button class="feedback-button" onclick="sendFeedback(\${index}, 'not-helpful')">👎 Not Helpful</button>
                        <button class="feedback-button" onclick="sendFeedback(\${index}, 'incorrect')">❌ Incorrect</button>
                    \`;
                    messageDiv.appendChild(feedbackDiv);
                }
                
                container.appendChild(messageDiv);
            });
            
            // Scroll to bottom
            container.scrollTop = container.scrollHeight;
        }

        function processCodeBlocks(content, messageIndex) {
            // Simple code block detection and rendering
            const codeBlockRegex = /\`\`\`(\w+)?\\n([\\s\\S]*?)\`\`\`/g;
            return content.replace(codeBlockRegex, (match, language, code) => {
                const lang = language || 'text';
                const escapedCode = code.replace(/</g, '&lt;').replace(/>/g, '&gt;');
                return \`
                    <div class="code-block">
                        <div class="code-header">
                            <span>\${lang}</span>
                            <button class="copy-button" onclick="copyCode(\${messageIndex}, '\${lang}')">Copy</button>
                        </div>
                        <pre><code>\${escapedCode}</code></pre>
                    </div>
                \`;
            });
        }

        function formatTimestamp(timestamp) {
            if (!timestamp) return '';
            const date = new Date(timestamp);
            return date.toLocaleTimeString();
        }

        function copyCode(messageIndex, language) {
            const message = messages[messageIndex];
            if (message && message.content) {
                const codeBlockRegex = /\`\`\`(\w+)?\\n([\\s\\S]*?)\`\`\`/g;
                let match;
                while ((match = codeBlockRegex.exec(message.content)) !== null) {
                    if (match[1] === language || (!match[1] && language === 'text')) {
                        navigator.clipboard.writeText(match[2]).then(() => {
                            vscode.postMessage({
                                command: 'showInfo',
                                message: 'Code copied to clipboard'
                            });
                        });
                        return;
                    }
                }
            }
        }

        function sendFeedback(messageIndex, feedbackType) {
            vscode.postMessage({
                command: 'sendFeedback',
                messageIndex: messageIndex,
                feedbackType: feedbackType
            });
        }

        function updateUI() {
            const sendButton = document.getElementById('sendButton');
            const loading = document.getElementById('loading');
            const messageInput = document.getElementById('messageInput');
            
            sendButton.disabled = isProcessing;
            messageInput.disabled = isProcessing;
            
            if (isProcessing) {
                loading.classList.add('show');
            } else {
                loading.classList.remove('show');
            }
        }

        // Event listeners
        document.getElementById('sendButton').addEventListener('click', sendMessage);
        document.getElementById('messageInput').addEventListener('keydown', (e) => {
            if (e.key === 'Enter' && !e.shiftKey) {
                e.preventDefault();
                sendMessage();
            }
        });

        function sendMessage() {
            const input = document.getElementById('messageInput');
            const message = input.value.trim();
            
            if (message && !isProcessing) {
                vscode.postMessage({
                    command: 'sendMessage',
                    message: message
                });
                input.value = '';
            }
        }

        // Initial render
        renderMessages();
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
