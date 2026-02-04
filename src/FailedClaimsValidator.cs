namespace PharmacyWorkflow;

/// <summary>
/// Validation logic for failed pharmacy claims.
/// Based on Anupam Sharma's real pattern at Humana - 10 sequential validation checks
/// that must pass before a failed claim can be automatically reprocessed.
///
/// This class is SHARED between pre-temporal and Temporal implementations.
/// The validation logic is identical - only the orchestration differs.
///
/// Each check is designed to:
/// 1. Simulate real-world validation (address, insurance, inventory, etc.)
/// 2. Take varying amounts of time (some checks are fast, some slow)
/// 3. Return pass/fail with optional manual review flag
/// </summary>
public class FailedClaimsValidator
{
    private readonly Random _random = new();

    /// <summary>
    /// Get all validation checks to run. Used by both pre-temporal (loop) and Temporal (activity per check).
    /// </summary>
    public IReadOnlyList<Func<FailedClaimInput, Task<ValidationResult>>> GetValidationChecks()
    {
        return new Func<FailedClaimInput, Task<ValidationResult>>[]
        {
            ValidatePatientAddressAsync,
            ValidateInsuranceCoverageAsync,
            ValidateRefillEligibilityAsync,
            ValidateInventoryAvailabilityAsync,
            ValidateDrugInteractionsAsync,
            ValidatePriorAuthorizationAsync,
            ValidateControlledSubstanceComplianceAsync,
            ValidateColdChainRequirementsAsync,
            ValidatePatientConsentAsync,
            ValidateAdjudicationEligibilityAsync
        };
    }

    /// <summary>
    /// Get the names of all validation checks (for logging/display).
    /// </summary>
    public IReadOnlyList<string> GetValidationCheckNames()
    {
        return new[]
        {
            "Patient Address Validation",
            "Insurance Coverage Verification",
            "Refill Eligibility Check",
            "Inventory Availability Check",
            "Drug Interaction Screening",
            "Prior Authorization Verification",
            "Controlled Substance Compliance",
            "Cold Chain Requirements Check",
            "Patient Consent Verification",
            "Adjudication Eligibility Check"
        };
    }

    // ============================================================================
    // CHECK 1: Validate Patient Address
    // Ensures the delivery address is valid and serviceable
    // ============================================================================
    public async Task<ValidationResult> ValidatePatientAddressAsync(FailedClaimInput input)
    {
        await SimulateApiCallAsync(200, 500); // Fast check

        if (string.IsNullOrWhiteSpace(input.PatientAddress))
        {
            return ValidationResult.Fail("Patient Address Validation",
                "Patient address is missing or empty", requiresManualReview: true);
        }

        // Simulate address validation logic
        if (input.PatientAddress.Contains("PO Box") && input.RequiresColdPack)
        {
            return ValidationResult.Fail("Patient Address Validation",
                "Cannot deliver cold pack items to PO Box addresses", requiresManualReview: true);
        }

        return ValidationResult.Pass("Patient Address Validation",
            $"Address verified: {input.PatientAddress}");
    }

    // ============================================================================
    // CHECK 2: Validate Insurance Coverage
    // Verifies the patient's insurance is active and covers the medication
    // ============================================================================
    public async Task<ValidationResult> ValidateInsuranceCoverageAsync(FailedClaimInput input)
    {
        await SimulateApiCallAsync(500, 1500); // Slow external API call

        if (string.IsNullOrWhiteSpace(input.InsuranceId))
        {
            return ValidationResult.Fail("Insurance Coverage Verification",
                "No insurance ID on file", requiresManualReview: true);
        }

        // Simulate insurance verification
        if (input.FailureReason.Contains("Invalid insurance", StringComparison.OrdinalIgnoreCase))
        {
            return ValidationResult.Fail("Insurance Coverage Verification",
                "Insurance plan is no longer active or does not cover this medication", requiresManualReview: true);
        }

        return ValidationResult.Pass("Insurance Coverage Verification",
            $"Insurance {input.InsuranceId} verified and active");
    }

