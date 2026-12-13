using System;
using System.Collections.Generic;
using System.IO;
using Jiangnan.Persistence;

namespace Jiangnan.Validation
{
    public static class WorkRootResolverTests
    {
        public static List<string> RunAll()
        {
            List<string> passed = new List<string>();
            Run(passed, "WorkRootResolver.PackageDefaultStaysBesidePlayer", PackageDefaultStaysBesidePlayer);
            Run(passed, "WorkRootResolver.EmptyOverrideKeepsFallback", EmptyOverrideKeepsFallback);
            Run(passed, "WorkRootResolver.AbsoluteOverrideSelectsWorkspaceSlot", AbsoluteOverrideSelectsWorkspaceSlot);
            Run(passed, "WorkRootResolver.RelativeOverrideIsRejected", RelativeOverrideIsRejected);
            return passed;
        }

        private static void PackageDefaultStaysBesidePlayer()
        {
            string resolved = WorkRootResolver.GetPackageLocalRoot(
                @"D:\VR_PICO\.agent_tmp\fresh-package\Jiangnan_Data");
            string expected = Path.GetFullPath(
                @"D:\VR_PICO\.agent_tmp\fresh-package\UserData\Works");
            Require(string.Equals(resolved, expected, StringComparison.OrdinalIgnoreCase),
                "A packaged Windows Player must keep its default work root beside that extracted package.");
        }

        private static void EmptyOverrideKeepsFallback()
        {
            string fallback = @"D:\VR_PICO\.agent_tmp\fresh-package\UserData\Works";
            string resolved = WorkRootResolver.Resolve(fallback, "  ");
            Require(string.Equals(resolved, Path.GetFullPath(fallback), StringComparison.OrdinalIgnoreCase),
                "An absent process override must preserve the package-local default.");
        }

        private static void AbsoluteOverrideSelectsWorkspaceSlot()
        {
            string fallback = @"D:\VR_PICO\.agent_tmp\fresh-package\UserData\Works";
            string configured = @"D:\VR_PICO\UserData\Works";
            string resolved = WorkRootResolver.Resolve(fallback, "  " + configured + "  ");
            Require(string.Equals(resolved, Path.GetFullPath(configured), StringComparison.OrdinalIgnoreCase),
                "An explicit absolute process override must select the existing compatible workspace slot.");
        }

        private static void RelativeOverrideIsRejected()
        {
            bool rejected = false;
            try { WorkRootResolver.Resolve(@"D:\VR_PICO\UserData\Works", @"UserData\Works"); }
            catch (ArgumentException) { rejected = true; }
            Require(rejected, "A relative override must not silently resolve against an unpredictable working directory.");
        }

        private static void Run(List<string> passed, string name, Action test)
        {
            test();
            passed.Add(name);
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
