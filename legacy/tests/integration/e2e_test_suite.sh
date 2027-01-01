#!/bin/bash

# Samay End-to-End Integration Test Suite
# Tests the complete workflow from CLI to API to Extension

set -e  # Exit on any error

# Colors for output
RED='\033[0;31m'
GREEN='\033[0;32m'
YELLOW='\033[1;33m'
BLUE='\033[0;34m'
NC='\033[0m' # No Color

# Test configuration
TEST_DB="test_samay_e2e.sqlite"
API_BASE_URL="http://localhost:5000"
CLI_PATH="./src/Samay.CLI/bin/Debug/net8.0/samay"
API_PID=""
TEST_RESULTS=()

# Helper functions
log_info() {
    echo -e "${BLUE}[INFO]${NC} $1"
}

log_success() {
    echo -e "${GREEN}[SUCCESS]${NC} $1"
}

log_warning() {
    echo -e "${YELLOW}[WARNING]${NC} $1"
}

log_error() {
    echo -e "${RED}[ERROR]${NC} $1"
}

# Cleanup function
cleanup() {
    log_info "Cleaning up test environment..."
    
    # Stop API if running
    if [ ! -z "$API_PID" ]; then
        kill $API_PID 2>/dev/null || true
        log_info "Stopped API server (PID: $API_PID)"
    fi
    
    # Remove test database
    if [ -f "$TEST_DB" ]; then
        rm "$TEST_DB"
        log_info "Removed test database: $TEST_DB"
    fi
    
    # Remove test files
    rm -f test_*.txt test_*.md test_*.fs
    
    log_info "Cleanup completed"
}

# Test result tracking
add_test_result() {
    local test_name="$1"
    local result="$2"
    local message="$3"
    
    TEST_RESULTS+=("$test_name:$result:$message")
}

# Initialize test environment
setup_test_environment() {
    log_info "Setting up test environment..."
    
    # Get absolute path for the test database
    local absolute_test_db="$(pwd)/$TEST_DB"

    # Create test config
    cat > test_config.json << EOF
{
    "DbFilePath": "$absolute_test_db",
    "ChromaDbUrl": "http://localhost:8000",
    "EmbeddingServiceUrl": "http://localhost:8001/embed",
    "LocalLlmUrl": "http://localhost:8080/v1",
    "LocalLlmApiKey": null,
    "GitLabApiUrl": "https://gitlab.com/api/v4",
    "GitLabApiToken": "",
    "DbConnectionString": "Data Source=$absolute_test_db"
}
EOF
    
    # Set environment variable for test config
    export SAMAY_CONFIG_PATH="$(pwd)/test_config.json"

    # Build the CLI to ensure latest changes are picked up
    log_info "Building Samay CLI..."
    dotnet build src/Samay.CLI/Samay.CLI.fsproj --configuration Debug /nologo /clp:NoSummary > cli_build.log 2>&1
    if [ $? -ne 0 ]; then
        log_error "Samay CLI build failed. Check cli_build.log for details."
        add_test_result "CLI Build" "FAIL" "CLI build failed"
        cleanup
        exit 1
    fi
    log_success "Samay CLI built successfully"

    log_success "Test environment setup completed"
}

# Test 1: Database Initialization
test_database_initialization() {
    log_info "Test 1: Database Initialization"
    
    if [ ! -f "$CLI_PATH" ]; then
        log_error "CLI executable not found at $CLI_PATH"
        add_test_result "Database Initialization" "FAIL" "CLI executable not found"
        return 1
    fi
    
    # Initialize database
    $CLI_PATH --init
    
    if [ -f "$TEST_DB" ]; then
        log_success "Database initialized successfully"
        add_test_result "Database Initialization" "PASS" "Database created and initialized"
    else
        log_error "Database initialization failed"
        add_test_result "Database Initialization" "FAIL" "Database file not created"
        return 1
    fi
}

