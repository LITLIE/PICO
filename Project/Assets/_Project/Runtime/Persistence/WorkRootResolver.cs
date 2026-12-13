using System;
using System.IO;

namespace Jiangnan.Persistence
{
    public static class WorkRootResolver
    {
        public static string GetPackageLocalRoot(string applicationDataPath)
        {
            if (string.IsNullOrWhiteSpace(applicationDataPath))
                throw new ArgumentException("A Unity application data path is required.", nameof(applicationDataPath));
            string dataDirectory = Path.GetFullPath(applicationDataPath);
            string packageDirectory = Path.GetDirectoryName(dataDirectory);
            if (string.IsNullOrEmpty(packageDirectory))
                throw new ArgumentException("The Unity application data path must be inside a package directory.", nameof(applicationDataPath));
            return Path.GetFullPath(Path.Combine(packageDirectory, "UserData", "Works"));
        }

        public static string Resolve(string fallbackRoot, string configuredRoot)
        {
            string selectedRoot = string.IsNullOrWhiteSpace(configuredRoot) ? fallbackRoot : configuredRoot.Trim();
            if (string.IsNullOrWhiteSpace(selectedRoot))
                throw new ArgumentException("A work data root is required.", nameof(fallbackRoot));
            if (!Path.IsPathFullyQualified(selectedRoot))
                throw new ArgumentException("The work data root must be a fully qualified path.", nameof(configuredRoot));
            return Path.GetFullPath(selectedRoot);
        }
    }
}
