@echo off
rem Compila HKTDesk.exe con el compilador de C# que ya trae Windows, y la DLL con Build Tools 2022.
rem Uso: compilar.cmd [/exe]   (/exe omite la DLL, que Explorer bloquea mientras esta en uso)
setlocal
cd /d "%~dp0"
if not exist HKTDesk mkdir HKTDesk
if /i not "%~1"=="/exe" call src\compilar-dll.cmd || exit /b 1
set F=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
"%F%\csc.exe" /nologo /codepage:65001 /target:winexe /platform:x64 /optimize /win32icon:src\icono.ico /resource:src\icono.ico,icono.ico /resource:src\fuentes\Rubik.ttf,Rubik.ttf /resource:src\fuentes\OFL-Rubik.txt,OFL-Rubik.txt /out:HKTDesk\HKTDesk.exe /r:"%F%\WPF\PresentationCore.dll" /r:"%F%\WPF\PresentationFramework.dll" /r:"%F%\WPF\WindowsBase.dll" /r:"%F%\WPF\UIAutomationClient.dll" /r:"%F%\WPF\UIAutomationTypes.dll" /r:System.Xaml.dll /r:System.Web.Extensions.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:Microsoft.CSharp.dll /r:System.Core.dll /r:System.Runtime.dll /r:System.Runtime.InteropServices.WindowsRuntime.dll /r:"%WINDIR%\System32\WinMetadata\Windows.Foundation.winmd" /r:"%WINDIR%\System32\WinMetadata\Windows.Media.winmd" /r:"%WINDIR%\System32\WinMetadata\Windows.Devices.winmd" /r:"%WINDIR%\System32\WinMetadata\Windows.Storage.winmd" src\App.cs src\Interfaz.cs src\Motor.cs src\Barra.cs src\Widgets.cs src\WidgetsNuevos.cs src\Galeria.cs src\Letra.cs src\Editor.cs src\Inclinar.cs src\Vidrio.cs src\Perfiles.cs src\Estilo.cs src\Musica.cs src\Sonido.cs src\Rejilla.cs src\Inicio.cs src\Colores.cs src\Calculo.cs src\Isla.cs src\Equipos.cs src\Conexiones.cs src\Genio.cs src\Explorador.cs src\Carpetas.cs src\Lateral.cs src\Informatico.cs
