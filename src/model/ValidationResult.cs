using System.Text.Json.Serialization;

namespace PharmacyWorkflow;

/// <summary>
/// Result of a single validation check.
/// Each check passes or fails independently - failures don't stop the workflow,
/// they just mark the claim for manual review.
/// </summary>
public class ValidationResult
{
    [JsonPropertyName("checkName")]
    public string CheckName { get; set; } = "";

    [JsonPropertyName("passed")]
    public bool Passed { get; set; }

    [JsonPropertyName("message")]
    public string Message { get; set; } = "";

    [JsonPropertyName("requiresManualReview")]
    public bool RequiresManualReview { get; set; }

    [JsonPropertyName("executedAt")]
    public DateTime ExecutedAt { get; set; } = DateTime.UtcNow;

    public ValidationResult() { }

    public ValidationResult(string checkName, bool passed, string message, bool requiresManualReview = false)
    {
        CheckName = checkName;
        Passed = passed;
        Message = message;
        RequiresManualReview = requiresManualReview;
        ExecutedAt = DateTime.UtcNow;
    }

    public static ValidationResult Pass(string checkName, string message = "")
        => new(checkName, true, string.IsNullOrEmpty(message) ? "Validation passed" : message);

    public static ValidationResult Fail(string checkName, string message, bool requiresManualReview = true)
        => new(checkName, false, message, requiresManualReview);
}

/// <summary>
/// Aggregated results from all validation checks for a claim.
/// </summary>
public class ValidationSummary
{
    [JsonPropertyName("orderId")]
    public string OrderId { get; set; } = "";

    [JsonPropertyName("totalChecks")]
    public int TotalChecks { get; set; }

    [JsonPropertyName("passedChecks")]
    public int PassedChecks { get; set; }

    [JsonPropertyName("failedChecks")]
    public int FailedChecks { get; set; }

    [JsonPropertyName("requiresManualReview")]
    public bool RequiresManualReview { get; set; }

    [JsonPropertyName("canAutoProcess")]
    public bool CanAutoProcess => !RequiresManualReview && FailedChecks == 0;

    [JsonPropertyName("results")]
    public List<ValidationResult> Results { get; set; } = new();

    public void AddResult(ValidationResult result)
    {
        Results.Add(result);
        TotalChecks++;
        if (result.Passed)
            PassedChecks++;
        else
            FailedChecks++;
        if (result.RequiresManualReview)
            RequiresManualReview = true;
    }
}
