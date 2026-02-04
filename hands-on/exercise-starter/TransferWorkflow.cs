using Temporalio.Workflows;

namespace WalletTransfer;

/// <summary>
/// Input for the money transfer workflow.
/// </summary>
public record TransferInput(
    string FromAccount,
    string ToAccount,
    decimal Amount
);

/// <summary>
/// Output from the money transfer workflow.
/// </summary>
public record TransferOutput(
    bool Success,
    string Message
);

/// <summary>
/// EXERCISE: Implement a Temporal Workflow for money transfers.
///
/// A workflow is:
/// - Durable: survives crashes, restarts, even server failures
/// - Deterministic: must produce the same results when replayed
/// - The orchestrator: calls activities to do the actual work
///
/// Rules for workflow code:
/// - NO network calls (use activities)
/// - NO random numbers (use Workflow.Random if needed)
/// - NO current time (use Workflow.UtcNow)
/// - NO Thread.Sleep (use Workflow.DelayAsync)
/// </summary>
[Workflow]
public class TransferWorkflow
{
    // =========================================================================
    // EXERCISE 4: Implement the workflow's Run method
    //
    // Steps:
    // 1. Debit the source account (call DebitAccountAsync activity)
    // 2. Credit the destination account (call CreditAccountAsync activity)
    // 3. If credit fails, compensate by calling RefundAccountAsync
    //
    // Use try/finally to ensure compensation happens!
    //
    // Calling an activity looks like:
    //   await Workflow.ExecuteActivityAsync(
    //       (TransferActivities act) => act.DebitAccountAsync(accountId, amount),
    //       TransferActivities.WalletOptions);
    // =========================================================================

    [WorkflowRun]
    public async Task<TransferOutput> RunAsync(TransferInput input)
    {
        // TODO: Implement the workflow

        // Hint: Structure it like this:
        //
        // bool debitCompleted = false;
        // try
        // {
        //     // Step 1: Debit
        //     await Workflow.ExecuteActivityAsync(...);
        //     debitCompleted = true;
        //
        //     // Step 2: Credit
        //     await Workflow.ExecuteActivityAsync(...);
        //
        //     return new TransferOutput(true, "Transfer complete!");
        // }
        // catch (Exception ex)
        // {
        //     // If debit succeeded but credit failed, compensate
        //     if (debitCompleted)
        //     {
        //         await Workflow.ExecuteActivityAsync(/* RefundAccountAsync */);
        //     }
        //     return new TransferOutput(false, ex.Message);
        // }

        throw new NotImplementedException("TODO: Implement TransferWorkflow.RunAsync");
    }
}
