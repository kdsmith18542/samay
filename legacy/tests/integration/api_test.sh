#!/bin/bash

# API Integration Test for Samay
# Tests API endpoints and server functionality

set -e

# Colors for output
RED='\033[0;31m'
GREEN='\033[0;32m'
YELLOW='\033[1;33m'
BLUE='\033[0;34m'
NC='\033[0m'

API_BASE_URL="http://localhost:5001"
API_PID=""

log_info() {
    echo -e "${BLUE}[INFO]${NC} $1"
}

log_success() {
    echo -e "${GREEN}[SUCCESS]${NC} $1"
}

log_error() {
    echo -e "${RED}[ERROR]${NC} $1"
}

# Cleanup function
cleanup() {
    log_info "Cleaning up API test environment..."
    
    # Stop API if running
    if [ ! -z "$API_PID" ]; then
        kill $API_PID 2>/dev/null || true
        log_info "Stopped API server (PID: $API_PID)"
    fi
    
    # Remove test files
    rm -f api_test_*.json
    
    log_info "API test cleanup completed"
}

trap cleanup EXIT

# Test 1: Start API server
test_api_startup() {
    log_info "Test 1: Starting API server..."
    
    # Start API server in background
    cd src/Samay.API
    dotnet run --urls "http://localhost:5001" > api.log 2>&1 &
    API_PID=$!
    cd ../..
    
    # Wait for API to start
    local max_attempts=30
    local attempt=0
    
    while [ $attempt -lt $max_attempts ]; do
        if curl -s "$API_BASE_URL/health" > /dev/null 2>&1; then
            log_success "API server started successfully (PID: $API_PID)"
            return 0
        fi
        
        sleep 1
        attempt=$((attempt + 1))
    done
    
    log_error "API server failed to start"
    return 1
}

# Test 2: Health endpoint
test_health_endpoint() {
    log_info "Test 2: Testing health endpoint..."
    
    local response=$(curl -s "$API_BASE_URL/health" 2>&1)
    if [ $? -eq 0 ]; then
        log_success "Health endpoint responding"
    else
        log_error "Health endpoint failed: $response"
        return 1
    fi
}

# Test 3: Issues endpoint (GET)
test_get_issues() {
    log_info "Test 3: Testing GET /api/issues..."
    
    local response=$(curl -s "$API_BASE_URL/api/issues" 2>&1)
    if echo "$response" | grep -q "issues"; then
        log_success "GET /api/issues endpoint working"
        echo "$response" > api_test_get_issues.json
    else
        log_error "GET /api/issues endpoint failed: $response"
        return 1
    fi
}

# Test 4: Issues endpoint (POST)
test_create_issue() {
    log_info "Test 4: Testing POST /api/issues..."
    
    local new_issue_data='{"title":"API Test Issue","description":"Created via API integration test"}'
    local response=$(curl -s -X POST "$API_BASE_URL/api/issues" \
        -H "Content-Type: application/json" \
        -d "$new_issue_data" 2>&1)
    
    if echo "$response" | grep -q "id"; then
        local issue_id=$(echo "$response" | grep -o '"id":"[^"]*"' | cut -d'"' -f4)
        log_success "POST /api/issues endpoint working, created issue: $issue_id"
        echo "$issue_id" > api_test_issue_id.txt
        echo "$response" > api_test_create_issue.json
    else
        log_error "POST /api/issues endpoint failed: $response"
        return 1
    fi
}

# Test 5: Get specific issue
test_get_issue() {
    log_info "Test 5: Testing GET /api/issues/{id}..."
    
    if [ ! -f "api_test_issue_id.txt" ]; then
        log_error "No test issue ID found"
        return 1
    fi
    
    local issue_id=$(cat api_test_issue_id.txt)
    local response=$(curl -s "$API_BASE_URL/api/issues/$issue_id" 2>&1)
    
    if echo "$response" | grep -q "id"; then
        log_success "GET /api/issues/{id} endpoint working"
        echo "$response" > api_test_get_issue.json
    else
        log_error "GET /api/issues/{id} endpoint failed: $response"
        return 1
    fi
}

# Test 6: Update issue
test_update_issue() {
    log_info "Test 6: Testing PUT /api/issues/{id}..."
    
    if [ ! -f "api_test_issue_id.txt" ]; then
        log_error "No test issue ID found"
        return 1
    fi
    
    local issue_id=$(cat api_test_issue_id.txt)
    local update_data='{"status":"in-progress"}'
    local response=$(curl -s -X PUT "$API_BASE_URL/api/issues/$issue_id" \
        -H "Content-Type: application/json" \
        -d "$update_data" 2>&1)
    
    if echo "$response" | grep -q "success"; then
        log_success "PUT /api/issues/{id} endpoint working"
        echo "$response" > api_test_update_issue.json
    else
        log_error "PUT /api/issues/{id} endpoint failed: $response"
        return 1
    fi
}

# Test 7: API response validation
test_api_validation() {
    log_info "Test 7: Validating API responses..."
    
    # Check if all test files were created
    local test_files=("api_test_get_issues.json" "api_test_create_issue.json" "api_test_get_issue.json" "api_test_update_issue.json")
    
    for file in "${test_files[@]}"; do
        if [ -f "$file" ]; then
            log_success "Test file created: $file"
        else
            log_error "Test file missing: $file"
            return 1
        fi
    done
    
    # Validate JSON structure
    for file in "${test_files[@]}"; do
        if python3 -m json.tool "$file" > /dev/null 2>&1; then
            log_success "Valid JSON in: $file"
        else
            log_error "Invalid JSON in: $file"
            return 1
        fi
    done
}

# Main execution
main() {
    echo "=========================================="
    echo "    SAMAY API INTEGRATION TESTS"
    echo "=========================================="
    echo
    
    test_api_startup
    test_health_endpoint
    test_get_issues
    test_create_issue
    test_get_issue
    test_update_issue
    test_api_validation
    
    echo
    echo "=========================================="
    echo -e "${GREEN}🎉 All API integration tests passed!${NC}"
    echo "=========================================="
    echo
    echo "API server is running on $API_BASE_URL"
    echo "Test files created in current directory"
}

main "$@" 