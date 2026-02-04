# Temporal Workshop: From Manual Chaos to Durable Workflows

**Duration:** 3 hours (85 min hands-on + 10 min break + 85 min demo)
**Audience:** RPA team familiar with workflow orchestration challenges
**Goal:** Hands-on Temporal experience + real-world patterns for pharmacy claims

---

## Agenda

| Time | Section | Description |
|------|---------|-------------|
| 0:00 | **Hands-On: Money Transfer** | Build a Temporal workflow from scratch |
| 1:25 | **Break** | 10 minutes |
| 1:35 | **Demo: Failed Claims Workflow** | Walk through production-ready patterns |
| 3:00 | **Done!** | |

---

## Prerequisites (Before Workshop)

### Everyone Needs:
```bash
# .NET 9 or 10
dotnet --version

# Python 3.8+ (for the flaky service)
python --version

# Temporal CLI
brew install temporal  # macOS
# or: https://docs.temporal.io/cli#install
```

### Clone the Repo:
```bash
git clone <repo-url>
cd pharmacy-workflow
```

---

# PART 1: HANDS-ON EXERCISE (85 min)

## The Scenario

You're building a money transfer system. To transfer $100 from Alice to Bob:
1. **Debit** Alice's account (-$100)
2. **Credit** Bob's account (+$100)

**The catch:** The bank API is flaky (fails ~30% of requests).

**The problem:** What if Step 1 succeeds but Step 2 fails? Alice loses $100!

---

## Setup (5 min)

### Terminal 1: Start Temporal
```bash
temporal server start-dev
```
Leave running. UI: http://localhost:8233

### Terminal 2: Start the Flaky Bank Service
```bash
cd hands-on/flaky-service
pip install -r requirements.txt
./run.sh
```
Leave running on port 5050.

### Terminal 3: Working directory
```bash
cd hands-on/exercise-starter
dotnet run -- --setup   # Create test accounts
```

---

## Exercise 0: See the Problem (10 min)

Run the "before Temporal" manual approach:
```bash
dotnet run -- --manual
```

Run it 3-4 times until you see failures. Notice:
- Verbose retry loops everywhere
- When refund (compensation) is needed
- **"CRITICAL"** when refund also fails = money lost!

**Discussion:** What's wrong with this approach?

---

## Exercise 1-3: Implement Activities (20 min)

Open `TransferActivities.cs`. Implement the three `[Activity]` methods:

```csharp
[Activity]
public async Task DebitAccountAsync(string accountId, decimal amount)
{
    var logger = ActivityExecutionContext.Current.Logger;
    logger.LogInformation("Debiting ${Amount} from {AccountId}", amount, accountId);

    await _client.DebitAsync(accountId, amount);

    logger.LogInformation("✓ Debit complete");
}
```

Do the same for `CreditAccountAsync` and `RefundAccountAsync`.

**Key insight:** No retry logic! Temporal retries automatically using `WalletOptions`.

---

## Exercise 4: Implement the Workflow (25 min)

Open `TransferWorkflow.cs`. Complete the `RunAsync` method:

```csharp
[WorkflowRun]
public async Task<TransferOutput> RunAsync(TransferInput input)
{
    bool debitCompleted = false;

    try
    {
        // Step 1: Debit
        await Workflow.ExecuteActivityAsync(
            (TransferActivities act) => act.DebitAccountAsync(input.FromAccount, input.Amount),
            TransferActivities.WalletOptions);
        debitCompleted = true;

        // Step 2: Credit
        await Workflow.ExecuteActivityAsync(
            (TransferActivities act) => act.CreditAccountAsync(input.ToAccount, input.Amount),
            TransferActivities.WalletOptions);

        return new TransferOutput(true, "Transfer complete!");
    }
    catch (Exception ex)
    {
        // COMPENSATION: If debit worked but credit failed, refund!
        if (debitCompleted)
        {
            await Workflow.ExecuteActivityAsync(
                (TransferActivities act) => act.RefundAccountAsync(input.FromAccount, input.Amount),
                TransferActivities.WalletOptions);
        }
        return new TransferOutput(false, $"Failed: {ex.Message}");
    }
}
```

---

## Exercise 5: Wire Up the Worker (15 min)

Open `Program.cs`. Complete `RunTemporalTransfer()`:

```csharp
// Connect to Temporal
var temporalClient = await TemporalClient.ConnectAsync(new("localhost:7233"));

// Create worker with our activities and workflow
using var worker = new TemporalWorker(
    temporalClient,
    new TemporalWorkerOptions("money-transfer-queue")
        .AddActivity(new TransferActivities(client))
        .AddWorkflow<TransferWorkflow>());

// Run worker and execute workflow
await worker.ExecuteAsync(async () =>
{
    var result = await temporalClient.ExecuteWorkflowAsync(
        (TransferWorkflow wf) => wf.RunAsync(new TransferInput("alice", "bob", 100)),
        new(id: $"transfer-{Guid.NewGuid():N}", taskQueue: "money-transfer-queue"));

    Console.WriteLine($"Result: {result.Success} - {result.Message}");
});
```

---

## Test It! (10 min)

```bash
# Reset accounts
dotnet run -- --setup

# Run your Temporal workflow
dotnet run
```

Open http://localhost:8233 and watch:
- Workflow executing
- Activity retries when the flaky service fails
- Complete history of what happened

