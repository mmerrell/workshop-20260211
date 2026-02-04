# Temporal Workshop: Failed Claims Validation

**Duration:** 3 hours
**Audience:** RPA team familiar with workflow orchestration challenges
**Goal:** Demonstrate how Temporal eliminates infrastructure complexity

---

## Prerequisites

### Attendee Setup
```bash
# .NET 9 or 10
dotnet --version

# Temporal CLI (for local dev server)
brew install temporal  # macOS
# or: https://docs.temporal.io/cli#install

# Clone the repo
git clone <repo-url>
cd pharmacy-workflow
```

### Start Temporal Dev Server
```bash
# In a separate terminal - leave running throughout workshop
temporal server start-dev
```

Temporal UI: http://localhost:8233

---

## Part 1: The Problem (30 min)

### Branch: `pre-temporal`

```bash
git checkout pre-temporal
./run.sh
```

**Key files to review:**
- `src/WorkflowOrchestrator.cs` - Manual lock/unlock logic
- `src/WorkflowRepository.cs` - Database operations

**Discussion points:**

1. **The Lock Problem**
   - What happens if the process crashes between lock and unlock?
   - The order stays locked forever → manual intervention required
   - At 100K claims/day, even 0.1% failure = 100 stuck orders daily

2. **No Visibility**
   - Where is processing stuck?
   - Which step failed?
   - How long has it been running?

3. **Retry Complexity**
   - Each external call needs try/catch
   - Exponential backoff logic repeated everywhere
   - Different timeout/retry needs per operation

**Live demo:** Kill the process mid-execution (`Ctrl+C`), show the locked order in the database:
```bash
sqlite3 src/pharmacy_workflow.db "SELECT order_id, status, locked_at FROM orders WHERE status = 'locked';"
```

---

## Part 2: Data Models (20 min)

### Branch: `step-1-models`

```bash
git checkout step-1-models
```

**Key files:**
- `src/model/FailedClaimInput.cs` - Input data structure
- `src/model/ValidationResult.cs` - Check results + summary
- `src/model/WorkflowResult.cs` - Final outcome

**Discussion points:**

1. **JSON Serialization**
   - Temporal serializes all data as JSON by default
   - Similar to Python's `@dataclass` with JSON support
   - Records with `{ get; init; }` work perfectly

2. **Design for Workflow History**
   - Every input/output is recorded in history
   - Keep payloads reasonably sized
   - Think about what needs to survive replay

---

## Part 3: Activities (30 min)

### Branch: `step-2-activities`

```bash
git checkout step-2-activities
```

**Key files:**
- `src/FailedClaimsValidator.cs` - Core validation logic (10 checks)
- `src/FailedClaimsActivities.cs` - Temporal activity wrappers

**Discussion points:**

1. **What is an Activity?**
   - Unit of work that can fail and be retried
   - Runs outside the workflow (not replayed)
   - Can have its own timeout and retry policy

2. **Activity Options**
   ```csharp
   public static readonly ActivityOptions LockOptions = new()
   {
       StartToCloseTimeout = TimeSpan.FromSeconds(30),
       RetryPolicy = new()
       {
           InitialInterval = TimeSpan.FromMilliseconds(500),
           MaximumInterval = TimeSpan.FromSeconds(5),
           BackoffCoefficient = 2,
           MaximumAttempts = 10
       }
   };
   ```

3. **The Unlock Activity - Key Insight**
   ```csharp
   public static readonly ActivityOptions UnlockOptions = new()
   {
       // No MaximumAttempts = retry forever until success
       // This is safe because Temporal guarantees the finally block runs
   };
   ```

**Note:** This branch passes full `FailedClaimInput` to each activity. Look at the activity signatures:
```csharp
public async Task<ValidationResult> ValidatePatientAddressAsync(FailedClaimInput input)
```

---

## Part 4: Claim Check Pattern (30 min)

### Branch: `step-3-claim-check`

```bash
git checkout step-3-claim-check
```

**Key changes:**
- `src/WorkflowDatabase.cs` - Adds `claim_data_json` column
- `src/WorkflowRepository.cs` - Adds `StoreClaimDataAsync` / `GetClaimDataAsync`
- `src/FailedClaimsActivities.cs` - Activities now take `orderId` only

**Discussion points:**

1. **The Problem at Scale**
   - 100K claims/day × 10 activities × ~2KB input = 2GB of duplicated data in history
   - Workflow history has size limits
   - Replay time increases with history size

2. **The Solution: Claim Check Pattern**
   ```
   Workflow Start
        │
        ▼
   ┌─────────────────┐
   │ StoreClaimData  │  ← Store full input ONCE
   │   (activity)    │
   └────────┬────────┘
            │ returns: orderId
            ▼
   ┌─────────────────┐
   │ ValidateAddress │  ← Pass only orderId
   │   (activity)    │     Activity fetches data internally
   └────────┬────────┘
            │
            ▼
        ... etc
   ```

3. **Compare the signatures:**

   **Before (step-2):**
   ```csharp
   public async Task<ValidationResult> ValidatePatientAddressAsync(FailedClaimInput input)
   ```

   **After (step-3):**
   ```csharp
   public async Task<ValidationResult> ValidatePatientAddressAsync(string orderId)
   {
       var input = await _repository.GetClaimDataAsync(orderId);
       // ...
   }
   ```

