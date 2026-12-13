# Decisions

## D-050 — Default Windows Player work data to its own package directory

- The packaged Windows Player resolves its default work root to `UserData/Works` beside `Jiangnan.exe`, so independent extracted packages do not share the developer's formal slot. Unity Editor keeps the existing `D:\VR_PICO\UserData\Works` path; Android continues using its private persistent data directory.
- The controlled workspace launcher clears any inherited `JIANGNAN_WORK_ROOT` and sets it only when the user explicitly passes a fully qualified path inside `D:\VR_PICO`. This is process-scoped; no global environment setting is changed.
- A fresh-package two-process save/exit/load smoke passed against the actual Unity Player GUID `5626b28815da4507b680c483f3fb7cf0`: both processes exited 0, loaded the same 26-entity document, and left the formal work slot unchanged. Evidence: `TestEvidence/WindowsWorkRootSmoke/20261213T060347840Z/Acceptance.json`. This accepts the Windows package-local storage behavior; visible GUI, PICO and actual LAN acceptance remain separate. Existing frozen v10 artifacts are unchanged.
- The Android v11 candidate was subsequently built from the same extracted source ZIP. Both platforms' 164 Unity input hashes match the archive. The v11 APK was `install -r` updated to the serial-pinned device with firstInstallTime preserved; version/hash were checked and the app was not launched. Full binding: `TestEvidence/V11-Source-Build-Binding-20261213.json`.
- Every future visible Windows launch must use the controlled launcher with an explicit workspace log. The direct launch at 2026-12-13T06:07:24Z updated the default external LocalLow Player.log and encountered a firewall prompt; the incident is recorded without external cleanup or security-setting changes.

## D-051 — Bind v11 to frozen source and current PICO install

- Source ZIP SHA-256 `1FF8CF6F065A665ECABAD15F525ABF7B373C8D2A87398BB9B00FB0F80B1D5802`, Android versionCode 11 APK SHA-256 `A394440A7CE84E29D1B8D4826524909F148627D2CA57925E20BFDDB874F41400`, and Windows ZIP SHA-256 `68B7EF225FC3C29BF3404B095D6B4BA5EFD4E5FD4BB261CD760D3807E8DCE36F` are bound in a single nonfinal checkpoint.
- The Android build has exit 0, an accepted full-log validation and BuildPipeline success; its report records 0 compiler errors, exceptions and validation errors. The Windows build and fresh-directory scripted roles pass. Source inputs match the same frozen ZIP; available tool and dependency caches were reused.
- The device is A8110 / OS fingerprint `Pico/Phoenix/PICOA8110:10/5.9.2/smartcm.1709320744:user/dev-keys`. v11 installed APK hash matches, preserved firstInstallTime and was not launched. No physical XR or movement acceptance is inferred. v7 remains historical because its mixed incremental diagnostics lack a source-input manifest.
- `aapt` verified the package name/versionCode and `apksigner` verified APK Signature Scheme v2. The 40-row v11 matrix binds every case to exact artifact hashes and records only Windows package-local storage isolation as PASS (`V1-Acceptance-v11.csv`, SHA-256 `9CCD2209AD8E656C5983D387A38049C3EE88538933D6BAD5A89ED0F94797F30A`).
- v11 stays NONFINAL pending wearable PICO checks, real LAN, physical comfort/performance, human-visible Windows startup, and the 50m gate.

## D-047 — v10 Windows 可见检查补充为候选级证据

- v10 Windows ZIP SHA-256、Windows Build GUID 与 142 个清单文件匹配均写入 TestEvidence/Windows-v10-Visible-Acceptance-20261213.json。该新目录可见启动满足候选级 T01；本次未出现 Windows 网络访问提示，但 v9 旧提示的原因仍未知。
- 可见任务序列为 9/9 → 6/9（主要景石遮挡）→ 调整后 8/9（门槛 7）→ 重置。Windows 本地撤销与保存/加载可见操作分别补充 T16/T18/T21，但这些用例仍未满足跨作者、PICO 或完整退出重启范围。
- 保存/加载曾影响共享作品槽，现已用原始备份恢复并核对 manifest/scene 散列；本次生成的 scene.previous.json 已移入回收站。候选归档未修改。
- 这次检查没有运行 PICO 控制、实际 Wi-Fi LAN、WIM、碰撞、舒适性或帧时验收；候选继续 NONFINAL，50m 模板仍等 12m 头显门槛。


## D-048 — 12m traversal source frame audit; physical gate unchanged

- Reviewed `PicoGardenRoomView.EnterFullScale()`, `XrGardenMotor` and `GardenTraversal`: full-scale mode places the XR Origin in the meter frame, places the garden root at world zero with identity rotation and unit scale, then builds committed traversal proxies under that root. Horizontal joystick movement changes only the XR Origin; the camera's local tracked pose and unit scale remain the tracking frame. The source coordinate mapping is internally consistent for the current 12m template.
- The five reviewed files in the working Project match the frozen v10 source extraction byte-for-byte. Hashes and scope are in `Documents/TestEvidence/LocomotionSourceFrameAudit-20261213.json`. This is source inspection, not proof of headset input, collision, comfort or performance. The 50m template remains gated on actual 12m PICO acceptance.
- Added a capture-only 600-second headset session handoff to `Documents/Pico4Acceptance.md`; it requires the operator to wear the device and confirm v10 is running before observation begins. No device process was launched in this review.
## D-044 — Bind v10 to the archived source; keep physical acceptance open

