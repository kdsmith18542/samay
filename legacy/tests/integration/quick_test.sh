#!/bin/bash

# Quick Integration Test for Samay Core Functionality
# Tests CLI and database operations without API server

set -e

# Colors for output
RED='\033[0;31m'
GREEN='\033[0;32m'
YELLOW='\033[1;33m'
BLUE='\033[0;34m'
NC='\033[0m'

# Test configuration
TEST_DB="quick_test_samay.sqlite"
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

# Cleanup
cleanup() {
    log_info "Cleaning up..."
    rm -f "$TEST_DB" test_*.txt test_*.json config.json
}

trap cleanup EXIT

# Test 1: Build all projects
test_builds() {
    log_info "Test 1: Building all projects..."
    
    dotnet build src/Samay.Brain/Samay.Brain.fsproj
    dotnet build src/Samay.CLI/Samay.CLI.fsproj
    dotnet build src/Samay.API/Samay.API.fsproj
    
    log_success "All projects built successfully"
}

# Test 2: CLI initialization
test_cli_init() {
    log_info "Test 2: CLI initialization..."
    
    # Create test config in current directory (where CLI expects it)
    cat > config.json << EOF
{
    "DbFilePath": "$TEST_DB",
    "ChromaDbUrl": "http://localhost:8000",
    "EmbeddingServiceUrl": "http://localhost:8001/embed",
    "LocalLlmUrl": "http://localhost:8080/v1",
    "LocalLlmApiKey": null,
    "GitLabApiUrl": "https://gitlab.com/api/v4",
    "GitLabApiToken": "",
    "DbConnectionString": "Data Source=$TEST_DB"
}
EOF
    
    # Test init command
    $CLI_PATH --init
    
    if [ -f "$TEST_DB" ]; then
        log_success "Database initialized successfully"
    else
        log_error "Database initialization failed"
        exit 1
    fi
}

# Test 3: Issue tracking workflow
test_issue_workflow() {
    log_info "Test 3: Issue tracking workflow..."
    
    # Create issue
    local output=$($CLI_PATH -ti "Quick Test Issue" "Testing issue creation" 2>&1)
    
    if echo "$output" | grep -q "Tracked issue created with ID"; then
        local issue_id=$(echo "$output" | grep -o "ISSUE-[0-9]*" | head -1)
        log_success "Issue created: $issue_id"
        echo "$issue_id" > test_issue_id.txt
        
        # Test work-on command
        local work_output=$($CLI_PATH -wo "$issue_id" 2>&1)
        if echo "$work_output" | grep -q "Plan generated"; then
            log_success "Work-on command executed"
        else
            log_error "Work-on command failed: $work_output"
            exit 1
        fi
        
        # Test execute plan
        local exec_output=$($CLI_PATH -ep "$issue_id" 2>&1)
        log_info "Execute plan output: $exec_output"
        
        # Test log solution
        local log_output=$($CLI_PATH -ls "$issue_id" 2>&1)
        if echo "$log_output" | grep -q "Solution logged"; then
            log_success "Solution logged successfully"
        else
            log_error "Solution logging failed: $log_output"
            exit 1
        fi
        
    else
        log_error "Issue creation failed: $output"
        exit 1
    fi
}

# Test 4: CLI commands
test_cli_commands() {
    log_info "Test 4: CLI commands..."
    
    # Test version
    local version_output=$($CLI_PATH version 2>&1)
    if echo "$version_output" | grep -q "Samay Agent"; then
        log_success "Version command working"
    else
        log_error "Version command failed"
        exit 1
    fi
    
    # Test chat
    local chat_output=$($CLI_PATH -ch "Hello" 2>&1)
    log_info "Chat command executed"
    
    # Test search
    local search_output=$($CLI_PATH -sr "test" 2>&1)
    log_info "Search command executed"
}

# Test 5: Database operations
test_database_operations() {
    log_info "Test 5: Database operations..."
    
    if [ -f "test_issue_id.txt" ]; then
        local issue_id=$(cat test_issue_id.txt)
        
        # Check if issue exists in database
        local db_check=$($CLI_PATH -sr "issue $issue_id" 2>&1)
        if echo "$db_check" | grep -q "$issue_id"; then
            log_success "Issue found in database"
        else
            log_error "Issue not found in database"
            exit 1
        fi
    else
        log_error "No test issue ID found"
        exit 1
    fi
}

# Main execution
main() {
    echo "=========================================="
    echo "    SAMAY QUICK INTEGRATION TESTS"
    echo "=========================================="
    echo
    
    test_builds
    test_cli_init
    test_issue_workflow
    test_cli_commands
    test_database_operations
    
    echo
    echo "=========================================="
    echo -e "${GREEN}🎉 All quick tests passed!${NC}"
    echo "=========================================="
}

main "$@" 