namespace PharmacyWorkflow;

public record Order(
    string OrderId,
    string PatientName,
    string DrugName,
    decimal Amount,
    bool RequiresApproval = false
);

public record OrderResult(
    string OrderId,
    bool Success,
    string Status,
    string? Error = null
);
