@echo off
rem Otomatik baslatmayi ve bekci gorevini kaldirir, calisan sunucuyu durdurur.
rem PlayCafe.exe elle acilsa da gorevi yeniden kurmaz; geri almak icin Otomatik-Baslatmayi-Kur.bat.
cd /d "%~dp0"
if not exist "%~dp0data" mkdir "%~dp0data"
echo kapali> "%~dp0data\otomatik-kapali.txt"
schtasks /delete /tn "PlayCafe Sunucu" /f >nul 2>&1
taskkill /im PlayCafe.exe /f >nul 2>&1
echo PlayCafe otomatik baslatma kaldirildi ve sunucu durduruldu.
pause
