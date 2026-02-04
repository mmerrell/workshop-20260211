namespace PharmacyWorkflow;

/// <summary>
/// Simulates an external pharmacy service that can fail.
/// </summary>
public class PharmacyService
{
    private readonly Random _random = new();
    private readonly double _failureRate;

    public PharmacyService(double failureRate = 0.3)
    {
        _failureRate = failureRate;
    }

    public async Task<bool> ValidateOrderAsync(Order order)
    {
        await Task.Delay(100); // Simulate network latency

        if (_random.NextDouble() < _failureRate)
            throw new Exception("Validation service unavailable");

        // Simple validation
        return order.Amount > 0 && !string.IsNullOrEmpty(order.DrugName);
    }

    public async Task<bool> CheckInventoryAsync(Order order)
    {
        await Task.Delay(100);

        if (_random.NextDouble() < _failureRate)
            throw new Exception("Inventory service unavailable");

        return true; // Assume in stock
    }

    public async Task FulfillOrderAsync(Order order)
    {
        await Task.Delay(200);

        if (_random.NextDouble() < _failureRate)
            throw new Exception("Fulfillment service unavailable");
    }

    public async Task RefundOrderAsync(Order order)
    {
        await Task.Delay(100);

        if (_random.NextDouble() < _failureRate)
            throw new Exception("Refund service unavailable");
    }
}
