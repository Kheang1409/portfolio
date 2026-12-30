using System;

namespace KaiAssistant.Tests.Integration;

internal static class MongoTestRunner
{
    public static IMongoTestRunner Start(bool replSet = false)
    {
        // CI / test environment: use the configured MongoDB test URI
        // (e.g. MongoDB Atlas). Set MONGODB_TEST_URI or ConnectionStrings__MongoDb.
        var externalUri = Environment.GetEnvironmentVariable("MONGODB_TEST_URI")
            ?? Environment.GetEnvironmentVariable("ConnectionStrings__MongoDb");

        if (!string.IsNullOrEmpty(externalUri))
        {
            var mode = replSet ? " (replica set)" : "";
            Console.WriteLine($"[MongoTestRunner] Using external MongoDB{mode}: {MaskUri(externalUri)}");
            return new ExternalMongoRunner(externalUri);
        }

        // No test database configured. Fail fast with a clear message instead of
        // hanging for 30s per test trying to start a local mongod that isn't there.
        throw new InvalidOperationException(
            "No MongoDB test URI configured. Set the MONGODB_TEST_URI or " +
            "ConnectionStrings__MongoDb environment variable to point to a test " +
            "MongoDB instance (e.g. MongoDB Atlas). Without a test database, " +
            "MongoDB-dependent integration tests cannot run.");
    }

    // Mask credentials in log output (keep scheme, host, port, database).
    private static string MaskUri(string uri)
    {
        // Avoid logging credentials; return a sanitized placeholder.
        try
        {
            var at = uri.IndexOf('@');
            if (at > 0 && uri.Contains("://"))
            {
                var schemeHost = uri.Substring(0, uri.IndexOf("://") + 3);
                var afterAt = uri.Substring(at + 1);
                return $"{schemeHost}***:***@{afterAt}";
            }
        }
        catch { /* best-effort masking */ }
        return "<redacted>";
    }

    internal interface IMongoTestRunner : IDisposable
    {
        string ConnectionString { get; }
    }

    private sealed class ExternalMongoRunner : IMongoTestRunner
    {
        private readonly string _connectionString;
        public ExternalMongoRunner(string connectionString) => _connectionString = connectionString;
        public string ConnectionString => _connectionString;
        public void Dispose() { /* no-op for external MongoDB service */ }
    }
}