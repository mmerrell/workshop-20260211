#!/bin/bash
# Run the flaky wallet service

# Default 30% failure rate, override with: FAILURE_RATE=0.5 ./run.sh
export FAILURE_RATE=${FAILURE_RATE:-0.3}

echo "Starting Flaky Wallet Service (failure rate: $FAILURE_RATE)"
echo "Install deps if needed: pip install -r requirements.txt"
echo ""

python app.py
