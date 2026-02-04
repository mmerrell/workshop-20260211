# Temporal Workshop: From Manual Chaos to Durable Workflows

**Duration:** 3 hours
**Audience:** RPA team familiar with workflow orchestration challenges
**Goal:** Hands-on Temporal experience + real-world patterns for pharmacy claims

---

## Prerequisites (Before Workshop)

Put these instructions in the zoom chat before showing the slides--people can work on this while the presentation is going.

### Everyone Needs:
```bash
# .NET 10 or later
dotnet --version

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

# DEMO - FAILED CLAIMS WORKFLOW (45 min)

Let's see Temporal patterns at production scale.

---

## The Real Problem

### Branch: `pre-temporal`
```bash
git checkout pre-temporal
./run.sh
```

**The lock/unlock problem:**
- Lock order → Process → Unlock order
- If crash mid-processing → Order locked forever

**Live demo:** Kill mid-execution, check the database:
```bash
sqlite3 src/pharmacy_workflow.db "SELECT order_id, status FROM orders WHERE status = 'locked';"
```

### The Workflow, implemented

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

## Live Demo: Crash Recovery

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

# ☕ BREAK (10 min)

---

# HANDS-ON EXERCISES

## The Scenario

You're building a money transfer system. To transfer $100 from Alice to Bob:
1. **Debit** Alice's account (-$100)
2. **Credit** Bob's account (+$100)

**The catch:** The bank API is flaky (fails ~30% of requests).

**The problem:** What if Step 1 succeeds but Step 2 fails? Alice loses $100!

---

## Setup

### Terminal 1: Start Temporal
```bash
temporal server start-dev
```
Leave running. UI: http://localhost:8233

### Terminal 2: Start the Flaky Bank Service
```bash
cd hands-on/flaky-service
./run.sh
```
Leave running on port 5050.

### Terminal 3: Working directory
```bash
cd hands-on/exercise-starter
dotnet run -- --setup   # Create test accounts
```

---

## Exercise 0: See the Problem

### Naive approach (happy path only)
```bash
dotnet run -- --naive
```
Run it a few times. When the API fails, the whole thing fails. No retries, no recovery.

### Ad-hoc approach (manual retries and compensation)
```bash
dotnet run -- --adhoc
```
Run it a few times until you see failures. Notice:
- Manual retry loops for each step
- Compensation logic when credit fails after debit succeeds
- **"CRITICAL"** when even the refund fails

**Discussion:** What's wrong with these approaches?

---

## Exercise 1: Implement the Workflow (with stubbed activities)

Create `TransferWorkflow.cs` with a workflow that calls three stubbed activities:
- `DebitAccountAsync`
- `CreditAccountAsync`
- `RefundAccountAsync` (for compensation)

The activities don't need to do anything real yet - just log and return.

**Goal:** See your workflow running in Temporal UI (http://localhost:8233) before implementing the real logic.

---

## Exercise 2: Wire up the Worker

Update `Program.cs` to:
1. Connect to Temporal
2. Create a worker with your activities and workflow
3. Execute the workflow

```csharp
var temporalClient = await TemporalClient.ConnectAsync(new("localhost:7233"));

using var worker = new TemporalWorker(
    temporalClient,
    new TemporalWorkerOptions("money-transfer-queue")
        .AddActivity(new TransferActivities(client))
        .AddWorkflow<TransferWorkflow>());

await worker.ExecuteAsync(async () =>
{
    var result = await temporalClient.ExecuteWorkflowAsync(
        (TransferWorkflow wf) => wf.RunAsync(new TransferInput("alice", "bob", 100)),
        new(id: $"transfer-{Guid.NewGuid():N}", taskQueue: "money-transfer-queue"));
});
```

---

## Exercise 3: Implement Activities

Open `TransferActivities.cs`. Replace the stubs with real calls to the flaky service:

```csharp
[Activity]
public async Task DebitAccountAsync(string accountId, decimal amount)
{
    await _client.DebitAsync(accountId, amount);
}
```

Do the same for `CreditAccountAsync` and `RefundAccountAsync`.

**Key insight:** No retry logic! Temporal retries automatically based on the activity options.

---

## Test It!

```bash
dotnet run -- --setup   # Reset accounts
dotnet run              # Run Temporal workflow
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

## Key Takeaways

1. **Finally blocks are guaranteed** - even across crashes
2. **Timer + cancellation scope for timeouts** - not WorkflowExecutionTimeout
3. **Activities are retry boundaries** - each has its own policy
4. **Workflows must be deterministic** - no I/O, no random, no wall-clock

---

## Resources

- [Temporal .NET SDK](https://docs.temporal.io/develop/dotnet)
- [Workflow Timeouts](https://docs.temporal.io/encyclopedia/workflow-timeouts)
- [Activity Retries](https://docs.temporal.io/develop/dotnet/failure-detection)
