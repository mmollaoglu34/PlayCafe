@echo off
rem PlayCafe'nin her zaman calismasini saglar. Gorev Zamanlayicisi'na "PlayCafe Sunucu" gorevi kurulur:
rem  - Windows acilip oturum acilinca PlayCafe kendiliginden baslar (VR gozluk takibi, uzaktan baglanti vb. dahil).
rem  - Biri kapatirsa ya da cokerse en gec 1 dakikada yeniden acilir.
rem Gorevi PlayCafe.exe kendisi kurar ve her acilista denetler; bu dosya bir kez calistirilmasi yeterli.
cd /d "%~dp0"
if exist "%~dp0data\otomatik-kapali.txt" del /f /q "%~dp0data\otomatik-kapali.txt"
if exist "%~dp0data\durduruldu.txt" del /f /q "%~dp0data\durduruldu.txt"
start "" "%~dp0PlayCafe.exe"
timeout /t 5 /nobreak >nul
schtasks /query /tn "PlayCafe Sunucu" >nul 2>&1
if errorlevel 1 (
    echo Gorev olusturulamadi. Ayrinti: data\sunucu.log
    pause
    exit /b 1
)
echo.
echo PlayCafe otomatik baslatma kuruldu.
echo  - Bilgisayar yeniden baslayinca PlayCafe kendiliginden acilir.
echo  - Kasa ekrani: PlayCafe.exe'ye cift tiklayin veya http://localhost:8080
echo  - Guncelleme icin once Durdur.bat   Kaldirmak icin: Otomatik-Baslatmayi-Kaldir.bat
pause
