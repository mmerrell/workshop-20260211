using Microsoft.Extensions.Logging;
using Temporalio.Workflows;

namespace PharmacyWorkflow;

/// <summary>
/// Temporal Workflow for processing failed pharmacy claims.
///
/// KEY DIFFERENCES FROM PRE-TEMPORAL VERSION:
///
/// 1. LOCK/UNLOCK GUARANTEE:
///    The unlock operation is in a finally block. With Temporal, this finally block
///    is GUARANTEED to run even if:
///    - The worker crashes mid-execution
///    - The workflow times out
///    - The Temporal server restarts
///
///    This is because Temporal replays the workflow history and re-executes the code.
///    The finally block is part of the workflow code, so it runs.
///
/// 2. TIMEOUT HANDLING (Anupam's Pattern):
///    WorkflowExecutionTimeout is like "kill -9" - it terminates without cleanup.
///    Instead, we use a workflow timer + cancellation scope:
///    - Timer fires after 10 minutes
///    - Cancellation scope catches the timeout
///    - We can gracefully handle the timeout and still run cleanup (unlock)
///
/// 3. VISIBILITY:
///    Each validation check is a separate activity, visible in the Temporal UI.
///    You can see exactly where the workflow is in the validation sequence.
///
/// 4. CLAIM CHECK PATTERN:
///    Instead of passing full FailedClaimInput to every activity (bloating history),
///    we store it once and pass only orderId. Activities retrieve data as needed.
///    Critical for scale (100K claims/day).
///
/// 5. NO INFRASTRUCTURE CODE:
///    No database polling, no manual state machine, no retry logic.
///    Just business logic.
/// </summary>
[Workflow]
public class FailedClaimsWorkflow
{
    // Workflow state (survives crashes via event sourcing)
    private ValidationSummary _summary = new();
    private string _currentStep = "initializing";
    private int _completedChecks = 0;
    private bool _timedOut = false;
    private string _orderId = "";

