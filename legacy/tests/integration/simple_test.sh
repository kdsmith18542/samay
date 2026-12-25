#!/bin/bash

# Simple Integration Test for Samay Core Functionality
# Uses default configuration and tests basic CLI operations

set -e

# Colors for output
RED='\033[0;31m'
GREEN='\033[0;32m'
YELLOW='\033[1;33m'
BLUE='\033[0;34m'
NC='\033[0m'

CLI_PATH="./src/Samay.CLI/bin/Debug/net8.0/samay"

log_info() {
    echo -e "${BLUE}[INFO]${NC} $1"
}

log_success() {
    echo -e "${GREEN}[SUCCESS]${NC} $1"
}

log_error() {
    echo -e "${RED}[ERROR]${NC} $1"
}

# Test 1: Build verification
test_builds() {
    log_info "Test 1: Verifying builds..."
    
    if [ -f "$CLI_PATH" ]; then
        log_success "CLI executable found"
    else
        log_error "CLI executable not found at $CLI_PATH"
        exit 1
    fi
}

# Test 2: CLI version
test_cli_version() {
    log_info "Test 2: CLI version command..."
    
    local output=$($CLI_PATH --version 2>&1)
    if echo "$output" | grep -q "Samay Agent"; then
        log_success "Version command working: $output"
    else
        log_error "Version command failed: $output"
        exit 1
    fi
}

# Test 3: CLI help
test_cli_help() {
    log_info "Test 3: CLI help command..."
    
    local output=$($CLI_PATH --help 2>&1)
    if echo "$output" | grep -q "USAGE:"; then
        log_success "Help command working"
    else
        log_error "Help command failed"
        exit 1
    fi
}

# Test 4: Issue tracking (basic)
test_issue_tracking() {
    log_info "Test 4: Issue tracking..."
    
    # Create issue
    local output=$($CLI_PATH -ti "Simple Test Issue" "Testing basic issue creation" 2>&1)
    
    if echo "$output" | grep -q "Tracked issue created with ID"; then
        local issue_id=$(echo "$output" | grep -o "ISSUE-[0-9]*" | head -1)
        log_success "Issue created successfully: $issue_id"
        
        # Store issue ID for later tests
        echo "$issue_id" > test_issue_id.txt
        
        # Test work-on command (may fail without LLM, but should not crash)
        local work_output=$($CLI_PATH -wo "$issue_id" 2>&1)
        log_info "Work-on command executed (output: $work_output)"
        
        # Test execute plan (may fail without plan, but should not crash)
        local exec_output=$($CLI_PATH -ep "$issue_id" 2>&1)
        log_info "Execute plan command executed (output: $exec_output)"
        
        # Test log solution (may fail without solution, but should not crash)
        local log_output=$($CLI_PATH -ls "$issue_id" 2>&1)
        log_info "Log solution command executed (output: $log_output)"
        
    else
        log_error "Issue creation failed: $output"
        exit 1
    fi
}

# Test 5: CLI commands (basic)
test_cli_commands() {
    log_info "Test 5: Basic CLI commands..."
    
    # Test chat (should not crash)
    local chat_output=$($CLI_PATH -ch "Hello" 2>&1)
    log_info "Chat command executed"
    
    # Test search (should not crash)
    local search_output=$($CLI_PATH -sr "test" 2>&1)
    log_info "Search command executed"
    
    # Test scan (should not crash)
    echo "// TODO: Add more tests" > test_todo.txt
    local scan_output=$($CLI_PATH -sc "test_todo.txt" 2>&1)
    log_info "Scan command executed"
    
    # Clean up test file
    rm -f test_todo.txt
}

# Test 6: Tool commands (basic)
test_tool_commands() {
    log_info "Test 6: Tool commands..."
    
    # Test tool call (should not crash)
    local tool_output=$($CLI_PATH -tc "echo" "test" 2>&1)
    log_info "Tool call command executed"
}

# Main execution
main() {
    echo "=========================================="
    echo "    SAMAY SIMPLE INTEGRATION TESTS"
    echo "=========================================="
    echo
    
    test_builds
    test_cli_version
    test_cli_help
    test_issue_tracking
    test_cli_commands
    test_tool_commands
    
    echo
    echo "=========================================="
    echo -e "${GREEN}🎉 All simple tests completed!${NC}"
    echo "=========================================="
    echo
    echo "Note: Some commands may show errors due to missing LLM services,"
    echo "but the CLI should not crash and should handle errors gracefully."
}

# Cleanup
cleanup() {
    rm -f test_issue_id.txt test_*.txt
}

trap cleanup EXIT
main "$@" 