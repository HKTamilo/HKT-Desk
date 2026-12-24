<div align="center">

<img src="docs/icono.png" alt="Icono de HKT Desk" width="112">

# HKT Desk

**Tu Windows 11, a tu manera.**<br>
Barra de tareas, colores, ventanas, iconos y widgets desde un solo lugar.

[![Versión](https://img.shields.io/github/v/release/HKTamilo/HKT-Desk?label=versi%C3%B3n&color=E84A1C)](https://github.com/HKTamilo/HKT-Desk/releases/latest)
[![Descargas](https://img.shields.io/github/downloads/HKTamilo/HKT-Desk/total?label=descargas&color=4FC3B0)](https://github.com/HKTamilo/HKT-Desk/releases)
![Windows 11](https://img.shields.io/badge/Windows%2011-64%20bits-0078D4)

### [⬇ Descargar HKT Desk](https://github.com/HKTamilo/HKT-Desk/releases/latest/download/HKTDesk.zip)

[Estilos](#estilos) · [Música](#la-música-se-ve) · [Widgets](#widgets) · [Barra de tareas](#barra-de-tareas) · [Instalar](#instalar) · [Compilar](#compilar)

<img src="docs/portada.png" alt="Ventana de HKT Desk en la sección Estilos, junto a los widgets de reloj, música, calendario y sistema" width="100%">

</div>

## Estilos

Un clic cambia la barra, las ventanas, el color de énfasis y los widgets. Después puedes ajustar cada cosa por separado.

| Estilo | Cómo se ve |
| :-- | :-- |
| **Apple** | Dock flotante, ventanas redondeadas y azul de macOS. Respeta tu tema claro u oscuro. |
| **Sora** | Negro y naranjo, con dock flotante y borde encendido en las ventanas. |
| **Hacker** | Negro y verde, esquinas rectas y todo alineado a la izquierda. |
| **Minimalista** | Barra transparente, sin línea ni botones de más. |

Con **Liquid Glass** sumas vidrio con desenfoque y brillo a la barra y los widgets. Se combina con cualquier estilo.

Con **Colores de tu fondo**, HKT Desk saca la paleta de lo que se ve en el escritorio, también con Wallpaper Engine, y la usa en todo. Puedes volver a tus colores de antes.

## La música se ve

<div align="center">
<img src="docs/musica.gif" alt="Widget de música: la carátula es una pelota que se infla y suelta un anillo con cada golpe de bajo" width="600">
</div>

La carátula es una pelota que **late con los golpes de bajo**, y una onda sigue el sonido. Muestra lo que suena en los programas que comparten su música con Windows, como Spotify o YouTube en el navegador, y trae anterior, pausa y siguiente.

De fondo puedes ponerle una imagen tuya o la misma carátula desenfocada. Y si prefieres, cambia la pelota por un **vinilo** que gira con la carátula al centro.

El audio se analiza en memoria. No se graba ni se envía.

## Widgets

<div align="center">
<img src="docs/escritorio.png" alt="Widgets de reloj, sistema, música, notas y calendario" width="100%">
</div>

Reloj, calendario, música, sistema, notas, repositorios de GitHub y foto. Viven sobre el escritorio, detrás de tus ventanas. Arrástralos y se acomodan solos en espacios fijos, siempre alineados y sin quedar uno encima de otro. Tira de la esquina inferior derecha para agrandarlos o achicarlos. El reloj puede ser digital o análogo.

## Isla de arriba

Una isla negra pegada al borde de la pantalla con tu uso de Claude, la música, el procesador y la hora. Pasa el mouse y se abre con el detalle. Si una ventana ocupa ese lugar, queda solo una pestaña, y en pantalla completa se esconde.

## Barra de tareas

<img src="docs/barra.png" alt="Opciones de la barra de tareas: fondo, color, opacidad, esquinas y margen" width="100%">

Transparente, de color o de vidrio, en todos los monitores. Con esquinas redondeadas y margen se convierte en un dock flotante, y los iconos pueden **elevarse al pasar el mouse**, uno solo o en **ola**.

## Perfiles

<img src="docs/perfiles.png" alt="Perfiles Trabajo, Juegos y Noche, cada uno con su atajo de teclado" width="100%">

Guarda hasta nueve combinaciones y cambia entre ellas con <kbd>Ctrl</kbd> + <kbd>Alt</kbd> + <kbd>1</kbd> a <kbd>9</kbd>.

## Y además

- **Tema y color:** claro, oscuro o según la hora, y color de énfasis.
- **Ventanas:** color de título, texto y borde, y forma de las esquinas. Con el **efecto genio**, al minimizar entran en su icono de la barra.
- **Iconos:** cambia los de accesos directos, carpetas y sistema con archivos ICO, PNG o JPG, y haz que los del escritorio se eleven al pasar el mouse.
- **Inicio estilo Mac:** un panel limpio con tus aplicaciones, que se abre con la tecla Windows. El buscador también hace cuentas, abre ajustes de Windows y acepta comandos con `>`. Tamaño, colores e iconos a tu gusto.
- **Fondo:** elige la imagen del escritorio.
- **Marcha atrás:** **Restaurar Windows** deshace los cambios hechos con HKT Desk.

## Instalar

1. Descarga [**HKTDesk.zip**](https://github.com/HKTamilo/HKT-Desk/releases/latest/download/HKTDesk.zip).
2. Descomprímelo en una carpeta tuya, por ejemplo Documentos.
3. Abre `HKTDesk.exe`. Después lo encuentras buscando **HKT Desk** en Windows.

> [!NOTE]
> El programa no está firmado, así que Windows puede mostrar un aviso la primera vez. El código está completo en este repositorio, y GitHub compila cada versión a partir de él.

> [!IMPORTANT]
> Antes de borrar la carpeta, usa **Restaurar Windows** y sal desde el icono junto al reloj. Los valores originales se guardan en `datos\original.json`.

## Compilar

Necesitas Windows 11 de 64 bits y [Visual Studio 2022 o Build Tools](https://visualstudio.microsoft.com/es/downloads/) con C++ y el SDK de Windows. El compilador de C# ya viene con Windows.

```bat
git clone https://github.com/HKTamilo/HKT-Desk.git
cd HKT-Desk
compilar.cmd
```

El programa queda en `HKTDesk\HKTDesk.exe`. Con `compilar.cmd /exe` se recompila solo la interfaz.

<details>
<summary><b>Cómo funciona por dentro</b></summary>
<br>

No usa drivers ni modifica archivos de Windows.

- **Barra de tareas:** `src/barra.cpp` es una DLL que Explorer carga mediante la API de diagnóstico XAML de Windows. Es una vía pensada para herramientas de desarrollo: una actualización de Windows puede dejarla sin efecto, y un antivirus podría avisar.
- **Ventanas:** usa atributos de DWM. El cambio dura mientras HKT Desk esté abierto.
- **Inicio estilo Mac:** escucha la tecla Windows y el clic en el botón Inicio. No registra lo que escribes, y con un juego o video en pantalla completa deja de escuchar.
- **Iconos del escritorio:** HKT Desk dibuja encima una copia que se eleva y deja pasar los clics. No carga nada en Explorer para esto.
- **Efecto genio:** el compositor de Windows dibuja la ventana en franjas. No carga nada en otros programas.
- **Uso de Claude:** sale de `plan-usage-history.json`, un archivo que la app de Claude para Windows guarda en tu equipo. HKT Desk no lee claves ni conversaciones, y no envía ese dato.
- **Lo demás:** usa el registro del usuario y las API del escritorio.

</details>

<details>
<summary><b>Límites conocidos</b></summary>
<br>

- Liquid Glass desenfoca y pone brillo, pero no deforma la imagen de atrás como en los equipos de Apple.
- Los programas que dibujan su propia barra de título, como Chrome, solo cambian en el borde y las esquinas.
- La pelota y la onda siguen todo lo que suena en el equipo, no solo la canción.
- El uso de Claude aparece solo si tienes su app para Windows, y puede ir con algunos minutos de atraso.
- Las ventanas de programas abiertos como administrador se minimizan con la animación de Windows.
- El widget de GitHub consulta `api.github.com` cada 15 minutos con el usuario que escribas.

</details>

## Inspiración

La ola, el efecto genio y la isla toman ideas de [Muelle](https://github.com/crafter-station/Muelle). Los colores del fondo y los diseños de widgets, de [Norbanner](https://github.com/NobodyNot543/Norbanner). El código de HKT Desk está escrito desde cero.

<div align="center"><sub>Imágenes hechas con la propia app y datos de muestra.</sub></div>
