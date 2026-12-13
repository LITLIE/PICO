@echo off
rem ================================================================
rem  PICO (SpaceOS) emulator launcher
rem  Routes Android user/AVD state and temporary files under D:\VR_PICO.
rem  Usage:
rem    Start-PicoEmulator.bat                 cold boot, default flags
rem    Start-PicoEmulator.bat -gpu host       extra args appended, -gpu auto dropped
rem    Start-PicoEmulator.bat --stop          stop running emulator
rem ================================================================
setlocal EnableExtensions

set "WORKSPACE_ROOT=D:\VR_PICO"
set "EMU_ROOT=%WORKSPACE_ROOT%\swan_rls_spaceos_K_pico_emulator_win64_20261130"
set "EMU_EXE=%EMU_ROOT%\emulator.exe"
set "ADB_EXE=%EMU_ROOT%\system-images\platform-tools\adb.exe"
set "ANDROID_USER_HOME=%EMU_ROOT%\picoAvdConfig"
set "ANDROID_SDK_HOME=%EMU_ROOT%\picoAvdConfig"
set "ANDROID_AVD_HOME=%EMU_ROOT%\picoAvdConfig\avd"
set "ANDROID_EMULATOR_HOME=%EMU_ROOT%\picoAvdConfig"
set "ANDROID_HOME=%EMU_ROOT%"
set "ANDROID_SDK_ROOT=%EMU_ROOT%"
set "ANDROID_ADB_SERVER_PORT=5038"
set "EMU_TEMP=%WORKSPACE_ROOT%\.agent_tmp\pico-emulator\temp"
set "TEMP=%EMU_TEMP%"
set "TMP=%EMU_TEMP%"

if not exist "%EMU_TEMP%" mkdir "%EMU_TEMP%"
if errorlevel 1 (
    echo [ERROR] cannot create workspace temp path: %EMU_TEMP%
    exit /b 1
)

if /i "%~1"=="--stop" (
    if exist "%ADB_EXE%" (
        "%ADB_EXE%" emu kill
    ) else (
        echo [ERROR] adb not found: %ADB_EXE%
    )
    exit /b 0
)

if not exist "%EMU_EXE%" (
    echo [ERROR] emulator.exe not found: %EMU_EXE%
    echo [ERROR] edit EMU_ROOT at the top of this script if the package moved.
    exit /b 1
)

if not exist "%EMU_ROOT%\lib64\vulkan\vulkan-1.dll" (
    echo [WARN] lib64\vulkan\vulkan-1.dll is missing.
    echo [WARN] GPU init will fail with "Vulkan is not supported".
)

rem SDK root is inferred from the working directory, so start from package root.
pushd "%EMU_ROOT%"
if errorlevel 1 (
    echo [ERROR] cannot change directory to %EMU_ROOT%
    exit /b 1
)

set "EMU_ARGS=-avd Pico -gpu auto -no-snapshot-save"
if not "%~1"=="" set "EMU_ARGS=-avd Pico -no-snapshot-save %*"

echo [INFO] root : %EMU_ROOT%
echo [INFO] args : %EMU_ARGS%
echo [INFO] starting, first cold boot may take a few minutes...
"%EMU_EXE%" %EMU_ARGS%

set "RC=%ERRORLEVEL%"
popd
echo [INFO] emulator exited with code %RC%
exit /b %RC%