### Experiments:
1. Kill the worker mid-transfer (`Ctrl+C`), restart it - watch it resume!
2. Increase failure rate: `FAILURE_RATE=0.5 ./run.sh` in Terminal 2
3. Look at workflow history - every retry is recorded

**Stuck?** Check `hands-on/exercise-solution/` for complete code.

---

# ☕ BREAK (10 min)

---

# PART 2: DEMO - FAILED CLAIMS WORKFLOW (85 min)

Now let's see Temporal patterns at production scale: **100K pharmacy claims/day**.

---

## The Real Problem (10 min)

### Branch: `pre-temporal`
```bash
git checkout pre-temporal
./run.sh
```

**The lock/unlock problem:**
- Lock order → Process → Unlock order
- If crash mid-processing → Order locked forever
- At 100K/day, even 0.1% failures = 100 stuck orders daily

**Live demo:** Kill mid-execution, check the database:
```bash
sqlite3 src/pharmacy_workflow.db "SELECT order_id, status FROM orders WHERE status = 'locked';"
```

---

## Building the Solution: Step by Step

### Step 1: Data Models (10 min)

```bash
git checkout step-1-models
```

**Key files:** `src/model/FailedClaimInput.cs`, `ValidationResult.cs`, `WorkflowResult.cs`

- JSON serialization by default (like Python `@dataclass`)
- Records with `{ get; init; }` work perfectly
- Everything in workflow history is serialized

---

### Step 2: Activities (15 min)

```bash
git checkout step-2-activities
```

**Key files:** `src/FailedClaimsActivities.cs`, `src/FailedClaimsValidator.cs`

10 validation checks, each as an activity:
- ValidatePatientAddress
- ValidateInsuranceCoverage
- ValidateRefillEligibility
- ... etc.

**The Unlock Activity - Key Insight:**
```csharp
public static readonly ActivityOptions UnlockOptions = new()
{
    RetryPolicy = new()
    {
        // No MaximumAttempts = retry FOREVER
        // Safe because Temporal guarantees finally blocks run
    }
};
```

---

### Step 3: Claim Check Pattern (15 min)

```bash
git checkout step-3-claim-check
```

**Problem at scale:**
- 100K claims × 10 activities × 2KB = 2GB of duplicated data in history

**Solution:** Store data once, pass only IDs:
```csharp
// Before: Every activity gets full input
ValidatePatientAddressAsync(FailedClaimInput input)

// After: Store once, fetch in activity
ValidatePatientAddressAsync(string orderId)
{
    var input = await _repository.GetClaimDataAsync(orderId);
    // ...
}
```

---

### Step 4: The Workflow (20 min)

```bash
git checkout step-4-workflow
./run.sh
```

**Critical Insight - Timeout Handling:**

❌ **DON'T** use `WorkflowExecutionTimeout`:
```csharp
// This is like "kill -9" - no cleanup!
WorkflowExecutionTimeout = TimeSpan.FromMinutes(5)
```

✅ **DO** use timer + cancellation scope:
```csharp
var timeoutTask = Workflow.DelayAsync(workflowTimeout);
var validationTask = RunAllValidationsAsync(orderId);

var completedTask = await Task.WhenAny(validationTask, timeoutTask);

if (completedTask == timeoutTask)
{
    // Cancel validations, but finally block STILL RUNS
}
```

**Guaranteed Finally Block:**
```csharp
try {
    // Lock, validate, save results...
}
finally {
    // THIS ALWAYS RUNS - crash, timeout, whatever
    await UnlockOrderAsync(orderId, finalStatus);
}
```

---

## Live Demo: Crash Recovery (15 min)

1. Start the workflow: `./run.sh`
2. Kill the worker mid-execution: `Ctrl+C`
3. Check Temporal UI - workflow is "Running"
4. Restart the worker
5. Watch it resume and complete (including unlock!)

**This is the magic.** No stuck locks. Ever.

---

## Comparison Summary

| Aspect | Before Temporal | With Temporal |
|--------|-----------------|---------------|
| Crash mid-execution | Locked forever | Auto-resumes |
| Visibility | Check logs/DB | Full UI + history |
| Retry logic | Manual try/catch | Declarative policy |
| Timeout | Process killed | Graceful + cleanup |
| Audit trail | Build it yourself | Built-in |

---

## Quick Reference

### Commands
```bash
./run.sh                    # Run Temporal workflow
./run.sh --pre-temporal     # Run old version (for comparison)
temporal server start-dev   # Start Temporal (keep running)
```

### Branch Progression
```
pre-temporal       → The problem
step-1-models      → Data structures
step-2-activities  → Activity wrappers
step-3-claim-check → Scale optimization
step-4-workflow    → Complete workflow
main               → Everything
```

---

## Key Takeaways

1. **Finally blocks are guaranteed** - even across crashes
2. **Timer + cancellation scope for timeouts** - not WorkflowExecutionTimeout
3. **Claim check pattern at scale** - store once, pass IDs
4. **Activities are retry boundaries** - each has its own policy
5. **Workflows must be deterministic** - no I/O, no random, no wall-clock

---

## Resources

- [Temporal .NET SDK](https://docs.temporal.io/develop/dotnet)
- [Workflow Timeouts](https://docs.temporal.io/encyclopedia/workflow-timeouts)
- [Activity Retries](https://docs.temporal.io/develop/dotnet/failure-detection)
