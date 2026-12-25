// Samay Status Bridge: stderr-to-WebSocket relay
// Usage: node status-bridge.js

const WebSocket = require('ws');
const readline = require('readline');

const wss = new WebSocket.Server({ port: 9001 });
const clients = new Set();
const taskStatus = new Map(); // taskId -> last status event

wss.on('connection', ws => {
  clients.add(ws);
  // Send all current statuses to new client
  for (const [, status] of taskStatus) {
    ws.send(JSON.stringify(status));
  }
  ws.on('close', () => clients.delete(ws));
});

// Read JSON lines from stdin (redirect stderr from Samay CLI here)
const rl = readline.createInterface({ input: process.stdin });
rl.on('line', line => {
  try {
    const event = JSON.parse(line);
    if (event.eventType === 'StatusUpdate' && event.payload && event.payload.taskId) {
      taskStatus.set(event.payload.taskId, event);
      // Broadcast to all clients
      for (const ws of clients) {
        if (ws.readyState === WebSocket.OPEN) {
          ws.send(JSON.stringify(event));
        }
      }
    }
  } catch (e) {
    // Ignore non-JSON lines
  }
});

console.log('Samay Status Bridge running on ws://localhost:9001');
