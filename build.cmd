@echo off
rem Builds Lethe.exe with the C# compiler that ships with Windows 10/11 (.NET Framework 4). No SDK needed.
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
set ICON=
if exist "%~dp0assets\lethe.ico" set ICON=/win32icon:"%~dp0assets\lethe.ico"
"%CSC%" /nologo /target:winexe /optimize+ %ICON% /out:"%~dp0Lethe.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Management.dll "%~dp0src\*.cs"