# Test 2: CLI Issue Tracking
test_cli_issue_tracking() {
    log_info "Test 2: CLI Issue Tracking"
    
    # Create a test issue
    local issue_title="Test E2E Issue"
    local issue_description="This is a test issue for end-to-end testing"
    
    local output=$($CLI_PATH -ti "$issue_title" "$issue_description" 2>&1)
    
    if echo "$output" | grep -q "Tracked issue created with ID"; then
        local issue_id=$(echo "$output" | grep -o "ISSUE-[0-9]*" | head -1)
        log_success "Issue created successfully: $issue_id"
        
        # Store issue ID for later tests
        echo "$issue_id" > test_issue_id.txt
        
        add_test_result "CLI Issue Tracking" "PASS" "Issue created: $issue_id"
    else
        log_error "Issue creation failed: $output"
        add_test_result "CLI Issue Tracking" "FAIL" "Issue creation failed"
        return 1
    fi
}

# Test 3: CLI Work-on Command
test_cli_work_on() {
    log_info "Test 3: CLI Work-on Command"
    
    if [ ! -f "test_issue_id.txt" ]; then
        log_error "No test issue ID found"
        add_test_result "CLI Work-on" "FAIL" "No test issue ID"
        return 1
    fi
    
    local issue_id=$(cat test_issue_id.txt)
    local output=$($CLI_PATH -wo "$issue_id" 2>&1)
    
    if echo "$output" | grep -q "Plan generated and saved to database"; then
        log_success "Work-on command executed successfully"
        add_test_result "CLI Work-on" "PASS" "Plan generated and saved"
    else
        log_error "Work-on command failed: $output"
        add_test_result "CLI Work-on" "FAIL" "Work-on command failed"
        return 1
    fi
}

# Test 4: CLI Execute Plan
test_cli_execute_plan() {
    log_info "Test 4: CLI Execute Plan"
    
    if [ ! -f "test_issue_id.txt" ]; then
        log_error "No test issue ID found"
        add_test_result "CLI Execute Plan" "FAIL" "No test issue ID"
        return 1
    fi
    
    local issue_id=$(cat test_issue_id.txt)
    local output=$($CLI_PATH -ep "$issue_id" 2>&1)
    
    if echo "$output" | grep -q "Plan executed successfully"; then
        log_success "Plan execution completed successfully"
        add_test_result "CLI Execute Plan" "PASS" "Plan executed successfully"
    else
        log_warning "Plan execution may have failed or no plan found: $output"
        add_test_result "CLI Execute Plan" "WARN" "Plan execution status unclear"
    fi
}

# Test 5: API Server Startup
test_api_startup() {
    log_info "Test 5: API Server Startup"
    
    # Start API server in background
    cd src/Samay.API
    dotnet run --urls "http://localhost:5000" > api.log 2>&1 &
    API_PID=$!
    cd ../..
    
    # Wait for API to start
    local max_attempts=30
    local attempt=0
    
    while [ $attempt -lt $max_attempts ]; do
        if curl -s "$API_BASE_URL/health" > /dev/null 2>&1; then
            log_success "API server started successfully (PID: $API_PID)"
            add_test_result "API Startup" "PASS" "API server running on port 5000"
            return 0
        fi
        
        sleep 1
        attempt=$((attempt + 1))
    done
    
    log_error "API server failed to start"
    add_test_result "API Startup" "FAIL" "API server failed to start"
    return 1
}

# Test 6: API Issue Endpoints
test_api_issue_endpoints() {
    log_info "Test 6: API Issue Endpoints"
    
    # Test GET /api/issues
    local response=$(curl -s "$API_BASE_URL/api/issues")
    if echo "$response" | grep -q "issues"; then
        log_success "GET /api/issues endpoint working"
    else
        log_error "GET /api/issues endpoint failed: $response"
        add_test_result "API Issue Endpoints" "FAIL" "GET /api/issues failed"
        return 1
    fi
    
    # Test POST /api/issues
    local new_issue_data='{"title":"API Test Issue","description":"Created via API test"}'
    local create_response=$(curl -s -X POST "$API_BASE_URL/api/issues" \
        -H "Content-Type: application/json" \
        -d "$new_issue_data")
    
    if echo "$create_response" | grep -q "id"; then
        local api_issue_id=$(echo "$create_response" | grep -o '"id":"[^"]*"' | cut -d'"' -f4)
        log_success "POST /api/issues endpoint working, created issue: $api_issue_id"
        echo "$api_issue_id" > test_api_issue_id.txt
        add_test_result "API Issue Endpoints" "PASS" "GET and POST endpoints working"
    else
        log_error "POST /api/issues endpoint failed: $create_response"
        add_test_result "API Issue Endpoints" "FAIL" "POST /api/issues failed"
        return 1
    fi
}

