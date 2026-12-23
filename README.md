# HKT Desk

Aplicación para personalizar la parte visual de Windows 11 desde un solo lugar. Todo se puede deshacer con **Restaurar Windows**.

## Qué hace

- **Estilos:** aplica un look completo de una vez. Incluye uno inspirado en macOS, con dock flotante, y la opción Liquid Glass para la barra y los widgets.
- **Barra de tareas:** transparente o de color, esquinas, margen, posición de los iconos, búsqueda y ocultación automática.
- **Tema y color:** claro, oscuro o según la hora, y color de énfasis.
- **Iconos:** accesos directos, carpetas y elementos del sistema, con archivos ICO, PNG o JPG.
- **Ventanas:** color de título, texto y borde, y forma de las esquinas.
- **Fondo:** imagen de escritorio.
- **Widgets:** reloj, calendario, sistema, notas, repositorios de GitHub y foto.
- **Perfiles:** hasta nueve, con Ctrl + Alt + 1 a 9.

## Compilar

Necesitas Windows 11 de 64 bits y [Build Tools para Visual Studio 2022](https://visualstudio.microsoft.com/es/downloads/) con C++ y el SDK de Windows. El compilador de C# ya viene con Windows.

```bat
compilar.cmd
```

El programa queda en `HKTDesk\HKTDesk.exe`. Con `compilar.cmd /exe` se recompila solo la interfaz.

## Cómo funciona

No usa drivers ni modifica archivos de Windows.

- La barra de tareas se cambia con `src/barra.cpp`, una DLL que Explorer carga mediante la API de diagnóstico XAML de Windows. Es una vía pensada para herramientas de desarrollo: una actualización de Windows puede dejarla sin efecto, y un antivirus podría avisar.
- Las ventanas usan atributos de DWM. El cambio dura mientras HKT Desk esté abierto.
- El resto usa el registro del usuario y las API del escritorio.

Antes de cada cambio se guarda el valor anterior en `HKTDesk\datos\original.json`. No borres ese archivo si quieres poder restaurar.

## Límites

- Liquid Glass desenfoca y pone brillo, pero no deforma la imagen de atrás como en los equipos de Apple. El desenfoque dura mientras HKT Desk esté abierto.
- Los programas que dibujan su propia barra de título, como Chrome, solo cambian en el borde y las esquinas.
- El widget de GitHub consulta `api.github.com` cada 15 minutos con el usuario que escribas.
