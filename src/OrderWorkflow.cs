using Temporalio.Workflows;

namespace PharmacyWorkflow;

[Workflow]
public class OrderWorkflow
{
    private string _status = "started";

    [WorkflowQuery]
    public string GetStatus() => _status;

    [WorkflowRun]
    public async Task<OrderResult> RunAsync(Order order)
    {
        var orderId = order.OrderId;
        string finalStatus = "unknown";
        bool locked = false;
        bool fulfilled = false;

        try
        {
            // Step 0: Store order data (claim check pattern)
            _status = "storing";
            await Workflow.ExecuteActivityAsync(
                (OrderActivities a) => a.StoreOrderAsync(order),
                OrderActivities.DefaultOptions);

            // Step 1: Lock the order
            _status = "locking";
            locked = await Workflow.ExecuteActivityAsync(
                (OrderActivities a) => a.LockOrderAsync(orderId),
                OrderActivities.DefaultOptions);

            if (!locked)
            {
                finalStatus = "already_locked";
                return new OrderResult(orderId, false, finalStatus, "Order is already being processed");
            }

            // Step 2: Validate the order
            _status = "validating";
            var valid = await Workflow.ExecuteActivityAsync(
                (OrderActivities a) => a.ValidateOrderAsync(orderId),
                OrderActivities.DefaultOptions);

            if (!valid)
            {
                finalStatus = "invalid";
                return new OrderResult(orderId, false, finalStatus, "Validation failed");
            }

            // Step 3: Human approval (if required)
            if (order.RequiresApproval)
            {
                _status = "pending_approval";
                var approved = await Workflow.ExecuteActivityAsync(
                    (OrderActivities a) => a.RequestApprovalAsync(orderId),
                    OrderActivities.DefaultOptions);

                if (!approved)
                {
                    finalStatus = "rejected";
                    return new OrderResult(orderId, false, finalStatus, "Order rejected by approver");
                }
            }

            // Step 4: Fulfill the order
            _status = "fulfilling";
            await Workflow.ExecuteActivityAsync(
                (OrderActivities a) => a.FulfillOrderAsync(orderId),
                OrderActivities.DefaultOptions);
            fulfilled = true;

            finalStatus = "complete";
            _status = "complete";
            return new OrderResult(orderId, true, finalStatus);
        }
        catch (Exception ex)
        {
            finalStatus = "error";
            _status = "error";

            // Compensation: if we fulfilled but something went wrong, refund
            if (fulfilled)
            {
                await Workflow.ExecuteActivityAsync(
                    (OrderActivities a) => a.RefundOrderAsync(orderId),
                    OrderActivities.DefaultOptions);
                finalStatus = "refunded";
            }

            return new OrderResult(orderId, false, finalStatus, ex.Message);
        }
        finally
        {
            // GUARANTEED: This always runs, even after crashes
            if (locked)
            {
                await Workflow.ExecuteActivityAsync(
                    (OrderActivities a) => a.UnlockOrderAsync(orderId, finalStatus),
                    OrderActivities.UnlockOptions);
            }
        }
    }
}
