@echo off
rem Si cambias barra.cpp, sube el numero del archivo y de la clase de ventana:
rem Explorer reutiliza la DLL ya cargada que tenga el mismo nombre.
setlocal
cd /d "%~dp0"
set VS=
for /f "usebackq delims=" %%i in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VS=%%i"
if not defined VS echo Falta Visual Studio o Build Tools con C++. & exit /b 1
call "%VS%\VC\Auxiliary\Build\vcvars64.bat" >nul || exit /b 1
if not exist ..\obj mkdir ..\obj
if not exist ..\HKTDesk mkdir ..\HKTDesk
cl /nologo /std:c++17 /EHsc /O2 /MT /W3 /DUNICODE /D_UNICODE barra.cpp /Fo..\obj\ /LD /link /OUT:..\HKTDesk\HKTDeskBarra2.dll /IMPLIB:..\obj\barra.lib /EXPORT:DllGetClassObject,PRIVATE /EXPORT:DllCanUnloadNow,PRIVATE ole32.lib oleaut32.lib user32.lib uuid.lib runtimeobject.lib