- Both v10 platform build reports point to `D:\VR_PICO\.agent_tmp\source-export\20261212T180138180Z\Extracted\Project`. All 162 Unity source inputs match the frozen source ZIP, and the Android/Windows input hashes match each other. Package manifest and Android ProjectSettings hashes also match the archive. Evidence: `TestEvidence/V10-Source-Build-Binding-20261213.json`.
- Android build log has 0 compiler errors and a successful BuildPipeline result; Windows build log has 0 compiler errors and a successful BuildPipeline result. v10 APK (`672FF2…C8AE39`), Windows ZIP (`D885CD…B626049`) and source ZIP (`498B48…84E899`) are packaged together in `Garden-v10-NONFINAL-20261213T003720139Z`. Rebuild was on this machine with existing caches, not a cache-free or bit-identical reproduction claim.
- v7 `Build-v7.log` shows two `VisitorSafety` CS0103 errors from an incremental Csc attempt, followed by a Tundra retry and a Player success marker. No v7 build input manifest binds that APK to a frozen source snapshot. Keep v7 historical; do not use it as the reproducible release base or infer that it is invalid solely from the first failed attempt.
- PICO v10 update from v9 preserved app data and the device `base.apk` SHA matches. A 20-second process sample was stable but had 0 application telemetry samples and no human input. This proves package deployment only; XR, control, comfort, and performance acceptance remain open.
- Keep the v10 package nonfinal. The 50m template remains gated on passing 12m physical locomotion and performance tests; no V1 acceptance or goal completion is inferred.


## D-045 — v10 wake sample reached Unity startup, then paused without garden telemetry

- The audited v10 package was already installed; `CaptureExisting -RelaunchExisting -WakeForRuntimeTest -ObserveSeconds 30` performed two KEYCODE_WAKEUP events and one app force-stop/relaunch. It did not install/update the APK, clear app data, change firmware/settings, or synthesize controller/UI input. Device APK stayed versionCode 10 with SHA-256 `672FF2A0F80B7ADE196339A9AE982EF47933CEE61B6A68D9D79DD2D4B5C8AE39`.
- The start-of-window power snapshot was Awake/ON. PID-bound logs show OpenXR runtime load and instance creation, then `subsystem_registration`, `after_assemblies_loaded`, and `before_splash_screen` (`sceneCount=1`). The session briefly reached FOCUSED, then emitted pause and FOCUSED→VISIBLE. No `before_scene_load`/`after_scene_load`, garden callback, or acceptance sample was recorded; the final Activity dump again reports sleeping/STOPPED. Evidence: `TestEvidence/PhysicalPicoGarden-v10-20261213T005325437Z.json` and `TestEvidence/V10-Physical-Wake-Interpretation-20261213.md` (interpretation SHA-256 `C6277C569B170574D6EC55C40810A86EC05D0CF78FEB1874FAAEF68C4704A43E`).
- This proves startup instrumentation and a brief OpenXR session-state sequence on the exact APK; it does not prove rendered headset imagery, tracking, garden controls, comfort, or performance, and does not diagnose failure. Stop unattended wake/relaunch cycles; next XR acceptance needs a person wearing the headset.

## D-046 — Do not attribute the Windows prompt to automatic room hosting

- The saved v9 screenshot shows the room UI in `Offline graybox` state under a Windows network-access prompt. Its SHA-256 is `DCB5E6EFFC14C606ED99A3201BADBD239AF6915BA47E365AC289EC93909E097A`.
- The M2 production scene contains `RoomGrayboxView` and `GrayboxRoomAdapter`, not `RoomPlayerSmokeTest`. `GrayboxRoomAdapter.Awake()` starts offline; `RoomGrayboxView.Start()` runs smoke coroutines only when explicit command-line smoke flags are present. The production TCP listener is created only by the explicit `主持` button and binds `IPAddress.Any` for LAN hosting. These source files and the M2 scene hash-match the v10 Windows build input manifest.
- The cause of the saved prompt remains unknown; it is not evidence that normal v10 startup automatically hosts or that its visible startup passed. No dialog interaction, firewall change, or product-code change was made. Keep visible Windows GUI and real LAN status open; handle any OS security prompt manually.
- Interpretation: `TestEvidence/Windows-NetworkPrompt-Interpretation-20261213.md`, SHA-256 `FE8FBD515878EC61DD31D92893F2B9A2CCD8D1A7BCC0A4ECD50BE914537D0244`.

## D-043 — Keep v9 NONFINAL until physical acceptance

- New source ZIP `18535283BDDDB265D7B18D7340C19AF77516A974F9EA5FC79B772C0EF72BA50D` was extracted and built into both platforms with existing inventoried caches; 160 Unity input hashes and 163 synthetic inputs match. Separate GUID/hash per platform. This is current-machine archive rebuilding, not bit-identical or arbitrary clean-machine reproducibility.
- v9 real install/update/hash is established; active-headset controls/optics/comfort/performance, offline flow, real LAN and 50m gate remain. Keep Goal active and candidate NONFINAL. Do not substitute startup logs or scripted desktop checks for physical tests.
- Stop Windows visible automation at its OS network access security request under the computer-use mandatory rule; leave human handling explicit without changing firewall.


## D-042 — Keep the physical gate explicit while completing independent art and guide work

