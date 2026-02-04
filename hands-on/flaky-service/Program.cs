using System.Collections.Concurrent;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

var accounts = new ConcurrentDictionary<string, Account>();
var failureRate = double.Parse(Environment.GetEnvironmentVariable("FAILURE_RATE") ?? "0.3");
var random = new Random();

Console.WriteLine($@"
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
");

app.MapGet("/health", () => Results.Ok(new { status = "healthy", failure_rate = failureRate }));

app.MapPost("/accounts", (CreateAccountRequest? req) =>
{
    var id = req?.AccountId ?? Guid.NewGuid().ToString()[..8];
    if (accounts.ContainsKey(id))
        return Results.Conflict(new { error = "Account already exists" });

    accounts[id] = new Account(id, req?.Name ?? "Unnamed", 0);
    Console.WriteLine($"✅ Created account {id}");
    return Results.Created($"/accounts/{id}", accounts[id]);
});

app.MapGet("/accounts/{id}", (string id) =>
{
    if (!accounts.TryGetValue(id, out var account))
        return Results.NotFound(new { error = "Account not found" });
    return Results.Ok(account);
});

app.MapPost("/accounts/{id}/credit", (string id, AmountRequest req) =>
{
    if (random.NextDouble() < failureRate)
    {
        Console.WriteLine($"💥 Simulated failure in credit for {id}");
        return Results.Json(new { error = "Service temporarily unavailable" }, statusCode: 503);
    }

    if (!accounts.TryGetValue(id, out var account))
        return Results.NotFound(new { error = "Account not found" });

    accounts[id] = account with { Balance = account.Balance + req.Amount };
    Console.WriteLine($"✅ Credit {id}: +${req.Amount} (now ${accounts[id].Balance})");
    return Results.Ok(accounts[id]);
});

app.MapPost("/accounts/{id}/debit", (string id, AmountRequest req) =>
{
    if (random.NextDouble() < failureRate)
    {
        Console.WriteLine($"💥 Simulated failure in debit for {id}");
        return Results.Json(new { error = "Service temporarily unavailable" }, statusCode: 503);
    }

    if (!accounts.TryGetValue(id, out var account))
        return Results.NotFound(new { error = "Account not found" });

    if (account.Balance < req.Amount)
        return Results.BadRequest(new { error = "Insufficient funds" });

    accounts[id] = account with { Balance = account.Balance - req.Amount };
    Console.WriteLine($"✅ Debit {id}: -${req.Amount} (now ${accounts[id].Balance})");
    return Results.Ok(accounts[id]);
});

app.MapPost("/reset", () =>
{
    accounts.Clear();
    Console.WriteLine("🔄 Reset");
    return Results.Ok(new { status = "reset" });
});

app.Run("http://localhost:5050");

record Account(string Id, string Name, decimal Balance);
record CreateAccountRequest(string? AccountId, string? Name);
record AmountRequest(decimal Amount);
