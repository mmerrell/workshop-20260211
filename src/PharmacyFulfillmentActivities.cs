using Microsoft.Extensions.Logging;
using Temporalio.Activities;
using Temporalio.Exceptions;
using Temporalio.Workflows;

namespace PharmacyWorkflow;

public class PharmacyFulfillmentActivities
{
    public static readonly ActivityOptions options = new()
    {
        StartToCloseTimeout = TimeSpan.FromSeconds(10),
        RetryPolicy = new()
        {
            InitialInterval = TimeSpan.FromSeconds(1),
            MaximumInterval = TimeSpan.FromSeconds(30),
            BackoffCoefficient = 2
        }
    };

    private static readonly string PHARMACY_SYSTEM_DOWNTIME = "PharmacyFulfillmentWorkflowAPIDowntime";
    private static readonly string INVALID_PRESCRIPTION = "PharmacyFulfillmentWorkflowInvalidPrescription";

    [Activity]
    public async Task<string> VerifyOrderAsync(PrescriptionInput input)
    {
        var logger = ActivityExecutionContext.Current.Logger;
        logger.LogInformation("Verify order activity started, input = {}", input);

        // simulate external API call to verify prescription validity
        await SimulateExternalOperationAsync(1500);

        logger.LogInformation("Order verification complete for prescription ID: {}", input.PrescriptionId);
        return "SUCCESS";
    }

    [Activity]
    public async Task<string> LoadPrescriptionToPharmacySystemAsync(string idempotencyKey, PrescriptionInput input, string type)
    {
        var logger = ActivityExecutionContext.Current.Logger;
        logger.LogInformation("Load prescription to pharmacy system started, prescription ID = {}", input.PrescriptionId);
        int attempt = ActivityExecutionContext.Current.Info.Attempt;

        // simulate external API call to pharmacy management system
        string error = await SimulateExternalOperationAsync(2000, type, attempt);
        logger.LogInformation("Pharmacy system load complete, type = {}, error = {}", type, error);

        if (PHARMACY_SYSTEM_DOWNTIME == error)
        {
            // a transient error, which can be retried
            logger.LogInformation("Pharmacy system unavailable, attempt = {}", attempt);
            throw new Exception("Load prescription activity failed, pharmacy system unavailable");
        }

        return "SUCCESS";
    }

    [Activity]
    public async Task<AdjudicationResponse> AdjudicationAsync(string idempotencyKey, PrescriptionInput input, string type)
    {
        var logger = ActivityExecutionContext.Current.Logger;
        logger.LogInformation("Adjudication activity started, prescription ID = {}", input.PrescriptionId);
        int attempt = ActivityExecutionContext.Current.Info.Attempt;

        // simulate external API call to insurance adjudication system
        string error = await SimulateExternalOperationAsync(3000, type, attempt);
        logger.LogInformation("Adjudication call complete, type = {}, error = {}", type, error);

        if (INVALID_PRESCRIPTION == error)
        {
            // a business error, which cannot be retried
            throw new ApplicationFailureException("Adjudication activity failed, prescription is invalid or not covered", nonRetryable: true);
        }

        return new AdjudicationResponse(
            $"adj-{input.PrescriptionId}-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}",
            "80% covered",
            15.99,
            "APPROVED"
        );
    }

    [Activity]
    public async Task<string> NotifyCustomerAsync(PrescriptionInput input)
    {
        var logger = ActivityExecutionContext.Current.Logger;
        logger.LogInformation("Notify customer activity started, patient ID = {}", input.PatientId);

        // simulate external API call to notification service
        await SimulateExternalOperationAsync(1000);

        logger.LogInformation("Customer notification sent for prescription ID: {}", input.PrescriptionId);
        return "SUCCESS";
    }

    [Activity]
    public async Task<bool> ReversePharmacySystemLoadAsync(PrescriptionInput input)
    {
        var logger = ActivityExecutionContext.Current.Logger;
        logger.LogInformation("Reverse pharmacy system load started, prescription ID = {}", input.PrescriptionId);

        // simulate external API call to remove prescription from pharmacy system
        await SimulateExternalOperationAsync(1500);

        logger.LogInformation("Pharmacy system load reversed for prescription ID: {}", input.PrescriptionId);
        return true;
    }

    private static async Task<string> SimulateExternalOperationAsync(int ms)
    {
        await Task.Delay(ms);
        return "SUCCESS";
    }

    private static async Task<string> SimulateExternalOperationAsync(int ms, string type, int attempt)
    {
        await SimulateExternalOperationAsync(ms / attempt);
        return (attempt < 5) ? type : "NoError";
    }
}