- v8 update is installed and hash-bound on A8110/5.9.2. Its initial sample occurred asleep; one bounded wake produced OpenXR FOCUSED then paused, no app telemetry or human operation. Preserve raw events; neither process survival nor a startup PxrMetric line is a performance pass. No new white-circle diagnosis is inferred from an unattended headset.
- Independent source work refines the old 12m assets and adds three safe observation points plus explainable occlusion-adjust-recheck-reset flow. These changes are v9, not already installed v8; fresh archive builds and real-device revalidation are required.
- Keep the existing template ID/version and schema. Six procedural material families remain one shared opaque shader, no reflection/fluid/transparent-vegetation stack. The material detail uses authored coordinates and disables high frequency at miniature scale. Preserve AI provenance and meter-space collision/occlusion separation.
- Do not implement/open the requested 50m template until the user-required 12m physical locomotion and performance gate passes. This is a deferred requirement, not a cancellation or replacement with 18m.


## D-040 — Bind the upgraded device and reject v7 as a reproducible base

- Fresh read-only inventory binds A8110 / 5.9.2 / smartcm.1709320744 to installed versionCode 7 and the exact workspace v7 SHA-256. Prior 5.2.8 evidence remains historical. User-observed successful running is preserved; no controller/comfort/LAN pass is inferred.
- v7 built from the main Project, initially omitted VisitorSafety.cs from its Player compiler list, then regenerated and successfully compiled. Preserve the mixed log and APK; require an archive-bound clean build without unexplained compiler diagnostics for the new release candidate.

## D-041 — Keep traversal separate from editing, selection and visibility

- Shared meter-space traversal proxies feed visitor authority protection and the Unity walking capsule. Use pavilion posts/open interior, conservative moon corridor, solid plants/rocks/water and independent courtyard boundaries. Selection boxes and challenge occluders remain separate.
- Continuous movement translates only the unit-scale XR Origin. Clamp long frame deltas, use capsule sweep plus <=2cm safety substeps, slide along obstacles, suppress movement in menus/miniature, require stick release after interruptions, and send existing observer poses without edit revisions. Right stick now owns 30-degree snap turn; left stick owns planar movement.
- Application handshake m6-walk-1 prevents mixing the changed safety rules with old binaries. 50m is the user-selected next independent template size; implementation waits for the explicit 12m physical locomotion/performance gate. No original feature is removed.

## D-037 — Treat the user-confirmed OS upgrade as a runtime baseline, not as a completed acceptance gate

- On 2026-12-12 the user reported that the installed software runs after upgrading the headset system to 5.9.0 or higher and that the former white-circle loading issue is resolved.
- Accept this as the current user-observed baseline for planning. Do not rewrite the earlier 5.2.8 diagnostic evidence or infer stereo, controller, LAN, WIM or performance acceptance from the report alone. Capture the exact current OS build and installed APK hash before the next release decision.

## D-038 — Add locomotion as an opt-in 1:1 feature before enlarging the map

- Implement continuous movement only on the 1:1 XR Origin, with the existing teleport and snap-turn paths retained as fallbacks. Do not scale the tracking camera, move the miniature root, or encode locomotion as edit commands.
- Validate collision, standing volume, water/wall rejection, boundary handling, menu reachability and disconnect/reconnect behavior on the existing 12m template before introducing an 18m template.

## D-039 — Require a clean source rebuild before treating v7 as the next release base

- The v7 Android log has both the PXR settings registration marker and a later Unity success marker, but also records `VisitorSafety` CS0103 diagnostics in `SpaceAuthority.cs`.
- Preserve the APK and evidence. Rebuild from a clean source snapshot and require zero unexplained compiler diagnostics; do not use the success marker alone to promote v7.

## D-024 — Bake inspectable garden geometry in one shared Unity project

- Generated walls, portals, roofs, plants, stone and water now use Unity procedural model source and a common baked vertex-pigment shader, rather than a third-party garden pack. The official OFL-licensed Noto font is an independent UI asset. Document AI assistance without claiming personal manual authorship or course approval.
- Each registered model uses a shared baked submesh and uses separate edit/standing proxies. Desktop audit verified 17 meshes, a 163,440-triangle asset-only bound at the 60-object cap, and 9 reference rays clearing the moon opening; this is not hardware timing or mesh-level traversal evidence.
- In shared editing, a challenge request is correlated and checked by the PC authority at an exact commit version; the player carries only its own observation pose. The game returns geometry guidance privately without advancing revision. Offline use uses the same policy. Version `m5-editor-3` / catalog `asset-library-3` rejects mixed older checkpoints.

## D-025 — Distribute matching nonfinal artifacts, do not promote the device gate

- Source export, two rebuilds, Windows fresh extraction, GUI observation, staged/synthetic tests, software-emulator startup and physical acceptance are independently labeled. Release `Garden-NONFINAL-20261210T033320506Z` binds the Windows/Android project inputs and their own GUIDs and hashes, with the same-source synthetic Player's separate GUID. Continue at real PICO 4 integration when the device is available; no simulator result turns a physical test into a pass.

## D-026 — Record Android Guest collaboration as protocol-only evidence

- The later supplemental checkpoint `Garden-NONFINAL-20261210T062804009Z` preserves the unchanged Windows ZIP, v6 ARM64 garden APK and source ZIP while adding exact v6 emulator evidence and a separate x86_64 Android diagnostic APK/build report/log.
- The actual Windows checkpoint Player and diagnostic Guest passed 20 commits in each direction, reached revision 40, froze committed state during disconnection, and restored an exactly matching snapshot after rejoin. Transport was ADB reverse to Windows loopback; this does not promote physical PICO 4, the ARM64 garden APK's XR collaboration, or Wi-Fi LAN acceptance.
- Keep physical-device rows unexecuted until a PICO 4 and its actual OS/controller configuration are available.

