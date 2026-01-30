using System.Text.Json.Serialization;

namespace PharmacyWorkflow;

public class PrescriptionInput
{
    [JsonPropertyName("prescriptionId")]
    public string PrescriptionId { get; set; }

    [JsonPropertyName("patientId")]
    public string PatientId { get; set; }

    [JsonPropertyName("medicationName")]
    public string MedicationName { get; set; }

    [JsonPropertyName("quantity")]
    public int Quantity { get; set; }

    [JsonPropertyName("doctorId")]
    public string DoctorId { get; set; }

    [JsonPropertyName("pharmacyId")]
    public string PharmacyId { get; set; }

    [JsonPropertyName("insuranceId")]
    public string InsuranceId { get; set; }

    public PrescriptionInput()
    {
        PrescriptionId = "";
        PatientId = "";
        MedicationName = "";
        Quantity = 0;
        DoctorId = "";
        PharmacyId = "";
        InsuranceId = "";
    }

    public PrescriptionInput(string prescriptionId, string patientId, string medicationName,
        int quantity, string doctorId, string pharmacyId, string insuranceId)
    {
        PrescriptionId = prescriptionId;
        PatientId = patientId;
        MedicationName = medicationName;
        Quantity = quantity;
        DoctorId = doctorId;
        PharmacyId = pharmacyId;
        InsuranceId = insuranceId;
    }
}