    /// <summary>
    /// The main workflow entry point.
    /// </summary>
    [WorkflowRun]
    public async Task<WorkflowResult> ProcessFailedClaimAsync(FailedClaimInput input)
    {
        var logger = Workflow.Logger;
        _orderId = input.OrderId;
        _summary.OrderId = input.OrderId;

        logger.LogInformation("=== Starting Failed Claims Workflow for order {OrderId} ===", input.OrderId);
        logger.LogInformation("Failure reason: {Reason}", input.FailureReason);

        // Default timeout for the entire workflow (10 minutes)
        var workflowTimeout = TimeSpan.FromMinutes(10);
        var lockAcquired = false;
        WorkflowResult result;

        try
        {
            // ================================================================
            // STEP 0: STORE CLAIM DATA (Claim Check Pattern)
            // Store the full input once, then only pass orderId to activities.
            // This keeps workflow history small (critical at scale).
            // ================================================================
            _currentStep = "storing_claim_data";
            logger.LogInformation("Storing claim data for order {OrderId} (claim check pattern)", input.OrderId);

            await Workflow.ExecuteActivityAsync(
                (FailedClaimsActivities act) => act.StoreClaimDataAsync(input),
                FailedClaimsActivities.StoreDataOptions);

            // ================================================================
            // STEP 1: ACQUIRE LOCK
            // This is where pre-temporal code starts to get dangerous.
            // If we crash after this point, the lock must be released.
            // ================================================================
            _currentStep = "acquiring_lock";
            logger.LogInformation("Acquiring lock on order {OrderId}...", input.OrderId);

            lockAcquired = await Workflow.ExecuteActivityAsync(
                (FailedClaimsActivities act) => act.LockOrderAsync(input.OrderId, 15),
                FailedClaimsActivities.LockOptions);

            if (!lockAcquired)
            {
                logger.LogWarning("Could not acquire lock on order {OrderId} - already being processed", input.OrderId);
                return WorkflowResult.Failed(input.OrderId, "Order is already locked by another process");
            }

            logger.LogInformation("Lock acquired on order {OrderId}", input.OrderId);

            // ================================================================
            // STEP 2: RUN VALIDATIONS WITH TIMEOUT
            // This is the KEY pattern from Anupam's solution:
            // - Use a workflow timer (not WorkflowExecutionTimeout)
            // - Wrap validation loop in a cancellation scope
            // - Timer fires and cancels the scope if we take too long
            // - We catch the cancellation and handle gracefully
            //
            // CLAIM CHECK: We only pass orderId to activities now.
            // ================================================================
            _currentStep = "validating";

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(Workflow.CancellationToken);
            var timeoutTask = Workflow.DelayAsync(workflowTimeout, timeoutCts.Token);

            try
            {
                // Run validations - each as a separate activity, passing only orderId
                var validationTask = RunAllValidationsAsync(input.OrderId, timeoutCts.Token);

                // Wait for either validations to complete OR timeout
                var completedTask = await Task.WhenAny(validationTask, timeoutTask);

                if (completedTask == timeoutTask)
                {
                    // Timeout occurred!
                    _timedOut = true;
                    logger.LogWarning("Workflow timeout reached for order {OrderId} after {Timeout}",
                        input.OrderId, workflowTimeout);

                    result = WorkflowResult.TimedOut(input.OrderId, _summary);
                }
                else
                {
                    // Validations completed - check results
                    await validationTask; // Get any exceptions

                    if (_summary.CanAutoProcess)
                    {
                        result = WorkflowResult.Success(input.OrderId, _summary);
                        logger.LogInformation("All validations passed for order {OrderId} - ready for reprocessing",
                            input.OrderId);
                    }
                    else
                    {
                        result = WorkflowResult.ManualReview(input.OrderId, _summary);
                        logger.LogWarning("Order {OrderId} requires manual review: {FailedChecks} check(s) failed",
                            input.OrderId, _summary.FailedChecks);
                    }
                }

                // Cancel whichever task is still running
                timeoutCts.Cancel();
            }
            catch (OperationCanceledException) when (_timedOut)
            {
                // Expected when timeout fires
                result = WorkflowResult.TimedOut(input.OrderId, _summary);
            }

            // Save validation results
            _currentStep = "saving_results";
            await Workflow.ExecuteActivityAsync(
                (FailedClaimsActivities act) => act.SaveValidationResultsAsync(input.OrderId, _summary),
                FailedClaimsActivities.ValidationOptions);

            return result;
        }
        catch (Exception ex)
        {
            logger.LogError("Workflow failed for order {OrderId}: {Error}", input.OrderId, ex.Message);
            return WorkflowResult.Failed(input.OrderId, ex.Message);
        }
        finally
        {
            // ================================================================
            // STEP 3: RELEASE LOCK (GUARANTEED!)
            //
            // THIS IS THE KEY DIFFERENCE FROM PRE-TEMPORAL:
            // This finally block WILL run even if:
            // - The worker crashed
            // - The workflow timed out
            // - Any exception was thrown
            //
            // Temporal replays the workflow history and ensures this code executes.
            // The order will ALWAYS be unlocked.
            // ================================================================
            if (lockAcquired)
            {
                _currentStep = "releasing_lock";
                logger.LogInformation("Releasing lock on order {OrderId} (finally block)...", input.OrderId);

                var finalStatus = _timedOut ? "timed_out" :
                    _summary.CanAutoProcess ? "ready_for_reprocessing" : "manual_review";

                try
                {
                    await Workflow.ExecuteActivityAsync(
                        (FailedClaimsActivities act) => act.UnlockOrderAsync(input.OrderId, finalStatus),
                        FailedClaimsActivities.UnlockOptions);

                    logger.LogInformation("Lock released on order {OrderId}", input.OrderId);
                }
                catch (Exception ex)
                {
                    // Even if unlock fails, Temporal will keep retrying the activity
                    // until it succeeds (no MaximumAttempts on UnlockOptions)
                    logger.LogError("Error releasing lock on order {OrderId}: {Error}", input.OrderId, ex.Message);
                    throw; // Let Temporal retry
                }
            }
        }
    }

