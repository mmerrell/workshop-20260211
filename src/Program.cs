using Microsoft.Extensions.Logging;
using Temporalio.Client;
using Temporalio.Worker;
using Temporalio.Converters;

using PharmacyWorkflow;

string GetEnvVarWithDefault(string envName, string defaultValue)
{
    string? value = Environment.GetEnvironmentVariable(envName);
    if (string.IsNullOrEmpty(value))
    {
        return defaultValue;
    }
    return value;
}

var address = GetEnvVarWithDefault("TEMPORAL_ADDRESS", "127.0.0.1:7233");
var temporalNamespace = GetEnvVarWithDefault("TEMPORAL_NAMESPACE", "default");
var tlsCertPath = GetEnvVarWithDefault("TEMPORAL_CERT_PATH", "");
var tlsKeyPath = GetEnvVarWithDefault("TEMPORAL_KEY_PATH", "");
var taskQueue = GetEnvVarWithDefault("TEMPORAL_PHARMACY_TASKQUEUE", "PharmacyFulfillment");
var encryptPayloads = GetEnvVarWithDefault("ENCRYPT_PAYLOADS", "")
    .Equals("true", StringComparison.CurrentCultureIgnoreCase);
var key = GetEnvVarWithDefault("TEMPORAL_API_KEY", "");
var apiKey = key.Equals("") ? null : key;
var rpcMetadata = new Dictionary<string, string>();

TlsOptions? tls = null;
if (apiKey != null)
{
    rpcMetadata.Add("temporal-namespace", temporalNamespace);
    tls = new();
    var printableApiKey = apiKey.Substring(0, 4) + "..." + apiKey.Substring(apiKey.Length - 4);
    Console.WriteLine($"Using API Key: {printableApiKey}");
    Console.WriteLine($"metadata {rpcMetadata}");
}
else if (!string.IsNullOrEmpty(tlsCertPath) && !string.IsNullOrEmpty(tlsKeyPath))
{
    Console.WriteLine("Setting TLS");
    tls = new()
    {
        ClientCert = await File.ReadAllBytesAsync(tlsCertPath),
        ClientPrivateKey = await File.ReadAllBytesAsync(tlsKeyPath),
    };
}
else if (!address.Equals("localhost:7233") && !address.Equals("127.0.0.1:7233"))
{
    Console.WriteLine($"Missing API key or mTLS cert for non local Temporal Address {address}");
    throw new ArgumentException("You must specify either an API KEY or mTLS certificate");
}

var dataConverter = DataConverter.Default;
if (encryptPayloads)
{
    Console.WriteLine("Encrypting payloads");
    dataConverter = DataConverter.Default with { PayloadCodec = new EncryptionCodec() };
}

Console.WriteLine($"Address is {address}");
Console.WriteLine($"Task queue is {taskQueue}");

var client = await TemporalClient.ConnectAsync(
    new(address)
    {
        Namespace = temporalNamespace,
        Tls = tls,
        ApiKey = apiKey,
        RpcMetadata = rpcMetadata,
        LoggerFactory = LoggerFactory.Create(builder =>
            builder
                .AddSimpleConsole(options => options.TimestampFormat = "[HH:mm:ss] ")
                .SetMinimumLevel(LogLevel.Information)),
        DataConverter = dataConverter,
    });

using var tokenSource = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    tokenSource.Cancel();
    eventArgs.Cancel = true;
};

var activities = new PharmacyFulfillmentActivities();

using var worker = new TemporalWorker(
    client,
    new TemporalWorkerOptions(taskQueue)
        .AddAllActivities(activities)
        .AddWorkflow<PharmacyFulfillmentWorkflow>()
        .AddWorkflow<PharmacyFulfillmentWorkflowScenarios>());

// Run worker until cancelled
Console.WriteLine("Running Pharmacy Fulfillment worker...");
try
{
    await worker.ExecuteAsync(tokenSource.Token);
}
catch (OperationCanceledException)
{
    Console.WriteLine("Worker cancelled");
}
