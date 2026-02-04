using Microsoft.Extensions.Logging;
using PharmacyWorkflow;
using Temporalio.Client;
using Temporalio.Worker;

// =============================================================================
// PHARMACY FULFILLMENT WORKFLOW - WITH TEMPORAL
// =============================================================================
// This implementation shows how Temporal eliminates infrastructure complexity:
// - No manual state persistence (Temporal's event sourcing)
// - No database polling (Temporal's task queue)
// - No distributed locking worries (Temporal guarantees exactly-once execution)
// - No manual retry logic (declarative retry policies)
// - Guaranteed cleanup (finally blocks always run)
//
// Compare this to the 'pre-temporal' branch to see the difference!
// =============================================================================

var loggerFactory = LoggerFactory.Create(builder =>
    builder
        .AddSimpleConsole(options =>
        {
            options.TimestampFormat = "[HH:mm:ss] ";
            options.SingleLine = true;
        })
        .SetMinimumLevel(LogLevel.Information));

var logger = loggerFactory.CreateLogger<Program>();

logger.LogInformation("=================================================");
logger.LogInformation("Failed Claims Workflow - WITH TEMPORAL");
logger.LogInformation("=================================================");
logger.LogInformation("");
logger.LogInformation("With Temporal, you get for FREE:");
logger.LogInformation("  - Guaranteed lock release (finally blocks always run)");
logger.LogInformation("  - Automatic retries with backoff");
logger.LogInformation("  - Full visibility in Temporal UI");
logger.LogInformation("  - Durable execution across crashes");
logger.LogInformation("  - No polling, no state machine, no locking code");
logger.LogInformation("");

// Check for pre-temporal mode
var usePreTemporal = args.Contains("--pre-temporal");

if (usePreTemporal)
{
    logger.LogInformation("Running in PRE-TEMPORAL mode for comparison");
    await RunPreTemporalModeAsync(logger, loggerFactory);
}
else
{
    await RunTemporalModeAsync(logger, loggerFactory);
}

// =============================================================================
// TEMPORAL MODE
// =============================================================================
async Task RunTemporalModeAsync(ILogger logger, ILoggerFactory loggerFactory)
{
    // Initialize database (same as pre-temporal - shared infrastructure)
    var db = new WorkflowDatabase("pharmacy_workflow.db");
    logger.LogInformation("Initializing database...");
    await db.InitializeAsync();

    // Create repository, validator, and activities
    var repository = new WorkflowRepository(
        db.ConnectionString,
        loggerFactory.CreateLogger<WorkflowRepository>());

    var validator = new FailedClaimsValidator();
    var activities = new FailedClaimsActivities(repository, validator);

    // Populate demo data
    logger.LogInformation("Populating failed claims database...");
    await PopulateFailedClaimsAsync(db.ConnectionString, logger);

    // Connect to Temporal server
    logger.LogInformation("Connecting to Temporal server at localhost:7233...");
    var client = await TemporalClient.ConnectAsync(new("localhost:7233")
    {
        LoggerFactory = loggerFactory
    });
    logger.LogInformation("Connected to Temporal!");

    // Setup cancellation
    using var tokenSource = new CancellationTokenSource();
    Console.CancelKeyPress += (_, eventArgs) =>
    {
        logger.LogInformation("Shutdown requested...");
        tokenSource.Cancel();
        eventArgs.Cancel = true;
    };

    // Create worker
    using var worker = new TemporalWorker(
        client,
        new TemporalWorkerOptions("failed-claims-queue")
            .AddActivity(activities.StoreClaimDataAsync)  // Claim check pattern: store once
            .AddActivity(activities.LockOrderAsync)
            .AddActivity(activities.UnlockOrderAsync)
            .AddActivity(activities.SaveValidationResultsAsync)
            .AddActivity(activities.ValidatePatientAddressAsync)
            .AddActivity(activities.ValidateInsuranceCoverageAsync)
            .AddActivity(activities.ValidateRefillEligibilityAsync)
            .AddActivity(activities.ValidateInventoryAvailabilityAsync)
            .AddActivity(activities.ValidateDrugInteractionsAsync)
            .AddActivity(activities.ValidatePriorAuthorizationAsync)
            .AddActivity(activities.ValidateControlledSubstanceComplianceAsync)
            .AddActivity(activities.ValidateColdChainRequirementsAsync)
            .AddActivity(activities.ValidatePatientConsentAsync)
            .AddActivity(activities.ValidateAdjudicationEligibilityAsync)
            .AddWorkflow<FailedClaimsWorkflow>());

    // Start the worker in the background
    var workerTask = worker.ExecuteAsync(tokenSource.Token);

    logger.LogInformation("");
    logger.LogInformation("Temporal worker started on queue 'failed-claims-queue'");
    logger.LogInformation("View workflows at: http://localhost:8233");
    logger.LogInformation("");

    // Batch scheduler - starts workflows instead of calling sync processor
    logger.LogInformation("Starting batch scheduler (processing every 10 seconds)...");
    logger.LogInformation("Press Ctrl+C to stop");
    logger.LogInformation("");

    while (!tokenSource.Token.IsCancellationRequested)
    {
        try
        {
            // Get next batch of failed claims
            var failedClaims = await repository.GetFailedClaimsAsync(batchSize: 10);

            if (failedClaims.Count > 0)
            {
                logger.LogInformation("Starting workflows for {Count} failed claims", failedClaims.Count);

                foreach (var (orderId, reason) in failedClaims)
                {
                    try
                    {
                        // Create workflow input
                        var input = new FailedClaimInput(orderId, orderId, "patient-" + orderId, reason);

                        // Start workflow - this returns immediately!
                        // Temporal handles all the execution, retries, and cleanup
                        var handle = await client.StartWorkflowAsync(
                            (FailedClaimsWorkflow wf) => wf.ProcessFailedClaimAsync(input),
                            new WorkflowOptions
                            {
                                Id = $"failed-claim-{orderId}",
                                TaskQueue = "failed-claims-queue"
                            });

                        logger.LogInformation("Started workflow {WorkflowId} for order {OrderId}",
                            handle.Id, orderId);

                        // Mark as processed (workflow is now handling it)
                        await repository.MarkClaimProcessedAsync(orderId);
                    }
                    catch (Exception ex)
                    {
                        // Workflow might already exist (idempotent start)
                        logger.LogWarning("Could not start workflow for {OrderId}: {Error}",
                            orderId, ex.Message);
                    }
                }
            }
            else
            {
                logger.LogDebug("No failed claims to process");
            }

            // Wait before next batch
            await Task.Delay(TimeSpan.FromSeconds(10), tokenSource.Token);
        }
        catch (OperationCanceledException)
        {
            break;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error in batch scheduler");
        }
    }

    // Wait for worker to shutdown
    try
    {
        await workerTask;
    }
    catch (OperationCanceledException)
    {
        // Expected
    }

    logger.LogInformation("Temporal worker stopped");
}

