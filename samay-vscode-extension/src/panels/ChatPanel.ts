import * as vscode from 'vscode';
import { SamayBackendService } from '../services/backendService';

export class ChatPanel {
    public static currentPanel: ChatPanel | undefined;
    private readonly _panel: vscode.WebviewPanel;
    private _disposables: vscode.Disposable[] = [];
    private _conversation: Array<{ role: string; content: string }>;
    private _extensionUri: vscode.Uri;
    private _context: vscode.ExtensionContext;
    private _backendService: SamayBackendService;
    private static readonly STORAGE_KEY = 'samayChatConversation';

    public static readonly viewType = 'samayChatWebview';

    public static createOrShow(extensionUri: vscode.Uri, context: vscode.ExtensionContext, backendService: SamayBackendService) {
        const column = vscode.window.activeTextEditor ? vscode.window.activeTextEditor.viewColumn : undefined;

        // If we already have a panel, show it.
        if (ChatPanel.currentPanel) {
            ChatPanel.currentPanel._panel.reveal(column);
            return;
        }

        // Otherwise, create a new panel.
        const panel = vscode.window.createWebviewPanel(
            ChatPanel.viewType,
            'Samay Chat',
            column || vscode.ViewColumn.One,
            {
                enableScripts: true,
                retainContextWhenHidden: true,
                localResourceRoots: [vscode.Uri.joinPath(extensionUri, 'media')]
            }
        );

        ChatPanel.currentPanel = new ChatPanel(panel, extensionUri, context, backendService);
    }

    private constructor(panel: vscode.WebviewPanel, extensionUri: vscode.Uri, context: vscode.ExtensionContext, backendService: SamayBackendService) {
        this._panel = panel;
        this._extensionUri = extensionUri;
        this._context = context;
        this._backendService = backendService;
        this._conversation = this._context.globalState.get<Array<{ role: string; content: string }>>(ChatPanel.STORAGE_KEY, []);
        this._panel.webview.html = this._getHtmlForWebview();
        setTimeout(() => this._updateWebview(), 100); // Ensure initial render

        // Handle messages from the webview
        this._panel.webview.onDidReceiveMessage(
            message => {
                switch (message.command) {
                    case 'sendMessage':
                        this._onSendMessage(message.text);
                        break;
                }
            },
            null,
            this._disposables
        );

        this._panel.onDidDispose(() => this.dispose(), null, this._disposables);
    }

    public dispose() {
        ChatPanel.currentPanel = undefined;
        this._panel.dispose();
        while (this._disposables.length) {
            const x = this._disposables.pop();
            if (x) {
                x.dispose();
            }
        }
    }

    private async _onSendMessage(text: string) {
        // Add user message to conversation
        this._conversation.push({ role: 'user', content: text });
        this._saveConversation();
        this._updateWebview();
        // Call backend and append assistant reply
        try {
            const reply = await this._backendService.sendChatMessage(text);
            if (reply.success && reply.message) {
                this._conversation.push({ role: 'assistant', content: reply.message });
            } else {
                this._conversation.push({ role: 'assistant', content: reply.error || 'No reply from assistant.' });
            }
        } catch (err: any) {
            this._conversation.push({ role: 'assistant', content: 'Error: ' + (err?.message || err) });
        }
        this._saveConversation();
        this._updateWebview();
    }

    private _saveConversation() {
        this._context.globalState.update(ChatPanel.STORAGE_KEY, this._conversation);
    }

    private _updateWebview() {
        this._panel.webview.postMessage({
            command: 'updateConversation',
            conversation: this._conversation
        });
    }

    private _getHtmlForWebview(): string {
        // Basic HTML/JS for chat UI
        return `
            <!DOCTYPE html>
            <html lang="en">
            <head>
                <meta charset="UTF-8">
                <meta name="viewport" content="width=device-width, initial-scale=1.0">
                <title>Samay Chat</title>
                <style>
                    body { font-family: sans-serif; margin: 0; padding: 0; background: #1e1e1e; color: #ddd; }
                    #chat { height: 80vh; overflow-y: auto; padding: 1em; }
                    .msg { margin: 0.5em 0; padding: 0.5em 1em; border-radius: 1em; max-width: 70%; }
                    .user { background: #007acc; color: #fff; align-self: flex-end; margin-left: auto; }
                    .assistant { background: #333; color: #fff; align-self: flex-start; margin-right: auto; }
                    #inputRow { display: flex; padding: 1em; background: #222; }
                    #input { flex: 1; padding: 0.5em; border-radius: 0.5em; border: none; }
                    #send { margin-left: 1em; padding: 0.5em 1em; border-radius: 0.5em; border: none; background: #007acc; color: #fff; cursor: pointer; }
                </style>
            </head>
            <body>
                <div id="chat"></div>
                <div id="inputRow">
                    <input id="input" type="text" placeholder="Type your message..." />
                    <button id="send">Send</button>
                </div>
                <script>
                    const vscode = acquireVsCodeApi();
                    const chat = document.getElementById('chat');
                    const input = document.getElementById('input');
                    const send = document.getElementById('send');

                    function renderConversation(conversation) {
                        chat.innerHTML = '';
                        for (const msg of conversation) {
                            const div = document.createElement('div');
                            div.className = 'msg ' + msg.role;
                            div.textContent = msg.content;
                            chat.appendChild(div);
                        }
                        chat.scrollTop = chat.scrollHeight;
                    }

                    send.onclick = () => {
                        if (input.value.trim()) {
                            vscode.postMessage({ command: 'sendMessage', text: input.value });
                            input.value = '';
                        }
                    };
                    input.addEventListener('keydown', e => {
                        if (e.key === 'Enter' && !e.shiftKey) {
                            e.preventDefault();
                            send.onclick();
                        }
                    });

                    window.addEventListener('message', event => {
                        const message = event.data;
                        if (message.command === 'updateConversation') {
                            renderConversation(message.conversation);
                        }
                    });
                </script>
            </body>
            </html>
        `;
    }
}