## D-027 — Keep connection-edge cases partial until the product UI is observed

- The latest source-only validation passed protocol/application/catalog/template/session mismatch rejection and transport tests for conflicting ports and invalid or stopped endpoints.
- At that checkpoint, T25 was `PARTIAL_LOGIC_ONLY` and T26 `PARTIAL_LOGIC_AND_TRANSPORT_ONLY`; D-028 supersedes T25's current evidence level. Live product messaging, cancel/retry/offline workflow and actual PICO network behavior remain unverified.

## D-028 — Use exact Windows Player handshake evidence without promoting LAN acceptance

- The selected `fc72e2e0fb5a4cf1a26dfeabf8cd54e8` Windows checkpoint now has a verified six-case raw TCP rejection run and a second loopback Host/Client run with 20 commits each, revision 40 and exact snapshot equality.
- Keep T25 `PARTIAL_WINDOWS_LOOPBACK_REJECTION` because the test uses a same-PC raw socket and two Windows processes; it does not verify PICO compatibility, the XR connection UI or Wi-Fi LAN.
- The successful runner retains its run-specific workspace temporary directory. No deletion is attempted after the execution policy rejected the earlier cleanup command.

## D-029 — Fix and revalidate mirrored Garden world-space text

- The official v6 Garden APK received one software-emulator controller-right Test Server tap and the Guest screenshot changed from menu page 1/3 to 2/3. This proves that specific page transition in that simulator, not general XR input behavior.
- The screenshot reveals horizontally mirrored world-space text and overlapping page/status labels. Preserve the findings; fix the presentation source and add a geometric/text-bound regression before building a new APK. Re-observe through the same official APK input probe and compare Guest images; a non-pink renderer or a transform test alone is insufficient.
- Keep physical PICO 4 text readability, optical quality, comfort and real-controller use unverified.

## D-030 — Join supported templates into the host's committed work

- Keep exact wire/app/catalog validation and reject unsupported template versions. The active local template need not equal the hosted one when both are built into the same product; a stock graybox Guest receives the PC's authoritative courtyard via Welcome without replacing the PC work.
- The post-v6 source change passes the core regression for this flow. Existing binaries are unchanged; actual product networking must be retested after a legitimate Unity rebuild.

## D-031 — Distinguish PnP presence from an accessible USB ADB transport

- On 2026-12-11, Windows PnP listed the PICO 4 Enterprise/ADB interface, but a newly owned Unity ADB server on port 5039 enumerated only MuMu's `emulator-5556`; USB transport selection returned `no devices found`. Preserve the prior authenticated A8110/5.2.8 inventory as the latest valid OS evidence, and do not describe this failed enumeration as device disconnection.
- This transport finding was superseded by authenticated USB queries through the existing port-5037 service. A separate CleanProbe and, after the user's installation request, the nonfinal Garden v6 candidate were subsequently installed under serial-pinned guards. Do not treat the old isolated-port failure as current unavailability or as permission to upgrade firmware.
- The read-only helper binds each shell request to the serial from the USB-only selector, preventing an unrelated MuMu emulator in the same ADB listing from being selected as the physical target.

## D-032 — Treat the physical white spinner as XR initialization unresolved

- On PICO 4 Enterprise A8110 / OS 5.2.8, CleanProbe Activity stayed foreground and emitted Unity telemetry, while 13 decoded samples reported no running XR display/input providers, stereo, or head/hand tracking. The samples have gaps; do not describe them as a continuous 15- or 62-second trace.
- `com.pico.xr.openxr_runtime` 2.1.6 and the APK's Unity Integration 3.4.0 label are distinct components with independent version schemes. Their version numbers alone do not establish a mismatch. Existing app-PID logs do not identify a specific OpenXR initialization error.
- A historical `PXR_BuildProcessor.OnPreprocessBuild` null reference is traced to missing `Unity.XR.PXR.Settings` registration. The source now registers that config and rejects contradictory build logs. The fix is source-compiled, not yet Unity-built; after licensing is restored, compare a newly built CleanProbe on the same device/OS before deciding whether the white spinner is fixed.

## D-033 — Freeze a source-only checkpoint while Unity licensing is blocked

- Source snapshots `Source-NONFINAL-20261211T095523825Z` and `Source-NONFINAL-20261211T104418370Z` were frozen while Unity licensing was blocked; the latter includes physical Garden startup evidence. Neither has matching updated binaries or establishes Unity build reproducibility or V1 completion. After Unity entitlement returns, build both platforms from a fresh extraction before promoting it.
- A preceding source archive's extracted core logic run passed 141 checks with zero diagnostics (`Documents/TestEvidence/SourceArchiveCoreTests-20261211T095400Z.json`); all 30 runtime/validation input hashes match the current archive inventory. This proves the current archive contains the tested C# core inputs, not that Unity builds or runtime behavior reproduce.

## D-035 — Preserve nonfinal physical Garden startup evidence

