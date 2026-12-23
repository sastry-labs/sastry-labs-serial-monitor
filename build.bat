@echo off
rem Builds bin\Sastry_Labs_Serial_Monitor.exe with the C# compiler that is part of Windows. Nothing has to be installed.
rem "build.bat test" also builds and runs the tests.
setlocal
cd /d "%~dp0"
set NET=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
set OPTIONS=/nologo /codepage:65001 /optimize+ /warn:4 /warnaserror+ /lib:"%NET%","%NET%\WPF" /r:WindowsBase.dll /r:PresentationCore.dll /r:PresentationFramework.dll /r:System.Xaml.dll /r:System.Web.Extensions.dll /res:src\Theme.xaml,Theme.xaml /res:src\MainWindow.xaml,MainWindow.xaml /res:LICENSE,LICENSE /res:icon.ico,icon.ico
if not exist bin mkdir bin
"%NET%\csc.exe" %OPTIONS% /target:winexe /win32icon:icon.ico /win32manifest:src\app.manifest /main:SastryLabs.Program /out:bin\Sastry_Labs_Serial_Monitor.exe src\*.cs || exit /b 1
if not "%1"=="test" exit /b 0
if not exist build mkdir build
"%NET%\csc.exe" %OPTIONS% /target:exe /win32manifest:src\app.manifest /main:SastryLabs.Tests /out:build\tests.exe src\*.cs tests\*.cs || exit /b 1
build\tests.exe