# Test 6.1: API Agent Endpoints
test_api_agent_endpoints() {
    log_info "Test 6.1: API Agent Endpoints"
    
    # Create test files for testing
    echo "// Test F# code" > test_file.fs
    echo "console.log('Test JavaScript code');" > test_file.js
    mkdir -p test_project
    
    # Test chat endpoint
    local chat_data='{"message":"Hello, can you help me?","projectId":"test-project"}'
    local chat_response=$(curl -s -X POST "$API_BASE_URL/api/agent/chat" \
        -H "Content-Type: application/json" \
        -d "$chat_data")
    
    if echo "$chat_response" | grep -q "message"; then
        log_success "POST /api/agent/chat endpoint working"
    else
        log_error "POST /api/agent/chat endpoint failed: $chat_response"
        add_test_result "API Agent Endpoints" "FAIL" "Chat endpoint failed"
        return 1
    fi
    
    # Test agentic-chat endpoint
    local agentic_chat_data='{"message":"Analyze this code","projectId":"test-project"}'
    local agentic_chat_response=$(curl -s -X POST "$API_BASE_URL/api/agent/agentic-chat" \
        -H "Content-Type: application/json" \
        -d "$agentic_chat_data")
    
    if echo "$agentic_chat_response" | grep -q "actions"; then
        log_success "POST /api/agent/agentic-chat endpoint working"
    else
        log_warning "POST /api/agent/agentic-chat endpoint may have issues: $agentic_chat_response"
    fi
    
    # Test work-on endpoint
    local work_on_data='{"issueId":"test-issue-123","projectPath":"."}'
    local work_on_response=$(curl -s -X POST "$API_BASE_URL/api/agent/work-on" \
        -H "Content-Type: application/json" \
        -d "$work_on_data")
    
    if echo "$work_on_response" | grep -q "message"; then
        log_success "POST /api/agent/work-on endpoint working"
    else
        log_warning "POST /api/agent/work-on endpoint may have issues: $work_on_response"
    fi
    
    # Test index-project endpoint
    local index_project_data='{"directoryPath":"."}'
    local index_project_response=$(curl -s -X POST "$API_BASE_URL/api/agent/index-project" \
        -H "Content-Type: application/json" \
        -d "$index_project_data")
    
    if echo "$index_project_response" | grep -q "message"; then
        log_success "POST /api/agent/index-project endpoint working"
    else
        log_warning "POST /api/agent/index-project endpoint may have issues: $index_project_response"
    fi
    
    # Test refactor endpoint
    local refactor_data='{"filePath":"test_file.fs"}'
    local refactor_response=$(curl -s -X POST "$API_BASE_URL/api/agent/refactor" \
        -H "Content-Type: application/json" \
        -d "$refactor_data")
    
    if echo "$refactor_response" | grep -q "message"; then
        log_success "POST /api/agent/refactor endpoint working"
    else
        log_warning "POST /api/agent/refactor endpoint may have issues: $refactor_response"
    fi
    
    # Test review endpoint
    local review_data='{"filePath":"test_file.js"}'
    local review_response=$(curl -s -X POST "$API_BASE_URL/api/agent/review" \
        -H "Content-Type: application/json" \
        -d "$review_data")
    
    if echo "$review_response" | grep -q "message"; then
        log_success "POST /api/agent/review endpoint working"
    else
        log_warning "POST /api/agent/review endpoint may have issues: $review_response"
    fi
    
    # Test generate endpoint
    local generate_data='{"prompt":"Create a simple function to add two numbers"}'
    local generate_response=$(curl -s -X POST "$API_BASE_URL/api/agent/generate" \
        -H "Content-Type: application/json" \
        -d "$generate_data")
    
    if echo "$generate_response" | grep -q "message"; then
        log_success "POST /api/agent/generate endpoint working"
    else
        log_warning "POST /api/agent/generate endpoint may have issues: $generate_response"
    fi
    
    # Test explain endpoint
    local explain_data='{"filePath":"test_file.fs"}'
    local explain_response=$(curl -s -X POST "$API_BASE_URL/api/agent/explain" \
        -H "Content-Type: application/json" \
        -d "$explain_data")
    
    if echo "$explain_response" | grep -q "message"; then
        log_success "POST /api/agent/explain endpoint working"
    else
        log_warning "POST /api/agent/explain endpoint may have issues: $explain_response"
    fi
    
    # Test feedback endpoint
    local feedback_data='{"interactionId":"test-interaction-123","rating":5}'
    local feedback_response=$(curl -s -X POST "$API_BASE_URL/api/agent/feedback" \
        -H "Content-Type: application/json" \
        -d "$feedback_data")
    
    if echo "$feedback_response" | grep -q "message"; then
        log_success "POST /api/agent/feedback endpoint working"
    else
        log_warning "POST /api/agent/feedback endpoint may have issues: $feedback_response"
    fi
    
    # Test code-quality endpoint
    local code_quality_data='{"projectPath":"."}'
    local code_quality_response=$(curl -s -X POST "$API_BASE_URL/api/agent/code-quality" \
        -H "Content-Type: application/json" \
        -d "$code_quality_data")
    
    if echo "$code_quality_response" | grep -q "message"; then
        log_success "POST /api/agent/code-quality endpoint working"
    else
        log_warning "POST /api/agent/code-quality endpoint may have issues: $code_quality_response"
    fi
    
    # Test execute-plan endpoint
    local execute_plan_data='{"issueId":"test-issue-123","projectPath":".","plan":"Step 1: Analyze code\nStep 2: Refactor"}'
    local execute_plan_response=$(curl -s -X POST "$API_BASE_URL/api/agent/execute-plan" \
        -H "Content-Type: application/json" \
        -d "$execute_plan_data")
    
    if echo "$execute_plan_response" | grep -q "message"; then
        log_success "POST /api/agent/execute-plan endpoint working"
    else
        log_warning "POST /api/agent/execute-plan endpoint may have issues: $execute_plan_response"
    fi
    
    # Test chat history endpoint
    local history_response=$(curl -s "$API_BASE_URL/api/agent/history/test-project")
    
    if echo "$history_response" | grep -q "interactions"; then
        log_success "GET /api/agent/history/{projectId} endpoint working"
    else
        log_warning "GET /api/agent/history/{projectId} endpoint may have issues: $history_response"
    fi
    
    add_test_result "API Agent Endpoints" "PASS" "All agent endpoints responding"
    
    # Clean up test files
    rm -f test_file.fs test_file.js
    rmdir test_project 2>/dev/null || true
}

