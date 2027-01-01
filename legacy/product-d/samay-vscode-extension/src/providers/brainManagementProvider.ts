import * as vscode from 'vscode';
import { SamayBackendService } from '../services/backendService';
import { SamayWebSocketService } from '../services/webSocketService';

export class BrainManagementProvider implements vscode.WebviewViewProvider {
    public static readonly viewType = 'samay-brain-management';

    private _view?: vscode.WebviewView;

    constructor(
        private readonly _extensionUri: vscode.Uri,
        private readonly backendService: SamayBackendService,
        private readonly webSocketService: SamayWebSocketService
    ) {}

    public resolveWebviewView(
        webviewView: vscode.WebviewView,
        context: vscode.WebviewViewResolveContext,
        _token: vscode.CancellationToken,
    ) {
        this._view = webviewView;

        webviewView.webview.options = {
            enableScripts: true,
            localResourceRoots: [
                this._extensionUri
            ]
        };

        webviewView.webview.html = this._getHtmlForWebview(webviewView.webview);

        // Handle messages from the webview
        webviewView.webview.onDidReceiveMessage(async (data) => {
            switch (data.type) {
                case 'refresh-issues':
                    await this.refreshIssues();
                    break;
                case 'update-issue':
                    await this.updateIssue(data.issueId, data.updates);
                    break;
                case 'work-on-issue':
                    await this.workOnIssue(data.issueId);
                    break;
                case 'refresh-stats':
                    await this.refreshStats();
                    break;
                case 'refresh-activity':
                    await this.refreshActivity();
                    break;
                case 'refresh-performance':
                    await this.refreshPerformance();
                    break;
                case 'analyze-code-quality':
                    await this.analyzeCodeQuality();
                    break;
            }
        });

        // Initialize data
        this.refreshAll();

        // Listen for WebSocket updates
        this.webSocketService.addEventListener('StatusUpdate', (message) => {
            this.sendUpdate('activity-update', { message });
        });
    }

    private async refreshAll() {
        await Promise.all([
            this.refreshIssues(),
            this.refreshStats(),
            this.refreshActivity(),
            this.refreshPerformance()
        ]);
    }

    private async refreshIssues() {
        try {
            const issues = await this.backendService.getIssues();
            this.sendUpdate('issues-data', { issues });
        } catch (error) {
            console.error('Failed to fetch issues:', error);
            this.sendUpdate('error', { message: 'Failed to fetch issues' });
        }
    }

    private async updateIssue(issueId: string, updates: any) {
        try {
            const result = await this.backendService.updateIssue(issueId, updates);
            if (result.success) {
                await this.refreshIssues();
                vscode.window.showInformationMessage(`Issue ${issueId} updated successfully`);
            } else {
                vscode.window.showErrorMessage(`Failed to update issue: ${result.error}`);
            }
        } catch (error) {
            console.error('Failed to update issue:', error);
            vscode.window.showErrorMessage('Failed to update issue');
        }
    }

    private async workOnIssue(issueId: string) {
        try {
            await vscode.window.withProgress({
                location: vscode.ProgressLocation.Notification,
                title: `Samay is working on issue ${issueId}...`,
                cancellable: false
            }, async (progress) => {
                const result = await this.backendService.workOnIssue(issueId);
                if (result.success) {
                    vscode.window.showInformationMessage(`Started working on issue ${issueId}`);
                    await this.refreshIssues();
                } else {
                    vscode.window.showErrorMessage(`Failed to start work on issue: ${result.error}`);
                }
            });
        } catch (error) {
            console.error('Failed to work on issue:', error);
            vscode.window.showErrorMessage('Failed to start work on issue');
        }
    }

    private async refreshStats() {
        try {
            const stats = await this.backendService.getBrainStats();
            this.sendUpdate('stats-data', { stats });
        } catch (error) {
            console.error('Failed to fetch stats:', error);
        }
    }

    private async refreshActivity() {
        try {
            // Generate mock activity data similar to Theia
            const activities = this.generateMockActivities();
            this.sendUpdate('activity-data', { activities });
        } catch (error) {
            console.error('Failed to fetch activity:', error);
        }
    }

    private async refreshPerformance() {
        try {
            const performance = await this.backendService.getPerformanceMetrics();
            this.sendUpdate('performance-data', { performance });
        } catch (error) {
            console.error('Failed to fetch performance:', error);
        }
    }

    private async analyzeCodeQuality() {
        try {
            const activeEditor = vscode.window.activeTextEditor;
            if (!activeEditor) {
                vscode.window.showWarningMessage('No active file to analyze');
                return;
            }

            await vscode.window.withProgress({
                location: vscode.ProgressLocation.Notification,
                title: "Analyzing code quality...",
                cancellable: false
            }, async (progress) => {
                const result = await this.backendService.analyzeCodeQuality(activeEditor.document.fileName);
                this.sendUpdate('code-quality-data', { metrics: result.metrics });
                vscode.window.showInformationMessage('Code quality analysis completed');
            });
        } catch (error) {
            console.error('Failed to analyze code quality:', error);
            vscode.window.showErrorMessage('Failed to analyze code quality');
        }
    }

    private generateMockActivities() {
        const activityTypes = ['file_edit', 'ai_suggestion', 'analysis_complete', 'error_detected', 'optimization', 'collaboration'];
        const severities = ['info', 'warning', 'error', 'success'];
        
        const activities = [];
        for (let i = 0; i < 20; i++) {
            const type = activityTypes[Math.floor(Math.random() * activityTypes.length)];
            const severity = severities[Math.floor(Math.random() * severities.length)];
            
            activities.push({
                id: `activity-${i}`,
                timestamp: new Date(Date.now() - Math.random() * 86400000).toISOString(),
                type,
                title: this.getActivityTitle(type),
                description: this.getActivityDescription(type),
                severity,
                filePath: type === 'file_edit' ? `/src/file${i}.ts` : undefined,
                metadata: {
                    generated: true,
                    index: i
                }
            });
        }
        
        return activities.sort((a, b) => new Date(b.timestamp).getTime() - new Date(a.timestamp).getTime());
    }

