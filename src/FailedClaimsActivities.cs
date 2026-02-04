using Microsoft.Extensions.Logging;
using Temporalio.Activities;
using Temporalio.Workflows;

namespace PharmacyWorkflow;

/// <summary>
/// Temporal Activities for the Failed Claims workflow.
///
/// CLAIM CHECK PATTERN:
/// Instead of passing the full FailedClaimInput to every activity (which bloats
/// workflow history), we:
/// 1. Store the claim data once at workflow start (StoreClaimDataAsync)
/// 2. Pass only the orderId to each activity
/// 3. Activities retrieve the data they need using GetClaimDataAsync
///
/// Benefits:
/// - Smaller workflow history (critical at 100K claims/day)
/// - Activities are self-contained and independently testable
/// - All activities see a consistent snapshot of the data
///
/// Each validation check is wrapped as a separate Activity because:
/// 1. Activities can be individually retried if they fail
/// 2. Each activity execution is recorded in workflow history
/// 3. If the worker crashes, activities resume from where they left off
/// 4. Activities can have their own timeout and retry policies
/// </summary>
public class FailedClaimsActivities
{
    private readonly WorkflowRepository _repository;
    private readonly FailedClaimsValidator _validator;

    /// <summary>
    /// Activity options for storing claim data - should succeed quickly.
    /// </summary>
    public static readonly ActivityOptions StoreDataOptions = new()
    {
        StartToCloseTimeout = TimeSpan.FromSeconds(10),
        RetryPolicy = new()
        {
            InitialInterval = TimeSpan.FromMilliseconds(500),
            MaximumInterval = TimeSpan.FromSeconds(5),
            BackoffCoefficient = 2,
            MaximumAttempts = 5
        }
    };

    /// <summary>
    /// Activity options for lock operations - short timeout, aggressive retry.
    /// </summary>
    public static readonly ActivityOptions LockOptions = new()
    {
        StartToCloseTimeout = TimeSpan.FromSeconds(30),
        RetryPolicy = new()
        {
            InitialInterval = TimeSpan.FromMilliseconds(500),
            MaximumInterval = TimeSpan.FromSeconds(5),
            BackoffCoefficient = 2,
            MaximumAttempts = 10
        }
    };

    /// <summary>
    /// Activity options for validation checks - longer timeout, moderate retry.
    /// </summary>
    public static readonly ActivityOptions ValidationOptions = new()
    {
        StartToCloseTimeout = TimeSpan.FromSeconds(30),
        RetryPolicy = new()
        {
            InitialInterval = TimeSpan.FromSeconds(1),
            MaximumInterval = TimeSpan.FromSeconds(10),
            BackoffCoefficient = 2,
            MaximumAttempts = 3
        }
    };

    /// <summary>
    /// Activity options for unlock - MUST succeed, very aggressive retry.
    /// This is the CRITICAL difference from pre-temporal:
    /// The unlock activity will keep retrying until it succeeds.
    /// </summary>
    public static readonly ActivityOptions UnlockOptions = new()
    {
        StartToCloseTimeout = TimeSpan.FromSeconds(60),
        RetryPolicy = new()
        {
            InitialInterval = TimeSpan.FromMilliseconds(100),
            MaximumInterval = TimeSpan.FromSeconds(10),
            BackoffCoefficient = 2,
            // No max attempts - keep retrying until success
            // This ensures the lock is ALWAYS released
        }
    };

    public FailedClaimsActivities(WorkflowRepository repository, FailedClaimsValidator validator)
    {
        _repository = repository;
        _validator = validator;
    }

    // ============================================================================
    // CLAIM CHECK PATTERN: Store data once, retrieve by orderId
    // ============================================================================

    /// <summary>
    /// Store claim data at workflow start.
    /// This is the "store" half of the claim check pattern.
    /// After this, we only pass orderId to activities.
    /// </summary>
    [Activity]
    public async Task StoreClaimDataAsync(FailedClaimInput claimData)
    {
        var logger = ActivityExecutionContext.Current.Logger;
        logger.LogInformation("Storing claim data for order {OrderId} (claim check pattern)",
            claimData.OrderId);

        await _repository.StoreClaimDataAsync(claimData.OrderId, claimData);

        logger.LogInformation("Claim data stored for order {OrderId}", claimData.OrderId);
    }