- The user explicitly asked to install the application on the headset. After confirming package absence, the verified nonfinal v6 Garden APK was installed on A8110 / OS 5.2.8 as a diagnostic baseline; it was not uninstalled, and its data was not cleared.
- The install and ActivityManager launch succeeded. PID `26857` remained across 10 host samples, but the bound log only shows IL2CPP and a SurfaceView creation/destruction sequence; no XR telemetry or subsystem markers were observed. Raw target Activity dump says `STOPPED`, stopped and sleeping; the headset stack is asleep. A prior global `ResumedActivity:` substring check was a false positive. Do not claim sustained rendering from process survival.
- The v6 binary predates current source fixes. T02 remains partial; after Unity licensing recovers, build/install the matching current-source candidate and repeat the XR/device checks.
- The current Unity 2022 + Integration 3.4.0/OpenXR 1.14.1 stack is not documented as supporting the recorded 5.2.8 device OS. Historical PXR is not ruled out, but no exact OS/SDK compatibility proof has been found. Keep the XR stack unlocked until official version-specific evidence and real-device results exist.
- A later four-second Android host screenshot is uniformly black at 4320×2160 while the headset is asleep/display-off. Record it as idle-state diagnostic capture only; it does not establish the user's view through the lenses or show the reported spinner.

## D-036 — Distinguish Native OpenXR support from Unity compatibility

- PICO's Native OpenXR SDK 2.1.0 release notes specify a device OS floor of 5.2.0; the device's 5.2.8 build can meet that historical Native baseline.
- This is not evidence that the current Unity Integration 3.4.0/OpenXR 1.14.1 stack or an older Unity PXR plugin supports this headset. No Native app is an allowed substitute for the Unity product. Keep the Unity XR route unresolved until an exact Unity package is built and verified on the device.

## D-032 — Classify physical CleanProbe as native startup only

- The independent ARM64 CleanProbe installed and cold-launched on the actual A8110 / OS 5.2.8 device. The package stayed alive in recorded samples, and PID-bound logcat showed IL2CPP `JNI_OnLoad` plus a `4320x2160` SurfaceView. No `JIANGNAN_XR_CHUNK`, Garden callback, human stereo confirmation, head pose change, or controller input was recorded.
- Keep T02 partial (`PARTIAL_PHYSICAL_NATIVE_STARTUP_NO_XR`). Do not infer XR loader compatibility, tracking, readable UI, comfort, or PICO 4 support from native startup. The nonfinal Garden v6 candidate is installed as a startup baseline only; the current-source Garden APK remains unbuilt.
- The runner's first cleanup report had a wrapper bug around expected `pidof` exit code 1. A corrected guarded force-stop and PID check confirmed no remaining app PID and an unchanged ADB server. Preserve both the original and corrected evidence; rerun the fixed runner only if a new diagnostic sample is needed.

## D-001 — Keep Unity 2022.3.34f1c1 as the first candidate

- Status: current M2 Windows Mono build and multiple exact-build Player smokes pass at build GUID `92556c2e80b649529062561e079876ae`; XR and PC/PICO combination remain unlocked.
- Evidence: the executable, Android Build Support, Windows x64 Mono player files, and matching Unity-bundled Android SDK/NDK/JDK are present in the locations listed in `Environment.md`.
- Why: it is the only discovered Unity installation with Android and Windows player support on disk.
- Alternatives: Unity 6.0.5f1c1 exists but its playback-engine modules were not observed; independent SDK/JDK installations are not selected.
- Exit condition: verify the same minimum scene on Windows and the actual PICO 4. PICO XR package remains unselected until OS is known.

## D-002 — Start with a plain-renderer, one-cube graybox

- Status: built for Windows; scripted runtime rendering/logic passed, while visible window input and PICO minimum runtime remain unverified.
- Scope: one Unity project, non-XR screen camera for Windows graybox, one ground, one cube, minimal keyboard/mouse controls and a visible UI reset. No Unity package download, external model, or PICO compatibility claim.
- Rationale: ACTION_GUIDE.md requires an empty scene and synchronized cube before broader editor features. Current desktop evidence is intermediate and does not satisfy the two-platform gate.

## D-005 — Preserve the actual write-boundary incident

- The first approved Unity run produced the Windows graybox, but metadata comparisons found additional files under LocalLow outside the initial scope. They were reported immediately; no external cleanup or restoration was attempted.
- The historical stop was resolved by the user's later approvals; preserve the original incident and scope records in `Permissions.md`.
- Independent pure C# logic tests may continue in memory with the installed Unity Roslyn libraries and a .NET Standard 2.1 API boundary. This does not advance M1/M2 runtime gates.

## D-006 — Keep dedup outcomes stable through each epoch

- The M2 preparation preserves outcomes for accepted and rejected command IDs, scoped by client. A changed payload using the same ID is rejected. Deleted entity IDs remain reserved within the epoch.
- No silent eviction: after 8,192 distinct remembered outcomes in an epoch, reject new commands with a clear save/reload instruction. Confirmed duplicates still return their original outcome. This prevents memory growth without re-enabling an old create. The cap is a starting guard, not a tested room capacity claim.
- A duplicate acknowledgement can contain an old revision. The later client adapter must never apply it as a fresh state update over a newer snapshot.
- Epoch replacement validates all source objects before touching current state, then changes epoch, resets versions/revision, and clears transient contexts. Placement currently covers finite values, scale, floor, and rotated bounds; scene collision/visitor safety remains later integration work.

## D-007 — Separate messages from transport while M1 runtime is gated

