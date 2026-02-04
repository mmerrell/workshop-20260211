using System.Collections.Concurrent;

// ============================================================================
// FLAKY WALLET SERVICE
// A deliberately unreliable microservice for Temporal training.
//
// Endpoints:
//   POST /accounts           - Create account
//   GET  /accounts/{id}      - Get balance
//   POST /accounts/{id}/credit  - Add money (CAN FAIL!)
//   POST /accounts/{id}/debit   - Remove money (CAN FAIL!)
//   POST /reset              - Clear all data
//
// Set FAILURE_RATE env var (0.0 to 1.0, default 0.3 = 30% failures)
// ============================================================================

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

// In-memory database
var accounts = new ConcurrentDictionary<string, Account>();
var transactions = new List<Transaction>();

// Configurable failure rate
var failureRate = double.Parse(Environment.GetEnvironmentVariable("FAILURE_RATE") ?? "0.3");
var random = new Random();

Console.WriteLine($"""

╔══════════════════════════════════════════════════════════════╗
║           🎰 FLAKY WALLET SERVICE 🎰                         ║
║                                                              ║
║  Failure Rate: {failureRate * 100,5:F1}%                                       ║
║  Set FAILURE_RATE env var to change (0.0 - 1.0)              ║
║                                                              ║
║  Endpoints:                                                  ║
║    POST /accounts              - Create account              ║
║    GET  /accounts/{{id}}         - Get balance                ║
║    POST /accounts/{{id}}/credit  - Add money (can fail!)      ║
║    POST /accounts/{{id}}/debit   - Remove money (can fail!)   ║
║    POST /reset                 - Clear all data              ║
╚══════════════════════════════════════════════════════════════╝

""");

// Health check
app.MapGet("/health", () => Results.Ok(new { status = "healthy", failure_rate = failureRate }));

// Create account
app.MapPost("/accounts", (CreateAccountRequest? req) =>
{
    var id = req?.AccountId ?? Guid.NewGuid().ToString()[..8];

    if (accounts.ContainsKey(id))
        return Results.Conflict(new { error = "Account already exists" });

    var account = new Account(id, req?.Name ?? "Unnamed", 0, DateTime.UtcNow);
    accounts[id] = account;

    Console.WriteLine($"✅ Created account {id}");
    return Results.Created($"/accounts/{id}", account);
});

// Get account
app.MapGet("/accounts/{id}", (string id) =>
{
    if (!accounts.TryGetValue(id, out var account))
        return Results.NotFound(new { error = "Account not found" });

    return Results.Ok(account);
});

// Credit account (CAN FAIL!)
app.MapPost("/accounts/{id}/credit", (string id, AmountRequest req) =>
{
    // Maybe fail randomly
    if (random.NextDouble() < failureRate)
    {
        Console.WriteLine($"💥 Simulated failure in credit for {id}!");
        return Results.Json(
            new { error = "Service temporarily unavailable", operation = "credit", retry = true },
            statusCode: 503);
    }

    if (!accounts.TryGetValue(id, out var account))
        return Results.NotFound(new { error = "Account not found" });

    if (req.Amount <= 0)
        return Results.BadRequest(new { error = "Amount must be positive" });

    var oldBalance = account.Balance;
    var newBalance = oldBalance + req.Amount;
    accounts[id] = account with { Balance = newBalance };

    var tx = new Transaction(
        Guid.NewGuid().ToString()[..8],
        id, "credit", req.Amount,
        oldBalance, newBalance,
        DateTime.UtcNow);
    lock (transactions) { transactions.Add(tx); }

    Console.WriteLine($"✅ Credit {id}: +${req.Amount} (${oldBalance} → ${newBalance})");
    return Results.Ok(tx);
});

// Debit account (CAN FAIL!)
app.MapPost("/accounts/{id}/debit", (string id, AmountRequest req) =>
{
    // Maybe fail randomly
    if (random.NextDouble() < failureRate)
    {
        Console.WriteLine($"💥 Simulated failure in debit for {id}!");
        return Results.Json(
            new { error = "Service temporarily unavailable", operation = "debit", retry = true },
            statusCode: 503);
    }

    if (!accounts.TryGetValue(id, out var account))
        return Results.NotFound(new { error = "Account not found" });

    if (req.Amount <= 0)
        return Results.BadRequest(new { error = "Amount must be positive" });

    if (account.Balance < req.Amount)
        return Results.BadRequest(new { error = "Insufficient funds", balance = account.Balance, requested = req.Amount });

    var oldBalance = account.Balance;
    var newBalance = oldBalance - req.Amount;
    accounts[id] = account with { Balance = newBalance };

    var tx = new Transaction(
        Guid.NewGuid().ToString()[..8],
        id, "debit", req.Amount,
        oldBalance, newBalance,
        DateTime.UtcNow);
    lock (transactions) { transactions.Add(tx); }

    Console.WriteLine($"✅ Debit {id}: -${req.Amount} (${oldBalance} → ${newBalance})");
    return Results.Ok(tx);
});

// Get transactions for account
app.MapGet("/accounts/{id}/transactions", (string id) =>
{
    if (!accounts.ContainsKey(id))
        return Results.NotFound(new { error = "Account not found" });

    List<Transaction> accountTxs;
    lock (transactions) { accountTxs = transactions.Where(t => t.AccountId == id).ToList(); }
    return Results.Ok(accountTxs);
});

// Reset all data
app.MapPost("/reset", () =>
{
    accounts.Clear();
    lock (transactions) { transactions.Clear(); }
    Console.WriteLine("🔄 Database reset");
    return Results.Ok(new { status = "reset complete" });
});

app.Run("http://localhost:5050");

// Records
record Account(string Id, string Name, decimal Balance, DateTime CreatedAt);
record Transaction(string Id, string AccountId, string Type, decimal Amount, decimal OldBalance, decimal NewBalance, DateTime Timestamp);
record CreateAccountRequest(string? AccountId, string? Name);
record AmountRequest(decimal Amount);
