using System.Text.Json.Serialization;

namespace PharmacyWorkflow;

/// <summary>
/// Input for processing a failed pharmacy claim.
/// Based on Humana's real failed claims pattern - ~100K claims per day
/// that need validation before reprocessing.
/// </summary>
public class FailedClaimInput
{
    [JsonPropertyName("orderId")]
    public string OrderId { get; set; } = "";

    [JsonPropertyName("prescriptionId")]
    public string PrescriptionId { get; set; } = "";

    [JsonPropertyName("patientId")]
    public string PatientId { get; set; } = "";

    [JsonPropertyName("patientAddress")]
    public string PatientAddress { get; set; } = "";

    [JsonPropertyName("insuranceId")]
    public string InsuranceId { get; set; } = "";

    [JsonPropertyName("pharmacyId")]
    public string PharmacyId { get; set; } = "";

    [JsonPropertyName("medicationNdc")]
    public string MedicationNdc { get; set; } = "";

    [JsonPropertyName("quantity")]
    public int Quantity { get; set; }

    [JsonPropertyName("lastFillDate")]
    public DateTime? LastFillDate { get; set; }

    [JsonPropertyName("failureReason")]
    public string FailureReason { get; set; } = "";

    [JsonPropertyName("requiresColdPack")]
    public bool RequiresColdPack { get; set; }

    [JsonPropertyName("isControlledSubstance")]
    public bool IsControlledSubstance { get; set; }

    public FailedClaimInput() { }

    public FailedClaimInput(
        string orderId,
        string prescriptionId,
        string patientId,
        string failureReason)
    {
        OrderId = orderId;
        PrescriptionId = prescriptionId;
        PatientId = patientId;
        FailureReason = failureReason;
        // Defaults for demo
        PatientAddress = "123 Main St, Louisville, KY 40202";
        InsuranceId = "INS-" + patientId;
        PharmacyId = "PHARM-001";
        MedicationNdc = "12345-678-90";
        Quantity = 30;
    }
}
