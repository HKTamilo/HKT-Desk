@echo off
rem Si cambias barra.cpp, sube el numero del archivo y de la clase de ventana:
rem Explorer reutiliza la DLL ya cargada que tenga el mismo nombre.
setlocal
cd /d "%~dp0"
call "%ProgramFiles(x86)%\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat" >nul || exit /b 1
if not exist ..\obj mkdir ..\obj
if not exist ..\HKTDesk mkdir ..\HKTDesk
cl /nologo /std:c++17 /EHsc /O2 /MT /W3 /DUNICODE /D_UNICODE barra.cpp /Fo..\obj\ /LD /link /OUT:..\HKTDesk\HKTDeskBarra1.dll /IMPLIB:..\obj\barra.lib /EXPORT:DllGetClassObject,PRIVATE /EXPORT:DllCanUnloadNow,PRIVATE ole32.lib oleaut32.lib user32.lib uuid.lib runtimeobject.lib
