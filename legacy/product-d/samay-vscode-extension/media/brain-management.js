(function() {
    const vscode = acquireVsCodeApi();
    
    // State management
    let currentTab = 'issues';
    let issuesData = [];
    let activitiesData = [];
    let performanceData = {};
    let qualityData = {};
    
    // Initialize the interface
    document.addEventListener('DOMContentLoaded', function() {
        initializeTabs();
        initializeEventListeners();
        requestInitialData();
    });
    
    function initializeTabs() {
        const tabs = document.querySelectorAll('.nav-tab');
        const panels = document.querySelectorAll('.tab-panel');
        
        tabs.forEach(tab => {
            tab.addEventListener('click', () => {
                const tabName = tab.getAttribute('data-tab');
                switchTab(tabName);
            });
        });
    }
    
    function switchTab(tabName) {
        // Update tab state
        currentTab = tabName;
        
        // Update UI
        document.querySelectorAll('.nav-tab').forEach(tab => {
            tab.classList.toggle('active', tab.getAttribute('data-tab') === tabName);
        });
        
        document.querySelectorAll('.tab-panel').forEach(panel => {
            panel.classList.toggle('active', panel.id === `${tabName}-panel`);
        });
        
        // Load data for the active tab
        loadTabData(tabName);
    }
    
    function initializeEventListeners() {
        // Issues panel
        document.getElementById('refresh-issues')?.addEventListener('click', () => {
            vscode.postMessage({ type: 'refresh-issues' });
        });
        
        document.getElementById('issues-search')?.addEventListener('input', (e) => {
            filterIssues(e.target.value);
        });
        
        // Activity panel
        document.getElementById('refresh-activity')?.addEventListener('click', () => {
            vscode.postMessage({ type: 'refresh-activity' });
        });
        
        document.getElementById('activity-filter')?.addEventListener('change', (e) => {
            filterActivities(e.target.value);
        });
        
        // Performance panel
        document.getElementById('refresh-performance')?.addEventListener('click', () => {
            vscode.postMessage({ type: 'refresh-performance' });
        });
        
        // Quality panel
        document.getElementById('analyze-quality')?.addEventListener('click', () => {
            vscode.postMessage({ type: 'analyze-code-quality' });
        });
    }
    
    function requestInitialData() {
        vscode.postMessage({ type: 'refresh-issues' });
        vscode.postMessage({ type: 'refresh-stats' });
        vscode.postMessage({ type: 'refresh-activity' });
        vscode.postMessage({ type: 'refresh-performance' });
    }
    
    function loadTabData(tabName) {
        switch (tabName) {
            case 'issues':
                renderIssuesTable();
                break;
            case 'activity':
                renderActivityFeed();
                break;
            case 'performance':
                renderPerformanceMetrics();
                break;
            case 'quality':
                renderCodeQualityMetrics();
                break;
        }
    }
    
    // Issues Management
    function renderIssuesTable() {
        const tbody = document.getElementById('issues-tbody');
        const statsElement = document.getElementById('issues-stats');
        
        if (!issuesData || issuesData.length === 0) {
            tbody.innerHTML = '<tr><td colspan="6" class="loading">No issues found</td></tr>';
            statsElement.textContent = '0 issues';
            return;
        }
        
        statsElement.textContent = `${issuesData.length} issues`;
        
        tbody.innerHTML = issuesData.map(issue => `
            <tr>
                <td>#${issue.id || 'N/A'}</td>
                <td><strong>${escapeHtml(issue.title || '')}</strong></td>
                <td>${escapeHtml(issue.description || '')}</td>
                <td>
                    <select class="status-select" data-issue-id="${issue.id}" onchange="updateIssueStatus(this)">
                        <option value="open" ${issue.status === 'open' ? 'selected' : ''}>Open</option>
                        <option value="in-progress" ${issue.status === 'in-progress' ? 'selected' : ''}>In Progress</option>
                        <option value="closed" ${issue.status === 'closed' ? 'selected' : ''}>Closed</option>
                    </select>
                </td>
                <td>${formatDate(issue.dateOpened || issue.timestamp)}</td>
                <td>
                    <button class="action-btn primary" onclick="workOnIssue('${issue.id}')">🔧 Work On</button>
                    <button class="action-btn" onclick="viewIssue('${issue.id}')">👁️ View</button>
                </td>
            </tr>
        `).join('');
    }
    
    function filterIssues(searchTerm) {
        const rows = document.querySelectorAll('#issues-tbody tr');
        const term = searchTerm.toLowerCase();
        
        rows.forEach(row => {
            const text = row.textContent.toLowerCase();
            row.style.display = text.includes(term) ? '' : 'none';
        });
    }
    
    // Make functions available globally for onclick handlers
    window.updateIssueStatus = function(selectElement) {
        const issueId = selectElement.getAttribute('data-issue-id');
        const newStatus = selectElement.value;
        
        vscode.postMessage({
            type: 'update-issue',
            issueId: issueId,
            updates: { status: newStatus }
        });
    };
    
    window.workOnIssue = function(issueId) {
        vscode.postMessage({
            type: 'work-on-issue',
            issueId: issueId
        });
    };
    
    window.viewIssue = function(issueId) {
        const issue = issuesData.find(i => i.id === issueId);
        if (issue) {
            alert(`Issue #${issueId}\nTitle: ${issue.title}\nDescription: ${issue.description}\nStatus: ${issue.status}`);
        }
    };
    
    // Activity Feed
    function renderActivityFeed() {
        const feedElement = document.getElementById('activity-feed');
        const statsElement = document.getElementById('activity-stats');
        
        if (!activitiesData || activitiesData.length === 0) {
            feedElement.innerHTML = '<div class="loading">No recent activity</div>';
            statsElement.textContent = '0 activities';
            return;
        }
        
        statsElement.textContent = `${activitiesData.length} activities`;
        
        feedElement.innerHTML = activitiesData.map(activity => `
            <div class="activity-item">
                <div class="activity-icon">${getActivityIcon(activity.type)}</div>
                <div class="activity-content">
                    <div class="activity-title">${escapeHtml(activity.title)}</div>
                    <div class="activity-description">${escapeHtml(activity.description)}</div>
                    <div class="activity-meta">
                        <span class="activity-timestamp">${formatTimeAgo(activity.timestamp)}</span>
                        ${activity.filePath ? `<a href="#" class="activity-file" onclick="openFile('${activity.filePath}')">${activity.filePath}</a>` : ''}
                        <span class="severity-badge severity-${activity.severity}">${activity.severity}</span>
                    </div>
                </div>
            </div>
        `).join('');
    }
    
    function filterActivities(filterType) {
        const items = document.querySelectorAll('.activity-item');
        
        items.forEach(item => {
            if (filterType === 'all') {
                item.style.display = '';
            } else {
                const activityData = activitiesData.find(a => 
                    item.textContent.includes(a.title) && 
                    item.textContent.includes(a.description)
                );
                item.style.display = activityData && activityData.type === filterType ? '' : 'none';
            }
        });
    }
    
    function getActivityIcon(type) {
        const icons = {
            file_edit: '📝',
            ai_suggestion: '🤖',
            analysis_complete: '✅',
            error_detected: '⚠️',
            optimization: '⚡',
            collaboration: '👥'
        };
        return icons[type] || '📋';
    }
    
    function openFile(filePath) {
        vscode.postMessage({
            type: 'open-file',
            filePath: filePath
        });
    }
    
    // Performance Metrics
    function renderPerformanceMetrics() {
        const container = document.getElementById('performance-metrics');
        
        if (!performanceData || Object.keys(performanceData).length === 0) {
            container.innerHTML = '<div class="loading">Loading performance data...</div>';
            return;
        }
        
        const metrics = [
            { label: 'Response Time', value: performanceData.responseTime || 0, unit: 'ms', trend: 'down' },
            { label: 'Memory Usage', value: performanceData.memoryUsage || 0, unit: '%', trend: 'stable' },
            { label: 'CPU Usage', value: performanceData.cpuUsage || 0, unit: '%', trend: 'up' },
            { label: 'Analysis Speed', value: performanceData.analysisSpeed || 0, unit: 's', trend: 'down' },
            { label: 'Active Files', value: performanceData.activeFiles || 0, unit: '', trend: 'stable' },
            { label: 'Success Rate', value: performanceData.successRate || 0, unit: '%', trend: 'up' }
        ];
        
        container.innerHTML = metrics.map(metric => `
            <div class="performance-metric-card">
                <div class="metric-header">
                    <span class="metric-label">${metric.label}</span>
                    <span class="metric-trend">${getTrendIcon(metric.trend)}</span>
                </div>
                <div class="metric-value">${metric.value.toFixed(metric.unit === '%' ? 1 : 0)}${metric.unit}</div>
                <div class="metric-change ${metric.trend === 'up' ? 'positive' : metric.trend === 'down' ? 'negative' : ''}">
                    ${metric.trend === 'up' ? '+' : metric.trend === 'down' ? '-' : '±'}${(Math.random() * 5).toFixed(1)}${metric.unit}
                </div>
            </div>
        `).join('');
    }
    
    function getTrendIcon(trend) {
        const icons = {
            up: '📈',
            down: '📉',
            stable: '➡️'
        };
        return icons[trend] || '➡️';
    }
    
    // Code Quality Metrics
    function renderCodeQualityMetrics() {
        const container = document.getElementById('quality-metrics');
        
        if (!qualityData || Object.keys(qualityData).length === 0) {
            container.innerHTML = '<div class="loading">Click analyze to check code quality...</div>';
            return;
        }
        
        const metrics = [
            { label: 'Complexity', value: qualityData.complexity || 0, type: 'low-is-good' },
            { label: 'Maintainability', value: qualityData.maintainability || 0, type: 'score' },
            { label: 'Readability', value: qualityData.readability || 0, type: 'score' },
            { label: 'Test Coverage', value: qualityData.testCoverage || 0, type: 'percentage' },
            { label: 'Security Score', value: qualityData.securityScore || 0, type: 'score' },
            { label: 'Performance', value: qualityData.performanceScore || 0, type: 'score' }
        ];
        
        container.innerHTML = metrics.map(metric => `
            <div class="quality-metric ${getQualityClass(metric.value, metric.type)}">
                <div class="quality-metric-value">
                    ${metric.type === 'percentage' ? metric.value.toFixed(0) + '%' : metric.value.toFixed(1)}
                </div>
                <div class="quality-metric-label">${metric.label}</div>
            </div>
        `).join('');
    }
    
    function getQualityClass(value, type) {
        if (type === 'low-is-good') {
            return value < 3 ? 'excellent' : value < 6 ? 'good' : 'needs-improvement';
        } else if (type === 'percentage') {
            return value >= 80 ? 'excellent' : value >= 60 ? 'good' : 'needs-improvement';
        } else {
            return value >= 8 ? 'excellent' : value >= 6 ? 'good' : 'needs-improvement';
        }
    }
    
    // Utility functions
    function escapeHtml(text) {
        const div = document.createElement('div');
        div.textContent = text;
        return div.innerHTML;
    }
    
    function formatDate(dateString) {
        if (!dateString) return 'Unknown';
        const date = new Date(dateString);
        return date.toLocaleDateString() + ' ' + date.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
    }
    
    function formatTimeAgo(dateString) {
        if (!dateString) return 'Unknown';
        const date = new Date(dateString);
        const now = new Date();
        const diffMs = now - date;
        const diffMins = Math.floor(diffMs / 60000);
        const diffHours = Math.floor(diffMins / 60);
        const diffDays = Math.floor(diffHours / 24);
        
        if (diffMins < 1) return 'Just now';
        if (diffMins < 60) return `${diffMins}m ago`;
        if (diffHours < 24) return `${diffHours}h ago`;
        return `${diffDays}d ago`;
    }
    
    // Message handling from extension
    window.addEventListener('message', event => {
        const message = event.data;
        
        switch (message.type) {
            case 'issues-data':
                issuesData = message.issues || [];
                if (currentTab === 'issues') {
                    renderIssuesTable();
                }
                break;
                
            case 'activity-data':
                activitiesData = message.activities || [];
                if (currentTab === 'activity') {
                    renderActivityFeed();
                }
                break;
                
            case 'activity-update':
                // Add new activity to the top of the list
                if (message.message) {
                    activitiesData.unshift({
                        id: 'live-' + Date.now(),
                        timestamp: new Date().toISOString(),
                        type: 'collaboration',
                        title: 'Live Update',
                        description: message.message.payload?.phase || 'Agent activity',
                        severity: 'info'
                    });
                    
                    // Keep only last 50 activities
                    activitiesData = activitiesData.slice(0, 50);
                    
                    if (currentTab === 'activity') {
                        renderActivityFeed();
                    }
                }
                break;
                
            case 'performance-data':
                performanceData = message.performance || {};
                if (currentTab === 'performance') {
                    renderPerformanceMetrics();
                }
                break;
                
            case 'code-quality-data':
                qualityData = message.metrics || {};
                if (currentTab === 'quality') {
                    renderCodeQualityMetrics();
                }
                break;
                
            case 'stats-data':
                // Update stats display in issues panel
                const stats = message.stats || {};
                const issuesStatsElement = document.getElementById('issues-stats');
                if (issuesStatsElement && stats.trackedIssues !== undefined) {
                    issuesStatsElement.textContent = `${stats.trackedIssues} total issues`;
                }
                break;
                
            case 'error':
                console.error('Error from extension:', message.message);
                break;
        }
    });
})(); 