---

## Part 5: The Workflow (45 min)

### Branch: `step-4-workflow`

```bash
git checkout step-4-workflow
./run.sh
```

**Key files:**
- `src/FailedClaimsWorkflow.cs` - The complete Temporal workflow
- `src/Program.cs` - Worker setup and workflow starter

**Discussion points:**

### 1. Timeout Handling - The Critical Insight

**DON'T use `WorkflowExecutionTimeout`:**
```csharp
// This is like "kill -9" - no cleanup, no finally block!
WorkflowExecutionTimeout = TimeSpan.FromMinutes(5)  // BAD
```

**DO use timer + cancellation scope:**
```csharp
using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(
    Workflow.CancellationToken);

var timeoutTask = Workflow.DelayAsync(workflowTimeout, timeoutCts.Token);
var validationTask = RunAllValidationsAsync(input.OrderId, timeoutCts.Token);

var completedTask = await Task.WhenAny(validationTask, timeoutTask);

if (completedTask == timeoutTask)
{
    // Timeout! Cancel validations, but finally block STILL RUNS
    timeoutCts.Cancel();
}
```

### 2. Guaranteed Finally Block

```csharp
try
{
    // Lock, validate, save results...
}
finally
{
    // THIS ALWAYS RUNS - even after:
    // - Worker crash
    // - Server restart
    // - Timeout
    // - Cancellation

    await Workflow.ExecuteActivityAsync(
        (FailedClaimsActivities act) => act.UnlockOrderAsync(orderId, finalStatus),
        FailedClaimsActivities.UnlockOptions);
}
```

**Live demo:**
1. Start a workflow
2. Kill the worker mid-execution (`Ctrl+C`)
3. Show workflow is "Running" in Temporal UI
4. Restart the worker
5. Watch it resume and complete (including unlock!)

### 3. Workflow Query

```csharp
[WorkflowQuery]
public string GetStatus() => _currentStatus;
```

Query from CLI:
```bash
temporal workflow query \
  --workflow-id "failed-claim-ORD-12345" \
  --type GetStatus
```

---

## Part 6: Compare Pre-Temporal vs Temporal (15 min)

### Run both modes:

```bash
# Temporal mode (default)
./run.sh

# Pre-temporal mode
./run.sh --pre-temporal
```

**Side-by-side comparison:**

| Aspect | Pre-Temporal | Temporal |
|--------|--------------|----------|
| Crash mid-execution | Order locked forever | Workflow resumes, finally runs |
| Visibility | Check logs, database | Temporal UI shows every step |
| Retry logic | Manual try/catch everywhere | Declarative retry policies |
| Timeout handling | Process-level timeout | Graceful cancellation scope |
| History/audit | Build it yourself | Built-in event history |

---

## Part 7: Hands-On Exercise (30 min)

### Option A: Add a New Validation Check

1. Add a method to `FailedClaimsValidator.cs`
2. Add an activity to `FailedClaimsActivities.cs`
3. Call it from `FailedClaimsWorkflow.cs`

### Option B: Implement Conditional Logic

Modify the workflow to:
- Skip controlled substance check for non-controlled drugs
- Add a "fast path" for claims under $100

### Option C: Add a Signal Handler

Allow external systems to cancel a workflow:
```csharp
[WorkflowSignal]
public async Task CancelValidationAsync(string reason)
{
    _cancellationRequested = true;
    _cancellationReason = reason;
}
```

---

## Quick Reference

### Branch Progression
```
pre-temporal      → The problem (manual lock/unlock)
    │
step-1-models     → Add data models
    │
step-2-activities → Add activities (full input)
    │
step-3-claim-check→ Optimize with claim check pattern
    │
step-4-workflow   → Add workflow + Program.cs
    │
main              → Complete solution
```

### Essential Commands
```bash
# Switch branches (db auto-cleaned by run.sh)
git checkout <branch-name>

# Run the workflow
./run.sh

# Run pre-temporal comparison
./run.sh --pre-temporal

# Start Temporal dev server
temporal server start-dev

# Temporal UI
open http://localhost:8233

# Query workflow status
temporal workflow query --workflow-id "failed-claim-ORD-12345" --type GetStatus

# List running workflows
temporal workflow list

# Check locked orders in database
sqlite3 src/pharmacy_workflow.db "SELECT * FROM orders WHERE status = 'locked';"
```

---

## Key Takeaways

1. **Temporal guarantees finally blocks run** - even across crashes and restarts

2. **Use timer + cancellation scope for timeouts** - `WorkflowExecutionTimeout` is like `kill -9`

3. **Claim check pattern for scale** - store data once, pass IDs to activities

4. **Activities are your retry boundary** - each can have its own timeout/retry policy

5. **Workflows are deterministic** - no I/O, no random, no wall-clock time in workflow code

---

## Resources

- [Temporal .NET SDK Docs](https://docs.temporal.io/develop/dotnet)
- [Workflow Timeouts Explained](https://docs.temporal.io/encyclopedia/workflow-timeouts)
- [Activity Retry Policies](https://docs.temporal.io/develop/dotnet/failure-detection)
