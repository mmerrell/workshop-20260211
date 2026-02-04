using Temporalio.Activities;
using Temporalio.Workflows;

namespace PharmacyWorkflow;

public class OrderActivities
{
    private readonly PharmacyService _service;

    public OrderActivities() : this(new PharmacyService(0.3)) { }

    public OrderActivities(PharmacyService service)
    {
        _service = service;
    }

    public static readonly ActivityOptions DefaultOptions = new()
    {
        StartToCloseTimeout = TimeSpan.FromSeconds(30),
        RetryPolicy = new()
        {
            InitialInterval = TimeSpan.FromSeconds(1),
            MaximumInterval = TimeSpan.FromSeconds(10),
            BackoffCoefficient = 2,
            MaximumAttempts = 5
        }
    };

    public static readonly ActivityOptions UnlockOptions = new()
    {
        StartToCloseTimeout = TimeSpan.FromSeconds(60),
        RetryPolicy = new()
        {
            InitialInterval = TimeSpan.FromMilliseconds(500),
            MaximumInterval = TimeSpan.FromSeconds(5),
            BackoffCoefficient = 2
            // No MaximumAttempts - retry forever until success
        }
    };

    // Claim check: store the order once, activities receive orderId
    [Activity]
    public async Task StoreOrderAsync(Order order)
    {
        Console.WriteLine($"[Activity] Storing order {order.OrderId}");
        Database.SetStatus(order.OrderId, "stored");
        await Task.CompletedTask;
    }

    [Activity]
    public async Task<bool> LockOrderAsync(string orderId)
    {
        Console.WriteLine($"[Activity] Locking order {orderId}");
        var locked = Database.TryLock(orderId);
        if (locked)
        {
            Database.SetStatus(orderId, "locked");
            Console.WriteLine($"[Activity] Order {orderId} locked");
        }
        else
        {
            Console.WriteLine($"[Activity] Order {orderId} already locked!");
        }
        return locked;
    }

    [Activity]
    public async Task<bool> ValidateOrderAsync(string orderId)
    {
        Console.WriteLine($"[Activity] Validating order {orderId}");
        // Get order from claim check storage (simplified - use orderId as proxy)
        var order = new Order(orderId, "Patient", "Drug", 100m);
        var valid = await _service.ValidateOrderAsync(order);
        Database.SetStatus(orderId, valid ? "validated" : "invalid");
        Console.WriteLine($"[Activity] Order {orderId} validation: {(valid ? "PASSED" : "FAILED")}");
        return valid;
    }

    [Activity]
    public async Task<bool> RequestApprovalAsync(string orderId)
    {
        Console.WriteLine($"[Activity] Requesting approval for {orderId}");
        Database.SetStatus(orderId, "pending_approval");

        // Simulate human approval (auto-approve for demo)
        await Task.Delay(500);
        var approved = true;

        Database.SetApproval(orderId, approved);
        Database.SetStatus(orderId, approved ? "approved" : "rejected");
        Console.WriteLine($"[Activity] Order {orderId} approval: {(approved ? "APPROVED" : "REJECTED")}");
        return approved;
    }

    [Activity]
    public async Task FulfillOrderAsync(string orderId)
    {
        Console.WriteLine($"[Activity] Fulfilling order {orderId}");
        var order = new Order(orderId, "Patient", "Drug", 100m);
        await _service.FulfillOrderAsync(order);
        Database.SetStatus(orderId, "fulfilled");
        Console.WriteLine($"[Activity] Order {orderId} fulfilled");
    }

    [Activity]
    public async Task RefundOrderAsync(string orderId)
    {
        Console.WriteLine($"[Activity] Refunding order {orderId} (compensation)");
        var order = new Order(orderId, "Patient", "Drug", 100m);
        await _service.RefundOrderAsync(order);
        Database.SetStatus(orderId, "refunded");
        Console.WriteLine($"[Activity] Order {orderId} refunded");
    }

    [Activity]
    public async Task UnlockOrderAsync(string orderId, string finalStatus)
    {
        Console.WriteLine($"[Activity] Unlocking order {orderId} with status {finalStatus}");
        Database.Unlock(orderId);
        Database.SetStatus(orderId, finalStatus);
        Console.WriteLine($"[Activity] Order {orderId} unlocked");
        await Task.CompletedTask;
    }
}