- The M2 coordinator holds protocol messages and deterministic authority handling; framed TCP owns transport and the Unity adapter applies validated messages on the main thread. Validate joined peer identity plus protocol/session/epoch for every message, and keep one remote at a time.
- Authoritative command replays are explicitly tagged; they return only an acknowledgement and cannot emit another StateChanged snapshot over newer state. Strict outer/inner command IDs, object IDs and room context must match.
- Latest-only previews are validated without formal mutation, rate-limited at 10 Hz, normalized like final transforms, and expire from the pending queue after 0.5 seconds. Renewing a lease cannot revive an old preview. These are design starting values, not device performance evidence.
- Host state notifications clone each payload and isolate errors/reentrancy. The current Windows Player passes a two-process loopback test with 20 formal edits per endpoint, reconnect snapshot and a separate owner-rule/lease renewal smoke. Actual PC/PICO LAN, visible contention feedback, device input and timing remain unverified.

## D-008 — Do not broaden permission from repeated Unity writes

- The five-file LocalLow supplement was explicitly approved and used for historical M1 run 2. The next metadata audit found two separate Unity config files; those were reported and left intact.
- The later user instruction, “批准一切操作，尽量不将产物写入C盘即可”, covers necessary V1 Unity, Player, ADB, Android/device and dependency operations. Keep controllable outputs on D:, use only process-scoped environment overrides, and do not clean external files, upgrade device OS, change global settings or modify the firewall. See `Permissions.md`.

## D-009 — Keep domain assets independent from the garden template

- `GrayboxAssetSet` defines stable built-in IDs, physical footprint/height, scale and declared support categories. `RegisteredAssetPresentation` maps IDs to block descriptors separately from the editor, with a non-garden example recipe. This is a separation seam, not yet a fully authorable/catalog-loaded topic pack.
- `EditorAssetLibrary` aggregates the yard pack with `builtin.industry.crate` under `asset-library-1`; editor lookup, presentation, authority, handshake version and work validation share the combined catalog. The example did not change the entity command shape. Authorable/downloadable packs and fuller version negotiation remain future work.
- The 16 placeholders are not the required original garden models or final art. Geometry is visibly identified as graybox; future course-disclosed manual/AI model work can replace presentations without changing IDs, commands or stored transforms.
- `SpaceRules` checks floor bounds and declared support heights. Solid bounding-box intersections give an explainable non-blocking occupancy warning because holes and irregular meshes are not represented by the cuboids. This is not an aesthetic score or visitor-safety test. The 60-entity limit, finite values, scale and support rules remain authoritative. Undo, copy, nudge, rotate, scale, placement preview, presentation lookup, and script-level collaboration/storage smokes passed on the current Windows build. Support-surface UI, actual LAN, PICO/XR and garden task remain unverified.

## D-012 — Treat greybox occupancy as a warning

- The editable modules are block-composed placeholders. A full oriented-box overlap can overstate collision for lattice walls, planting clusters and irregular rocks; it therefore appears as amber preview/selection guidance rather than a command rejection. Final meshes need authored query and occlusion geometry before making stronger collision or observer-safety decisions.
- Ground and stacking are separate: formal transforms retain height; stacking is permitted only when the support asset declares a compatible top surface and the full footprint lies on it. The current PC UI exposes compatible support placement, but that route still needs a visible smoke and garden-specific support shapes.

## D-013 — Keep garden meters independent of view scale

- Formal entities remain in garden meters. `GardenSpaceMapper` applies view origin, rigid yaw and a view-root scale of 1:15 or 1:1; tracked camera/head offsets are not scaled by this mapping.
- Full-scale anchor solving uses the current tracked head local offset and heading to place the rig root over a chosen garden anchor, leaving head height as measured by tracking. It does not assign a fixed eye height.
- The data transform and head-anchor formulas pass in-memory tests, but are not wired to XR Origin/provider, teleport, view scenes or PICO input. Physical WIM remains unverified.

## D-014 — Treat the through-window task as sample visibility

- The task counts sampled tower points in a fixed reference field of view, through the opening derived from the current editable moon-wall, and clear of shared-catalog OBB proxies. Missing/replaced window hosts are rejected. Results name counts, a blocker ID and the source document epoch/revision.
- The Windows graybox panel offers positive/blocked template layouts, check, explanation, historical-result notice and reset. It states that its observer is fixed at `(0, 1.6, 0)` facing north and is not the real exploration view.
- The feedback is geometric guidance, not an aesthetic score or area measurement. OBBs remain coarse and do not stand for final mesh collision or visibility. Final garden models, a live PC camera/actual XR head pose, and PICO hookup remain incomplete.

## D-015 — Separate the fictional task from historical garden examples

- The fictional moon-gate courtyard and tower communicate framing/borrowed-view concepts. They are not a reconstruction of a specific garden. The interface and `Documents/CulturalNotes.md` say this explicitly.
- Two Shanghai Municipal Administration of Landscaping and City Appearance culture pages provide checked written context: the 2021 framing note describes doors/windows/openings as view frames; the 2020 article discusses Humble Administrator's Garden borrowing the outside Beisi Pagoda. Neither page licenses the project's graybox models.
- Current cube-composed presentations are AI-assisted placeholders. `Documents/AI_Use.md` records that no final original garden model or third-party art pack has been delivered.

## D-016 — Treat PICO emulator inputs as simulated host evidence

