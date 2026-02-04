using Temporalio.Client;
using Temporalio.Worker;
using PharmacyWorkflow;

Console.WriteLine("=== Pharmacy Order Processor (Temporal) ===\n");

var order = new Order(
    OrderId: $"ORD-{DateTime.Now:HHmmss}",
    PatientName: "John Smith",
    DrugName: "Lisinopril",
    Amount: 150.00m,
    RequiresApproval: true
);

Console.WriteLine($"Order: {order.OrderId}");
Console.WriteLine($"  Patient: {order.PatientName}");
Console.WriteLine($"  Drug: {order.DrugName}");
Console.WriteLine($"  Amount: ${order.Amount}");
Console.WriteLine($"  Requires Approval: {order.RequiresApproval}");
Console.WriteLine();

// Connect to Temporal
var client = await TemporalClient.ConnectAsync(new("localhost:7233"));
Console.WriteLine("Connected to Temporal\n");

// Create and run worker
using var worker = new TemporalWorker(
    client,
    new TemporalWorkerOptions("pharmacy-queue")
        .AddActivity(new OrderActivities())
        .AddWorkflow<OrderWorkflow>());

await worker.ExecuteAsync(async () =>
{
    var result = await client.ExecuteWorkflowAsync(
        (OrderWorkflow wf) => wf.RunAsync(order),
        new(id: order.OrderId, taskQueue: "pharmacy-queue"));

    Console.WriteLine($"\nResult: {result.Status}");
    if (result.Error != null)
        Console.WriteLine($"Error: {result.Error}");
});

Database.ShowState();
