#!/bin/bash
export FAILURE_RATE=${FAILURE_RATE:-0.3}
cd "$(dirname "$0")"
dotnet run
