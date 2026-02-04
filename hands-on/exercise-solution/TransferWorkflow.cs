using Temporalio.Workflows;

namespace WalletTransfer;

public record TransferInput(
    string FromAccount,
    string ToAccount,
    decimal Amount
);

public record TransferOutput(
    bool Success,
    string Message
);

/// <summary>
/// SOLUTION: Temporal Workflow for money transfers with compensation.
/// </summary>
[Workflow]
public class TransferWorkflow
{
    [WorkflowRun]
    public async Task<TransferOutput> RunAsync(TransferInput input)
    {
        var logger = Workflow.Logger;
        logger.LogInformation("Starting transfer: ${Amount} from {From} to {To}",
            input.Amount, input.FromAccount, input.ToAccount);

        bool debitCompleted = false;

        try
        {
            // Step 1: Debit source account
            logger.LogInformation("Step 1: Debiting {Account}...", input.FromAccount);
            await Workflow.ExecuteActivityAsync(
                (TransferActivities act) => act.DebitAccountAsync(input.FromAccount, input.Amount),
                TransferActivities.WalletOptions);
            debitCompleted = true;
            logger.LogInformation("Step 1 complete: Debit succeeded");

            // Step 2: Credit destination account
            logger.LogInformation("Step 2: Crediting {Account}...", input.ToAccount);
            await Workflow.ExecuteActivityAsync(
                (TransferActivities act) => act.CreditAccountAsync(input.ToAccount, input.Amount),
                TransferActivities.WalletOptions);
            logger.LogInformation("Step 2 complete: Credit succeeded");

            return new TransferOutput(
                Success: true,
                Message: $"Successfully transferred ${input.Amount} from {input.FromAccount} to {input.ToAccount}"
            );
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Transfer failed: {Message}", ex.Message);

            // COMPENSATION: If debit succeeded but credit failed, refund!
            if (debitCompleted)
            {
                logger.LogWarning("Debit succeeded but credit failed - compensating with refund...");

                try
                {
                    await Workflow.ExecuteActivityAsync(
                        (TransferActivities act) => act.RefundAccountAsync(input.FromAccount, input.Amount),
                        TransferActivities.WalletOptions);

                    logger.LogInformation("Compensation complete: Refund succeeded");

                    return new TransferOutput(
                        Success: false,
                        Message: $"Transfer failed (credit error), but successfully refunded ${input.Amount} to {input.FromAccount}"
                    );
                }
                catch (Exception refundEx)
                {
                    // Even with Temporal's retries, if refund ultimately fails,
                    // we have a complete record in the workflow history for manual resolution
                    logger.LogError(refundEx, "CRITICAL: Refund also failed!");

                    return new TransferOutput(
                        Success: false,
                        Message: $"CRITICAL: Transfer failed and refund failed. Check workflow history for details."
                    );
                }
            }

            return new TransferOutput(
                Success: false,
                Message: $"Transfer failed: {ex.Message}"
            );
        }
    }
}
