using Microsoft.Data.Sqlite;

namespace PharmacyWorkflow;

/// <summary>
/// Database initialization for the failed claims workflow.
/// This is shared infrastructure - both pre-temporal and Temporal versions use the same schema.
/// The difference is HOW the lock/unlock operations are orchestrated.
/// </summary>
public class WorkflowDatabase
{
    private readonly string _dbPath;

    public string ConnectionString => $"Data Source={_dbPath}";

    public WorkflowDatabase(string dbPath)
    {
        _dbPath = dbPath;
    }

    public async Task InitializeAsync()
    {
        await using var connection = new SqliteConnection(ConnectionString);
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = @"
            -- Orders table with lock tracking
            -- This is the PAIN POINT we're demonstrating:
            -- Pre-temporal: If crash happens between lock and unlock, order stays locked forever
            -- Temporal: Finally block is GUARANTEED to run, even on crash
            CREATE TABLE IF NOT EXISTS orders (
                order_id TEXT PRIMARY KEY,
                prescription_id TEXT NOT NULL,
                patient_id TEXT NOT NULL,
                failure_reason TEXT NOT NULL,
                status TEXT NOT NULL DEFAULT 'pending',

                -- Lock fields - THE CORE PROBLEM
                locked_at TEXT,
                locked_by TEXT,
                lock_timeout_at TEXT,

                -- Claim Check Pattern: store full claim data once, retrieve by orderId
                -- This keeps workflow history small (just orderId passed to activities)
                claim_data_json TEXT,

                -- Processing tracking
                validation_results TEXT,
                processed_at TEXT,
                created_at TEXT NOT NULL DEFAULT (datetime('now')),
                updated_at TEXT NOT NULL DEFAULT (datetime('now'))
            );

            -- Failed claims queue (for batch scheduler to pick up)
            CREATE TABLE IF NOT EXISTS failed_claims (
                order_id TEXT PRIMARY KEY,
                reason TEXT NOT NULL,
                processed INTEGER DEFAULT 0,
                created_at TEXT NOT NULL DEFAULT (datetime('now'))
            );

            -- Index for finding unlocked/timed-out orders
            CREATE INDEX IF NOT EXISTS idx_orders_lock ON orders(locked_at, lock_timeout_at);
            CREATE INDEX IF NOT EXISTS idx_orders_status ON orders(status);
            CREATE INDEX IF NOT EXISTS idx_failed_claims_processed ON failed_claims(processed);
        ";

        await command.ExecuteNonQueryAsync();
    }
}
