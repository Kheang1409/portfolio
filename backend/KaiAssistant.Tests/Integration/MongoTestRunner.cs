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

        return replSet
            ? MongoDbRunner.Start(dataDirectory: root, binariesSearchDirectory: binariesSearchDirectory, singleNodeReplSet: true)
            : MongoDbRunner.Start(dataDirectory: root, binariesSearchDirectory: binariesSearchDirectory);
    }
}
