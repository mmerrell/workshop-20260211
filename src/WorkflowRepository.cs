using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace PharmacyWorkflow;

/// <summary>
/// Repository for lock/unlock operations on orders.
///
/// THE CORE PROBLEM THIS DEMONSTRATES:
///
/// Pre-Temporal: These lock/unlock operations are called from a try/finally block.
/// But if the process crashes (kill -9, OOM, hardware failure), the finally block
/// never runs and the order stays LOCKED FOREVER.
///
/// WorkflowExecutionTimeout (10 min) won't help because it's like "kill -9" -
/// it terminates the workflow without running any cleanup code.
///
/// With Temporal: The unlock operation is called from Workflow.ExecuteActivityAsync
/// in a try/finally. Temporal GUARANTEES the finally block runs even if:
/// - The worker crashes
/// - The workflow times out (using workflow timer + cancellation scope)
/// - The server restarts
///
/// This is because Temporal replays the workflow history and re-executes from
/// where it left off. The finally block is part of the workflow code, so it runs.
/// </summary>
public class WorkflowRepository
{
    private readonly string _connectionString;
    private readonly ILogger<WorkflowRepository> _logger;
    private readonly string _workerId;

    public WorkflowRepository(string connectionString, ILogger<WorkflowRepository> logger)
    {
        _connectionString = connectionString;
        _logger = logger;
        _workerId = $"worker-{Environment.MachineName}-{Environment.ProcessId}-{Guid.NewGuid():N}";
    }

    /// <summary>
    /// Acquire a lock on an order for processing.
    /// Returns true if lock acquired, false if already locked by another worker.
    /// </summary>
    public async Task<bool> TryLockOrderAsync(string orderId, TimeSpan timeout)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();

        var now = DateTime.UtcNow;
        var timeoutAt = now.Add(timeout);

        // First, ensure the order exists
        await using var checkCmd = connection.CreateCommand();
        checkCmd.CommandText = "SELECT order_id FROM orders WHERE order_id = @orderId";
        checkCmd.Parameters.AddWithValue("@orderId", orderId);

        var exists = await checkCmd.ExecuteScalarAsync() != null;
        if (!exists)
        {
            _logger.LogWarning("Order {OrderId} does not exist, creating placeholder", orderId);
            await using var insertCmd = connection.CreateCommand();
            insertCmd.CommandText = @"
                INSERT OR IGNORE INTO orders (order_id, prescription_id, patient_id, failure_reason, status)
                VALUES (@orderId, @orderId, 'unknown', 'unknown', 'pending')";
            insertCmd.Parameters.AddWithValue("@orderId", orderId);
            await insertCmd.ExecuteNonQueryAsync();
        }

        // Try to acquire lock (only if not locked or lock has expired)
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = @"
            UPDATE orders SET
                locked_at = @lockedAt,
                locked_by = @lockedBy,
                lock_timeout_at = @timeoutAt,
                status = 'processing',
                updated_at = @now
            WHERE order_id = @orderId
              AND (locked_at IS NULL OR lock_timeout_at < @now)
        ";

        cmd.Parameters.AddWithValue("@orderId", orderId);
        cmd.Parameters.AddWithValue("@lockedAt", now.ToString("O"));
        cmd.Parameters.AddWithValue("@lockedBy", _workerId);
        cmd.Parameters.AddWithValue("@timeoutAt", timeoutAt.ToString("O"));
        cmd.Parameters.AddWithValue("@now", now.ToString("O"));

        var rowsAffected = await cmd.ExecuteNonQueryAsync();

        if (rowsAffected > 0)
        {
            _logger.LogInformation("Acquired lock on order {OrderId} until {TimeoutAt}", orderId, timeoutAt);
            return true;
        }

