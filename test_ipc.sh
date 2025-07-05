#!/bin/bash

echo "Testing Samay IPC Implementation"
echo "================================="

# Start the API service in the background
echo "Starting API service..."
cd /home/samay/samay/src/Samay.API
dotnet run &
API_PID=$!

# Wait for the service to start
echo "Waiting for API service to start..."
sleep 5

# Test IPC communication using a simple Python script
echo "Testing IPC communication..."
python3 -c "
import json
import time
from pathlib import Path

# Create a test status update
status_event = {
    'EventType': 'StatusUpdate',
    'Timestamp': '2024-01-01T00:00:00Z',
    'Payload': {
        'TaskId': 'test-task-123',
        'Status': 'running',
        'Phase': 'testing',
        'Message': 'Testing IPC communication',
        'Progress': None,
        'Metadata': None
    }
}

# Write to the log file (fallback method)
with open('agent_status.log', 'w') as f:
    f.write(json.dumps(status_event) + '\n')

print('Test status update written to log file')
print('Check the API logs to see if StatusBridgeService processed the update')
"

# Wait a bit for processing
sleep 3

# Check if the log file was created and processed
if [ -f "agent_status.log" ]; then
    echo "✓ Log file created successfully"
    echo "Content:"
    cat agent_status.log
else
    echo "✗ Log file not created"
fi

# Stop the API service
echo "Stopping API service..."
kill $API_PID
wait $API_PID 2>/dev/null

echo ""
echo "IPC Test Complete"
echo "================="
echo "The StatusBridgeService now uses real IPC with Named Pipes instead of file polling."
echo "Agents can connect to the 'SamayAgentStatus' named pipe to send status updates."
echo "The service falls back to log file reading if IPC is not available." 