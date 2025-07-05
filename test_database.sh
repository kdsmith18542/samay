#!/bin/bash
# Database Verification Script for Samay Agent
# Checks if chat history and RAG components are working

echo "🗄️  Database Verification for RAG Implementation"
echo "==============================================="
echo ""

DB_PATH="/home/samay/samay/samay_brain.sqlite"

# Check if database exists
if [ ! -f "$DB_PATH" ]; then
    echo "❌ Database not found at $DB_PATH"
    exit 1
fi

echo "✅ Database found at $DB_PATH"
echo ""

# Check Interactions table
echo "1. Checking Interactions table..."
INTERACTION_COUNT=$(sqlite3 "$DB_PATH" "SELECT COUNT(*) FROM Interactions;" 2>/dev/null || echo "0")
echo "   Total interactions: $INTERACTION_COUNT"

if [ "$INTERACTION_COUNT" -gt 0 ]; then
    echo "✅ Interactions table has data"
    
    # Show recent interactions
    echo "   Recent interactions:"
    sqlite3 "$DB_PATH" "SELECT Role, substr(Content, 1, 50) || '...' as Content, Timestamp FROM Interactions ORDER BY Timestamp DESC LIMIT 5;" 2>/dev/null | while read line; do
        echo "     $line"
    done
else
    echo "⚠️  No interactions found - chat history may not be saving"
fi
echo ""

# Check TrackedIssues table
echo "2. Checking TrackedIssues table..."
ISSUES_COUNT=$(sqlite3 "$DB_PATH" "SELECT COUNT(*) FROM TrackedIssues;" 2>/dev/null || echo "0")
echo "   Total issues: $ISSUES_COUNT"

if [ "$ISSUES_COUNT" -gt 0 ]; then
    echo "✅ TrackedIssues table has data"
    
    # Show recent issues
    echo "   Recent issues:"
    sqlite3 "$DB_PATH" "SELECT Title, Status FROM TrackedIssues ORDER BY DateOpened DESC LIMIT 3;" 2>/dev/null | while read line; do
        echo "     $line"
    done
else
    echo "⚠️  No issues found"
fi
echo ""

# Check ProjectIndexEntries table (for vector embeddings)
echo "3. Checking ProjectIndexEntries table..."
INDEX_COUNT=$(sqlite3 "$DB_PATH" "SELECT COUNT(*) FROM ProjectIndexEntries;" 2>/dev/null || echo "0")
echo "   Total index entries: $INDEX_COUNT"

if [ "$INDEX_COUNT" -gt 0 ]; then
    echo "✅ ProjectIndexEntries table has data"
    
    # Show recent index entries
    echo "   Recent index entries:"
    sqlite3 "$DB_PATH" "SELECT SymbolName, SymbolType, substr(Summary, 1, 40) || '...' as Summary FROM ProjectIndexEntries ORDER BY Timestamp DESC LIMIT 3;" 2>/dev/null | while read line; do
        echo "     $line"
    done
else
    echo "⚠️  No index entries found - vector embeddings may not be working"
fi
echo ""

# Check database performance
echo "4. Testing database performance..."
START_TIME=$(date +%s.%N)
sqlite3 "$DB_PATH" "SELECT COUNT(*) FROM Interactions WHERE Role = 'user';" > /dev/null 2>&1
END_TIME=$(date +%s.%N)
QUERY_TIME=$(echo "$END_TIME - $START_TIME" | bc -l)
echo "   Query time: ${QUERY_TIME}s"

if (( $(echo "$QUERY_TIME < 0.1" | bc -l) )); then
    echo "✅ Database queries are fast"
else
    echo "⚠️  Database queries may be slow"
fi
echo ""

# Check for required tables
echo "5. Verifying required tables exist..."
REQUIRED_TABLES=("Interactions" "TrackedIssues" "ProjectIndexEntries")
for table in "${REQUIRED_TABLES[@]}"; do
    if sqlite3 "$DB_PATH" ".tables" | grep -q "$table"; then
        echo "✅ $table table exists"
    else
        echo "❌ $table table missing"
    fi
done
echo ""

# Database schema verification
echo "6. Checking table schemas..."
echo "   Interactions table schema:"
sqlite3 "$DB_PATH" ".schema Interactions" 2>/dev/null | head -5 | sed 's/^/     /'

echo "   TrackedIssues table schema:"
sqlite3 "$DB_PATH" ".schema TrackedIssues" 2>/dev/null | head -5 | sed 's/^/     /'
echo ""

# RAG functionality test
echo "7. Testing RAG retrieval simulation..."
if [ "$INTERACTION_COUNT" -gt 0 ]; then
    # Get a sample user message
    SAMPLE_USER_MSG=$(sqlite3 "$DB_PATH" "SELECT Content FROM Interactions WHERE Role = 'user' ORDER BY Timestamp DESC LIMIT 1;" 2>/dev/null)
    if [ -n "$SAMPLE_USER_MSG" ]; then
        echo "   Sample user message found: ${SAMPLE_USER_MSG:0:50}..."
        
        # Test semantic search (simplified)
        RELATED_COUNT=$(sqlite3 "$DB_PATH" "SELECT COUNT(*) FROM Interactions WHERE Content LIKE '%hello%' OR Content LIKE '%issue%' OR Content LIKE '%help%';" 2>/dev/null || echo "0")
        echo "   Related messages for context: $RELATED_COUNT"
        
        if [ "$RELATED_COUNT" -gt 0 ]; then
            echo "✅ RAG retrieval has potential data"
        else
            echo "⚠️  Limited data for RAG retrieval"
        fi
    else
        echo "⚠️  No user messages found for RAG testing"
    fi
else
    echo "⚠️  No interactions available for RAG testing"
fi
echo ""

# Summary
echo "📊 Database Status Summary"
echo "========================="
echo "Interactions: $INTERACTION_COUNT"
echo "Issues: $ISSUES_COUNT"
echo "Index Entries: $INDEX_COUNT"
echo "Query Performance: ${QUERY_TIME}s"
echo ""

if [ "$INTERACTION_COUNT" -gt 0 ] && [ "$ISSUES_COUNT" -gt 0 ] && [ "$INDEX_COUNT" -gt 0 ]; then
    echo "🎉 Database is ready for RAG implementation!"
    echo "   All required components are in place."
else
    echo "⚠️  Database needs more data for optimal RAG performance."
    echo "   Use the chat interface to generate interactions."
fi

echo ""
echo "💡 Database Tips:"
echo "   - View database: sqlite3 $DB_PATH"
echo "   - Check logs: tail -f /var/log/samay/*.log"
echo "   - Add test data: Use the chat API to create interactions"
echo "   - Monitor size: ls -lh $DB_PATH"
