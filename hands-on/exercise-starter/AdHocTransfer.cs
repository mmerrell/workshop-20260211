namespace WalletTransfer;

/// <summary>
/// Ad-hoc implementation - manual retries and compensation.
/// </summary>
public class AdHocTransfer
{
    private readonly WalletClient _client;

    public AdHocTransfer(WalletClient client)
    {
        _client = client;
    }

    public async Task TransferAsync(string fromAccount, string toAccount, decimal amount)
    {
        Console.WriteLine($"Transferring ${amount} from {fromAccount} to {toAccount}");

        // Step 1: Debit with retries
        bool debitDone = false;
        for (int i = 1; i <= 3; i++)
        {
            try
            {
                Console.WriteLine($"  Debit attempt {i}...");
                await _client.DebitAsync(fromAccount, amount);
                Console.WriteLine($"  Debited {fromAccount}");
                debitDone = true;
                break;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  Failed: {ex.Message}");
                if (i < 3) await Task.Delay(1000 * i);
            }
        }

        if (!debitDone)
        {
            Console.WriteLine("Debit failed after 3 attempts. Giving up.");
            return;
        }

        // Step 2: Credit with retries
        bool creditDone = false;
        for (int i = 1; i <= 3; i++)
        {
            try
            {
                Console.WriteLine($"  Credit attempt {i}...");
                await _client.CreditAsync(toAccount, amount);
                Console.WriteLine($"  Credited {toAccount}");
                creditDone = true;
                break;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  Failed: {ex.Message}");
                if (i < 3) await Task.Delay(1000 * i);
            }
        }

        if (!creditDone)
        {
            // Credit failed - need to refund the debit
            Console.WriteLine("Credit failed. Attempting refund...");

            for (int i = 1; i <= 3; i++)
            {
                try
                {
                    Console.WriteLine($"  Refund attempt {i}...");
                    await _client.CreditAsync(fromAccount, amount);
                    Console.WriteLine($"  Refunded {fromAccount}");
                    Console.WriteLine("Transfer failed but refund succeeded.");
                    return;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"  Failed: {ex.Message}");
                    if (i < 3) await Task.Delay(1000 * i);
                }
            }

            Console.WriteLine("CRITICAL: Refund failed! Money may be lost!");
            return;
        }

        Console.WriteLine("Transfer complete!");
    }
}
