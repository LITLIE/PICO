# M2 independent source preparation contract

M0 is still open. M1–M6 are not passed. The following pure C# work is independent preparation permitted while the Unity launch request is pending. It is not a replacement for PC/PICO runtime, Unity import/build, or any device test.

- Namespace `Jiangnan.Domain` contains the public DTOs already written under `Project/Assets/_Project/Runtime/Domain`.
- `SpaceAuthority` will take `AssetCatalog catalog, SpaceRules rules, IMonotonicClock clock, string sessionId` in its constructor.
- Public `Snapshot()` returns a deep clone of the current `SpaceDocument`.
- `Apply(EditCommand)` returns a `CommandResult`; create/set/delete are the only currently prepared commands. This is not the M3 undo/editor implementation.
- `AcquireEdit(sessionId, documentEpoch, clientId, entityId)`, `RenewEdit(...)`, `ReleaseEdit(...)` return `LeaseResult`. `Disconnect(clientId)` clears that client's leases. All context-bearing operations validate the current session and epoch.
- `ReplaceDocument(SpaceDocument)` validates the full input first, issues a fresh epoch, resets revision to zero and entity versions to one, clears leases/results/used IDs. It must not adopt mutable input references. Invalid documents leave current state unchanged.
- The authority uses a five-second monotonic lease, requires it for set/delete, versions formal changes, and retains per-client commandId outcomes within an epoch. Replays with the same payload return the same outcome without another mutation; reuse with a changed payload is rejected. There is a finite per-epoch command budget with clear rejection rather than silent dedup eviction.
- JSON serialization belongs to the later Unity main-thread adapter; do not add third-party JSON dependencies now.
- Namespace `Jiangnan.Networking` uses the existing DTOs only where needed. Its `MessageFrameCodec.ReadMessage(Stream)` returns a strict UTF-8 string or null for a clean disconnect before the next header. `WriteMessage(Stream, string)` writes an unsigned 4-byte big-endian byte length followed by strict UTF-8 bytes; allowed body length 1–1,048,576 bytes. Partial header/body disconnects and malformed length/UTF-8 raise an exception. This pure codec performs no file, socket, or Unity operation itself.
- Test source will live under `Validation/` outside Assets to avoid introducing an unverified Unity test package. A public static `Jiangnan.Validation.OfflineTests.RunAll()` returns a list of strings, each identifying an actually run check; any failure throws. It must use only in-memory streams and the pure data classes, with no files, sockets, UI, or Unity APIs. Later a controlled in-process compiler may run it if its side effects are confined to the workspace; that would only prove offline C# behavior, not Unity/PICO compatibility.
- All code may only be written under `D:\VR_PICO`. Do not launch Unity, compilers, players, ADB, or external installs from a subtask.
