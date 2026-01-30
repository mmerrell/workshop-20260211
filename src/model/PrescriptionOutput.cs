using System.Text.Json.Serialization;

namespace PharmacyWorkflow;

public class PrescriptionOutput
{
    [JsonPropertyName("adjudicationResponse")]
    public AdjudicationResponse AdjudicationResponse { get; set; }

    [JsonPropertyName("fulfillmentStatus")]
    public string FulfillmentStatus { get; set; }

    [JsonPropertyName("pickupLocation")]
    public string PickupLocation { get; set; }

    public PrescriptionOutput()
    {
        AdjudicationResponse = new AdjudicationResponse();
        FulfillmentStatus = "";
        PickupLocation = "";
    }

    public PrescriptionOutput(AdjudicationResponse adjudicationResponse, string fulfillmentStatus, string pickupLocation)
    {
        AdjudicationResponse = adjudicationResponse;
        FulfillmentStatus = fulfillmentStatus;
        PickupLocation = pickupLocation;
    }
}
