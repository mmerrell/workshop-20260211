using PharmacyWorkflow;

Console.WriteLine("=== Pharmacy Order Processor (Naive) ===\n");

var service = new PharmacyService(failureRate: 0.3);
var processor = new NaiveProcessor(service);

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

try
{
    var result = await processor.ProcessOrderAsync(order);
    Console.WriteLine($"\nResult: {result.Status}");
    if (result.Error != null)
        Console.WriteLine($"Error: {result.Error}");
}
catch (Exception ex)
{
    Console.WriteLine($"\n❌ CRASH: {ex.Message}");
    Console.WriteLine("The order may be left in a locked state!");
}

Database.ShowState();
