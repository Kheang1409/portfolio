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
        // runners (and some dev machines) the package may not include a usable mongod.
        // Fall back to a system-installed mongod (e.g. /usr/bin/mongod from apt).
        var packageRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".nuget", "packages", "mongo2go", "4.0.0", "tools");

        string? binariesSearchDirectory = null;
        foreach (var dir in new[] { packageRoot, "/usr/bin", "/usr/local/bin" })
        {
            if (Directory.Exists(dir) && File.Exists(Path.Combine(dir, "mongod")))
            {
                binariesSearchDirectory = dir;
                break;
            }
        }

        binariesSearchDirectory ??= packageRoot;

        return replSet
            ? MongoDbRunner.Start(dataDirectory: root, binariesSearchDirectory: binariesSearchDirectory, singleNodeReplSet: true)
            : MongoDbRunner.Start(dataDirectory: root, binariesSearchDirectory: binariesSearchDirectory);
    }
}
