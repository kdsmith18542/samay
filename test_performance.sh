#!/bin/bash
# Quick Performance Test for Samay Agent
# Run this after starting the API server

echo "🧪 Samay Agent Performance Test"
echo "==============================="
echo ""

# Check if API server is running
echo "1. Checking API server status..."
if ! curl -s http://localhost:5000/health > /dev/null 2>&1; then
    echo "❌ API server not running on localhost:5000"
    echo "   Start the server first: dotnet run --project src/Samay.API"
    exit 1
fi
echo "✅ API server is running"
echo ""

# Test 1: Basic response time
echo "2. Testing basic chat response time..."
START_TIME=$(date +%s.%N)
RESPONSE=$(curl -s -X POST http://localhost:5000/api/agent/chat \
  -H "Content-Type: application/json" \
  -d '{"message": "Hello, how are you?"}')
END_TIME=$(date +%s.%N)
DURATION=$(echo "$END_TIME - $START_TIME" | bc -l)
echo "   Response time: ${DURATION}s"

# Check if response is successful
if echo "$RESPONSE" | grep -q "actions"; then
    echo "✅ Response format is correct"
else
    echo "❌ Response format issue: $RESPONSE"
fi
echo ""

# Test 2: Cache performance test
echo "3. Testing response caching..."
MESSAGE="What are the current issues in the project?"

# First request
START_TIME=$(date +%s.%N)
curl -s -X POST http://localhost:5000/api/agent/chat \
  -H "Content-Type: application/json" \
  -d "{\"message\": \"$MESSAGE\"}" > /dev/null
END_TIME=$(date +%s.%N)
FIRST_DURATION=$(echo "$END_TIME - $START_TIME" | bc -l)

# Wait a moment
sleep 1

# Second request (should be cached)
START_TIME=$(date +%s.%N)
curl -s -X POST http://localhost:5000/api/agent/chat \
  -H "Content-Type: application/json" \
  -d "{\"message\": \"$MESSAGE\"}" > /dev/null
END_TIME=$(date +%s.%N)
SECOND_DURATION=$(echo "$END_TIME - $START_TIME" | bc -l)

echo "   First request: ${FIRST_DURATION}s"
echo "   Cached request: ${SECOND_DURATION}s"

# Check if second request is faster (cache hit)
if (( $(echo "$SECOND_DURATION < $FIRST_DURATION" | bc -l) )); then
    echo "✅ Caching is working (2nd request faster)"
else
    echo "⚠️  Caching may not be working (2nd request not faster)"
fi
echo ""

# Test 3: Tool command performance
echo "4. Testing tool command performance..."
START_TIME=$(date +%s.%N)
TOOL_RESPONSE=$(curl -s -X POST http://localhost:5000/api/agent/chat \
  -H "Content-Type: application/json" \
  -d '{"message": "/search authentication"}')
END_TIME=$(date +%s.%N)
TOOL_DURATION=$(echo "$END_TIME - $START_TIME" | bc -l)
echo "   Tool command time: ${TOOL_DURATION}s"

if echo "$TOOL_RESPONSE" | grep -q "actions"; then
    echo "✅ Tool command executed successfully"
else
    echo "❌ Tool command failed: $TOOL_RESPONSE"
fi
echo ""

# Test 4: Long message handling (context truncation)
echo "5. Testing context truncation with long message..."
LONG_MESSAGE="Please explain in great detail every aspect of this project including all files, functions, classes, methods, variables, configurations, dependencies, architecture, design patterns, algorithms, data structures, performance characteristics, security considerations, testing strategies, deployment procedures, maintenance requirements, documentation standards, coding conventions, best practices, optimization techniques, scalability factors, error handling approaches, logging mechanisms, monitoring solutions, backup strategies, disaster recovery plans, compliance requirements, integration points, API specifications, database schemas, user interface components, and future enhancement possibilities."

START_TIME=$(date +%s.%N)
LONG_RESPONSE=$(curl -s -X POST http://localhost:5000/api/agent/chat \
  -H "Content-Type: application/json" \
  -d "{\"message\": \"$LONG_MESSAGE\"}")
END_TIME=$(date +%s.%N)
LONG_DURATION=$(echo "$END_TIME - $START_TIME" | bc -l)
echo "   Long message response time: ${LONG_DURATION}s"

if echo "$LONG_RESPONSE" | grep -q "actions"; then
    echo "✅ Long message handled correctly"
else
    echo "❌ Long message handling failed"
fi
echo ""

# Performance Summary
echo "📊 Performance Summary"
echo "======================"
echo "Basic chat response: ${DURATION}s"
echo "First request: ${FIRST_DURATION}s"
echo "Cached request: ${SECOND_DURATION}s"
echo "Tool command: ${TOOL_DURATION}s"
echo "Long message: ${LONG_DURATION}s"
echo ""

# Check if all tests pass performance targets
ALL_GOOD=true

if (( $(echo "$DURATION > 8" | bc -l) )); then
    echo "❌ Basic response too slow (>${DURATION}s, target: <8s)"
    ALL_GOOD=false
fi

if (( $(echo "$FIRST_DURATION > 10" | bc -l) )); then
    echo "❌ First request too slow (>${FIRST_DURATION}s, target: <10s)"
    ALL_GOOD=false
fi

if (( $(echo "$SECOND_DURATION > 2" | bc -l) )); then
    echo "❌ Cached request too slow (>${SECOND_DURATION}s, target: <2s)"
    ALL_GOOD=false
fi

if (( $(echo "$LONG_DURATION > 10" | bc -l) )); then
    echo "❌ Long message too slow (>${LONG_DURATION}s, target: <10s)"
    ALL_GOOD=false
fi

if $ALL_GOOD; then
    echo "🎉 All performance tests PASSED!"
    echo "   Your optimizations are working correctly."
else
    echo "⚠️  Some performance targets not met."
    echo "   Check the logs for potential issues."
fi

echo ""
echo "💡 Tips:"
echo "   - Check server logs: journalctl -u samay-api -f"
echo "   - Monitor resources: htop"
echo "   - Test database: sqlite3 samay_brain.sqlite"
echo "   - Verify LLM server: curl http://localhost:8080/health"
