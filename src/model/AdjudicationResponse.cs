using System.Text.Json.Serialization;

namespace PharmacyWorkflow;

public class AdjudicationResponse
{
    [JsonPropertyName("adjudicationId")]
    public string AdjudicationId { get; set; }

    [JsonPropertyName("insuranceCoverage")]
    public string InsuranceCoverage { get; set; }

    [JsonPropertyName("copayAmount")]
    public double CopayAmount { get; set; }

    [JsonPropertyName("approvalStatus")]
    public string ApprovalStatus { get; set; }

    public AdjudicationResponse()
    {
        AdjudicationId = "";
        InsuranceCoverage = "";
        CopayAmount = 0.0;
        ApprovalStatus = "";
    }

    public AdjudicationResponse(string adjudicationId, string insuranceCoverage, double copayAmount, string approvalStatus)
    {
        AdjudicationId = adjudicationId;
        InsuranceCoverage = insuranceCoverage;
        CopayAmount = copayAmount;
        ApprovalStatus = approvalStatus;
    }
}
