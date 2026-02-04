using Microsoft.Extensions.Logging;
using Temporalio.Activities;
using Temporalio.Workflows;

namespace WalletTransfer;

/// <summary>
/// SOLUTION: Temporal Activities for the money transfer.
/// </summary>
public class TransferActivities
{
    private readonly WalletClient _client;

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

    [Activity]
    public async Task DebitAccountAsync(string accountId, decimal amount)
    {
        var logger = ActivityExecutionContext.Current.Logger;
        logger.LogInformation("Debiting ${Amount} from account {AccountId}", amount, accountId);

        await _client.DebitAsync(accountId, amount);

        logger.LogInformation("✓ Debit complete: ${Amount} from {AccountId}", amount, accountId);
    }

    [Activity]
    public async Task CreditAccountAsync(string accountId, decimal amount)
    {
        var logger = ActivityExecutionContext.Current.Logger;
        logger.LogInformation("Crediting ${Amount} to account {AccountId}", amount, accountId);

        await _client.CreditAsync(accountId, amount);

        logger.LogInformation("✓ Credit complete: ${Amount} to {AccountId}", amount, accountId);
    }

    [Activity]
    public async Task RefundAccountAsync(string accountId, decimal amount)
    {
        var logger = ActivityExecutionContext.Current.Logger;
        logger.LogWarning("⚠️ COMPENSATION: Refunding ${Amount} to account {AccountId}", amount, accountId);

        await _client.CreditAsync(accountId, amount);

        logger.LogInformation("✓ Refund complete: ${Amount} to {AccountId}", amount, accountId);
    }
}
