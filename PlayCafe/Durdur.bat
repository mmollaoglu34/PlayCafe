@echo off
rem PlayCafe sunucusunu durdurur (guncelleme dosyalarini kopyalamak icin).
rem Bekci 15 dakika bekler; PlayCafe.exe'ye cift tiklayinca ya da bilgisayar yeniden baslayinca hemen acilir.
cd /d "%~dp0"
if not exist "%~dp0data" mkdir "%~dp0data"
echo durduruldu> "%~dp0data\durduruldu.txt"
taskkill /im PlayCafe.exe /f >nul 2>&1
echo PlayCafe durduruldu. Yeniden baslatmak icin PlayCafe.exe'ye cift tiklayin
echo (15 dakika icinde acmazsaniz kendiliginden yeniden acilir).
pause
