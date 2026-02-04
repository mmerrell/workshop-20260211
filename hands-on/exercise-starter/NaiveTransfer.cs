namespace WalletTransfer;

/// <summary>
/// Naive implementation - assumes everything works.
/// </summary>
public class NaiveTransfer
{
    private readonly WalletClient _client;

    public NaiveTransfer(WalletClient client)
    {
        _client = client;
    }

    public async Task TransferAsync(string fromAccount, string toAccount, decimal amount)
    {
        Console.WriteLine($"Transferring ${amount} from {fromAccount} to {toAccount}");

        // Step 1: Take money from source
        await _client.DebitAsync(fromAccount, amount);
        Console.WriteLine($"  Debited {fromAccount}");

        // Step 2: Give money to destination
        await _client.CreditAsync(toAccount, amount);
        Console.WriteLine($"  Credited {toAccount}");

        Console.WriteLine("Transfer complete!");
    }
}
