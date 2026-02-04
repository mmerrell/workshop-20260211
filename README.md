# Pharmacy Failed Claims Workflow

A hands-on demonstration of how **Temporal** eliminates infrastructure complexity when building reliable, distributed workflows.

This repository contains **two implementations** of the same pharmacy **failed claims** workflow, based on real code from Humana's Temporal implementation by Anupam Sharma.

## The Real-World Problem: Failed Claims

In pharmacy operations, sometimes prescriptions can't be filled immediately:
- Refill requested too soon
- Insurance denies coverage  
- Patient address not verified
- Cold-pack items (insulin) need special handling
- Controlled substances need approvals

These **failed claims** need manual review and remediation. Today, pharmacists spend hours every day processing these manually.

## Two Approaches

### Pre-Temporal Branch: Manual State Management (~150 lines of infrastructure)

**What you must build yourself:**
```
Batch Scheduler (every 10 seconds)
    ↓
Synchronous Processor (lock → validate → unlock)
    ├─ Manual lock acquisition (prevent concurrent processing)
    ├─ Sequential validation checks (address, insurance, inventory, etc.)
    ├─ Manual state tracking (which step are we on?)
    ├─ Exception handling in every try/catch
    ├─ Finally block unlock (but crashes before finally = stuck lock!)
    └─ No durability (crash = state lost)
```

**Pain points demonstrated:**
1. **Stuck locks**: If process crashes mid-execution, order lock is never released (stuck until 10-minute timeout)
2. **No state recovery**: Crash mid-step = restart from beginning, no memory of what was done
3. **Complex error handling**: Must handle lock failures, activity failures, and cleanup failures separately
4. **Limited observability**: Console logs only, no workflow history or retry tracking

**Run it:**
```bash
git checkout pre-temporal
cd src
dotnet run

# Watch the batch scheduler process failed claims
# Try pressing Ctrl+C mid-execution and restart - see what state remains
```

### Main Branch: Temporal Workflow (~80 lines of business logic only)

**What Temporal handles automatically:**
```
Batch Scheduler (every 10 seconds)
    ↓
Temporal Workflow
    ├─ Lock Activity (Temporal ensures this completes)
    ├─ Sequential Check Activities (each retries automatically on failure)
    ├─ If check fails → Complete workflow (mark for manual review)
    ├─ Finally Block → Unlock Activity (GUARANTEED to run, even on crash)
    └─ Workflow Timer + Cancellation Scope (clean timeout handling)
        Crash anywhere? Restart worker → Workflow resumes exactly where it paused
```

**What you get for free:**
1. **Durable locking**: Crash mid-process? Lock still releases when workflow resumes
2. **State recovery**: Restart worker → Workflow resumes at exact step, no data loss
3. **Built-in retries**: Activities retry with exponential backoff, no manual code needed
4. **Full observability**: Temporal UI shows workflow history, activity attempts, exact failure point
5. **Cleaner code**: Try/catch/finally works idiomatic to your language, no special infrastructure

**Run it:**
```bash
git checkout main
temporal server start-dev  # In another terminal

cd src
dotnet run

# Watch failed claims being processed
# Check http://localhost:8233 for Temporal UI
# See workflow execution history, activity retries, everything
```

## Comparing the Code

### Pre-Temporal: Manual Lock/Unlock
```csharp
public async Task ProcessFailedClaimAsync(string orderId, string reason)
{
    var workflowId = $"manual-{orderId}-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";
    
    // Must manually acquire lock
    bool lockAcquired = await _repository.TryLockOrderAsync(workflowId, orderId, TimeSpan.FromMinutes(10));
    if (!lockAcquired)
    {
        _logger.LogWarning("Could not acquire lock - already locked");
        return;
    }

    try
    {
        // Run checks in a loop
        for (int step = 1; step <= 10; step++)
        {
            await _repository.UpdateStepAsync(workflowId, step);
            var result = RunCheck(step);
            if (!result.Passed) break;  // Stop if check fails
        }
    }
    catch (Exception ex)
    {
        // If crash before finally block... lock is stuck!
        await _repository.MarkFailedAsync(workflowId, ex.Message);
        throw;
    }
    finally
    {
        // Must manually unlock
        await _repository.UnlockOrderAsync(workflowId);
    }
}
```

