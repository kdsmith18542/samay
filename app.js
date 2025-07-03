// Simple Express app with security and performance issues

const express = require('express');
const app = express();

// Security issue: Missing input validation
app.get('/user/:id', (req, res) => {
    const userId = req.params.id;
    
    // Performance issue: Synchronous file operation
    const fs = require('fs');
    const data = fs.readFileSync('./users.json', 'utf8');
    
    // Security issue: Potential XSS
    res.send(`<h1>User: ${userId}</h1><p>Data: ${data}</p>`);
});

// Performance issue: Inefficient array operations
function processLargeArray(arr) {
    let result = [];
    for (let i = 0; i < arr.length; i++) {
        for (let j = 0; j < arr.length; j++) {
            if (arr[i] === arr[j] && i !== j) {
                result.push(arr[i]); // O(n²) duplicate detection
            }
        }
    }
    return result;
}

// Code quality issue: No error handling
app.listen(3000, () => {
    console.log('Server running on port 3000');
});

module.exports = app; 