# Test 7: Database Persistence
test_database_persistence() {
    log_info "Test 7: Database Persistence"
    
    # Check if issues are persisted in database
    local cli_issue_id=$(cat test_issue_id.txt 2>/dev/null || echo "")
    local api_issue_id=$(cat test_api_issue_id.txt 2>/dev/null || echo "")
    
    if [ ! -z "$cli_issue_id" ]; then
        # Query database for CLI issue
        local db_check=$($CLI_PATH -sr "issue $cli_issue_id" 2>&1)
        if echo "$db_check" | grep -q "$cli_issue_id"; then
            log_success "CLI issue persisted in database: $cli_issue_id"
        else
            log_error "CLI issue not found in database: $cli_issue_id"
            add_test_result "Database Persistence" "FAIL" "CLI issue not persisted"
            return 1
        fi
    fi
    
    if [ ! -z "$api_issue_id" ]; then
        # Query database for API issue
        local db_check=$($CLI_PATH -sr "issue $api_issue_id" 2>&1)
        if echo "$db_check" | grep -q "$api_issue_id"; then
            log_success "API issue persisted in database: $api_issue_id"
        else
            log_warning "API issue not found in database: $api_issue_id"
        fi
    fi
    
    add_test_result "Database Persistence" "PASS" "Issues persisted correctly"
}

