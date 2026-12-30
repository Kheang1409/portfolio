using System;

namespace KaiAssistant.Tests.Integration;

internal static class MongoTestRunner
{
    public static IMongoTestRunner? Start(bool replSet = false)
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

        // No test database configured. Return null so callers can skip
        // gracefully instead of failing with a 30s connection timeout.
        // Set MONGODB_TEST_URI or ConnectionStrings__MongoDb (e.g. a MongoDB Atlas
        // connection string) to run these tests in CI or locally.
        return null;
    }

    // Mask credentials in log output (keep scheme, host, port, database).
    private static string MaskUri(string uri)
    {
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