    // ============================================================================
    // CHECK 3: Validate Refill Eligibility
    // Ensures the patient is eligible for a refill (not too soon)
    // ============================================================================
    public async Task<ValidationResult> ValidateRefillEligibilityAsync(FailedClaimInput input)
    {
        await SimulateApiCallAsync(300, 800);

        if (input.LastFillDate.HasValue)
        {
            var daysSinceLastFill = (DateTime.UtcNow - input.LastFillDate.Value).Days;

            // Typically need 75% of supply consumed before refill
            var minDaysForRefill = (int)(input.Quantity * 0.75);

            if (daysSinceLastFill < minDaysForRefill)
            {
                return ValidationResult.Fail("Refill Eligibility Check",
                    $"Refill too soon. Last fill: {daysSinceLastFill} days ago. Minimum: {minDaysForRefill} days",
                    requiresManualReview: true);
            }
        }

        if (input.FailureReason.Contains("Refill too soon", StringComparison.OrdinalIgnoreCase))
        {
            return ValidationResult.Fail("Refill Eligibility Check",
                "Original failure reason was refill timing - needs manual review", requiresManualReview: true);
        }

        return ValidationResult.Pass("Refill Eligibility Check",
            "Patient is eligible for refill");
    }

    // ============================================================================
    // CHECK 4: Validate Inventory Availability
    // Checks if the medication is in stock at the assigned pharmacy
    // ============================================================================
    public async Task<ValidationResult> ValidateInventoryAvailabilityAsync(FailedClaimInput input)
    {
        await SimulateApiCallAsync(400, 1000);

        // Simulate inventory check
        var inStock = _random.Next(100) > 10; // 90% in stock

        if (!inStock)
        {
            return ValidationResult.Fail("Inventory Availability Check",
                $"Medication {input.MedicationNdc} is out of stock at pharmacy {input.PharmacyId}",
                requiresManualReview: false); // Can auto-route to another pharmacy
        }

        return ValidationResult.Pass("Inventory Availability Check",
            $"Medication available at {input.PharmacyId} - {input.Quantity} units");
    }

    // ============================================================================
    // CHECK 5: Validate Drug Interactions
    // Screens for potential drug interactions with patient's other medications
    // ============================================================================
    public async Task<ValidationResult> ValidateDrugInteractionsAsync(FailedClaimInput input)
    {
        await SimulateApiCallAsync(600, 1200); // Complex check

        // Simulate drug interaction screening
        var hasInteraction = _random.Next(100) > 95; // 5% have interactions

        if (hasInteraction)
        {
            return ValidationResult.Fail("Drug Interaction Screening",
                "Potential drug interaction detected - pharmacist review required",
                requiresManualReview: true);
        }

        return ValidationResult.Pass("Drug Interaction Screening",
            "No drug interactions detected");
    }

    // ============================================================================
    // CHECK 6: Validate Prior Authorization
    // Checks if prior authorization is required and has been obtained
    // ============================================================================
    public async Task<ValidationResult> ValidatePriorAuthorizationAsync(FailedClaimInput input)
    {
        await SimulateApiCallAsync(700, 1500); // External payer API

        // Some medications require prior auth
        var requiresPriorAuth = input.MedicationNdc.StartsWith("999"); // Simulated

        if (requiresPriorAuth)
        {
            var hasAuth = _random.Next(100) > 30; // 70% have auth

            if (!hasAuth)
            {
                return ValidationResult.Fail("Prior Authorization Verification",
                    "Prior authorization required but not on file",
                    requiresManualReview: true);
            }
        }

        return ValidationResult.Pass("Prior Authorization Verification",
            "No prior authorization required or authorization on file");
    }

