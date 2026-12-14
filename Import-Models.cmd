@echo off
setlocal
set "NODE_DISABLE_COMPILE_CACHE=1"
node "%~dp0Tools\Import-Model.cjs" %*
pause
