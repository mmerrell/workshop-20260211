# Pharmacy Fulfillment Workflow

A demonstration of how [Temporal](https://temporal.io) dramatically simplifies building reliable, distributed workflows.

This repository contains **two implementations** of the same pharmacy prescription fulfillment workflow:

| Branch | Approach | Infrastructure Code |
|--------|----------|---------------------|
| `pre-temporal` | Manual state management | ~850 lines |
| `main` | Temporal workflow | ~300 lines |

## The Workflow

Both implementations handle the same business process:

```
┌─────────────────┐     ┌──────────────────────┐     ┌──────────────┐     ┌─────────────────┐
│  Verify Order   │────▶│  Load to Pharmacy    │────▶│ Adjudication │────▶│ Notify Customer │
│                 │     │  System              │     │ (Insurance)  │     │                 │
└─────────────────┘     └──────────────────────┘     └──────────────┘     └─────────────────┘
                                   │                        │
                                   ▼                        ▼
                        ┌──────────────────┐      ┌─────────────────┐
                        │ Retry on failure │      │ Rollback if     │
                        │ (transient)      │      │ non-retryable   │
                        └──────────────────┘      └─────────────────┘
```

**Requirements:**
- Each step must complete before the next begins
- Transient failures (API downtime) should retry with exponential backoff
- Permanent failures (invalid prescription) should trigger rollback
- The system must be resilient to crashes and restarts
- No duplicate side effects (idempotency)

---

## Without Temporal (`pre-temporal` branch)

You must build **all of this yourself**:

### 1. State Persistence (~100 lines)
```csharp
// WorkflowState.cs - Track everything manually
public class WorkflowState
{
    public string WorkflowId { get; set; }
    public WorkflowStatus Status { get; set; }
    public WorkflowStep CurrentStep { get; set; }
    public int RetryCount { get; set; }
    public DateTime? NextRetryTime { get; set; }
    public DateTime? LockedUntil { get; set; }  // For distributed locking
    public string? LockedBy { get; set; }
    public HashSet<WorkflowStep> CompletedSteps { get; set; }  // For idempotency
    // ... 20+ more fields
}
```

### 2. Database Repository (~250 lines)
```csharp
// WorkflowRepository.cs - Distributed locking, idempotency tracking
public async Task<WorkflowState?> TryAcquireAndGetNextWorkflowAsync(TimeSpan lockDuration)
{
    // BEGIN TRANSACTION
    // SELECT workflow WHERE status = 'pending' AND lock_expired
    // UPDATE SET locked_until = now + duration, locked_by = this_worker
    // COMMIT
    // Handle race conditions...
}

public async Task<T?> GetIdempotentResultAsync<T>(string key, string operation)
{
    // Check if we already did this operation
    // Return cached result to prevent duplicates
}
```

### 3. State Machine & Orchestration (~250 lines)
```csharp
// WorkflowOrchestrator.cs - Manual state machine
public async Task<bool> ProcessWorkflowAsync(WorkflowState state)
{
    switch (state.CurrentStep)
    {
        case WorkflowStep.NotStarted:
            return await ExecuteStepAsync(state, WorkflowStep.VerifyOrder, ...);
        case WorkflowStep.VerifyOrder:
            return await ExecuteStepAsync(state, WorkflowStep.LoadToPharmacySystem, ...);
        // ... handle each step, errors, retries, rollback
    }
}

private async Task<bool> HandleTransientErrorAsync(WorkflowState state, Exception ex)
{
    state.RetryCount++;
    if (state.RetryCount >= state.MaxRetries)
    {
        // Initiate rollback
    }
    // Calculate exponential backoff
    var delay = initialInterval * Math.Pow(backoffCoefficient, retryCount);
    state.NextRetryTime = DateTime.UtcNow.Add(delay);
    // Persist state, release lock, wait for retry...
}
```

### 4. Background Worker (~130 lines)
```csharp
// Program.cs - Poll database for work
while (!cancellationToken.IsCancellationRequested)
{
    var workflow = await repository.TryAcquireAndGetNextWorkflowAsync(lockDuration);
    if (workflow != null)
    {
        await orchestrator.ProcessWorkflowAsync(workflow);
    }
    await Task.Delay(pollInterval);  // Polling = latency + wasted resources
}
```

### 5. Custom Exception Types
```csharp
// Distinguish retryable vs non-retryable errors
public class TransientException : Exception { }      // Retry
public class NonRetryableException : Exception { }   // Rollback
```

**Total: ~850 lines of infrastructure code** that has nothing to do with your business logic.

---

## With Temporal (`main` branch)

### The Entire Workflow (~60 lines)
```csharp
[Workflow]
public class PharmacyFulfillmentWorkflow
{
    [WorkflowRun]
    public async Task<PrescriptionOutput> FulfillPrescriptionAsync(PrescriptionInput input)
    {
        // Verify Order
        await Workflow.ExecuteActivityAsync(
            (PharmacyFulfillmentActivities act) => act.VerifyOrderAsync(input),
            options);

        // Load to Pharmacy System
        await Workflow.ExecuteActivityAsync(
            (PharmacyFulfillmentActivities act) => act.LoadPrescriptionToPharmacySystemAsync(...),
            options);

        // Adjudication
        var response = await Workflow.ExecuteActivityAsync(
            (PharmacyFulfillmentActivities act) => act.AdjudicationAsync(...),
            options);

        // Notify Customer
        await Workflow.ExecuteActivityAsync(
            (PharmacyFulfillmentActivities act) => act.NotifyCustomerAsync(input),
            options);

        return new PrescriptionOutput(response, "READY_FOR_PICKUP", input.PharmacyId);
    }
}
```

### Activities (~50 lines)
```csharp
public class PharmacyFulfillmentActivities
{
    public static readonly ActivityOptions options = new()
    {
        StartToCloseTimeout = TimeSpan.FromSeconds(10),
        RetryPolicy = new()
        {
            InitialInterval = TimeSpan.FromSeconds(1),
            MaximumInterval = TimeSpan.FromSeconds(30),
            BackoffCoefficient = 2
        }
    };

    [Activity]
    public async Task<string> VerifyOrderAsync(PrescriptionInput input)
    {
        // Just your business logic - no infrastructure concerns!
        await CallExternalApiAsync(...);
        return "SUCCESS";
    }
}
```

### Worker Setup (~30 lines)
```csharp
var client = await TemporalClient.ConnectAsync(new("localhost:7233"));

using var worker = new TemporalWorker(
    client,
    new TemporalWorkerOptions("PharmacyFulfillment")
        .AddAllActivities(new PharmacyFulfillmentActivities())
        .AddWorkflow<PharmacyFulfillmentWorkflow>());

await worker.ExecuteAsync(cancellationToken);
```

**Total: ~300 lines**, and it's all business logic.

---

## What Temporal Handles Automatically

| Concern | Without Temporal | With Temporal |
|---------|-----------------|---------------|
| **State Persistence** | SQLite + custom schema | ✅ Built-in |
| **Distributed Locking** | Manual implementation | ✅ Built-in |
| **Retry Logic** | Custom backoff code | ✅ Declarative policy |
| **Idempotency** | Track completed operations | ✅ Automatic |
| **Crash Recovery** | Poll + resume from DB | ✅ Automatic |
| **Rollback/Compensation** | Manual state machine | ✅ Saga pattern support |
| **Visibility** | Custom query endpoints | ✅ Web UI + queries |
| **Distributed Tracing** | Manual instrumentation | ✅ Built-in |
| **Timeouts** | Manual tracking | ✅ Declarative |
| **Scheduling** | Cron jobs + DB | ✅ Built-in schedules |

---

## Running the Demo

### Prerequisites
- .NET 9.0 SDK
- For Temporal version: [Temporal CLI](https://docs.temporal.io/cli) or Docker

### Pre-Temporal Version
```bash
git checkout pre-temporal
cd src
dotnet run -- --create-sample
```

This will:
1. Create a SQLite database (`pharmacy_workflow.db`)
2. Create a sample prescription workflow
3. Start polling and processing

### Temporal Version
```bash
# Start Temporal server (in another terminal)
temporal server start-dev

# Run the worker
git checkout main
cd src
dotnet run
```

Start a workflow:
```bash
temporal workflow start \
  --task-queue PharmacyFulfillment \
  --type PharmacyFulfillmentWorkflow \
  --input '{"prescriptionId":"RX-123","patientId":"P-456","medicationName":"Amoxicillin","quantity":30,"doctorId":"DR-789","pharmacyId":"PHARM-001","insuranceId":"INS-ABC"}'
```

View in Temporal UI: http://localhost:8233

---

## Scenario Demos

Both implementations support failure scenarios via environment variable:

```bash
# Normal execution
SCENARIO_TYPE=Normal dotnet run

# Simulate API downtime (triggers retries)
SCENARIO_TYPE=PharmacyFulfillmentWorkflowAPIDowntime dotnet run

# Simulate invalid prescription (triggers rollback)
SCENARIO_TYPE=PharmacyFulfillmentWorkflowInvalidPrescription dotnet run
```

---

## Key Takeaways

1. **Infrastructure vs Business Logic**: Without Temporal, ~70% of your code is infrastructure. With Temporal, you write only business logic.

2. **Correctness**: The manual implementation has many edge cases (lock expiration, partial failures, race conditions). Temporal handles these correctly by design.

3. **Observability**: Temporal provides a UI showing workflow state, history, and pending activities. The manual version requires custom tooling.

4. **Maintenance**: Every change to retry logic, timeouts, or error handling in the manual version requires careful testing. Temporal's declarative approach is less error-prone.

5. **Scalability**: The polling approach wastes resources and adds latency. Temporal uses efficient event-driven processing.

---

## Learn More

- [Temporal Documentation](https://docs.temporal.io)
- [Temporal .NET SDK](https://github.com/temporalio/sdk-dotnet)
- [Temporal YouTube Channel](https://www.youtube.com/@temporalio)
