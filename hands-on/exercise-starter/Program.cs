using WalletTransfer;

var client = new WalletClient();

if (args.Contains("--setup"))
{
    Console.WriteLine("Setting up accounts...");
    await client.ResetAsync();
    await client.CreateAccountAsync("alice");
    await client.CreditAsync("alice", 1000);
    await client.CreateAccountAsync("bob");
    await client.CreditAsync("bob", 500);
    Console.WriteLine("Created alice ($1000) and bob ($500)");
    return;
}

Console.WriteLine($"Balances before: alice=${await client.GetBalanceAsync("alice")}, bob=${await client.GetBalanceAsync("bob")}");

if (args.Contains("--naive"))
{
    var transfer = new NaiveTransfer(client);
    try
    {
        await transfer.TransferAsync("alice", "bob", 100);
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Transfer failed: {ex.Message}");
    }
}
else if (args.Contains("--adhoc"))
{
    var transfer = new AdHocTransfer(client);
    await transfer.TransferAsync("alice", "bob", 100);
}
else
{
    // TODO: Temporal workflow
    Console.WriteLine("Usage:");
    Console.WriteLine("  dotnet run -- --setup    Create test accounts");
    Console.WriteLine("  dotnet run -- --naive    Run naive transfer (happy path only)");
    Console.WriteLine("  dotnet run -- --adhoc    Run ad-hoc transfer (manual retries)");
    Console.WriteLine("  dotnet run               Run Temporal workflow (exercise)");
    return;
}

Console.WriteLine($"Balances after: alice=${await client.GetBalanceAsync("alice")}, bob=${await client.GetBalanceAsync("bob")}");
