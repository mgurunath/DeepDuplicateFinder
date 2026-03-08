@echo off
setlocal

REM Root of your solution
set SOLUTION_ROOT=D:\Guru\Learning\DeepDuplicateFinder\DeepDupService\JDS

REM Run the packaging script
powershell -ExecutionPolicy Bypass -File "%~dp0package-solution.ps1" -SolutionRoot "%SOLUTION_ROOT%"

echo.
echo ==================================================
echo   Gemini bundle created under: %SOLUTION_ROOT%
echo ==================================================
echo.

pause
endlocal
