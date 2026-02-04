namespace PharmacyWorkflow;

/// <summary>
/// Naive order processor - simple sequential execution.
///
/// Problems this demonstrates:
/// 1. If we crash after locking, the order stays locked forever
/// 2. No retries - any failure stops the whole process
/// 3. No compensation - if fulfillment fails after charging, money is lost
/// 4. HITL is just blocking - no way to resume if process restarts
/// </summary>
public class NaiveProcessor
{
    private readonly PharmacyService _service;

    public NaiveProcessor(PharmacyService service)
    {
        _service = service;
    }

    public async Task<OrderResult> ProcessOrderAsync(Order order)
    {
        Console.WriteLine($"Processing order {order.OrderId}...");

        // Step 1: Lock the order
        Console.WriteLine("  Step 1: Locking order...");
        if (!Database.TryLock(order.OrderId))
        {
            return new OrderResult(order.OrderId, false, "locked", "Order is already being processed");
        }
        Database.SetStatus(order.OrderId, "locked");
        Console.WriteLine("  Locked.");

        // Step 2: Validate
        Console.WriteLine("  Step 2: Validating order...");
        var valid = await _service.ValidateOrderAsync(order);
        if (!valid)
        {
            Database.Unlock(order.OrderId);
            Database.SetStatus(order.OrderId, "invalid");
            return new OrderResult(order.OrderId, false, "invalid", "Validation failed");
        }
        Database.SetStatus(order.OrderId, "validated");
        Console.WriteLine("  Valid.");

        // Step 3: Human approval (if required)
        if (order.RequiresApproval)
        {
            Console.WriteLine("  Step 3: Waiting for human approval...");
            Database.SetStatus(order.OrderId, "pending_approval");

            // Simulate waiting for approval (in real life, this would block or poll)
            Console.Write("  Approve this order? (y/n): ");
            var input = Console.ReadLine();
            var approved = input?.ToLower() == "y";

            Database.SetApproval(order.OrderId, approved);
            if (!approved)
            {
                Database.Unlock(order.OrderId);
                Database.SetStatus(order.OrderId, "rejected");
                return new OrderResult(order.OrderId, false, "rejected", "Human rejected the order");
            }
            Database.SetStatus(order.OrderId, "approved");
            Console.WriteLine("  Approved.");
        }

        // Step 4: Fulfill the order
        Console.WriteLine("  Step 4: Fulfilling order...");
        await _service.FulfillOrderAsync(order);
        Database.SetStatus(order.OrderId, "fulfilled");
        Console.WriteLine("  Fulfilled.");

        // Step 5: Unlock
        Console.WriteLine("  Step 5: Unlocking order...");
        Database.Unlock(order.OrderId);
        Database.SetStatus(order.OrderId, "complete");
        Console.WriteLine("  Done!");

        return new OrderResult(order.OrderId, true, "complete");
    }
}
