#!/usr/bin/env node

// Test script to verify SignalR connection from the VS Code extension
const { HubConnectionBuilder, LogLevel } = require('@microsoft/signalr');

console.log('Testing SignalR connection to Samay backend...');

const connection = new HubConnectionBuilder()
    .withUrl('http://localhost:5000/hubs/tasks')
    .withAutomaticReconnect()
    .configureLogging(LogLevel.Information)
    .build();

connection.start().then(() => {
    console.log('✅ SignalR connection established successfully!');
    
    // Test subscribing to all tasks
    return connection.invoke('SubscribeToAllTasks');
}).then((result) => {
    console.log('✅ Subscribed to all tasks:', result);
    
    // Set up event listeners
    connection.on('TaskCreated', (task) => {
        console.log('📝 Task Created:', task);
    });
    
    connection.on('TaskUpdated', (task) => {
        console.log('📝 Task Updated:', task);
    });
    
    connection.on('TaskStatusChanged', (taskId, status) => {
        console.log('📝 Task Status Changed:', taskId, status);
    });
    
    connection.on('TaskCompleted', (taskId, result) => {
        console.log('✅ Task Completed:', taskId, result);
    });
    
    connection.on('TaskFailed', (taskId, error) => {
        console.log('❌ Task Failed:', taskId, error);
    });
    
    console.log('✅ Event listeners registered. Connection test complete!');
    console.log('🔄 Keeping connection open for 10 seconds to test real-time updates...');
    
    // Keep connection open for a few seconds to test
    setTimeout(() => {
        console.log('⏱️  Test completed. Closing connection.');
        connection.stop();
        process.exit(0);
    }, 10000);
    
}).catch((error) => {
    console.error('❌ SignalR connection failed:', error);
    process.exit(1);
});

// Handle cleanup
process.on('SIGINT', () => {
    console.log('\n🛑 Stopping connection...');
    connection.stop();
    process.exit(0);
});
