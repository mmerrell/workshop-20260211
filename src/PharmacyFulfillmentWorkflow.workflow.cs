using Microsoft.Extensions.Logging;
using Temporalio.Workflows;

namespace PharmacyWorkflow;

[Workflow]
public class PharmacyFulfillmentWorkflow
{
    private int progress = 0;
    private string prescriptionState = "starting";
    private AdjudicationResponse adjudicationResponse = new();

    [WorkflowRun]
    public async Task<PrescriptionOutput> FulfillPrescriptionAsync(PrescriptionInput input)
    {
        var logger = Workflow.Logger;
        var type = Workflow.Info.WorkflowType;
        logger.LogInformation("Pharmacy Fulfillment workflow started, type = {}", type);
        var idempotencyKey = Workflow.Random.Next().ToString();

        // Verify Order
        await Workflow.ExecuteActivityAsync((PharmacyFulfillmentActivities act) =>
            act.VerifyOrderAsync(input), PharmacyFulfillmentActivities.options);
        await UpdateProgressAsync(25, 1);

        // Load Prescription to Pharmacy System
        await Workflow.ExecuteActivityAsync((PharmacyFulfillmentActivities act) =>
            act.LoadPrescriptionToPharmacySystemAsync(idempotencyKey, input, type), PharmacyFulfillmentActivities.options);
        await UpdateProgressAsync(50, 2);

        // Adjudication
        adjudicationResponse = await Workflow.ExecuteActivityAsync((PharmacyFulfillmentActivities act) =>
            act.AdjudicationAsync(idempotencyKey, input, type), PharmacyFulfillmentActivities.options);
        await UpdateProgressAsync(75, 2);

        // Notify Customer
        await Workflow.ExecuteActivityAsync((PharmacyFulfillmentActivities act) =>
            act.NotifyCustomerAsync(input), PharmacyFulfillmentActivities.options);
        await UpdateProgressAsync(100, 1, "fulfilled");

        return new PrescriptionOutput(adjudicationResponse, "READY_FOR_PICKUP", input.PharmacyId);
    }

    [WorkflowQuery("prescriptionStatus")]
    public PrescriptionStatus QueryPrescriptionStatus()
    {
        return new PrescriptionStatus(progress, prescriptionState, string.Empty, adjudicationResponse, 0);
    }

    private async Task UpdateProgressAsync(int progress, int sleep)
    {
        await UpdateProgressAsync(progress, sleep, "processing");
    }

    private async Task UpdateProgressAsync(int progress, int sleep, string prescriptionState)
    {
        if (sleep > 0)
        {
            await Workflow.DelayAsync(TimeSpan.FromSeconds(sleep));
        }
        this.prescriptionState = prescriptionState;
        this.progress = progress;
    }
}
