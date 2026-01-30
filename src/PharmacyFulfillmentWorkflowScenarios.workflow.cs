using Microsoft.Extensions.Logging;
using Temporalio.Common;
using Temporalio.Converters;
using Temporalio.Exceptions;
using Temporalio.Workflows;

namespace PharmacyWorkflow;

[Workflow(Dynamic = true)]
public class PharmacyFulfillmentWorkflowScenarios
{
    private static readonly string BUG = "PharmacyFulfillmentWorkflowRecoverableFailure";
    private static readonly string NEEDS_APPROVAL = "PharmacyFulfillmentWorkflowHumanInLoop";
    private static readonly string ADVANCED_VISIBILITY = "PharmacyFulfillmentWorkflowAdvancedVisibility";

    private SearchAttributeKey<string> stepAttributeKey = SearchAttributeKey.CreateKeyword("Step");

    private int progress = 0;
    private string prescriptionState = "starting";
    private AdjudicationResponse adjudicationResponse = new();

    private int approvalTime = 30;
    private bool approved = false;

    [WorkflowRun]
    public async Task<PrescriptionOutput> RunAsync(IRawValue[] args)
    {
        var logger = Workflow.Logger;
        var type = Workflow.Info.WorkflowType;
        var input = Workflow.PayloadConverter.ToValue<PrescriptionInput>(args[0]);
        logger.LogInformation("Dynamic Pharmacy Fulfillment workflow started, type = {}", type);
        var idempotencyKey = Workflow.Random.Next().ToString();

        // Verify Order
        UpsertStep("VerifyOrder");
        await Workflow.ExecuteActivityAsync((PharmacyFulfillmentActivities act) =>
            act.VerifyOrderAsync(input), PharmacyFulfillmentActivities.options);
        await UpdateProgressAsync(25, 1);

        if (NEEDS_APPROVAL == type)
        {
            logger.LogInformation("Waiting on 'approvePrescription' Signal or Update for workflow ID: {}", Workflow.Info.WorkflowId);
            await UpdateProgressAsync(30, 0, "waiting");

            var receivedApproval = await Workflow.WaitConditionAsync(() => approved, TimeSpan.FromSeconds(approvalTime));
            if (!receivedApproval)
            {
                logger.LogInformation("Approval not received within the {}-second time window: Failing the workflow.", approvalTime);
                throw new ApplicationFailureException("Approval not received within " + approvalTime + " seconds");
            }
        }

        // Load Prescription to Pharmacy System
        UpsertStep("LoadPrescriptionToPharmacySystem");
        await Workflow.ExecuteActivityAsync((PharmacyFulfillmentActivities act) =>
            act.LoadPrescriptionToPharmacySystemAsync(idempotencyKey, input, type), PharmacyFulfillmentActivities.options);
        await UpdateProgressAsync(50, 2);

        if (BUG == type)
        {
            // Simulate bug
            throw new Exception("Simulated bug - fix me!");
        }

        // Adjudication
        UpsertStep("Adjudication");
        try
        {
            adjudicationResponse = await Workflow.ExecuteActivityAsync((PharmacyFulfillmentActivities act) =>
                act.AdjudicationAsync(idempotencyKey, input, type), PharmacyFulfillmentActivities.options);
            await UpdateProgressAsync(75, 2);
        }
        catch (ActivityFailureException e)
        {
            // if adjudication fails in an unrecoverable way, rollback the pharmacy system load and fail the workflow
            logger.LogInformation("Adjudication failed unrecoverable error, reverting pharmacy system load");

            // Reverse Pharmacy System Load (rollback)
            await Workflow.ExecuteActivityAsync((PharmacyFulfillmentActivities act) =>
                act.ReversePharmacySystemLoadAsync(input), PharmacyFulfillmentActivities.options);

            // return failure message
            throw new ApplicationFailureException(e.Message);
        }

        // Notify Customer
        UpsertStep("NotifyCustomer");
        await Workflow.ExecuteActivityAsync((PharmacyFulfillmentActivities act) =>
            act.NotifyCustomerAsync(input), PharmacyFulfillmentActivities.options);
        await UpdateProgressAsync(100, 1, "fulfilled");

        return new PrescriptionOutput(adjudicationResponse, "READY_FOR_PICKUP", input.PharmacyId);
    }

    [WorkflowQuery("prescriptionStatus")]
    public PrescriptionStatus QueryPrescriptionStatus()
    {
        return new PrescriptionStatus(progress, prescriptionState, string.Empty, adjudicationResponse, approvalTime);
    }

    [WorkflowSignal("approvePrescription")]
    public async Task ApprovePrescriptionSignal()
    {
        Workflow.Logger.LogInformation("Approve Signal Received");
        if (prescriptionState == "waiting")
        {
            approved = true;
        }
        else
        {
            Workflow.Logger.LogInformation("Signal not applied: Prescription is not waiting for approval");
        }
    }

    [WorkflowUpdate("approvePrescriptionUpdate")]
    public async Task<string> ApprovePrescriptionUpdate()
    {
        Workflow.Logger.LogInformation("Approve Update Validated: Approving Prescription");
        approved = true;
        return "successfully approved prescription";
    }

    [WorkflowUpdateValidator("ApprovePrescriptionUpdate")]
    public void ApprovePrescriptionUpdateValidator()
    {
        Workflow.Logger.LogInformation("Approve Update Received: Validating");
        if (approved)
        {
            throw new InvalidOperationException("Validation Failed: Prescription already approved");
        }
        if (prescriptionState != "waiting")
        {
            throw new InvalidOperationException("Validation Failed: Prescription doesn't require approval");
        }
    }

    private void UpsertStep(string step)
    {
        if (ADVANCED_VISIBILITY == Workflow.Info.WorkflowType)
        {
            Workflow.Logger.LogInformation("Advanced visibility .. {}", step);
            Workflow.UpsertTypedSearchAttributes(stepAttributeKey.ValueSet(step));
        }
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