    // ============================================================================
    // LOCK/UNLOCK ACTIVITIES
    // These are the KEY activities that demonstrate Temporal's value
    // ============================================================================

    /// <summary>
    /// Acquire a lock on the order before processing.
    /// Returns true if lock acquired, false otherwise.
    /// </summary>
    [Activity]
    public async Task<bool> LockOrderAsync(string orderId, int timeoutMinutes)
    {
        var logger = ActivityExecutionContext.Current.Logger;
        logger.LogInformation("Attempting to lock order {OrderId} for {Timeout} minutes",
            orderId, timeoutMinutes);

        var locked = await _repository.TryLockOrderAsync(orderId, TimeSpan.FromMinutes(timeoutMinutes));

        if (locked)
        {
            logger.LogInformation("Successfully locked order {OrderId}", orderId);
        }
        else
        {
            logger.LogWarning("Failed to lock order {OrderId} - already locked", orderId);
        }

        return locked;
    }

    /// <summary>
    /// Release the lock on an order.
    ///
    /// THIS IS THE MAGIC: With Temporal, this activity is called from a finally block
    /// in the workflow. Even if:
    /// - The worker crashes
    /// - The workflow times out (via our timer + cancellation scope)
    /// - The server restarts
    ///
    /// Temporal will replay the workflow history and ensure this activity runs.
    /// The order will ALWAYS be unlocked.
    /// </summary>
    [Activity]
    public async Task UnlockOrderAsync(string orderId, string finalStatus)
    {
        var logger = ActivityExecutionContext.Current.Logger;
        logger.LogInformation("Releasing lock on order {OrderId} with status {Status}",
            orderId, finalStatus);

        await _repository.UnlockOrderAsync(orderId, finalStatus);

        logger.LogInformation("Lock released on order {OrderId}", orderId);
    }

    /// <summary>
    /// Save validation results to the database.
    /// </summary>
    [Activity]
    public async Task SaveValidationResultsAsync(string orderId, ValidationSummary summary)
    {
        var logger = ActivityExecutionContext.Current.Logger;
        logger.LogInformation("Saving validation results for order {OrderId}: {Passed}/{Total} checks passed",
            orderId, summary.PassedChecks, summary.TotalChecks);

        await _repository.SaveValidationResultsAsync(orderId, summary);
    }

    // ============================================================================
    // VALIDATION CHECK ACTIVITIES
    // Each validation check is a separate activity for:
    // - Individual retry on failure
    // - Fine-grained visibility in Temporal UI
    // - Ability to see exactly where the workflow is in the validation sequence
    //
    // CLAIM CHECK: Each activity receives only orderId and fetches data itself.
    // This keeps workflow history small (important at scale).
    // ============================================================================

    [Activity]
    public async Task<ValidationResult> ValidatePatientAddressAsync(string orderId)
    {
        var logger = ActivityExecutionContext.Current.Logger;
        logger.LogInformation("Running validation: Patient Address for order {OrderId}", orderId);

        // Claim check: retrieve data by orderId
        var input = await _repository.GetClaimDataAsync(orderId)
            ?? throw new InvalidOperationException($"No claim data found for order {orderId}");

        var result = await _validator.ValidatePatientAddressAsync(input);
        LogValidationResult(logger, result);
        return result;
    }

    [Activity]
    public async Task<ValidationResult> ValidateInsuranceCoverageAsync(string orderId)
    {
        var logger = ActivityExecutionContext.Current.Logger;
        logger.LogInformation("Running validation: Insurance Coverage for order {OrderId}", orderId);

        var input = await _repository.GetClaimDataAsync(orderId)
            ?? throw new InvalidOperationException($"No claim data found for order {orderId}");

        var result = await _validator.ValidateInsuranceCoverageAsync(input);
        LogValidationResult(logger, result);
        return result;
    }

    [Activity]
    public async Task<ValidationResult> ValidateRefillEligibilityAsync(string orderId)
    {
        var logger = ActivityExecutionContext.Current.Logger;
        logger.LogInformation("Running validation: Refill Eligibility for order {OrderId}", orderId);

        var input = await _repository.GetClaimDataAsync(orderId)
            ?? throw new InvalidOperationException($"No claim data found for order {orderId}");

        var result = await _validator.ValidateRefillEligibilityAsync(input);
        LogValidationResult(logger, result);
        return result;
    }

