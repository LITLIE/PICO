# M1 runtime checklist — not executed

Use only after the precise tool-specific write scopes are approved. A successful build or package extraction does not mark any runtime step complete.

## Windows M1 graybox

Target build: second M1 Windows build identified by `TestEvidence/M1-BuildManifest-2.json`.

1. Confirm active external-write stop markers are resolved and `Windows-Player-Request.md` has explicit approval.
2. Capture metadata baseline for the approved app/Unity/driver paths, then start the exact controlled launcher. Keep its PID and actual command.
3. Verify the title and scene show one ground, cube, camera view, and reset button without shader/geometry errors. Save a genuine screenshot and runtime log under this workspace.
4. Drag the cube, preserving initial pointer offset; verify all four yard boundaries and rotated/scaled footprint edges.
5. Use Q/E for yaw and +/- for uniform scale; check 0.5–2 graybox limits and floor contact. These are graybox checks only, not the final module-specific scale rules.
6. Click Reset; verify position/yaw/scale return to initial values. UI clicks must not also select/drag world geometry.
7. Lose focus and release the mouse; no stuck drag on return. Resize/focus behavior should remain understandable.
8. Close normally, observe the same PID terminal, archive the log, compare external-write metadata, then repeat the same approved launch once and verify the scene again.
9. Record each outcome as pass/fail/not executed with build manifest, screenshot, actual input, runtime log, and exact resulting behavior. Any unexpected external write must be reported immediately and not cleaned.
10. The staged ZIP and fresh extraction in `M1-PackageStaging.json` have already passed hash comparison, but runtime from a new extraction remains unexecuted. Before final T01, approve and use a controlled launcher for that exact fresh directory rather than treating the original build-folder run as sufficient.

## PICO M1 minimum scene

1. Confirm exact PICO model, full OS/firmware version, storage, controller availability, and connection method before locking an SDK/loader combination. A manual OS photo or user-provided exact version can establish this without ADB.
2. Obtain a separate exact Android-build scope and then device installation/run permission. The existing Editor Windows build scopes do not cover either.
3. Build the minimum scene with a single coherent official XR route chosen for this actual device/OS. Record the actual package bytes/version/dependencies and build settings; do not claim latest or compatible merely from its name.
4. On the actual PICO verify both eyes, normal head and two-controller tracking, UI ray and button, simple cube interaction, reachable menu, teleport landing, snap turn, quit/restart and absence of persistent black screen.
5. Capture real install/launch and interactive evidence tied to the APK SHA-256. Do not substitute a desktop client, Android build success, targetFrameRate value, or editor screenshot.

M1 is passed only after the Windows and actual PICO minimum runtime conditions are met. Runtime collaboration, WIM, task, and performance gates are separate later work.