// =============================================================================
// PRE-TEMPORAL MODE (for comparison)
// =============================================================================
async Task RunPreTemporalModeAsync(ILogger logger, ILoggerFactory loggerFactory)
{
    logger.LogWarning("⚠️  Running in PRE-TEMPORAL mode");
    logger.LogWarning("⚠️  This demonstrates the lock/unlock problem");
    logger.LogWarning("");

    // Initialize database
    var db = new WorkflowDatabase("pharmacy_workflow.db");
    await db.InitializeAsync();

    // Create repository and processor
    var repository = new WorkflowRepository(
        db.ConnectionString,
        loggerFactory.CreateLogger<WorkflowRepository>());

    var validator = new FailedClaimsValidator();
    var processor = new FailedClaimsProcessor(
        repository,
        validator,
        loggerFactory.CreateLogger<FailedClaimsProcessor>());

    // Populate demo data
    await PopulateFailedClaimsAsync(db.ConnectionString, logger);

    // Setup cancellation
    using var tokenSource = new CancellationTokenSource();
    Console.CancelKeyPress += (_, eventArgs) =>
    {
        tokenSource.Cancel();
        eventArgs.Cancel = true;
    };

    logger.LogInformation("Starting PRE-TEMPORAL batch scheduler...");
    logger.LogInformation("Watch what happens if the process crashes mid-execution!");
    logger.LogInformation("");

    while (!tokenSource.Token.IsCancellationRequested)
    {
        try
        {
            var failedClaims = await repository.GetFailedClaimsAsync(batchSize: 10);

            if (failedClaims.Count > 0)
            {
                logger.LogInformation("Processing batch of {Count} failed claims", failedClaims.Count);

                foreach (var (orderId, reason) in failedClaims)
                {
                    try
                    {
                        // Synchronous processing - if this crashes, lock is stuck!
                        await processor.ProcessFailedClaimAsync(orderId, reason);
                        await repository.MarkClaimProcessedAsync(orderId);
                    }
                    catch (Exception ex)
                    {
                        logger.LogError(ex, "Failed to process {OrderId} - lock may be stuck!", orderId);
                    }
                }
            }

            await Task.Delay(TimeSpan.FromSeconds(10), tokenSource.Token);
        }
        catch (OperationCanceledException)
        {
            break;
        }
    }
}

// =============================================================================
// HELPER: Populate demo data
// =============================================================================
async Task PopulateFailedClaimsAsync(string connectionString, ILogger logger)
{
    using var connection = new Microsoft.Data.Sqlite.SqliteConnection(connectionString);
    await connection.OpenAsync();

    var reasons = new[]
    {
        "Refill too soon",
        "Invalid insurance",
        "Cold pack item requires signature",
        "Patient address not verified",
        "Controlled substance needs approval"
    };

    for (int i = 1; i <= 5; i++)
    {
        using var command = connection.CreateCommand();
        command.CommandText = @"
            INSERT OR IGNORE INTO failed_claims (order_id, reason, processed)
            VALUES (@orderId, @reason, 0)
        ";
        command.Parameters.AddWithValue("@orderId", $"RX-{i:D5}");
        command.Parameters.AddWithValue("@reason", reasons[i % reasons.Length]);

        await command.ExecuteNonQueryAsync();
    }

    logger.LogInformation("Database populated with sample failed claims");
}
