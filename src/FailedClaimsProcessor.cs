using Microsoft.Extensions.Logging;

namespace PharmacyWorkflow;

/// <summary>
/// Pre-Temporal version of the failed claims processor.
/// Included on main branch for comparison during the workshop.
///
/// THE PROBLEM THIS DEMONSTRATES:
///
/// This processor uses a try/finally pattern for lock/unlock.
/// But what happens if the process is killed mid-execution?
///
/// Scenario 1: Normal shutdown (Ctrl+C)
///   - Finally block runs ✓
///   - Lock is released ✓
///
/// Scenario 2: Unhandled exception
///   - Finally block runs ✓
///   - Lock is released ✓
///
/// Scenario 3: Process crash (kill -9, OOM, hardware failure)
///   - Finally block NEVER RUNS ✗
///   - Lock stays held until timeout ✗
///   - Other workers can't process this order for 10 minutes ✗
///
/// Scenario 4: WorkflowExecutionTimeout equivalent
///   - If we use a CancellationToken with timeout, we can cancel
///   - But if the operation is stuck in an uninterruptible call, no cleanup
///
/// WITH TEMPORAL:
///   - The unlock is in workflow code (not activity code)
///   - Temporal replays workflow history
///   - Finally block is guaranteed to execute
///   - Lock is ALWAYS released
/// </summary>
public class FailedClaimsProcessor
{
    private readonly WorkflowRepository _repository;
    private readonly FailedClaimsValidator _validator;
    private readonly ILogger<FailedClaimsProcessor> _logger;

    // Timeout for the entire processing - but this is problematic!
    // If we hit timeout, we can cancel... but can we cleanup?
    private readonly TimeSpan _processingTimeout = TimeSpan.FromMinutes(10);

    public FailedClaimsProcessor(
        WorkflowRepository repository,
        FailedClaimsValidator validator,
        ILogger<FailedClaimsProcessor> logger)
    {
        _repository = repository;
        _validator = validator;
        _logger = logger;
    }

    /// <summary>
    /// Process a failed claim synchronously.
    /// This is the PRE-TEMPORAL approach with manual lock/unlock.
    /// </summary>
    public async Task<WorkflowResult> ProcessFailedClaimAsync(string orderId, string failureReason)
    {
        _logger.LogInformation("=== Processing failed claim {OrderId} (PRE-TEMPORAL) ===", orderId);
        _logger.LogInformation("Failure reason: {Reason}", failureReason);

        var input = new FailedClaimInput(orderId, orderId, "patient-" + orderId, failureReason);
        var summary = new ValidationSummary { OrderId = orderId };
        var lockAcquired = false;

        try
        {
            // ================================================================
            // STEP 1: ACQUIRE LOCK
            // If we crash after this line, the lock is stuck!
            // ================================================================
            _logger.LogInformation("Acquiring lock on order {OrderId}...", orderId);
            lockAcquired = await _repository.TryLockOrderAsync(orderId, _processingTimeout);

            if (!lockAcquired)
            {
                _logger.LogWarning("Could not acquire lock on {OrderId} - already being processed", orderId);
                return WorkflowResult.Failed(orderId, "Order is already locked");
            }

            _logger.LogInformation("Lock acquired on order {OrderId}", orderId);

            // ================================================================
            // DANGER ZONE: If we crash anywhere in this section,
            // the finally block won't run and the lock stays held!
            // ================================================================

            // Run all validation checks
            var checks = _validator.GetValidationChecks();
            var checkNames = _validator.GetValidationCheckNames();

            for (int i = 0; i < checks.Count; i++)
            {
                _logger.LogInformation("Running validation {Index}/{Total}: {Name}",
                    i + 1, checks.Count, checkNames[i]);

                // PROBLEM: If we crash here, no cleanup happens
                // Uncomment to simulate:
                // if (i == 5) throw new Exception("Simulated crash mid-processing!");

                var result = await checks[i](input);
                summary.AddResult(result);

                if (result.Passed)
                {
                    _logger.LogInformation("✓ {CheckName}: PASSED", result.CheckName);
                }
                else
                {
                    _logger.LogWarning("✗ {CheckName}: FAILED - {Message}", result.CheckName, result.Message);
                }
            }

            // Save results
            await _repository.SaveValidationResultsAsync(orderId, summary);

            // Determine final status
            WorkflowResult workflowResult;
            if (summary.CanAutoProcess)
            {
                workflowResult = WorkflowResult.Success(orderId, summary);
                _logger.LogInformation("All validations passed for order {OrderId}", orderId);
            }
            else
            {
                workflowResult = WorkflowResult.ManualReview(orderId, summary);
                _logger.LogWarning("Order {OrderId} requires manual review", orderId);
            }

            return workflowResult;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error processing order {OrderId}", orderId);
            return WorkflowResult.Failed(orderId, ex.Message);
        }
        finally
        {
            // ================================================================
            // STEP 3: RELEASE LOCK
            //
            // THIS FINALLY BLOCK IS NOT GUARANTEED TO RUN!
            //
            // It runs for:
            //   - Normal completion
            //   - Exceptions
            //   - Ctrl+C (graceful shutdown)
            //
            // It DOES NOT run for:
            //   - kill -9
            //   - Out of memory killer
            //   - Hardware failure
            //   - Power loss
            //   - Container being killed
            //
            // In these cases, the order stays locked for 10 minutes,
            // blocking all other workers from processing it.
            // ================================================================
            if (lockAcquired)
            {
                _logger.LogInformation("Releasing lock on order {OrderId}...", orderId);
                try
                {
                    var finalStatus = summary.CanAutoProcess ? "ready_for_reprocessing" : "manual_review";
                    await _repository.UnlockOrderAsync(orderId, finalStatus);
                    _logger.LogInformation("Lock released on order {OrderId}", orderId);
                }
                catch (Exception ex)
                {
                    // If unlock fails, we're in trouble!
                    // No automatic retry, no guarantee of cleanup.
                    _logger.LogCritical(ex, "FAILED TO RELEASE LOCK on order {OrderId}! Manual intervention required.", orderId);
                }
            }
        }
    }
}