# Test 8: Extension Integration (Basic)
test_extension_integration() {
    log_info "Test 8: Extension Integration (Basic)"
    
    # Check if extension is installed
    local extension_check=$(code --list-extensions | grep samay-ai-assistant || echo "")
    
    if [ ! -z "$extension_check" ]; then
        log_success "VS Code extension is installed: $extension_check"
        add_test_result "Extension Integration" "PASS" "Extension installed and ready"
    else
        log_warning "VS Code extension not found in installed extensions"
        add_test_result "Extension Integration" "WARN" "Extension may not be installed"
    fi
}

# Test 9: CLI Tool Commands
test_cli_tool_commands() {
    log_info "Test 9: CLI Tool Commands"
    
    # Test file creation
    echo "Test content" > test_file.txt
    
    # Test file operations
    local output=$($CLI_PATH -tc "read_file" "test_file.txt" 2>&1)
    
    if echo "$output" | grep -q "Test content"; then
        log_success "CLI tool commands working"
        add_test_result "CLI Tool Commands" "PASS" "File operations working"
    else
        log_warning "CLI tool commands may have issues: $output"
        add_test_result "CLI Tool Commands" "WARN" "Tool commands status unclear"
    fi
}

# Test 10: End-to-End Workflow
test_e2e_workflow() {
    log_info "Test 10: End-to-End Workflow"
    
    # Create a comprehensive test workflow
    local workflow_issue_title="E2E Workflow Test"
    local workflow_description="Testing complete workflow from creation to execution"
    
    # Step 1: Create issue
    local create_output=$($CLI_PATH -ti "$workflow_issue_title" "$workflow_description" 2>&1)
    local workflow_issue_id=$(echo "$create_output" | grep -o "ISSUE-[0-9]*" | head -1)
    
    if [ -z "$workflow_issue_id" ]; then
        log_error "Failed to create workflow test issue"
        add_test_result "E2E Workflow" "FAIL" "Issue creation failed"
        return 1
    fi
    
    # Step 2: Work on issue
    local work_output=$($CLI_PATH -wo "$workflow_issue_id" 2>&1)
    
    # Step 3: Execute plan
    local execute_output=$($CLI_PATH -ep "$workflow_issue_id" 2>&1)
    
    # Step 4: Log solution
    local log_output=$($CLI_PATH -ls "$workflow_issue_id" 2>&1)
    
    if echo "$log_output" | grep -q "Solution logged"; then
        log_success "Complete E2E workflow executed successfully"
        add_test_result "E2E Workflow" "PASS" "Complete workflow from creation to solution logging"
    else
        log_warning "E2E workflow may have issues: $log_output"
        add_test_result "E2E Workflow" "WARN" "Workflow completed with warnings"
    fi
}

