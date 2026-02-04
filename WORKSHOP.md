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

### Start Temporal Dev Server:
```bash
temporal server start-dev
```
Leave running. UI: http://localhost:8233

---

## Branch Progression

```
pre-temporal              → Naive sequential code (shows the problems)
    │
step-1-stubbed-workflow   → Temporal workflow with stubbed activities
    │
step-2-full-activities    → Real activity implementations
    │
final-temporal            → Complete solution
```

---

# DEMO - PHARMACY ORDER WORKFLOW (45 min)

---

## The Problem: Naive Sequential Code

### Branch: `pre-temporal`
```bash
git checkout pre-temporal
./run.sh
```

This is a simple 5-step order processor:
1. **Lock** the order
2. **Validate** the order
3. **Get approval** (human-in-the-loop)
4. **Fulfill** the order
5. **Unlock** the order

**The problems:**
- If crash after locking → order stays locked forever
- No retries → any failure stops everything
- No compensation → if fulfillment fails after approval, inconsistent state
- Blocking HITL → can't resume after restart

**Live demo:** Kill mid-execution (`Ctrl+C`), then check:
```bash
./run.sh
# See the locked order that's now stuck
```

---

## The Solution: Temporal Workflow

### Branch: `final-temporal`
```bash
git checkout final-temporal
./run.sh
```

Same 5 steps, but now with Temporal:
- **Guaranteed unlock** via finally block
- **Automatic retries** via activity retry policies
- **Compensation** if fulfillment fails
- **Resumable** after crashes

**Key code - Guaranteed Finally Block:**
```csharp
try
{
    // Lock, validate, approve, fulfill...
}
finally
{
    // THIS ALWAYS RUNS - even after crashes
    if (locked)
    {
        await Workflow.ExecuteActivityAsync(
            (OrderActivities a) => a.UnlockOrderAsync(orderId, finalStatus),
            OrderActivities.UnlockOptions);
    }
}
```

**Key code - Retry Policy:**
```csharp
public static readonly ActivityOptions DefaultOptions = new()
{
    StartToCloseTimeout = TimeSpan.FromSeconds(30),
    RetryPolicy = new()
    {
        InitialInterval = TimeSpan.FromSeconds(1),
        MaximumInterval = TimeSpan.FromSeconds(10),
        BackoffCoefficient = 2,
        MaximumAttempts = 5
    }
};
```

---

## Live Demo: Crash Recovery

1. Start the workflow: `./run.sh`
2. Kill the worker mid-execution: `Ctrl+C`
3. Check Temporal UI - workflow is "Running" (http://localhost:8233)
4. Restart the worker: `./run.sh`
5. Watch it resume and complete (including unlock!)

**This is the magic.** No stuck locks. Ever.

---

## Comparison Summary

| Aspect | pre-temporal | final-temporal |
|--------|--------------|----------------|
| Crash mid-execution | Locked forever | Auto-resumes |
| Visibility | Console logs only | Full UI + history |
| Retry logic | None | Declarative policy |
| Compensation | Manual (often forgotten) | Structured in workflow |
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

### Terminal 1: Temporal (already running from demo)
UI: http://localhost:8233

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
2. **Activities are retry boundaries** - each has its own policy
3. **Compensation is explicit** - not an afterthought
4. **Workflows must be deterministic** - no I/O, no random, no wall-clock

---

## Resources

- [Temporal .NET SDK](https://docs.temporal.io/develop/dotnet)
- [Workflow Timeouts](https://docs.temporal.io/encyclopedia/workflow-timeouts)
- [Activity Retries](https://docs.temporal.io/develop/dotnet/failure-detection)
