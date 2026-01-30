using System.Text.Json.Serialization;

namespace PharmacyWorkflow;

public class PrescriptionStatus
{
    [JsonPropertyName("progressPercentage")]
    public int ProgressPercentage { get; set; }

    [JsonPropertyName("prescriptionState")]
    public string PrescriptionState { get; set; }

    [JsonPropertyName("workflowStatus")]
    public string WorkflowStatus { get; set; }

    [JsonPropertyName("adjudicationResult")]
    public AdjudicationResponse AdjudicationResponse { get; set; }

    [JsonPropertyName("approvalTime")]
    public int ApprovalTime { get; set; }

    public PrescriptionStatus()
    {
        ProgressPercentage = 0;
        PrescriptionState = "";
        WorkflowStatus = "";
        AdjudicationResponse = new AdjudicationResponse();
        ApprovalTime = 0;
    }

    public PrescriptionStatus(int progressPercentage, string prescriptionState, string workflowStatus,
        AdjudicationResponse adjudicationResponse, int approvalTime)
    {
        ProgressPercentage = progressPercentage;
        PrescriptionState = prescriptionState;
        WorkflowStatus = workflowStatus;
        AdjudicationResponse = adjudicationResponse;
        ApprovalTime = approvalTime;
    }
}
