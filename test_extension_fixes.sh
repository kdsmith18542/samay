#!/bin/bash
# Test VS Code Extension Fixes
# Tests both the close issue button fix and chat performance improvements

echo "🧪 Testing VS Code Extension Fixes"
echo "=================================="
echo ""

API_BASE="http://localhost:5000"

# Test 1: Verify PUT endpoint exists (fix for close issue button)
echo "1. Testing PUT /api/issues/{id} endpoint..."

# First, get an existing issue ID
ISSUES_RESPONSE=$(curl -s -X GET "$API_BASE/api/issues" 2>/dev/null)
if [ $? -eq 0 ] && echo "$ISSUES_RESPONSE" | grep -q "id"; then
    # Extract first issue ID
    ISSUE_ID=$(echo "$ISSUES_RESPONSE" | grep -o '"id":"[^"]*"' | head -1 | cut -d'"' -f4)
    
    if [ -n "$ISSUE_ID" ]; then
        echo "   Found issue ID: $ISSUE_ID"
        
        # Test PUT request
        PUT_RESPONSE=$(curl -s -X PUT "$API_BASE/api/issues/$ISSUE_ID" \
            -H "Content-Type: application/json" \
            -d '{"status": "in-progress"}' \
            -w "\nHTTP_STATUS:%{http_code}")
        
        HTTP_STATUS=$(echo "$PUT_RESPONSE" | grep "HTTP_STATUS" | cut -d: -f2)
        
        if [ "$HTTP_STATUS" = "200" ]; then
            echo "✅ PUT endpoint working correctly (HTTP 200)"
            echo "   Close issue button should now work"
        elif [ "$HTTP_STATUS" = "405" ]; then
            echo "❌ PUT endpoint still returns 405 Method Not Allowed"
            echo "   Close issue button will still fail"
        else
            echo "⚠️  PUT endpoint returned HTTP $HTTP_STATUS"
        fi
    else
        echo "⚠️  No issues found to test with"
    fi
else
    echo "⚠️  Cannot get issues list (server may not be running)"
fi
echo ""

# Test 2: Chat performance test
echo "2. Testing chat performance improvements..."

# Test basic chat with timeout
echo "   Testing basic chat response time..."
START_TIME=$(date +%s.%N)
CHAT_RESPONSE=$(timeout 12s curl -s -X POST "$API_BASE/api/agent/chat" \
    -H "Content-Type: application/json" \
    -d '{"message": "Hello, test message"}' 2>/dev/null)
END_TIME=$(date +%s.%N)

if [ $? -eq 124 ]; then
    echo "❌ Chat request timed out after 12 seconds"
    echo "   Extension timeout of 10s should handle this gracefully"
elif [ $? -eq 0 ] && echo "$CHAT_RESPONSE" | grep -q "actions"; then
    DURATION=$(echo "$END_TIME - $START_TIME" | bc -l)
    echo "✅ Chat responded in ${DURATION}s"
    
    if (( $(echo "$DURATION < 10" | bc -l) )); then
        echo "   ✅ Within 10-second extension timeout"
    else
        echo "   ⚠️  Longer than 10-second extension timeout"
    fi
else
    echo "⚠️  Chat request failed or returned invalid response"
fi
echo ""

# Test 3: Extension configuration
echo "3. Checking extension configuration..."

# Check if VS Code is available
if command -v code &> /dev/null; then
    echo "✅ VS Code is installed"
    
    # Check if extension is installed
    if code --list-extensions | grep -q "samay"; then
        echo "✅ Samay extension appears to be installed"
    else
        echo "⚠️  Samay extension may not be installed"
        echo "   Install with: code --install-extension samay-ai-assistant-1.0.0.vsix"
    fi
else
    echo "⚠️  VS Code command not found"
fi
echo ""

# Test 4: Backend service availability
echo "4. Testing backend services..."

SERVICES=("Backend:$API_BASE/api/health" "LLM:http://localhost:8080/health" "Embeddings:http://localhost:8003/health")

for service in "${SERVICES[@]}"; do
    NAME=$(echo "$service" | cut -d: -f1)
    URL=$(echo "$service" | cut -d: -f2-)
    
    if curl -s "$URL" > /dev/null 2>&1; then
        echo "✅ $NAME service is running"
    else
        echo "❌ $NAME service is not responding"
    fi
done
echo ""

# Summary
echo "📋 Fix Verification Summary"
echo "=========================="
echo "Issues to verify in VS Code:"
echo "1. 🔲 Close Issue button should work (no more 405 errors)"
echo "2. 🔲 Chat should timeout gracefully after 10 seconds"
echo "3. 🔲 Chat should show better error messages"
echo "4. 🔲 Chat should show processing indicators"
echo ""
echo "💡 To test in VS Code:"
echo "   1. Open the Samay panel"
echo "   2. Try closing an issue"
echo "   3. Send a chat message"
echo "   4. Observe loading states and error handling"

echo ""
echo "🔧 If issues persist:"
echo "   - Rebuild extension: cd samay-vscode-extension && npm run compile"
echo "   - Restart VS Code"
echo "   - Check Developer Console: Help > Toggle Developer Tools"