    [Activity]
    public async Task<ValidationResult> ValidateInventoryAvailabilityAsync(string orderId)
    {
        var logger = ActivityExecutionContext.Current.Logger;
        logger.LogInformation("Running validation: Inventory Availability for order {OrderId}", orderId);

        var input = await _repository.GetClaimDataAsync(orderId)
            ?? throw new InvalidOperationException($"No claim data found for order {orderId}");

        var result = await _validator.ValidateInventoryAvailabilityAsync(input);
        LogValidationResult(logger, result);
        return result;
    }

    [Activity]
    public async Task<ValidationResult> ValidateDrugInteractionsAsync(string orderId)
    {
        var logger = ActivityExecutionContext.Current.Logger;
        logger.LogInformation("Running validation: Drug Interactions for order {OrderId}", orderId);

        var input = await _repository.GetClaimDataAsync(orderId)
            ?? throw new InvalidOperationException($"No claim data found for order {orderId}");

        var result = await _validator.ValidateDrugInteractionsAsync(input);
        LogValidationResult(logger, result);
        return result;
    }

    [Activity]
    public async Task<ValidationResult> ValidatePriorAuthorizationAsync(string orderId)
    {
        var logger = ActivityExecutionContext.Current.Logger;
        logger.LogInformation("Running validation: Prior Authorization for order {OrderId}", orderId);

        var input = await _repository.GetClaimDataAsync(orderId)
            ?? throw new InvalidOperationException($"No claim data found for order {orderId}");

        var result = await _validator.ValidatePriorAuthorizationAsync(input);
        LogValidationResult(logger, result);
        return result;
    }

    [Activity]
    public async Task<ValidationResult> ValidateControlledSubstanceComplianceAsync(string orderId)
    {
        var logger = ActivityExecutionContext.Current.Logger;
        logger.LogInformation("Running validation: Controlled Substance Compliance for order {OrderId}", orderId);

        var input = await _repository.GetClaimDataAsync(orderId)
            ?? throw new InvalidOperationException($"No claim data found for order {orderId}");

        var result = await _validator.ValidateControlledSubstanceComplianceAsync(input);
        LogValidationResult(logger, result);
        return result;
    }

    [Activity]
    public async Task<ValidationResult> ValidateColdChainRequirementsAsync(string orderId)
    {
        var logger = ActivityExecutionContext.Current.Logger;
        logger.LogInformation("Running validation: Cold Chain Requirements for order {OrderId}", orderId);

        var input = await _repository.GetClaimDataAsync(orderId)
            ?? throw new InvalidOperationException($"No claim data found for order {orderId}");

        var result = await _validator.ValidateColdChainRequirementsAsync(input);
        LogValidationResult(logger, result);
        return result;
    }

    [Activity]
    public async Task<ValidationResult> ValidatePatientConsentAsync(string orderId)
    {
        var logger = ActivityExecutionContext.Current.Logger;
        logger.LogInformation("Running validation: Patient Consent for order {OrderId}", orderId);

        var input = await _repository.GetClaimDataAsync(orderId)
            ?? throw new InvalidOperationException($"No claim data found for order {orderId}");

        var result = await _validator.ValidatePatientConsentAsync(input);
        LogValidationResult(logger, result);
        return result;
    }

    [Activity]
    public async Task<ValidationResult> ValidateAdjudicationEligibilityAsync(string orderId)
    {
        var logger = ActivityExecutionContext.Current.Logger;
        logger.LogInformation("Running validation: Adjudication Eligibility for order {OrderId}", orderId);

        var input = await _repository.GetClaimDataAsync(orderId)
            ?? throw new InvalidOperationException($"No claim data found for order {orderId}");

        var result = await _validator.ValidateAdjudicationEligibilityAsync(input);
        LogValidationResult(logger, result);
        return result;
    }

    private static void LogValidationResult(ILogger logger, ValidationResult result)
    {
        if (result.Passed)
        {
            logger.LogInformation("✓ {CheckName}: PASSED - {Message}", result.CheckName, result.Message);
        }
        else
        {
            logger.LogWarning("✗ {CheckName}: FAILED - {Message} (Manual Review: {ManualReview})",
                result.CheckName, result.Message, result.RequiresManualReview);
        }
    }
}
