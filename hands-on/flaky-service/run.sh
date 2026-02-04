#!/bin/bash
# Run the flaky wallet service

# Default 30% failure rate, override with: FAILURE_RATE=0.5 ./run.sh
export FAILURE_RATE=${FAILURE_RATE:-0.3}

cd "$(dirname "$0")"
dotnet run
