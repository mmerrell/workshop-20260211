#!/bin/bash
# Workshop runner script - same name on all branches
# Cleans up database and runs the workflow

set -e

# Clean up SQLite database files
rm -f src/pharmacy_workflow.db src/pharmacy_workflow.db-shm src/pharmacy_workflow.db-wal

# Run the workflow (pass through any args like --pre-temporal)
cd src && dotnet run "$@"