- The installed SpaceOS 6.3 emulator includes a test-server protocol for querying runtime capabilities and, when enabled/supported, synthesizing gaze and OpenXR hand-tracking inputs. This can test only the host/guest behavior those runtime descriptors and reports actually expose; it does not turn the emulator into a physical PICO 4 or validate optical, comfort, thermal or real-controller behavior.
- Do not select a PICO 4 XR package solely because the emulator is SpaceOS 6.3. Physical device OS/build remains unknown. A source-tree audit of PICO Integration SDK release 3.4.0 found its Android platform loader is marked ARM64; it does not make the project's present x86_64 emulator APK an XR build.

## D-017 — Use a Unity-only OpenXR emulator candidate without vendor source

- The first Android XR experiment uses Unity XR Plug-in Management 4.3.3, Unity OpenXR 1.8.2, XR Core Utils 2.2.3 and Input System 1.7.0. Registry metadata reports these versions as compatible with the installed Unity 2022.3 editor; OpenXR 1.8.2 declares XRM 4.0.1 as a dependency floor, while XRM 4.3.3 is the direct version selected for this editor line.
- Unity OpenXR 1.8.2 Android loader ships only an ARM64 native loader. The emulator advertises `arm64-v8a` with `libhoudini.so`; build an ARM64 test APK and attempt install/start. If this combination fails, record the exact error; do not silently change it to x86_64 and claim XR coverage.
- No PICO proprietary source package was included in the generic OpenXR probe APK. The probe build enabled the project-authored PICO 4 controller profile based on Khronos `XR_BD_controller_interaction`; it does not include PICO's platform loader or its Android manifest build hook. The project's profile remains unverified on an actual PICO controller.
- This is a limited emulator experiment, not a final XR lock. Keep the Windows monitor-camera editor as its own platform scene; do not let its `Camera.main` orbit logic control an XR tracking camera.

## D-003 — Preserve the project data and package boundaries

- Domain, asset catalog, template, presentation, interaction, network, persistence, and challenge code must remain distinct as V1 grows.
- V1 runtime model import is only a reserved interface. No claim of runtime external GLB import.
- Yard scale remains 12 m by 12 m; miniature scale is 1:15; object cap starts at 60; task feedback is geometric visibility guidance rather than an authoritative beauty score.

## D-004 — Record asset and AI provenance honestly

- No third-party asset has been downloaded or imported.
- No AI-generated image or 3D model has been imported. Procedural geometry/code produced with AI assistance will be disclosed as AI-assisted, not described as entirely hand-modeled. Detailed course disclosure remains to be finalized after the actual asset/model work.

## D-010 — Bound client undo to confirmed room history

- Each endpoint tracks its own acknowledged formal commands and retains at most the authority's 30-entry undo window.
- Undo reads the current entity version from the latest confirmed snapshot; deleted targets use version 0. The host rejects attempts to skip another participant's top-of-stack change.
- Pending commands and undo targets clear on load/reset, epoch replacement, disconnect and fresh join. A failed send releases pending UI state.
- Pure regression checks and Windows Player smokes pass. Current Player build GUID is `92556c2e80b649529062561e079876ae`; PC/PICO undo remains unverified.

## D-011 — Keep emulator evidence separate from PICO 4 acceptance

- The installed PICO Emulator 6.3.0 boots an Android 16/API 36 x86_64 image identified as `swan_x86_64` with `ranchu` hardware.
- The current guest reports primary ABI `x86_64`, secondary ABI `arm64-v8a,x86_64`, and native bridge `libhoudini.so`. It may support translated ARM64 packages, but that is not yet tested and does not prove ARM64 XR plugin or runtime compatibility.
- Runtime test server reports supported interaction-mode, pointer, synthetic spatial-hand, 26-joint keyframe and gaze descriptors. These Host-side capabilities allow a candidate XR guest test; they do not establish Unity's Guest pose/input consumption until an instrumented app returns its own evidence.
- It cannot prove PICO 4 firmware compatibility, actual headset pose/tracking, physical controllers, optics, comfort, thermal behavior or device performance.
- Physical PICO 4 OS/firmware remains unknown. Do not lock the V1 XR loader or mark T02/T04/T07/T20/T24 passed from emulator evidence.

## D-018 — Preserve negative Guest evidence and defer vendor SDK adoption

- Generic OpenXR Probe3 uses Unity OpenXR 1.8.2 and the project's Khronos PICO 4 controller profile, not PICO's platform loader/manifest feature. Run `20261209T021629240Z` emitted 7 complete Guest PID samples, all with zero XR display/input subsystems and no tracked head/controllers. Run `20261209T025857062Z` emitted none and failed. System-wide XR success lines came from other PIDs and are not app evidence.
- The official PICO OpenXR SDK 1.4.1 UPM trial at `3aa3e62bff41df618529eeb60ff02c29a515dafe` failed Unity compilation in vendor code under this project's module configuration. The package reference and added trial modules were reverted; current Windows compilation and smoke suites pass again. Do not call the official loader tested or compatible.
- The earlier `XR_ERROR_VALIDATION_FAILURE` cause is unresolved. PICO loader/manifest requirements and Android instance-creation information are diagnostic hypotheses, not confirmed root causes. Repeating unchanged probe runs does not resolve this blocker.
- The user explicitly accepted the PICO SDK terms on 2026-12-09 and authorized continued in-scope work. Official terms permit SDK use under their conditions but do not authorize redistribution of vendor source/SDK copies. Continue the official PICO integration experiment within the project; exclude vendor content from any source archive and retain package coordinates/source retrieval instructions.

## D-019 — Treat clean Integration/OpenXR Guest startup as emulator-only evidence

