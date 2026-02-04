using Microsoft.Extensions.Logging;
using Temporalio.Client;
using Temporalio.Worker;
using WalletTransfer;

// ============================================================================
// TEMPORAL WORKSHOP: Money Transfer Exercise
//
// This program demonstrates:
// 1. The "before Temporal" approach with manual retry/compensation (broken!)
// 2. The Temporal approach with activities and workflows (your exercise!)
//
// Usage:
//   dotnet run                    # Run in Temporal mode (once you implement it)
//   dotnet run -- --manual        # Run in manual mode to see the problems
//   dotnet run -- --setup         # Create test accounts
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

// Default: Run Temporal workflow
await RunTemporalTransfer();

// ============================================================================
// Setup: Create test accounts with initial balances
// ============================================================================
async Task SetupAccounts()
{
    Console.WriteLine("Setting up test accounts...\n");

    await client.ResetAsync();

    // Create Alice with $1000
    await client.CreateAccountAsync("alice");
    await client.CreditAsync("alice", 1000);
    Console.WriteLine("Created account 'alice' with $1000");

    // Create Bob with $500
    await client.CreateAccountAsync("bob");
    await client.CreditAsync("bob", 500);
    Console.WriteLine("Created account 'bob' with $500");

    Console.WriteLine("\nAccounts ready! Run transfers with:");
    Console.WriteLine("  dotnet run -- --manual    # See the problems");
    Console.WriteLine("  dotnet run                # Use Temporal (after implementing)");
}

// ============================================================================
// Manual Transfer: Shows the problems with manual retry/compensation
// ============================================================================
async Task RunManualTransfer()
{
    Console.WriteLine("╔══════════════════════════════════════════════════════════════╗");
    Console.WriteLine("║  MANUAL TRANSFER MODE (Before Temporal)                      ║");
    Console.WriteLine("║  Watch how messy retry and compensation logic gets!          ║");
    Console.WriteLine("╚══════════════════════════════════════════════════════════════╝\n");

    var transfer = new ManualTransfer(client);

    // Show initial balances
    Console.WriteLine("Initial balances:");
    Console.WriteLine($"  Alice: ${await client.GetBalanceAsync("alice")}");
    Console.WriteLine($"  Bob:   ${await client.GetBalanceAsync("bob")}\n");

    // Transfer $100 from Alice to Bob
    var result = await transfer.TransferAsync("alice", "bob", 100);

    Console.WriteLine($"\nResult: {(result.Success ? "SUCCESS" : "FAILED")}");
    if (result.Success)
        Console.WriteLine($"  {result.Message}");
    else
        Console.WriteLine($"  Error: {result.Error}");

    if (result.RequiresManualIntervention)
    {
        Console.WriteLine("\n🚨 MANUAL INTERVENTION REQUIRED! 🚨");
        Console.WriteLine("This is exactly the problem Temporal solves.");
    }

    // Show final balances
    Console.WriteLine("\nFinal balances:");
    Console.WriteLine($"  Alice: ${await client.GetBalanceAsync("alice")}");
    Console.WriteLine($"  Bob:   ${await client.GetBalanceAsync("bob")}");
}

// ============================================================================
// Temporal Transfer: Your exercise implementation!
// ============================================================================
async Task RunTemporalTransfer()
{
    Console.WriteLine("╔══════════════════════════════════════════════════════════════╗");
    Console.WriteLine("║  TEMPORAL TRANSFER MODE                                      ║");
    Console.WriteLine("║  Durable, retryable, with automatic compensation!            ║");
    Console.WriteLine("╚══════════════════════════════════════════════════════════════╝\n");

    // Show initial balances
    Console.WriteLine("Initial balances:");
    Console.WriteLine($"  Alice: ${await client.GetBalanceAsync("alice")}");
    Console.WriteLine($"  Bob:   ${await client.GetBalanceAsync("bob")}\n");

    // =========================================================================
    // EXERCISE 5: Connect to Temporal and run the workflow
    //
    // Steps:
    // 1. Create a TemporalClient connected to localhost:7233
    // 2. Create a Worker that hosts your TransferActivities and TransferWorkflow
    // 3. Start the worker
    // 4. Execute the workflow
    // 5. Print the result
    //
    // Hints:
    //   var temporalClient = await TemporalClient.ConnectAsync(new("localhost:7233"));
    //
    //   var worker = new TemporalWorker(
    //       temporalClient,
    //       new TemporalWorkerOptions("money-transfer-queue")
    //           .AddActivity(new TransferActivities(client))
    //           .AddWorkflow<TransferWorkflow>());
    //
    //   await worker.ExecuteAsync(async () => {
    //       var result = await temporalClient.ExecuteWorkflowAsync(
    //           (TransferWorkflow wf) => wf.RunAsync(new TransferInput("alice", "bob", 100)),
    //           new(id: $"transfer-{Guid.NewGuid():N}", taskQueue: "money-transfer-queue"));
    //       Console.WriteLine($"Result: {result.Success} - {result.Message}");
    //   });
    // =========================================================================

    Console.WriteLine("TODO: Implement Temporal workflow execution in Program.cs");
    Console.WriteLine("\nOnce implemented, you'll see:");
    Console.WriteLine("  - Automatic retries when the flaky service fails");
    Console.WriteLine("  - Guaranteed compensation if credit fails after debit");
    Console.WriteLine("  - Full visibility in Temporal UI (http://localhost:8233)");

    // Show final balances
    Console.WriteLine("\nFinal balances:");
    Console.WriteLine($"  Alice: ${await client.GetBalanceAsync("alice")}");
    Console.WriteLine($"  Bob:   ${await client.GetBalanceAsync("bob")}");
}
