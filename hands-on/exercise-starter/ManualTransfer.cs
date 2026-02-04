namespace WalletTransfer;

/// <summary>
/// BEFORE TEMPORAL: Manual retry and compensation logic.
///
/// This class demonstrates the problems with handling retries and
/// compensation manually. Look at all the complexity!
///
/// Problems:
/// 1. Retry logic is verbose and error-prone
/// 2. Compensation (refund) can also fail - then what?
/// 3. No visibility into what step we're on
/// 4. If process crashes mid-transfer, money can be lost
/// 5. No audit trail of what happened
/// </summary>
public class ManualTransfer
{
    private readonly WalletClient _client;
    private const int MaxRetries = 3;

    public ManualTransfer(WalletClient client)
    {
        _client = client;
    }

    /// <summary>
    /// Transfer money from one account to another.
    ///
    /// Steps:
    /// 1. Debit the source account
    /// 2. Credit the destination account
    ///
    /// If step 2 fails after step 1 succeeds, we need to refund step 1!
    /// </summary>
    public async Task<TransferResult> TransferAsync(
        string fromAccount,
        string toAccount,
        decimal amount)
    {
        Console.WriteLine($"Starting transfer: ${amount} from {fromAccount} to {toAccount}");

        // STEP 1: Debit source account (with manual retry)
        bool debitSucceeded = false;
        Exception? lastDebitError = null;

        for (int attempt = 1; attempt <= MaxRetries; attempt++)
        {
            try
            {
                Console.WriteLine($"  Debit attempt {attempt}/{MaxRetries}...");
                await _client.DebitAsync(fromAccount, amount);
                debitSucceeded = true;
                Console.WriteLine($"  ✓ Debit succeeded");
                break;
            }
            catch (Exception ex)
            {
                lastDebitError = ex;
                Console.WriteLine($"  ✗ Debit failed: {ex.Message}");

                if (attempt < MaxRetries)
                {
                    var delay = TimeSpan.FromSeconds(Math.Pow(2, attempt - 1));
                    Console.WriteLine($"    Retrying in {delay.TotalSeconds}s...");
                    await Task.Delay(delay);
                }
            }
        }

        if (!debitSucceeded)
        {
            return new TransferResult
            {
                Success = false,
                Error = $"Debit failed after {MaxRetries} attempts: {lastDebitError?.Message}"
            };
        }

        // STEP 2: Credit destination account (with manual retry)
        bool creditSucceeded = false;
        Exception? lastCreditError = null;

        for (int attempt = 1; attempt <= MaxRetries; attempt++)
        {
            try
            {
                Console.WriteLine($"  Credit attempt {attempt}/{MaxRetries}...");
                await _client.CreditAsync(toAccount, amount);
                creditSucceeded = true;
                Console.WriteLine($"  ✓ Credit succeeded");
                break;
            }
            catch (Exception ex)
            {
                lastCreditError = ex;
                Console.WriteLine($"  ✗ Credit failed: {ex.Message}");

                if (attempt < MaxRetries)
                {
                    var delay = TimeSpan.FromSeconds(Math.Pow(2, attempt - 1));
                    Console.WriteLine($"    Retrying in {delay.TotalSeconds}s...");
                    await Task.Delay(delay);
                }
            }
        }

        if (!creditSucceeded)
        {
            // PROBLEM: Credit failed but debit succeeded!
            // We need to compensate by refunding the debit.
            // But what if the refund also fails?!

            Console.WriteLine($"  ⚠️ Credit failed! Attempting to refund debit...");

            bool refundSucceeded = false;
            for (int attempt = 1; attempt <= MaxRetries; attempt++)
            {
                try
                {
                    Console.WriteLine($"  Refund attempt {attempt}/{MaxRetries}...");
                    await _client.CreditAsync(fromAccount, amount);
                    refundSucceeded = true;
                    Console.WriteLine($"  ✓ Refund succeeded");
                    break;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"  ✗ Refund failed: {ex.Message}");

                    if (attempt < MaxRetries)
                    {
                        var delay = TimeSpan.FromSeconds(Math.Pow(2, attempt - 1));
                        await Task.Delay(delay);
                    }
                }
            }

            if (!refundSucceeded)
            {
                // CATASTROPHE: Money was debited but credit and refund both failed!
                // Manual intervention required!
                return new TransferResult
                {
                    Success = false,
                    Error = $"CRITICAL: Debit succeeded, credit failed, AND refund failed! " +
                            $"${amount} may be lost from {fromAccount}! " +
                            $"Manual intervention required!",
                    RequiresManualIntervention = true
                };
            }

            return new TransferResult
            {
                Success = false,
                Error = $"Credit failed after {MaxRetries} attempts (refund succeeded): {lastCreditError?.Message}"
            };
        }

        return new TransferResult
        {
            Success = true,
            Message = $"Successfully transferred ${amount} from {fromAccount} to {toAccount}"
        };
    }
}

public class TransferResult
{
    public bool Success { get; init; }
    public string? Message { get; init; }
    public string? Error { get; init; }
    public bool RequiresManualIntervention { get; init; }
}
