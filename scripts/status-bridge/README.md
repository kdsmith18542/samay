# Samay Status Bridge

This service relays real-time agent status updates from the Samay backend (stderr JSON) to frontend clients via WebSocket.

## How it works
- Reads JSON status events from Samay CLI's stderr (emitted by `Reporting.reportStatus`)
- Maintains an in-memory map of current agent tasks/status
- Broadcasts updates to all connected WebSocket clients
- On new connection, sends the latest status for all running tasks

## Usage
- Start this bridge alongside the Samay CLI/backend
- Connect your frontend (Theia extension) to the WebSocket endpoint (default: `ws://localhost:9001`)

## Protocol
- Messages are JSON objects with `eventType: "StatusUpdate"` and a `payload` matching the backend schema.

## Implementation
- See `status-bridge.js` for a simple Node.js implementation.
