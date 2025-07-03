#!/usr/bin/env node

// Test the extension's WebSocket service connection logic
const { HubConnectionBuilder, LogLevel } = require('@microsoft/signalr');

// Mock vscode configuration
const mockConfig = {
    get: (key) => {
        const settings = {
            'backendUrl': 'http://localhost:5000',
            'enableRealTimeMonitoring': true
        };
        return settings[key];
    }
};

// Mock vscode window
const mockVscode = {
    window: {
        showInformationMessage: (msg) => console.log('INFO:', msg),
        showWarningMessage: (msg) => console.log('WARNING:', msg)
    }
};

class TestWebSocketService {
    constructor() {
        this.connection = null;
        this.reconnectAttempts = 0;
        this.maxReconnectAttempts = 5;
        this.reconnectDelay = 1000;
        this.config = mockConfig;
    }

    getSignalRUrl() {
        const backendUrl = this.config.get('backendUrl') || 'http://localhost:5000';
        return `${backendUrl}/hubs/tasks`;
    }

    async connect() {
        console.log('WebSocketService.connect() called');
        
        if (!this.config.get('enableRealTimeMonitoring')) {
            console.log('Real-time monitoring is disabled');
            return;
        }

        console.log('Real-time monitoring is enabled, proceeding with connection');

        try {
            const hubUrl = this.getSignalRUrl();
            console.log('Connecting to SignalR Hub:', hubUrl);
            
            this.connection = new HubConnectionBuilder()
                .withUrl(hubUrl)
                .withAutomaticReconnect()
                .configureLogging(LogLevel.Information)
                .build();

            console.log('Starting SignalR connection...');
            await this.connection.start();
            console.log('SignalR connected successfully');
            this.reconnectAttempts = 0;
            mockVscode.window.showInformationMessage('Samay real-time monitoring connected');
            
            // Subscribe to all task events
            await this.subscribeToTaskEvents();
            
            console.log('Connection test complete!');
            
        } catch (error) {
            console.error('Failed to start SignalR connection:', error);
            console.error('Error details:', error);
            mockVscode.window.showWarningMessage('Failed to connect to Samay monitoring service');
        }
    }

    async subscribeToTaskEvents() {
        if (this.connection && this.connection.state === 'Connected') {
            try {
                // Subscribe to general task events
                const result = await this.connection.invoke('SubscribeToAllTasks');
                console.log('Subscribed to all task events:', result);
            } catch (error) {
                console.error('Failed to subscribe to task events:', error);
            }
        }
    }
}

async function test() {
    console.log('Testing WebSocketService connection logic...');
    const service = new TestWebSocketService();
    await service.connect();
    
    // Keep connection open for a few seconds
    setTimeout(() => {
        console.log('Test completed. Closing connection.');
        if (service.connection) {
            service.connection.stop();
        }
        process.exit(0);
    }, 5000);
}

test().catch(console.error);
