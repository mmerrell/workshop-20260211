using Microsoft.Extensions.Logging;
using Temporalio.Client;
using Temporalio.Worker;
using WalletTransfer;

// ============================================================================
// SOLUTION: Complete Temporal Money Transfer
// ============================================================================

var walletServiceUrl = Environment.GetEnvironmentVariable("WALLET_URL") ?? "http://localhost:5050";
var client = new WalletClient(walletServiceUrl);

if (args.Contains("--setup"))
{
    await SetupAccounts();
    return;
}

if (args.Contains("--manual"))
{
    await RunManualTransfer();
    return;
}

await RunTemporalTransfer();

async Task SetupAccounts()
{
    Console.WriteLine("Setting up test accounts...\n");

    await client.ResetAsync();

    await client.CreateAccountAsync("alice");
    await client.CreditAsync("alice", 1000);
    Console.WriteLine("Created account 'alice' with $1000");

    await client.CreateAccountAsync("bob");
    await client.CreditAsync("bob", 500);
    Console.WriteLine("Created account 'bob' with $500");

    Console.WriteLine("\nAccounts ready!");
}

async Task RunManualTransfer()
{
    Console.WriteLine("╔══════════════════════════════════════════════════════════════╗");
    Console.WriteLine("║  MANUAL TRANSFER MODE (Before Temporal)                      ║");
    Console.WriteLine("╚══════════════════════════════════════════════════════════════╝\n");

    var transfer = new ManualTransfer(client);

    Console.WriteLine("Initial balances:");
    Console.WriteLine($"  Alice: ${await client.GetBalanceAsync("alice")}");
    Console.WriteLine($"  Bob:   ${await client.GetBalanceAsync("bob")}\n");

    var result = await transfer.TransferAsync("alice", "bob", 100);

    Console.WriteLine($"\nResult: {(result.Success ? "SUCCESS" : "FAILED")}");
    if (result.Success)
        Console.WriteLine($"  {result.Message}");
    else
        Console.WriteLine($"  Error: {result.Error}");

    Console.WriteLine("\nFinal balances:");
    Console.WriteLine($"  Alice: ${await client.GetBalanceAsync("alice")}");
    Console.WriteLine($"  Bob:   ${await client.GetBalanceAsync("bob")}");
}

async Task RunTemporalTransfer()
{
    Console.WriteLine("╔══════════════════════════════════════════════════════════════╗");
    Console.WriteLine("║  TEMPORAL TRANSFER MODE                                      ║");
    Console.WriteLine("║  Durable, retryable, with automatic compensation!            ║");
    Console.WriteLine("╚══════════════════════════════════════════════════════════════╝\n");

    Console.WriteLine("Initial balances:");
    Console.WriteLine($"  Alice: ${await client.GetBalanceAsync("alice")}");
    Console.WriteLine($"  Bob:   ${await client.GetBalanceAsync("bob")}\n");

    // Connect to Temporal
    var temporalClient = await TemporalClient.ConnectAsync(new("localhost:7233"));
    Console.WriteLine("Connected to Temporal server\n");

    // Create and run the worker
    using var worker = new TemporalWorker(
        temporalClient,
        new TemporalWorkerOptions("money-transfer-queue")
            .AddActivity(new TransferActivities(client))
            .AddWorkflow<TransferWorkflow>());

    Console.WriteLine("Starting worker...\n");

    // Run the worker and execute a workflow
    await worker.ExecuteAsync(async () =>
    {
        var workflowId = $"transfer-{DateTime.UtcNow:yyyyMMdd-HHmmss}";

        Console.WriteLine($"Executing workflow: {workflowId}");
        Console.WriteLine("Watch it in Temporal UI: http://localhost:8233\n");

        var result = await temporalClient.ExecuteWorkflowAsync(
            (TransferWorkflow wf) => wf.RunAsync(new TransferInput("alice", "bob", 100)),
            new(id: workflowId, taskQueue: "money-transfer-queue"));

        Console.WriteLine($"\n{'=',-60}");
        Console.WriteLine($"RESULT: {(result.Success ? "✅ SUCCESS" : "❌ FAILED")}");
        Console.WriteLine($"Message: {result.Message}");
        Console.WriteLine($"{'=',-60}");
    });

    Console.WriteLine("\nFinal balances:");
    Console.WriteLine($"  Alice: ${await client.GetBalanceAsync("alice")}");
    Console.WriteLine($"  Bob:   ${await client.GetBalanceAsync("bob")}");
}