    // ============================================================================
    // CHECK 7: Validate Controlled Substance Compliance
    // For controlled substances, ensures DEA compliance
    // ============================================================================
    public async Task<ValidationResult> ValidateControlledSubstanceComplianceAsync(FailedClaimInput input)
    {
        await SimulateApiCallAsync(500, 1000);

        if (input.IsControlledSubstance)
        {
            if (input.FailureReason.Contains("Controlled substance", StringComparison.OrdinalIgnoreCase))
            {
                return ValidationResult.Fail("Controlled Substance Compliance",
                    "Controlled substance requires additional verification",
                    requiresManualReview: true);
            }

            // Check quantity limits for controlled substances
            if (input.Quantity > 30)
            {
                return ValidationResult.Fail("Controlled Substance Compliance",
                    $"Quantity {input.Quantity} exceeds 30-day supply limit for controlled substances",
                    requiresManualReview: true);
            }
        }

        return ValidationResult.Pass("Controlled Substance Compliance",
            input.IsControlledSubstance
                ? "Controlled substance compliance verified"
                : "Not a controlled substance - check passed");
    }

    // ============================================================================
    // CHECK 8: Validate Cold Chain Requirements
    // For temperature-sensitive medications, ensures proper handling
    // ============================================================================
    public async Task<ValidationResult> ValidateColdChainRequirementsAsync(FailedClaimInput input)
    {
        await SimulateApiCallAsync(200, 400); // Fast local check

        if (input.RequiresColdPack)
        {
            if (input.FailureReason.Contains("Cold pack", StringComparison.OrdinalIgnoreCase))
            {
                return ValidationResult.Fail("Cold Chain Requirements Check",
                    "Cold pack item requires signature confirmation",
                    requiresManualReview: true);
            }

            // Check for weekend delivery (can't leave cold items)
            var deliveryDay = DateTime.UtcNow.DayOfWeek;
            if (deliveryDay == DayOfWeek.Friday)
            {
                return ValidationResult.Fail("Cold Chain Requirements Check",
                    "Cold pack items cannot be scheduled for Friday delivery (weekend exposure risk)",
                    requiresManualReview: false); // Can auto-reschedule
            }
        }

        return ValidationResult.Pass("Cold Chain Requirements Check",
            input.RequiresColdPack
                ? "Cold chain delivery requirements met"
                : "No cold chain requirements");
    }

    // ============================================================================
    // CHECK 9: Validate Patient Consent
    // Ensures patient has provided necessary consents
    // ============================================================================
    public async Task<ValidationResult> ValidatePatientConsentAsync(FailedClaimInput input)
    {
        await SimulateApiCallAsync(300, 600);

        // Simulate consent verification
        var hasConsent = _random.Next(100) > 5; // 95% have consent

        if (!hasConsent)
        {
            return ValidationResult.Fail("Patient Consent Verification",
                "Patient consent not on file or expired",
                requiresManualReview: true);
        }

        return ValidationResult.Pass("Patient Consent Verification",
            "Patient consent verified and current");
    }

    // ============================================================================
    // CHECK 10: Validate Adjudication Eligibility
    // Final check to ensure claim can be resubmitted to payer
    // ============================================================================
    public async Task<ValidationResult> ValidateAdjudicationEligibilityAsync(FailedClaimInput input)
    {
        await SimulateApiCallAsync(800, 2000); // Slowest - full adjudication simulation

        // Check if original failure reason is resolvable
        var nonResolvableReasons = new[]
        {
            "Member terminated",
            "Duplicate claim",
            "Maximum benefit exceeded"
        };

        foreach (var reason in nonResolvableReasons)
        {
            if (input.FailureReason.Contains(reason, StringComparison.OrdinalIgnoreCase))
            {
                return ValidationResult.Fail("Adjudication Eligibility Check",
                    $"Original failure reason '{reason}' is not automatically resolvable",
                    requiresManualReview: true);
            }
        }

        return ValidationResult.Pass("Adjudication Eligibility Check",
            "Claim is eligible for adjudication resubmission");
    }

    /// <summary>
    /// Simulate an API call with variable latency.
    /// </summary>
    private async Task SimulateApiCallAsync(int minMs, int maxMs)
    {
        var delay = _random.Next(minMs, maxMs);
        await Task.Delay(delay);
    }
}
