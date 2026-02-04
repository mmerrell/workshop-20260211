using System.Text.Json.Serialization;

namespace PharmacyWorkflow;

/// <summary>
/// Final result of the failed claims workflow.
/// </summary>
public class WorkflowResult
{
    [JsonPropertyName("orderId")]
    public string OrderId { get; set; } = "";

    [JsonPropertyName("status")]
    public ClaimStatus Status { get; set; } = ClaimStatus.Pending;

    [JsonPropertyName("validationSummary")]
    public ValidationSummary ValidationSummary { get; set; } = new();

    [JsonPropertyName("processedAt")]
    public DateTime ProcessedAt { get; set; } = DateTime.UtcNow;

    [JsonPropertyName("message")]
    public string Message { get; set; } = "";

    [JsonPropertyName("wasLockReleased")]
    public bool WasLockReleased { get; set; }

    public WorkflowResult() { }

    public WorkflowResult(string orderId, ClaimStatus status, ValidationSummary summary, string message)
    {
        OrderId = orderId;
        Status = status;
        ValidationSummary = summary;
        Message = message;
        ProcessedAt = DateTime.UtcNow;
    }

    public static WorkflowResult Success(string orderId, ValidationSummary summary)
        => new(orderId, ClaimStatus.ReadyForReprocessing, summary, "All validations passed - ready for automatic reprocessing");

    public static WorkflowResult ManualReview(string orderId, ValidationSummary summary)
        => new(orderId, ClaimStatus.ManualReviewRequired, summary, $"Requires manual review: {summary.FailedChecks} validation(s) failed");

    public static WorkflowResult TimedOut(string orderId, ValidationSummary summary)
        => new(orderId, ClaimStatus.TimedOut, summary, "Workflow timed out before completing all validations");

    public static WorkflowResult Failed(string orderId, string error)
        => new(orderId, ClaimStatus.Failed, new ValidationSummary { OrderId = orderId }, $"Workflow failed: {error}");
}

public enum ClaimStatus
{
    Pending,
    Processing,
    ReadyForReprocessing,
    ManualReviewRequired,
    TimedOut,
    Failed
}
