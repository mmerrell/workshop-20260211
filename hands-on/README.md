# Hands-On Exercises: Money Transfer with Temporal

**Time:** ~90 minutes

In this exercise, you'll build a money transfer system that handles failures gracefully using Temporal.

## The Scenario

Transfer $100 from Alice to Bob:
1. **Step 1:** Debit Alice's account
2. **Step 2:** Credit Bob's account

**The catch:** The wallet service fails randomly (~30% of requests)!

What happens if Step 1 succeeds but Step 2 fails? Alice loses $100!
This is where Temporal's retry and compensation features shine.

---

## Setup (5 minutes)

### Terminal 1: Start Temporal Dev Server
```bash
temporal server start-dev
```
Leave this running. UI at http://localhost:8233

### Terminal 2: Start the Flaky Wallet Service
```bash
cd hands-on/flaky-service
pip install -r requirements.txt
./run.sh
```
Leave this running on port 5050.

### Terminal 3: Your working terminal
```bash
cd hands-on/exercise-starter

# Create test accounts
dotnet run -- --setup
```

---

## Part 1: See the Problem (10 minutes)

Run the manual (non-Temporal) transfer several times:

```bash
dotnet run -- --manual
```

Keep running it until you see failures. Notice:
- The verbose retry logic
- When compensation (refund) is needed
- The "CRITICAL" error when refund also fails

**Discussion:** What are the problems with this approach?

---

## Part 2: Implement Activities (20 minutes)

Open `TransferActivities.cs` and implement the three activities:

### Exercise 1: `DebitAccountAsync`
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

### Exercise 2: `CreditAccountAsync`
Same pattern as debit.

### Exercise 3: `RefundAccountAsync`
Same as credit, but log it as a "refund" for clarity.

**Key insight:** No retry logic needed! Temporal handles retries automatically based on `WalletOptions`.

---

## Part 3: Implement the Workflow (25 minutes)

Open `TransferWorkflow.cs` and implement `RunAsync`:

### Exercise 4: Complete the workflow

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
        // COMPENSATION: Refund if debit succeeded but credit failed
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

## Part 4: Wire Up the Worker (15 minutes)

Open `Program.cs` and complete `RunTemporalTransfer()`:

### Exercise 5: Connect and run

```csharp
// Connect to Temporal
var temporalClient = await TemporalClient.ConnectAsync(new("localhost:7233"));

// Create worker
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

## Part 5: Test It! (15 minutes)

```bash
# Reset accounts
dotnet run -- --setup

# Run Temporal transfer
dotnet run
```

Open http://localhost:8233 and watch:
- The workflow executing
- Activity retries when the flaky service fails
- Compensation happening automatically

### Experiment:
1. Increase failure rate: `FAILURE_RATE=0.5 ./run.sh` (in flaky-service terminal)
2. Kill the worker mid-transfer, restart it, watch it resume
3. Look at the workflow history - complete audit trail!

---

## Solutions

If you get stuck, check `hands-on/exercise-solution/` for the complete implementation.

---

## Key Takeaways

| Manual Approach | Temporal Approach |
|-----------------|-------------------|
| Verbose retry loops | Declarative retry policy |
| Compensation can fail | Compensation retries until success |
| No visibility | Full history in Temporal UI |
| Process crash = lost state | Workflow resumes automatically |
| No audit trail | Complete event history |
