using Temporalio.Activities;
using Temporalio.Workflows;

namespace PharmacyWorkflow;

public class OrderActivities
{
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
        // TODO: Implement real locking
        await Task.CompletedTask;
        return true;
    }

    [Activity]
    public async Task<bool> ValidateOrderAsync(string orderId)
    {
        Console.WriteLine($"[Activity] Validating order {orderId}");
        // TODO: Implement real validation
        await Task.CompletedTask;
        return true;
    }

    [Activity]
    public async Task<bool> RequestApprovalAsync(string orderId)
    {
        Console.WriteLine($"[Activity] Requesting approval for {orderId}");
        // TODO: Implement HITL approval
        await Task.CompletedTask;
        return true;
    }

    [Activity]
    public async Task FulfillOrderAsync(string orderId)
    {
        Console.WriteLine($"[Activity] Fulfilling order {orderId}");
        // TODO: Implement real fulfillment
        await Task.CompletedTask;
    }

    [Activity]
    public async Task RefundOrderAsync(string orderId)
    {
        Console.WriteLine($"[Activity] Refunding order {orderId}");
        // TODO: Implement compensation
        await Task.CompletedTask;
    }

    [Activity]
    public async Task UnlockOrderAsync(string orderId, string finalStatus)
    {
        Console.WriteLine($"[Activity] Unlocking order {orderId} with status {finalStatus}");
        // TODO: Implement real unlocking
        await Task.CompletedTask;
    }
}
