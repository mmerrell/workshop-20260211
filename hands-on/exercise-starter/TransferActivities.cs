using Temporalio.Activities;
using Temporalio.Workflows;

namespace WalletTransfer;

/// <summary>
/// EXERCISE: Implement Temporal Activities for the money transfer.
///
/// Activities are where you put code that:
/// - Makes network calls
/// - Does I/O (database, file system)
/// - Can fail and should be retried
///
/// Each activity should be a small, focused unit of work.
/// </summary>
public class TransferActivities
{
    private readonly WalletClient _client;

    /// <summary>
    /// Activity options for wallet operations.
    ///
    /// TODO: Adjust these values. Consider:
    /// - How long should we wait for a single attempt?
    /// - How many times should we retry?
    /// - How long between retries?
    /// </summary>
    public static readonly ActivityOptions WalletOptions = new()
    {
        StartToCloseTimeout = TimeSpan.FromSeconds(10),
        RetryPolicy = new()
        {
            InitialInterval = TimeSpan.FromSeconds(1),
            MaximumInterval = TimeSpan.FromSeconds(10),
            BackoffCoefficient = 2,
            MaximumAttempts = 5
        }
    };

    public TransferActivities(WalletClient client)
    {
        _client = client;
    }

    // =========================================================================
    // EXERCISE 1: Implement DebitAccountAsync
    //
    // This activity should:
    // 1. Call _client.DebitAsync(accountId, amount)
    // 2. Log what it's doing
    //
    // The [Activity] attribute tells Temporal this is an activity.
    // Temporal will handle retries automatically based on WalletOptions!
    // =========================================================================

    [Activity]
    public async Task DebitAccountAsync(string accountId, decimal amount)
    {
        // TODO: Implement this activity
        // Hint: Use ActivityExecutionContext.Current.Logger for logging

        throw new NotImplementedException("TODO: Implement DebitAccountAsync");
    }

    // =========================================================================
    // EXERCISE 2: Implement CreditAccountAsync
    //
    // Same as above, but for crediting an account.
    // =========================================================================

    [Activity]
    public async Task CreditAccountAsync(string accountId, decimal amount)
    {
        // TODO: Implement this activity

        throw new NotImplementedException("TODO: Implement CreditAccountAsync");
    }

    // =========================================================================
    // EXERCISE 3 (COMPENSATION): Implement RefundAccountAsync
    //
    // This is the "undo" for DebitAccountAsync.
    // If the credit fails after debit succeeds, we call this to refund.
    //
    // Question: How is this different from CreditAccountAsync?
    // Answer: Semantically it's a compensation/rollback, even though
    //         mechanically it's the same. In a real system you might
    //         log it differently or use a different transaction type.
    // =========================================================================

    [Activity]
    public async Task RefundAccountAsync(string accountId, decimal amount)
    {
        // TODO: Implement this activity
        // Hint: This is basically a credit, but logged as a "refund"

        throw new NotImplementedException("TODO: Implement RefundAccountAsync");
    }
}
