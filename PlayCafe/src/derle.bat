@echo off
rem PlayCafe.exe'yi kaynak koddan yeniden derler (yalnizca kodda degisiklik yapildiginda gerekir).
rem Windows ile gelen .NET Framework C# derleyicisini kullanir.
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
"%CSC%" /nologo /target:winexe /optimize+ /out:..\PlayCafe.exe /win32icon:PlayCafe.ico /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Core.dll /r:System.Security.dll /r:System.Drawing.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll PlayCafe.cs Vault.cs Admin.cs Reports.cs Campaign.cs ProductText.cs Vr.cs Updater.cs Tv.cs Program.cs
if errorlevel 1 (
    echo Derleme basarisiz.
    pause
    exit /b 1
)
echo PlayCafe.exe derlendi.