    /// <summary>
    /// Run all 10 validation checks sequentially.
    /// Each check is a separate activity for visibility and retry capability.
    ///
    /// CLAIM CHECK PATTERN: Only orderId is passed. Each activity fetches
    /// the claim data it needs from the database.
    /// </summary>
    private async Task RunAllValidationsAsync(string orderId, CancellationToken cancellationToken)
    {
        var logger = Workflow.Logger;

        // Check 1: Patient Address
        logger.LogInformation("Running validation 1/10: Patient Address");
        var result = await Workflow.ExecuteActivityAsync(
            (FailedClaimsActivities act) => act.ValidatePatientAddressAsync(orderId),
            FailedClaimsActivities.ValidationOptions);
        _summary.AddResult(result);
        _completedChecks = 1;

        // Check 2: Insurance Coverage
        logger.LogInformation("Running validation 2/10: Insurance Coverage");
        result = await Workflow.ExecuteActivityAsync(
            (FailedClaimsActivities act) => act.ValidateInsuranceCoverageAsync(orderId),
            FailedClaimsActivities.ValidationOptions);
        _summary.AddResult(result);
        _completedChecks = 2;

        // Check 3: Refill Eligibility
        logger.LogInformation("Running validation 3/10: Refill Eligibility");
        result = await Workflow.ExecuteActivityAsync(
            (FailedClaimsActivities act) => act.ValidateRefillEligibilityAsync(orderId),
            FailedClaimsActivities.ValidationOptions);
        _summary.AddResult(result);
        _completedChecks = 3;

        // Check 4: Inventory Availability
        logger.LogInformation("Running validation 4/10: Inventory Availability");
        result = await Workflow.ExecuteActivityAsync(
            (FailedClaimsActivities act) => act.ValidateInventoryAvailabilityAsync(orderId),
            FailedClaimsActivities.ValidationOptions);
        _summary.AddResult(result);
        _completedChecks = 4;

        // Check 5: Drug Interactions
        logger.LogInformation("Running validation 5/10: Drug Interactions");
        result = await Workflow.ExecuteActivityAsync(
            (FailedClaimsActivities act) => act.ValidateDrugInteractionsAsync(orderId),
            FailedClaimsActivities.ValidationOptions);
        _summary.AddResult(result);
        _completedChecks = 5;

        // Check 6: Prior Authorization
        logger.LogInformation("Running validation 6/10: Prior Authorization");
        result = await Workflow.ExecuteActivityAsync(
            (FailedClaimsActivities act) => act.ValidatePriorAuthorizationAsync(orderId),
            FailedClaimsActivities.ValidationOptions);
        _summary.AddResult(result);
        _completedChecks = 6;

        // Check 7: Controlled Substance Compliance
        logger.LogInformation("Running validation 7/10: Controlled Substance Compliance");
        result = await Workflow.ExecuteActivityAsync(
            (FailedClaimsActivities act) => act.ValidateControlledSubstanceComplianceAsync(orderId),
            FailedClaimsActivities.ValidationOptions);
        _summary.AddResult(result);
        _completedChecks = 7;

        // Check 8: Cold Chain Requirements
        logger.LogInformation("Running validation 8/10: Cold Chain Requirements");
        result = await Workflow.ExecuteActivityAsync(
            (FailedClaimsActivities act) => act.ValidateColdChainRequirementsAsync(orderId),
            FailedClaimsActivities.ValidationOptions);
        _summary.AddResult(result);
        _completedChecks = 8;

        // Check 9: Patient Consent
        logger.LogInformation("Running validation 9/10: Patient Consent");
        result = await Workflow.ExecuteActivityAsync(
            (FailedClaimsActivities act) => act.ValidatePatientConsentAsync(orderId),
            FailedClaimsActivities.ValidationOptions);
        _summary.AddResult(result);
        _completedChecks = 9;

        // Check 10: Adjudication Eligibility
        logger.LogInformation("Running validation 10/10: Adjudication Eligibility");
        result = await Workflow.ExecuteActivityAsync(
            (FailedClaimsActivities act) => act.ValidateAdjudicationEligibilityAsync(orderId),
            FailedClaimsActivities.ValidationOptions);
        _summary.AddResult(result);
        _completedChecks = 10;

        logger.LogInformation("All validations complete: {Passed}/{Total} passed",
            _summary.PassedChecks, _summary.TotalChecks);
    }

    /// <summary>
    /// Query to get the current status of the workflow.
    /// Visible in Temporal UI and via CLI: temporal workflow query --name claimStatus
    /// </summary>
    [WorkflowQuery("claimStatus")]
    public ClaimStatusQuery GetClaimStatus()
    {
        return new ClaimStatusQuery
        {
            OrderId = _summary.OrderId,
            CurrentStep = _currentStep,
            CompletedChecks = _completedChecks,
            TotalChecks = 10,
            PassedChecks = _summary.PassedChecks,
            FailedChecks = _summary.FailedChecks,
            RequiresManualReview = _summary.RequiresManualReview,
            TimedOut = _timedOut
        };
    }
}

/// <summary>
/// Query result for workflow status.
/// </summary>
public class ClaimStatusQuery
{
    public string OrderId { get; set; } = "";
    public string CurrentStep { get; set; } = "";
    public int CompletedChecks { get; set; }
    public int TotalChecks { get; set; }
    public int PassedChecks { get; set; }
    public int FailedChecks { get; set; }
    public bool RequiresManualReview { get; set; }
    public bool TimedOut { get; set; }
    public int ProgressPercentage => TotalChecks > 0 ? (CompletedChecks * 100) / TotalChecks : 0;
}