    private getActivityTitle(type: string): string {
        const titles: { [key: string]: string } = {
            file_edit: 'File Modified',
            ai_suggestion: 'AI Optimization Suggestion',
            analysis_complete: 'Code Analysis Complete',
            error_detected: 'Potential Issue Detected',
            optimization: 'Performance Optimization',
            collaboration: 'Team Update'
        };
        return titles[type] || 'Activity';
    }

    private getActivityDescription(type: string): string {
        const descriptions: { [key: string]: string } = {
            file_edit: 'Updated with new functionality',
            ai_suggestion: 'Performance improvement detected in function',
            analysis_complete: 'Analyzed files and found suggestions',
            error_detected: 'Null pointer access detected',
            optimization: 'Improved execution performance',
            collaboration: 'Team member updated code'
        };
        return descriptions[type] || 'Activity description';
    }

    private sendUpdate(type: string, data: any) {
        if (this._view) {
            this._view.webview.postMessage({ type, ...data });
        }
    }



    private _getHtmlForWebview(webview: vscode.Webview) {
        const scriptUri = webview.asWebviewUri(vscode.Uri.joinPath(this._extensionUri, 'media', 'brain-management.js'));
        const styleUri = webview.asWebviewUri(vscode.Uri.joinPath(this._extensionUri, 'media', 'brain-management.css'));

        return `<!DOCTYPE html>
            <html lang="en">
            <head>
                <meta charset="UTF-8">
                <meta name="viewport" content="width=device-width, initial-scale=1.0">
                <link href="${styleUri}" rel="stylesheet">
                <title>Brain Management</title>
            </head>
            <body>
                <div id="brain-management-container">
                    <!-- Navigation Tabs -->
                    <div class="brain-nav-tabs">
                        <button class="nav-tab active" data-tab="issues">🔍 Issues</button>
                        <button class="nav-tab" data-tab="activity">🔄 Activity</button>
                        <button class="nav-tab" data-tab="performance">📊 Performance</button>
                        <button class="nav-tab" data-tab="quality">✅ Quality</button>
                    </div>

                    <!-- Issues Panel -->
                    <div id="issues-panel" class="tab-panel active">
                        <div class="brain-management-toolbar">
                            <div class="brain-management-toolbar-left">
                                <h3>📋 Issues Management</h3>
                                <span class="brain-management-stats" id="issues-stats">Loading...</span>
                            </div>
                            <div class="brain-management-toolbar-right">
                                <input type="text" class="brain-management-search" id="issues-search" placeholder="Search issues...">
                                <button class="refresh-btn" id="refresh-issues">🔄</button>
                            </div>
                        </div>
                        <div class="issues-table-container">
                            <table class="issues-table" id="issues-table">
                                <thead>
                                    <tr>
                                        <th>ID</th>
                                        <th>Title</th>
                                        <th>Description</th>
                                        <th>Status</th>
                                        <th>Date</th>
                                        <th>Actions</th>
                                    </tr>
                                </thead>
                                <tbody id="issues-tbody">
                                    <tr>
                                        <td colspan="6" class="loading">Loading issues...</td>
                                    </tr>
                                </tbody>
                            </table>
                        </div>
                    </div>

                    <!-- Activity Feed Panel -->
                    <div id="activity-panel" class="tab-panel">
                        <div class="brain-management-toolbar">
                            <div class="brain-management-toolbar-left">
                                <h3>🔄 Activity Feed</h3>
                                <span class="brain-management-stats" id="activity-stats">Loading...</span>
                            </div>
                            <div class="brain-management-toolbar-right">
                                <select id="activity-filter" class="filter-select">
                                    <option value="all">All Activities</option>
                                    <option value="file_edit">File Edits</option>
                                    <option value="ai_suggestion">AI Suggestions</option>
                                    <option value="error_detected">Errors</option>
                                </select>
                                <button class="refresh-btn" id="refresh-activity">🔄</button>
                            </div>
                        </div>
                        <div class="activity-feed" id="activity-feed">
                            <div class="loading">Loading activities...</div>
                        </div>
                    </div>

                    <!-- Performance Panel -->
                    <div id="performance-panel" class="tab-panel">
                        <div class="brain-management-toolbar">
                            <div class="brain-management-toolbar-left">
                                <h3>📊 Performance Monitor</h3>
                            </div>
                            <div class="brain-management-toolbar-right">
                                <button class="refresh-btn" id="refresh-performance">🔄</button>
                            </div>
                        </div>
                        <div class="performance-metrics-grid" id="performance-metrics">
                            <div class="loading">Loading performance data...</div>
                        </div>
                    </div>

                    <!-- Code Quality Panel -->
                    <div id="quality-panel" class="tab-panel">
                        <div class="brain-management-toolbar">
                            <div class="brain-management-toolbar-left">
                                <h3>✅ Code Quality</h3>
                            </div>
                            <div class="brain-management-toolbar-right">
                                <button class="analyze-btn" id="analyze-quality">🔍 Analyze Current File</button>
                            </div>
                        </div>
                        <div class="code-quality-metrics" id="quality-metrics">
                            <div class="loading">Click analyze to check code quality...</div>
                        </div>
                    </div>
                </div>

                <script src="${scriptUri}"></script>
            </body>
            </html>`;
    }

    public refresh() {
        if (this._view) {
            this._view.webview.postMessage({ type: 'refresh-all' });
        }
    }
} 