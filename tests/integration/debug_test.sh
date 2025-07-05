#!/bin/bash

# Debug Test for Samay Issue Creation/Retrieval
# Isolates the issue with database operations

set -e

# Colors for output
RED='\033[0;31m'
GREEN='\033[0;32m'
YELLOW='\033[1;33m'
BLUE='\033[0;34m'
NC='\033[0m'

log_info() {
    echo -e "${BLUE}[INFO]${NC} $1"
}

log_success() {
    echo -e "${GREEN}[SUCCESS]${NC} $1"
}

log_error() {
    echo -e "${RED}[ERROR]${NC} $1"
}

log_debug() {
    echo -e "${YELLOW}[DEBUG]${NC} $1"
}

# Test 1: Create issue via CLI
test_cli_issue_creation() {
    log_info "Test 1: Creating issue via CLI..."
    
    local cli_output=$(./src/Samay.CLI/bin/Debug/net8.0/samay -ti "Debug Test Issue" "This is a debug test issue" 2>&1)
    
    if echo "$cli_output" | grep -q "ISSUE-"; then
        local issue_id=$(echo "$cli_output" | grep -o "ISSUE-[0-9]*")
        log_success "CLI created issue: $issue_id"
        echo "$issue_id" > debug_issue_id.txt
        echo "$cli_output" > debug_cli_output.txt
    else
        log_error "CLI failed to create issue: $cli_output"
        return 1
    fi
}

# Test 2: Check database for CLI issue
test_database_cli_issue() {
    log_info "Test 2: Checking database for CLI-created issue..."
    
    if [ ! -f "debug_issue_id.txt" ]; then
        log_error "No CLI issue ID found"
        return 1
    fi
    
    local issue_id=$(cat debug_issue_id.txt)
    local db_result=$(sqlite3 samay_brain.sqlite "SELECT Id, Title, Description FROM TrackedIssues WHERE Id = '$issue_id';")
    
    if [ -z "$db_result" ]; then
        log_error "CLI issue not found in database: $issue_id"
        return 1
    else
        log_success "CLI issue found in database: $db_result"
        echo "$db_result" > debug_db_cli_issue.txt
    fi
}

# Test 3: Create issue via API
test_api_issue_creation() {
    log_info "Test 3: Creating issue via API..."
    
    # Start API server
    cd src/Samay.API
    dotnet run --urls "http://localhost:5000" > api_debug.log 2>&1 &
    local api_pid=$!
    cd ../..
    
    # Wait for API to start
    sleep 5
    
    # Create issue via API
    local api_response=$(curl -s -X POST "http://localhost:5000/api/issues" \
        -H "Content-Type: application/json" \
        -d '{"title":"API Debug Test Issue","description":"Created via API debug test"}')
    
    if echo "$api_response" | grep -q "id"; then
        local api_issue_id=$(echo "$api_response" | grep -o '"id":"[^"]*"' | cut -d'"' -f4)
        log_success "API created issue: $api_issue_id"
        echo "$api_issue_id" > debug_api_issue_id.txt
        echo "$api_response" > debug_api_output.txt
    else
        log_error "API failed to create issue: $api_response"
        kill $api_pid 2>/dev/null || true
        return 1
    fi
    
    # Stop API
    kill $api_pid 2>/dev/null || true
}

# Test 4: Check database for API issue
test_database_api_issue() {
    log_info "Test 4: Checking database for API-created issue..."
    
    if [ ! -f "debug_api_issue_id.txt" ]; then
        log_error "No API issue ID found"
        return 1
    fi
    
    local issue_id=$(cat debug_api_issue_id.txt)
    local db_result=$(sqlite3 samay_brain.sqlite "SELECT Id, Title, Description FROM TrackedIssues WHERE Id = '$issue_id';")
    
    if [ -z "$db_result" ]; then
        log_error "API issue not found in database: $issue_id"
        return 1
    else
        log_success "API issue found in database: $db_result"
        echo "$db_result" > debug_db_api_issue.txt
    fi
}

# Test 5: Show all issues in database
test_show_all_issues() {
    log_info "Test 5: Showing all issues in database..."
    
    local all_issues=$(sqlite3 samay_brain.sqlite "SELECT Id, Title, Description FROM TrackedIssues;")
    
    if [ -z "$all_issues" ]; then
        log_error "No issues found in database"
    else
        log_success "All issues in database:"
        echo "$all_issues" | while IFS='|' read -r id title desc; do
            echo "  ID: $id"
            echo "  Title: $title"
            echo "  Description: $desc"
            echo "  ---"
        done
        echo "$all_issues" > debug_all_issues.txt
    fi
}

# Test 6: Test CLI work-on command
test_cli_work_on() {
    log_info "Test 6: Testing CLI work-on command..."
    
    if [ ! -f "debug_issue_id.txt" ]; then
        log_error "No CLI issue ID found for work-on test"
        return 1
    fi
    
    local issue_id=$(cat debug_issue_id.txt)
    local work_on_output=$(./src/Samay.CLI/bin/Debug/net8.0/samay -wo "$issue_id" 2>&1)
    
    if echo "$work_on_output" | grep -q "Working on issue"; then
        log_success "CLI work-on command working: $issue_id"
        echo "$work_on_output" > debug_work_on_output.txt
    else
        log_error "CLI work-on command failed: $work_on_output"
        return 1
    fi
}

# Main execution
main() {
    echo "=========================================="
    echo "    SAMAY DEBUG INTEGRATION TESTS"
    echo "=========================================="
    echo
    
    test_cli_issue_creation
    test_database_cli_issue
    test_api_issue_creation
    test_database_api_issue
    test_show_all_issues
    test_cli_work_on
    
    echo
    echo "=========================================="
    echo -e "${GREEN}🎉 Debug tests completed!${NC}"
    echo "=========================================="
    echo
    echo "Debug files created:"
    ls -la debug_*.txt debug_*.log 2>/dev/null || echo "No debug files found"
}

main "$@" 