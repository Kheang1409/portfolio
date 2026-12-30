using Mongo2Go;
using System;
using System.IO;

namespace KaiAssistant.Tests.Integration;

internal static class MongoTestRunner
{
    public static MongoDbRunner Start(bool replSet = false)
    {
        var root = Path.Combine(Path.GetTempPath(), "KaiAssistant.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        // Mongo2Go ships mongod binaries in its NuGet package tools folder, but on CI
        // runners (and some dev machines) the bundled mongod may not be usable.
        // Prefer a system-installed mongod (e.g. /usr/local/bin/mongod installed by CI),
        // then fall back to the NuGet-bundled binary.
        var packageRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".nuget", "packages", "mongo2go", "4.0.0", "tools");

        string? binariesSearchDirectory = null;
        foreach (var dir in new[] { "/usr/local/bin", "/usr/bin", packageRoot })
        {
            if (Directory.Exists(dir) && File.Exists(Path.Combine(dir, "mongod")))
            {
                binariesSearchDirectory = dir;
                break;
            }
        }

        if (binariesSearchDirectory == null)
        {
            throw new InvalidOperationException(
                $"No mongod binary found. Searched /usr/local/bin, /usr/bin, and {packageRoot}. " +
                "Install mongod or ensure the Mongo2Go NuGet package includes a usable binary.");
        }

        // Log which mongod binary is being used so CI failures are diagnosable.
        Console.WriteLine($"[MongoTestRunner] Using mongod binary from: {binariesSearchDirectory}");

        // Point mongod's stderr/stdout to a log file inside the data directory so that
        // startup failures (e.g. glibc incompatibility, permission errors) are captured
        // and available in the test artifacts instead of disappearing silently.
        var mongodLogPath = Path.Combine(root, "mongod.log");
        var additionalArgs = $"--logpath \"{mongodLogPath}\"";

        try
        {
            return replSet
                ? MongoDbRunner.Start(dataDirectory: root, binariesSearchDirectory: binariesSearchDirectory, singleNodeReplSet: true, additionalMongodArguments: additionalArgs)
                : MongoDbRunner.Start(dataDirectory: root, binariesSearchDirectory: binariesSearchDirectory, additionalMongodArguments: additionalArgs);
        }
        catch (Exception ex)
        {
            var logTail = "";
            try
            {
                if (File.Exists(mongodLogPath))
                {
                    var lines = File.ReadAllLines(mongodLogPath);
                    var start = Math.Max(0, lines.Length - 10);
                    logTail = string.Join(Environment.NewLine, lines, start, lines.Length - start);
                }
            }
            catch { /* best-effort log read */ }

            throw new InvalidOperationException(
                $"Mongo2Go failed to start mongod from {binariesSearchDirectory}. " +
                $"Ensure mongod is installed and compatible with the runner OS. " +
                $"Last lines of mongod log:{Environment.NewLine}{logTail}", ex);
        }
    }
}
