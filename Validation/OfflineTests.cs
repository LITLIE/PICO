using System.Collections.Generic;

namespace Jiangnan.Validation
{
    public static class OfflineTests
    {
        public static List<string> RunAll()
        {
            List<string> passed = new List<string>();
            passed.AddRange(EditorMenuTests.RunAll());
            passed.AddRange(EditorAssetLibraryTests.RunAll());
            passed.AddRange(StaticModelTests.RunAll());
            passed.AddRange(GardenSpaceMapperTests.RunAll());
            passed.AddRange(ThroughWindowChallengeTests.RunAll());
            passed.AddRange(JiangnanCourtyardTemplateTests.RunAll());
            passed.AddRange(FrameCodecTests.RunAll());
            passed.AddRange(AuthorityTests.RunAll());
            passed.AddRange(VisitorSafetyTests.RunAll());
            passed.AddRange(RejectedEditLeaseTests.RunAll());
            passed.AddRange(RoomCoordinatorTests.RunAll());
            passed.AddRange(TcpTransportTests.RunAll());
            passed.AddRange(RoomUndoLedgerTests.RunAll());
            passed.AddRange(WorkStoreTests.RunAll());
            passed.AddRange(WorldMapTests.RunAll());
            passed.AddRange(StreetPlanTests.RunAll());
            passed.AddRange(WorkshopTests.RunAll());
            passed.AddRange(WorkRootResolverTests.RunAll());
            return passed;
        }
    }
}
