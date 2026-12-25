@echo off
rem Rebuild PCLUnlock.dll and PCLUnlockTool.exe (uses .NET Framework 4.x csc, Windows only).
setlocal
set CSC=C:\\Windows\\Microsoft.NET\\Framework64\\v4.0.30319\\csc.exe
if not exist "%CSC%" set CSC=C:\\Windows\\Microsoft.NET\\Framework\\v4.0.30319\\csc.exe
pushd "%~dp0"
"%CSC%" /nologo /target:library /platform:anycpu /optimize+ /out:PCLUnlock.dll PCLUnlock.cs || goto :fail
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 /out:..\PCLUnlockTool.exe /resource:PCLUnlock.dll,PCLUnlock.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Xml.dll /r:System.dll Tool.cs AssemblyInfo.cs || goto :fail
del PCLUnlock.dll >nul 2>nul
echo [OK] Built ..\PCLUnlockTool.exe
popd
exit /b 0
:fail
popd
echo [X] Build failed
exit /b 1
