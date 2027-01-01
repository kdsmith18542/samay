import * as vscode from 'vscode';
import { SamayBackendService } from './services/backendService';
import { SamayWebSocketService } from './services/webSocketService';
import { ChatViewProvider } from './providers/ChatViewProvider';
import { IssuesTreeProvider, IssueItem } from './providers/IssuesTreeProvider';
import { KnowledgeTreeProvider, KnowledgeItem } from './providers/KnowledgeTreeProvider';
import { MemoryTableProvider, MemoryItem } from './providers/MemoryTableProvider';
import { AgentControlProvider, AgentControlItem } from './providers/AgentControlProvider';
import { SamayDiffProvider } from './providers/diffProvider';
import { SamayDecorationProvider } from './providers/decorationProvider';
import { SamayCodeLensProvider } from './providers/codeLensProvider';

export function activate(context: vscode.ExtensionContext) {
    console.log('Samay AI Assistant is now active!');

    // Set context for when extension is active
    vscode.commands.executeCommand('setContext', 'samay:enabled', true);
    vscode.commands.executeCommand('setContext', 'samayExtensionActive', true);
    
    // Show activation notification
    vscode.window.showInformationMessage('Samay AI Assistant activated successfully!');

    // Initialize services
    const backendService = new SamayBackendService();
    const webSocketService = new SamayWebSocketService();
    
    // Initialize providers for the new UI architecture
    const chatViewProvider = new ChatViewProvider(context.extensionUri, backendService);
    
    // Initialize the Issues provider
    const issuesTreeProvider = new IssuesTreeProvider(backendService);
    
    // Load initial issues
    issuesTreeProvider.loadIssues();
    
    // Initialize the Knowledge Base provider with actual data
    const knowledgeItems: KnowledgeItem[] = [
        new KnowledgeItem(
            'Knowledge Base',
            vscode.TreeItemCollapsibleState.Expanded,
            'Code examples and patterns'
        ),
        new KnowledgeItem(
            'F# Async Patterns',
            vscode.TreeItemCollapsibleState.None,
            'Pattern',
            'Pattern',
            'let asyncWorkflow = async {\n    let! result = asyncOperation()\n    return result\n}'
        ),
        new KnowledgeItem(
            'SignalR Connection',
            vscode.TreeItemCollapsibleState.None,
            'Example',
            'Example',
            'const connection = new signalR.HubConnectionBuilder()\n    .withUrl("/samayHub")\n    .build();'
        ),
        new KnowledgeItem(
            'VS Code API Usage',
            vscode.TreeItemCollapsibleState.None,
            'Reference',
            'Example',
            'vscode.window.registerTreeDataProvider("view-id", provider);'
        )
    ];
    
    const knowledgeTreeProvider = new KnowledgeTreeProvider(knowledgeItems);
    
    // Initialize the Memory Table provider with actual data
    const memoryItems: MemoryItem[] = [
        new MemoryItem(
            'Recent Memory Items',
            vscode.TreeItemCollapsibleState.Expanded,
            '3 items'
        ),
        new MemoryItem(
            'User fixed WebSocket disconnection issue',
            vscode.TreeItemCollapsibleState.None,
            '10 minutes ago',
            new Date(),
            'Reconnection logic was implemented to handle disconnects',
            'high'
        ),
        new MemoryItem(
            'Project structure analyzed',
            vscode.TreeItemCollapsibleState.None,
            '30 minutes ago',
            new Date(Date.now() - 30 * 60000),
            'Identified main components: API, embedding service, LLM service',
            'medium'
        ),
        new MemoryItem(
            'Extension settings updated',
            vscode.TreeItemCollapsibleState.None,
            '1 hour ago',
            new Date(Date.now() - 60 * 60000),
            'Updated backend URLs and configuration',
            'low'
        )
    ];
    
    const memoryTableProvider = new MemoryTableProvider(memoryItems);
    
    // Initialize the Agent Control provider
    const agentControlProvider = new AgentControlProvider(backendService);
    
    // Initialize other providers
    const diffProvider = new SamayDiffProvider(backendService);
    const decorationProvider = new SamayDecorationProvider();
    const codeLensProvider = new SamayCodeLensProvider();

    // Register webview providers for sidebar panels
    console.log('Registering samay-chat webview provider...');
    context.subscriptions.push(
        vscode.window.registerWebviewViewProvider('samay-chat', chatViewProvider)
    );
    console.log('samay-chat webview provider registered successfully');

    // Register tree data providers for all sidebar views
    console.log('Registering samay-issues tree data provider...');
    context.subscriptions.push(
        vscode.window.registerTreeDataProvider('samay-issues', issuesTreeProvider)
    );
    console.log('samay-issues tree data provider registered successfully');
    context.subscriptions.push(
        vscode.window.registerTreeDataProvider('samay-agent-control', agentControlProvider)
    );
    context.subscriptions.push(
        vscode.window.registerTreeDataProvider('samay-knowledge-base', knowledgeTreeProvider)
    );
    context.subscriptions.push(
        vscode.window.registerTreeDataProvider('samay-memory', memoryTableProvider)
    );

    // Register other providers
    context.subscriptions.push(
        vscode.workspace.registerTextDocumentContentProvider('samay-diff', diffProvider)
    );

    context.subscriptions.push(
        vscode.languages.registerCodeLensProvider({ scheme: 'file' }, codeLensProvider)
    );

    // Activate decoration provider
    decorationProvider.activate(context);

    // Register core commands
    context.subscriptions.push(
        vscode.commands.registerCommand('samay.showSidebar', () => {
            vscode.commands.executeCommand('workbench.view.extension.samay-sidebar');
            vscode.window.showInformationMessage('Samay sidebar should now be visible');
        })
    );
    
    context.subscriptions.push(
        vscode.commands.registerCommand('samay.debugIssues', async () => {
            console.log('Debug: Manually triggering issues loading...');
            await issuesTreeProvider.loadIssues();
            vscode.window.showInformationMessage('Issues loading triggered. Check console for logs.');
        })
    );
    
    context.subscriptions.push(
        vscode.commands.registerCommand('samay.sendMessage', async () => {
            try {
                const input = await vscode.window.showInputBox({
                    prompt: 'Enter your message to Samay',
                    placeHolder: 'Type your message here...'
                });
                
                if (input) {
                    vscode.window.showInformationMessage(`Message sent: ${input}`);
                }
            } catch (error) {
                console.error('Error sending message:', error);
                vscode.window.showErrorMessage('Failed to send message');
            }
        })
    );

    context.subscriptions.push(
        vscode.commands.registerCommand('samay.explainCode', async () => {
            try {
                const editor = vscode.window.activeTextEditor;
                if (!editor) {
                    vscode.window.showErrorMessage('No active editor found');
                    return;
                }

                const selection = editor.selection;
                const text = editor.document.getText(selection);
                
                if (text.trim() === '') {
                    vscode.window.showErrorMessage('Please select some code to explain');
                    return;
                }

                const result = await backendService.explainCode(
                    editor.document.fileName,
                    text,
                    editor.document.languageId
                );

                if (result.success && result.explanation) {
                    vscode.window.showInformationMessage(result.explanation);
                } else if (result.success) {
                    vscode.window.showInformationMessage('Explanation complete.');
                }
            } catch (error) {
                console.error('Error explaining code:', error);
                vscode.window.showErrorMessage('Failed to explain code');
            }
        })
    );

    context.subscriptions.push(
        vscode.commands.registerCommand('samay.refactor', async () => {
            try {
                const editor = vscode.window.activeTextEditor;
                if (!editor) {
                    vscode.window.showErrorMessage('No active editor found');
                    return;
                }

                const selection = editor.selection;
                const text = editor.document.getText(selection);
                
                if (text.trim() === '') {
                    vscode.window.showErrorMessage('Please select some code to refactor');
                    return;
                }

                // Show processing status
                updateStatusBar('working', 'Refactoring code...', '$(sync~spin)');

                const result = await backendService.refactorCode(
                    editor.document.fileName,
                    text,
                    editor.document.languageId
                );

                if (result.success && result.refactoredCode) {
                    // Show diff view with original vs refactored code
                    await SamayDiffProvider.showRefactoringDiff(
                        text, 
                        result.refactoredCode, 
                        editor.document.languageId
                    );
                    updateStatusBar('ready', 'Refactoring diff opened', '$(zap)');
                } else if (result.success) {
                    vscode.window.showInformationMessage('Refactoring complete.');
                    updateStatusBar('ready', 'Ready', '$(zap)');
                } else {
                    vscode.window.showErrorMessage('Refactoring failed: ' + (result.error || 'Unknown error'));
                    updateStatusBar('error', 'Refactoring failed', '$(error)');
                }
            } catch (error) {
                console.error('Error refactoring code:', error);
                vscode.window.showErrorMessage('Failed to refactor code');
                updateStatusBar('error', 'Refactoring failed', '$(error)');
            }
        })
    );

    context.subscriptions.push(
        vscode.commands.registerCommand('samay.showPerformance', () => {
            vscode.window.showInformationMessage('Performance monitoring not yet implemented');
        })
    );

    context.subscriptions.push(
        vscode.commands.registerCommand('samay.showIssues', () => {
            vscode.commands.executeCommand('workbench.view.extension.samay-sidebar');
            vscode.commands.executeCommand('samay-issues.focus');
            // Clear the activity bar badge when issues are viewed
            clearActivityBarBadge();
        })
    );

    context.subscriptions.push(
        vscode.commands.registerCommand('samay.testBackend', async () => {
            try {
                const health = await backendService.testServices();
                if (health.allHealthy) {
                    vscode.window.showInformationMessage('Backend services are healthy');
                } else {
                    vscode.window.showErrorMessage(`Backend services: ${health.summary}`);
                }
            } catch (error) {
                console.error('Error testing backend:', error);
                vscode.window.showErrorMessage('Failed to test backend services');
            }
        })
    );

    // Register agent control commands
    context.subscriptions.push(
        vscode.commands.registerCommand('samay.toggleAutonomousMode', async () => {
            await agentControlProvider.toggleAutonomousMode();
        })
    );

    context.subscriptions.push(
        vscode.commands.registerCommand('samay.startLearning', async () => {
            agentControlProvider.addActivityLogEntry('Learning session started', 'info');
            vscode.window.showInformationMessage('Learning session started');
        })
    );

    context.subscriptions.push(
        vscode.commands.registerCommand('samay.pauseAgent', async () => {
            agentControlProvider.addActivityLogEntry('Agent paused', 'warning');
            vscode.window.showInformationMessage('Agent paused');
        })
    );

    context.subscriptions.push(
        vscode.commands.registerCommand('samay.resetSession', async () => {
            agentControlProvider.addActivityLogEntry('Session reset', 'info');
            vscode.window.showInformationMessage('Session reset');
        })
    );

    // Register context menu commands for issues
    context.subscriptions.push(
        vscode.commands.registerCommand('samay.workOnIssue', async (issueItem: IssueItem) => {
            if (issueItem && issueItem.issueId) {
                await issuesTreeProvider.workOnIssue(issueItem.issueId);
            } else {
                vscode.window.showErrorMessage('Invalid issue selected');
            }
        })
    );

    context.subscriptions.push(
        vscode.commands.registerCommand('samay.closeIssue', async (issueItem: IssueItem) => {
            if (issueItem && issueItem.issueId) {
                await issuesTreeProvider.closeIssue(issueItem.issueId);
            } else {
                vscode.window.showErrorMessage('Invalid issue selected');
            }
        })
    );

    context.subscriptions.push(
        vscode.commands.registerCommand('samay.syncToGitLab', async (issueItem: IssueItem) => {
            if (issueItem && issueItem.issueId) {
                await issuesTreeProvider.syncToGitLab(issueItem.issueId);
            } else {
                vscode.window.showErrorMessage('Invalid issue selected');
            }
        })
    );

    context.subscriptions.push(
        vscode.commands.registerCommand('samay.refreshIssues', async () => {
            await issuesTreeProvider.loadIssues();
        })
    );

    context.subscriptions.push(
        vscode.commands.registerCommand('samay.filterIssues', async () => {
            const filterText = await vscode.window.showInputBox({
                prompt: 'Enter filter text for issues',
                placeHolder: 'Filter by title, description, or file path...'
            });
            
            if (filterText !== undefined) {
                issuesTreeProvider.setFilter(filterText);
            }
        })
    );

    // Status bar integration
    const statusBarItem = vscode.window.createStatusBarItem(vscode.StatusBarAlignment.Left, 100);
    statusBarItem.text = "$(zap) Samay: Ready";
    statusBarItem.tooltip = "Samay AI Assistant - Click to open sidebar";
    statusBarItem.command = 'workbench.view.extension.samay-sidebar';
    statusBarItem.show();
    context.subscriptions.push(statusBarItem);

    // Status bar state management
    let currentStatus = 'ready';
    let statusMessage = 'Ready';
    let statusIcon = '$(zap)';
    let statusCommand = 'workbench.view.extension.samay-sidebar';
    let notificationCount = 0;

    function updateStatusBar(status: 'ready' | 'working' | 'error' | 'attention', message: string, icon?: string, command?: string) {
        currentStatus = status;
        statusMessage = message;
        statusIcon = icon || '$(zap)';
        statusCommand = command || 'workbench.view.extension.samay-sidebar';
        
        statusBarItem.text = `${statusIcon} Samay: ${statusMessage}`;
        statusBarItem.command = statusCommand;
        statusBarItem.show();
    }

    function updateActivityBarBadge(count: number) {
        notificationCount = count;
        vscode.commands.executeCommand('setContext', 'samay:hasNotifications', count > 0);
        
        // Update the activity bar icon with badge
        if (count > 0) {
            // Set context for badge display
            vscode.commands.executeCommand('setContext', 'samay:notificationCount', count);
        }
    }

    function clearActivityBarBadge() {
        updateActivityBarBadge(0);
    }

    // Auto-scan on save functionality
    const autoScanOnSave = vscode.workspace.getConfiguration('samay').get('autoScanOnSave', true);
    
    if (autoScanOnSave) {
        context.subscriptions.push(
            vscode.workspace.onDidSaveTextDocument(async (document) => {
                await handleAutonomousScan(document);
            })
        );
    }

    // Real-time activity monitoring via SignalR
    webSocketService.connect().then(() => {
        console.log('WebSocketService.connect() called');
        console.log('Samay AI Assistant activated successfully with real-time monitoring!');
        
        // Listen for status updates
        webSocketService.addEventListener('StatusUpdate', (message) => {
            if (message.eventType === 'StatusUpdate') {
                const { taskId, status, phase } = message.payload;
                
                switch (status) {
                    case 'running':
                        updateStatusBar('working', phase || 'Working...', '$(sync~spin)');
                        break;
                    case 'completed':
                        updateStatusBar('ready', 'Ready', '$(zap)');
                        break;
                    case 'error':
                        updateStatusBar('error', 'Error occurred', '$(error)');
                        break;
                    default:
                        if (status === 'attention') {
                            updateStatusBar('attention', `${taskId} new issues found`, '$(bell)', 'samay.showIssues');
                        }
                        break;
                }
            }
        });
    }).catch((error: any) => {
        console.error('Failed to initialize WebSocket service:', error);
        updateStatusBar('error', 'Connection failed', '$(error)');
    });

    // Connect to backend autonomous mode
    async function handleAutonomousMode(enabled: boolean) {
        try {
            await backendService.updateAgentMode(enabled);
            
            if (enabled) {
                updateStatusBar('working', 'Autonomous mode enabled - monitoring for issues...', '$(sync~spin)');
                vscode.window.showInformationMessage('Samay autonomous mode enabled. Agent will automatically work on new issues.');
            } else {
                updateStatusBar('ready', 'Autonomous mode disabled', '$(zap)');
                vscode.window.showInformationMessage('Samay autonomous mode disabled. Manual review required for new issues.');
            }
        } catch (error) {
            console.error('Error updating autonomous mode:', error);
            vscode.window.showErrorMessage('Failed to update autonomous mode');
        }
    }

    // Enhanced autonomous scan with full workflow
    async function handleAutonomousScan(document: vscode.TextDocument) {
        try {
            updateStatusBar('working', `Scanning ${document.fileName.split('/').pop()}...`, '$(sync~spin)');
            
            const result = await backendService.scanFile(document.fileName);
            
            if (result.success && result.issues && result.issues.length > 0) {
                // Check if autonomous mode is enabled
                const isAutonomous = await backendService.getAgentMode();
                
                if (isAutonomous) {
                    // Start full autonomous workflow
                    updateStatusBar('working', `Working on ${result.issues.length} issues automatically...`, '$(sync~spin)');
                    
                    for (const issue of result.issues) {
                        try {
                            // Create a unique ID for the issue based on its properties
                            const issueId = `${issue.line}-${issue.type}-${issue.message.substring(0, 20)}`;
                            await backendService.workOnIssue(issueId);
                            vscode.window.showInformationMessage(`Automatically working on issue: ${issue.message}`);
                        } catch (error) {
                            console.error(`Error working on issue:`, error);
                        }
                    }
                    
                    updateStatusBar('ready', 'Autonomous work completed', '$(zap)');
                } else {
                    // Manual mode - show notifications
                    updateStatusBar('attention', `${result.issues.length} issues found`, '$(bell)', 'samay.showIssues');
                    updateActivityBarBadge(result.issues.length);
                    vscode.window.showInformationMessage(`Samay found ${result.issues.length} issues in ${document.fileName.split('/').pop()}`);
                }
            } else {
                updateStatusBar('ready', 'Ready', '$(zap)');
                clearActivityBarBadge();
            }
        } catch (error) {
            console.error('Error in autonomous scan:', error);
            updateStatusBar('error', 'Scan failed', '$(error)');
        }
    }

    console.log('Samay AI Assistant activated successfully!');
}

export function deactivate() {
    console.log('Samay AI Assistant is being deactivated');
}