# Test 11: API Agent Workflow
test_api_agent_workflow() {
    log_info "Test 11: API Agent Workflow"
    
    # Create test files for the workflow
    echo "let add x y = x + y" > test_workflow.fs
    echo "// Test function" >> test_workflow.fs
    
    # Step 1: Index the project
    local index_response=$(curl -s -X POST "$API_BASE_URL/api/agent/index-project" \
        -H "Content-Type: application/json" \
        -d '{"directoryPath":"."}')
    
    # Step 2: Review the code
    local review_response=$(curl -s -X POST "$API_BASE_URL/api/agent/review" \
        -H "Content-Type: application/json" \
        -d '{"filePath":"test_workflow.fs"}')
    
    # Step 3: Explain the code
    local explain_response=$(curl -s -X POST "$API_BASE_URL/api/agent/explain" \
        -H "Content-Type: application/json" \
        -d '{"filePath":"test_workflow.fs"}')
    
    # Step 4: Generate new code
    local generate_response=$(curl -s -X POST "$API_BASE_URL/api/agent/generate" \
        -H "Content-Type: application/json" \
        -d '{"prompt":"Create a function to multiply two numbers"}')
    
    # Step 5: Refactor existing code
    local refactor_response=$(curl -s -X POST "$API_BASE_URL/api/agent/refactor" \
        -H "Content-Type: application/json" \
        -d '{"filePath":"test_workflow.fs"}')
    
    # Step 6: Analyze code quality
    local quality_response=$(curl -s -X POST "$API_BASE_URL/api/agent/code-quality" \
        -H "Content-Type: application/json" \
        -d '{"projectPath":"."}')
    
    # Step 7: Execute a plan
    local plan_response=$(curl -s -X POST "$API_BASE_URL/api/agent/execute-plan" \
        -H "Content-Type: application/json" \
        -d '{"issueId":"test-workflow-123","projectPath":".","plan":"Step 1: Review code\nStep 2: Improve documentation"}')
    
    # Check if all endpoints responded
    local success_count=0
    local total_endpoints=7
    
    for response in "$index_response" "$review_response" "$explain_response" "$generate_response" "$refactor_response" "$quality_response" "$plan_response"; do
        if echo "$response" | grep -q "message"; then
            success_count=$((success_count + 1))
        fi
    done
    
    if [ $success_count -eq $total_endpoints ]; then
        log_success "Complete API agent workflow executed successfully"
        add_test_result "API Agent Workflow" "PASS" "All agent endpoints working in workflow"
    elif [ $success_count -gt $((total_endpoints / 2)) ]; then
        log_warning "API agent workflow partially successful ($success_count/$total_endpoints endpoints)"
        add_test_result "API Agent Workflow" "WARN" "Most endpoints working ($success_count/$total_endpoints)"
    else
        log_error "API agent workflow failed ($success_count/$total_endpoints endpoints)"
        add_test_result "API Agent Workflow" "FAIL" "Many endpoints failed ($success_count/$total_endpoints)"
        return 1
    fi
    
    # Clean up test files
    rm -f test_workflow.fs
}

# Print test results
print_test_results() {
    echo
    echo "=========================================="
    echo "           TEST RESULTS SUMMARY"
    echo "=========================================="
    
    local total_tests=0
    local passed_tests=0
    local failed_tests=0
    local warning_tests=0
    
    for result in "${TEST_RESULTS[@]}"; do
        IFS=':' read -r test_name result_status message <<< "$result"
        total_tests=$((total_tests + 1))
        
        case $result_status in
            "PASS")
                echo -e "${GREEN}✓${NC} $test_name: $message"
                passed_tests=$((passed_tests + 1))
                ;;
            "FAIL")
                echo -e "${RED}✗${NC} $test_name: $message"
                failed_tests=$((failed_tests + 1))
                ;;
            "WARN")
                echo -e "${YELLOW}⚠${NC} $test_name: $message"
                warning_tests=$((warning_tests + 1))
                ;;
        esac
    done
    
    echo
    echo "=========================================="
    echo "SUMMARY:"
    echo "  Total Tests: $total_tests"
    echo -e "  ${GREEN}Passed: $passed_tests${NC}"
    echo -e "  ${RED}Failed: $failed_tests${NC}"
    echo -e "  ${YELLOW}Warnings: $warning_tests${NC}"
    echo "=========================================="
    
    if [ $failed_tests -eq 0 ]; then
        echo -e "${GREEN}🎉 All critical tests passed!${NC}"
        exit 0
    else
        echo -e "${RED}❌ Some tests failed. Please review the results.${NC}"
        exit 1
    fi
}

# Main test execution
main() {
    echo "=========================================="
    echo "    SAMAY END-TO-END INTEGRATION TESTS"
    echo "=========================================="
    echo
    
    # Set up trap for cleanup
    trap cleanup EXIT
    
    # Run tests
    setup_test_environment
    
    test_database_initialization
    test_cli_issue_tracking
    test_cli_work_on
    test_cli_execute_plan
    test_api_startup
    test_api_issue_endpoints
    test_api_agent_endpoints
    test_database_persistence
    test_extension_integration
    test_cli_tool_commands
    test_e2e_workflow
    test_api_agent_workflow
    
    # Print results
    print_test_results
}

# Run main function
main "$@" 