- The clean probe was built from Assets/Packages/ProjectSettings without Library/Bee using Unity 2022.3.34f1c1, PICO Integration SDK 3.4.0 at commit `e0740bf309b26a0b9adae33c506514569bfe5d38`, Unity OpenXR 1.14.1 and XR Management 4.4.0. Build report: `Documents/TestEvidence/PicoIntegrationOpenXrCleanBuild-20261209T062440669Z.json`.
- In emulator run `20261209T073245168Z`, Test Server accepted one documented Host `controller_right` mode request but returned `guestAcknowledged=false`. The exact ARM64 APK then launched and its Guest PID emitted five samples with running stereo display/input, head-tracked and right-hand-tracked flags.
- The reported head and right-hand pose values were static and identical `(0, 1.65, 0)`, trigger/stick values were zero, and no Guest synthetic input or pose injection was performed. Therefore the run verifies XR subsystem startup and runtime telemetry on the emulator; it does not verify responsive 6-DoF pose/controller input or physical PICO 4 compatibility.
- Guest log contains `XR_ERROR_FUNCTION_UNSUPPORTED`, followed by successful PICO/OpenXR runtime diagnostics and probe samples. Preserve the warning as a known issue; do not infer it caused a crash.
- Keep Android architecture/package candidate unlocked for PICO 4 until the actual headset OS and interaction behavior are verified. Preserve prior failed generic OpenXR and launcher-gate runs as independent evidence.

## D-020 — Keep PICO vendor binaries out of the Windows release

- Current Windows M2 checkpoint GUID `7f513d700bca4d4a9892082c55c25aee` bundles PICO managed assemblies and Windows/Any native plugins from Integration SDK 3.4.0. The package metadata explicitly enables several for Standalone Windows.
- Do not publish that intermediate Player. Build a fresh Windows candidate from a clean copy with `com.unity.xr.picoxr` removed from the copy's package manifest; keep the main PICO project and Android configuration untouched. Verify the resulting inventory contains no PICO SDK runtime assemblies/plugins before preparing a Windows ZIP.
- Source archive may preserve the immutable package coordinate and user acceptance prerequisite, but excludes Library, PackageCache, SDK clones/tarballs, and vendor source. This is a technical distribution boundary; no legal conclusion beyond preserving the SDK's stated restrictions is made.
- First isolated PC-only build proved removing the package reference eliminates PICO Player binaries, but Unity logged missing scripts on three PICO settings assets serialized in `Assets/Resources`. Preserve that build as an intermediate candidate; rebuild the clone without only those package-generated Resources settings and their metas, then smoke-test before packaging.

## D-021 — Reuse the exact imported PICO SDK cache after TLS truncation

- Unity Android build versionCode 3 failed before compilation because UPM's fresh Git fetch of commit `e0740bf309b26a0b9adae33c506514569bfe5d38` ended with Schannel `early EOF`. No APK was produced; the isolated and main ProjectSettings hashes still matched.
- For versionCode 4, use the exact PICO 3.4.0 package tree already imported during the successful v2 build, verify package name/version and tree hash, and copy it into the isolated build clone under `Packages/`. Change only that clone's `manifest.json` dependency to `file:Packages/com.unity.xr.picoxr` and regenerate its lock. Main `Packages/manifest.json` and `packages-lock.json` remain byte-identical.
- The cache path/tree hash, clone reference and source lock hash are recorded in `PicoGardenRoomBuild-20261209T152446496Z.json`. This is a transport workaround for an already approved SDK, not a changed SDK/source version and not a redistribution decision. The package cache/source is excluded from releases and authored-source backup.

## D-022 — Preserve distinctions in Android emulator startup evidence

- The v4 APK reports successful install, resumed UnityPlayerActivity and PID stability for 15 seconds, with IL2CPP `JNI_OnLoad` and no captured package crash line; cleanup completed. The Unity engine log tag was absent, the Android activity log reported `Will skip draw vr activity`, and the app was not instrumented for Unity frame or XR callbacks.
- Record this as native app process startup observed with Unity-engine logging unavailable. Do not claim scene initialization, rendered frames, XR display/input, controller interaction or PICO 4 compatibility. The emulator is SpaceOS 6.3.0 Android 16/x86_64 (`ranchu`) with ARM64 translation, not physical PICO 4.

## D-023 — Keep visitor rejection and remote occupancy consistent

- A currently owned, current-version semantic SetTransform/Delete denial releases only that owner's lease. Wrong-owner, stale epoch/version, no-owner and replayed results do not release someone else's later lease.
- The PC authority notifies and broadcasts ReleaseEdit if its own command denial released the owner's lease. The remote coordinator appends the corresponding release event in the denial response only after confirming the command author owned the pre-apply lease.
- Pure C# tests cover authority/coordinator behavior (130 total checks). The latest synthetic Windows Unity Player regression covers host-local denial/release and synthetic PC lease/preview/commit/release events, including occupancy text and collider-free preview lifecycle. This remains single-process synthetic messaging; real LAN is untested.


## D-049 — Repair Windows v10 editing evidence without upgrading its scope

- Rebuilt the invalid editing JSON from the 17 saved screenshots and the controlled launcher record. The last two screenshot files are byte-identical, so they do not independently prove two state changes. The visible wall-like object after placement supports a GUI observation, while the missing object-count/state readback keeps T03 partial.
- The active 39-row matrix and its hash are synchronized in the evidence index; the archived candidate remains unchanged. No PICO, LAN, build or save action occurred in this evidence repair.