### Temporal: Declarative, Crash-Safe
```csharp
[Workflow]
public class FailedClaimsWorkflow
{
    [WorkflowRun]
    public async Task<WorkflowResult> ProcessFailedClaimAsync(FailedClaimInput input)
    {
        try
        {
            // Lock automatically
            await Workflow.ExecuteActivityAsync(
                (FailedClaimsActivities a) => a.LockOrderAsync(input.OrderId, input));

            // Run checks sequentially - each activity retries automatically
            var checks = new[] { 
                (FailedClaimsCheckStep.VerifyAddress, "Check address"),
                (FailedClaimsCheckStep.CheckRefill, "Check refill"),
                // ... etc
            };

            foreach (var (step, name) in checks)
            {
                var result = await Workflow.ExecuteActivityAsync(
                    (FailedClaimsActivities a) => a.ExecuteCheckAsync(step, input));
                
                if (!result.Passed)
                {
                    return new WorkflowResult { Success = false, Message = result.Message };
                }
            }

            return new WorkflowResult { Success = true };
        }
        finally
        {
            // Unlock GUARANTEED to run, even on crash
            // Temporal handles this - if worker crashes before reaching finally,
            // next worker picks up the workflow and runs finally
            await Workflow.ExecuteActivityAsync(
                (FailedClaimsActivities a) => a.UnlockOrderAsync(input.OrderId));
        }
    }
}
```

## Architecture

Both branches use the same:
- **SQLite database** for lock tracking and failed claims queue
- **Validation checks** (address, insurance, refill eligibility, inventory, adjudication)
- **Batch scheduling** (every 10 seconds, 10 claims per batch)
- **Lock duration**: 10 minutes (after which claim is released for retry)

The **only difference**: how you coordinate the steps.

## Project Structure

```
src/
├── Program.cs                          # Entry point (different per branch)
├── WorkflowDatabase.cs                 # SQLite schema initialization
├── WorkflowRepository.cs               # Lock/unlock DB operations
├── FailedClaimsValidator.cs            # Validation check logic
├── FailedClaimsProcessor.cs            # Pre-temporal: sync processor
├── FailedClaimsWorkflow.cs             # Main: Temporal workflow
├── FailedClaimsActivities.cs           # Main: Temporal activities
├── model/
│   ├── PrescriptionInput.cs            # Prescription data
│   ├── FailedClaimsCheckStep.cs        # Enum for validation steps
│   ├── AdjudicationResponse.cs
│   ├── PrescriptionOutput.cs
│   └── PrescriptionStatus.cs
└── bin/, obj/                          # Build artifacts
```

## Running the Demo

### Prerequisites
- .NET 9.0 SDK
- Temporal CLI (for main branch): `brew install temporal-cli`
- Or: Docker with `temporal/server:latest`

### Pre-Temporal Branch (Show the Pain)
```bash
git checkout pre-temporal
cd src
dotnet run

# You'll see:
# [HH:mm:ss] Initializing database...
# [HH:mm:ss] Populating failed claims database...
# [HH:mm:ss] Starting batch scheduler. Processing every 10 seconds...
# [HH:mm:ss] Processing batch of 5 failed claims
# [HH:mm:ss] Processing order RX-00001...
# [HH:mm:ss] Step 1: VerifyAddressExists - PASS
# ...

# Press Ctrl+C mid-execution
# Restart and notice:
# - Order is still locked
# - Have to wait 10 minutes or manually unlock in DB
# - No way to know which step failed last
```

### Main Branch (Show the Solution)
```bash
# Terminal 1: Start Temporal server
temporal server start-dev

# Terminal 2: Run the worker
git checkout main
cd src
dotnet run

# Terminal 3: View workflows
# Open http://localhost:8233
# Click through workflow executions, see every step, retry count, exactly what happened

# Press Ctrl+C on terminal 2 mid-execution
# Restart the worker
# Watch the workflow resume from EXACT point it paused
# No stuck locks, no data loss, automatic recovery
```

## Key Learnings

| Aspect | Pre-Temporal | Temporal |
|--------|------|----------|
| **Code for lock management** | 40+ lines | 1 activity call |
| **Code for state tracking** | 50+ lines | Built-in |
| **Code for retries** | 30+ lines | Built-in with policies |
| **Crash safety** | No (locks can stick) | Yes (finally always runs) |
| **Observability** | Console logs | Full UI + history |
| **Error handling** | Everywhere | Idiomatic try/finally |
| **Deployment complexity** | DB + polling | Temporal server + worker |

## For the Workshop

This codebase is designed for a 3-hour workshop with Humana's RPA team:

1. **Hour 1** (30 min context + 30 min concepts):
   - Intro to failed claims problem
   - Show pre-temporal branch: point out lock/unlock pain
   - Intro to Temporal fundamentals
   - Map RPA concepts → Temporal concepts

2. **Hours 2-3** (Hands-on lab):
   - Starter code: simplified processor (like pre-temporal)
   - Exercise: Convert to Temporal workflow
   - Demo failures and recovery
   - Compare with reference solutions

See `/TEMPORAL_MIGRATION_GUIDE.md` for detailed migration steps and patterns.

## Further Reading

- [Temporal Documentation](https://docs.temporal.io)
- [Temporal .NET SDK](https://github.com/temporalio/sdk-dotnet)
- Humana Failed Claims Code Review (September 2025) - Anupam Sharma's real implementation