        _logger.LogWarning("Failed to acquire lock on order {OrderId} - already locked", orderId);
        return false;
    }

    /// <summary>
    /// Release the lock on an order.
    ///
    /// WITH TEMPORAL: This is guaranteed to run because it's called from a finally block
    /// in the workflow code. Temporal replays the workflow and ensures all code paths execute.
    ///
    /// WITHOUT TEMPORAL: If the process crashes before reaching this line, the order
    /// stays locked until the timeout expires (10 minutes) - and even then, no cleanup runs.
    /// </summary>
    public async Task UnlockOrderAsync(string orderId, string? finalStatus = null)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = @"
            UPDATE orders SET
                locked_at = NULL,
                locked_by = NULL,
                lock_timeout_at = NULL,
                status = COALESCE(@status, status),
                updated_at = @now
            WHERE order_id = @orderId
        ";

        cmd.Parameters.AddWithValue("@orderId", orderId);
        cmd.Parameters.AddWithValue("@status", finalStatus ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("@now", DateTime.UtcNow.ToString("O"));

        await cmd.ExecuteNonQueryAsync();
        _logger.LogInformation("Released lock on order {OrderId}, final status: {Status}", orderId, finalStatus ?? "unchanged");
    }

    /// <summary>
    /// Save validation results for an order.
    /// </summary>
    public async Task SaveValidationResultsAsync(string orderId, ValidationSummary summary)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = @"
            UPDATE orders SET
                validation_results = @results,
                processed_at = @processedAt,
                updated_at = @now
            WHERE order_id = @orderId
        ";

        cmd.Parameters.AddWithValue("@orderId", orderId);
        cmd.Parameters.AddWithValue("@results", JsonSerializer.Serialize(summary));
        cmd.Parameters.AddWithValue("@processedAt", DateTime.UtcNow.ToString("O"));
        cmd.Parameters.AddWithValue("@now", DateTime.UtcNow.ToString("O"));

        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Get failed claims ready for processing (not yet processed).
    /// </summary>
    public async Task<List<(string OrderId, string Reason)>> GetFailedClaimsAsync(int batchSize = 10)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = @"
            SELECT order_id, reason FROM failed_claims
            WHERE processed = 0
            ORDER BY created_at
            LIMIT @batchSize
        ";
        cmd.Parameters.AddWithValue("@batchSize", batchSize);

        var claims = new List<(string, string)>();
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            claims.Add((reader.GetString(0), reader.GetString(1)));
        }

        return claims;
    }

    /// <summary>
    /// Mark a claim as processed.
    /// </summary>
    public async Task MarkClaimProcessedAsync(string orderId)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "UPDATE failed_claims SET processed = 1 WHERE order_id = @orderId";
        cmd.Parameters.AddWithValue("@orderId", orderId);

        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Check if an order is currently locked.
    /// </summary>
    public async Task<bool> IsOrderLockedAsync(string orderId)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = @"
            SELECT 1 FROM orders
            WHERE order_id = @orderId
              AND locked_at IS NOT NULL
              AND lock_timeout_at > @now
        ";
        cmd.Parameters.AddWithValue("@orderId", orderId);
        cmd.Parameters.AddWithValue("@now", DateTime.UtcNow.ToString("O"));

        return await cmd.ExecuteScalarAsync() != null;
    }

    // =========================================================================
    // CLAIM CHECK PATTERN
    // =========================================================================
    // Instead of passing the full FailedClaimInput through every activity call
    // (which bloats workflow history), we store it once and pass only the orderId.
    // Activities retrieve the data they need using the orderId as a "claim check".
    //
    // Benefits:
    // - Smaller workflow history (important at scale - 100K claims/day)
    // - Activities are self-contained (can be tested independently)
    // - Data consistency (all activities see the same snapshot)
    // =========================================================================

    /// <summary>
    /// Store claim data for later retrieval by activities.
    /// Called once at workflow start, before any activities run.
    /// </summary>
    public async Task StoreClaimDataAsync(string orderId, FailedClaimInput claimData)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = @"
            INSERT INTO orders (order_id, prescription_id, patient_id, failure_reason, status, claim_data_json, created_at, updated_at)
            VALUES (@orderId, @prescriptionId, @patientId, @failureReason, 'pending', @claimDataJson, @now, @now)
            ON CONFLICT(order_id) DO UPDATE SET
                prescription_id = @prescriptionId,
                patient_id = @patientId,
                failure_reason = @failureReason,
                claim_data_json = @claimDataJson,
                updated_at = @now
        ";

        cmd.Parameters.AddWithValue("@orderId", orderId);
        cmd.Parameters.AddWithValue("@prescriptionId", claimData.PrescriptionId);
        cmd.Parameters.AddWithValue("@patientId", claimData.PatientId);
        cmd.Parameters.AddWithValue("@failureReason", claimData.FailureReason);
        cmd.Parameters.AddWithValue("@claimDataJson", JsonSerializer.Serialize(claimData));
        cmd.Parameters.AddWithValue("@now", DateTime.UtcNow.ToString("O"));

        await cmd.ExecuteNonQueryAsync();
        _logger.LogInformation("Stored claim data for order {OrderId}", orderId);
    }

    /// <summary>
    /// Retrieve claim data by orderId (the "claim check").
    /// Called by activities that need the full claim data.
    /// </summary>
    public async Task<FailedClaimInput?> GetClaimDataAsync(string orderId)
    {
        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync();

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT claim_data_json FROM orders WHERE order_id = @orderId";
        cmd.Parameters.AddWithValue("@orderId", orderId);

        var json = await cmd.ExecuteScalarAsync() as string;
        if (string.IsNullOrEmpty(json))
        {
            _logger.LogWarning("No claim data found for order {OrderId}", orderId);
            return null;
        }

        return JsonSerializer.Deserialize<FailedClaimInput>(json);
    }
}
