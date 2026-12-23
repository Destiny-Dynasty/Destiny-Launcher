# Destiny Launcher

Esta rama prueba un rediseño de la interfaz WPF de Windows a partir de `c73b51b`. Para distribuir el launcher a jugadores se sigue usando el instalador de la release estable.

### Probar el rediseño sin cambiar la instalación habitual

Con el SDK de .NET 10 en Windows, ejecuta desde la raíz del repositorio

```powershell
.\tools\Publish-Launcher.ps1 -Experiment -PortableTest -OutputPath .\artifacts\redesign\portable
.\artifacts\redesign\portable\DestinyLauncher.exe
```

Con estos parámetros el ejecutable guarda por defecto su configuración, cuentas, caché y juego en `datos-prueba` junto al propio ejecutable. La copia portátil arranca sin los perfiles de la instalación habitual. Si se reproduce la intro, la línea `Aurora WPF` en `datos-prueba/logs` resume los cambios de fotograma entregados a WPF y su mayor intervalo. Estas cifras no miden directamente el refresco físico de la pantalla. La descarga del modpack es real si se confirma en Instalación. Para previsualizar estados simulados, usa las pruebas de interfaz descritas más abajo.

Launcher de escritorio para el modpack Destiny, construido con WPF y .NET 10.

La adaptación para Linux se desarrolla por separado con Avalonia. La rama `linux-port` comparte la lógica central de instalación y autenticación, y mantiene el ejecutable WPF de Windows separado. Consulta [DestinyLauncher.Linux](DestinyLauncher.Linux/README.md) para ver requisitos y el estado de la vista previa.

## Desarrollo

- Proyecto: `DestinyLauncher/DestinyLauncher.csproj`
- Compilación local: `dotnet build DestinyLauncher/DestinyLauncher.csproj -c Release`
- Publicación para Windows x64: `tools/Publish-Launcher.ps1`
- Publicación de prueba sin tocar `publish/`: `tools/Publish-Launcher.ps1 -Experiment` (salida en `publish-experiment/`).
- La salida de publicación se reemplaza en `publish/`; no se versiona en Git.
- La publicación es autocontenida para Windows x64 y genera un solo ejecutable, sin requerir una instalación de .NET.
- Destiny consulta `Destiny-Dynasty/Modpack/main/manifests/destiny.json`, con los archivos alojados en las releases de ese repositorio.
- Destiny Lite consulta `Destiny-Dynasty/Modpack-Lite/main/manifests/destiny-lite.json`. El repositorio está preparado para su primera publicación; mientras no exista un pack real no se publica un manifiesto vacío ni una versión ficticia.

## Datos del usuario

Al arrancar se reproduce [Aurora](DestinyLauncher/Assets/Intro/README.md), una animación de unos tres segundos en la que el árbol de Engaste crece sobre una medalla con el exterior transparente. Conserva la textura interior del emblema y se reproduce sin sonido. Un clic sobre el logo o Escape la omite; cerrar la intro cancela el arranque. Si Windows tiene las animaciones desactivadas, se abre directamente el launcher. Los fotogramas PNG con alfa están empaquetados dentro del ejecutable, sin reproductores ni códecs externos. La ventana principal se construye mientras se prepara el primer fotograma. La reproducción empieza al terminar esa carga y los fotogramas se liberan al cerrar la intro; las vistas previas de desarrollo no reproducen la intro. `tools/UiSmoke` con `--intro-only` comprueba recursos, transparencia, duración, omisión y cierre.

`dotnet run --project tools/StartupSmoke/StartupSmoke.csproj -c Release -- --data-root E:\Destiny\Launcher\artifacts\startup-smoke\data` comprueba el arranque real, que el logo preceda a la ventana principal y que cerrar esta última termine la aplicación. Guarda el resultado en `artifacts/startup-smoke/startup-result.json`. El campo `preparedWhileHidden` confirma que la ventana nativa y el botón principal ya tienen su disposición inicial al entrar en la intro. El campo `cadence` registra los fotogramas observados en WPF, cuántos aparecen en los primeros 1250 ms (75 a 60 fps) y el mayor intervalo entre ellos.

La configuración, el perfil, la caché y los logs del launcher se guardan bajo `%LOCALAPPDATA%\DestinyLauncher`, separados de los archivos de la aplicación. Las tres ediciones usan una sola carpeta de juego, por defecto `%APPDATA%\.minecraft\versions\DestinyDynasty`; mundos, `options.txt`, capturas, datos de Distant Horizons, assets y bibliotecas se comparten. Cada edición conserva su carpeta de mods y contenido administrado: `DestinyDynasty`, `DestinyDynasty-Lite` y `DestinyDynasty-Staff`. La carpeta de juego se puede cambiar desde Ajustes.

En Ajustes se edita únicamente la carpeta base, por defecto `%APPDATA%\.minecraft\versions`. El nombre final se muestra bloqueado y se añade al guardar. La configuración conserva la ruta completa para mantener la compatibilidad; si ya había una instalación con un nombre personalizado se conserva ese nombre. Abrir o guardar otros ajustes no mueve ni renombra archivos existentes.

Los argumentos de Java se guardan en `JavaArguments` y se aplican a ambas variantes. «Restablecer» devuelve el campo a `-XX:+UseG1GC -XX:MaxGCPauseMillis=200`; los cambios se aplican con «Guardar ajustes». Se usa una base conservadora de G1 para Java 17, de acuerdo con las [recomendaciones de Oracle](https://docs.oracle.com/en/java/javase/17/gctuning/garbage-first-garbage-collector-tuning.html), sin prometer mejoras universales de rendimiento ni fijar tamaños de regiones o generaciones. La RAM sigue generando `-Xmx` desde su selector, salvo que el usuario lo indique explícitamente entre sus argumentos. Un campo vacío desactiva estos extras, manteniendo los argumentos obligatorios del perfil y del sistema. Los argumentos admiten comillas dobles y rutas de Windows con espacios; los errores de comillas se muestran al guardar.

El launcher descarga Minecraft Java 1.20.1, instala Fabric y después sincroniza los archivos del modpack desde su manifiesto. Fabric carga los mods desde la carpeta específica de la edición seleccionada mediante `fabric.modsFolder`. Antes de jugar se aplican las configuraciones guardadas para esa edición; cuando se cierra Minecraft, se guardan todos sus cambios, incluidos los archivos personalizados y los archivos nuevos. Las configuraciones de Destiny se guardan en `.destiny-profile-data/destiny`; Lite y Staff las conservan en sus carpetas de perfil. Un registro recuperable conserva cambios si el launcher o el juego se cierra inesperadamente, y el launcher impide cambiar de perfil si detecta que Minecraft sigue abierto. Consulta Fabric Meta para elegir el loader estable más reciente compatible con Minecraft 1.20.1 y guarda esa selección durante 24 horas; si el servicio no está disponible, utiliza la versión fijada en el manifiesto o la configuración.

La sección **Juego** de Ajustes agrupa el modo de ventana, la resolución y «Entrar automáticamente al servidor». Permite elegir Ventana (1280 × 720 por defecto), Maximizada o Pantalla completa. La resolución editable se aplica al modo Ventana y admite anchos de 640 a 7680 y altos de 360 a 4320 píxeles. Maximizada usa el área de trabajo del escritorio; Pantalla completa activa el modo de Minecraft. Al volver a Ventana se desactiva también el `fullscreen` guardado por Minecraft, conservando el resto de `options.txt`, incluido el idioma. Los valores se guardan junto a los ajustes existentes y se aplican a ambas variantes. La sección **Rendimiento** reúne la RAM y los argumentos de Java. **Cuentas y Discord** contiene Multicuentas, la vinculación y la visibilidad de la actividad. Cambiar de sección conserva los cambios pendientes. Si falla la validación al guardar, se muestra la sección del campo afectado.

«Entrar automáticamente al servidor» controla la conexión a Destiny Dynasty al iniciar Minecraft. Está desactivada por defecto para configuraciones nuevas; se conserva la preferencia de los jugadores existentes. Desactivarla omite los argumentos de conexión y permite iniciar el juego en su menú.

En la primera instalación se crea `options.txt` compartido con `lang:es_es` (español de España), únicamente si todavía no existe ese archivo. Las instalaciones existentes, los reintentos con preferencias ya guardadas y las actualizaciones no sobrescriben el idioma ni otras opciones del jugador.

Al actualizar desde una versión anterior, los mundos, capturas, datos de Distant Horizons y archivos reutilizables de Lite y Staff se trasladan a la carpeta común. Si un mundo o una carpeta de servidor DH ya existe con el mismo nombre, la copia anterior se conserva con el sufijo de la edición, por ejemplo `Mi mundo (Lite)` o `Servidor (Staff)`. Los configs de cada edición se inicializan desde sus carpetas actuales y permanecen independientes.

## Versiones, perfiles y skins

Al abrir el launcher o cambiar de variante solo se lee `destiny-installed.json` y se consulta el manifiesto remoto. No se enumeran ni se calculan hashes de los mods. Jugar vuelve a consultar la versión; si coincide, inicia la instalación existente sin reparar el modpack. Los archivos básicos de Minecraft y las bibliotecas de Fabric siguen preparándose al lanzar el juego.

Si cambia la versión del manifiesto, se prepara la actualización al pulsar Jugar/Actualizar. Solo se inspeccionan los archivos cuyo contenido cambió en el manifiesto y los candidatos a eliminación. Se conservan las modificaciones y eliminaciones locales, así como los archivos añadidos por el jugador y las colisiones con archivos que el launcher no gestiona. Las descargas nuevas mantienen la validación de tamaño y SHA-256, la preparación temporal y la recuperación ante errores. Para distribuir un cambio del modpack hay que incrementar su versión en el manifiesto; republicar archivos con el mismo número no obliga a reparar instalaciones existentes.

Multicuentas está desactivado inicialmente. El perfil offline existente se conserva. Al activarlo en Ajustes, el perfil de la cabecera ofrece un menú con las cuentas guardadas y «Gestionar cuentas». El gestor añade o elimina nombres de 3 a 16 letras, números o guiones bajos, sin duplicados por mayúsculas/minúsculas. Sus cambios se aplican solo con Guardar. Eliminar la cuenta activa selecciona la primera restante; eliminar todas exige introducir un nombre válido para jugar. Desactivar la opción conserva la lista y restaura la edición sencilla del nombre. El perfil local puede usarse sin iniciar sesión con Microsoft.

Las cabezas se obtienen de la textura pública de Mojang correspondiente al nombre y se recortan con su capa de sombrero. La imagen verificada se guarda bajo `cache/player-heads` y se muestra desde disco antes de refrescar. La caché dura siete días; un fallo conserva la imagen anterior y retrasa seis horas el siguiente intento. Los nombres sin textura pública usan la inicial del perfil y nunca guardan un Steve de respaldo devuelto por un renderizador externo. Las skins de servicios privados del servidor no se consultan.

## Pruebas de interfaz y aislamiento

Para abrir una sesión con configuración, caché, registros e instalaciones de prueba independientes:

```powershell
.\publish\DestinyLauncher.exe --data-root E:\Destiny\Launcher\artifacts\ui-refinement\manual-data
```

En una raíz nueva, Destiny se instala dentro de `instances/Destiny` y Lite dentro de `instances/Destiny-Lite`. La ventana indica `DATOS AISLADOS`. Sin este argumento se conservan las rutas habituales del launcher. Los comandos de renderizado también usan datos temporales aislados.

```powershell
dotnet run --project tools/UiSmoke/UiSmoke.csproj -c Release -- artifacts/ui-refinement
dotnet run --project tools/UiSmoke/UiSmoke.csproj -c Release -- artifacts/ui-headless --headless
dotnet run --project tools/PackUpdaterSmoke/PackUpdaterSmoke.csproj -c Release
```

Ambos requieren el SDK de .NET 10. `UiSmoke` verifica estados, exclusividad de variantes, validación, persistencia, contraste y distribución, y guarda capturas WPF y un informe JSON. `--remote-skin` permite comprobar además el servicio externo de cabezas con un perfil de prueba. Los estados instalados y de descarga de estas capturas son fixtures explícitos; no descargan Minecraft. Los renderizados a 100/125/150/200 % comprueban la resolución de salida, no sustituyen una prueba manual cambiando la escala de Windows o moviendo la ventana entre monitores.

`--headless` usa únicamente controles WPF desconectados, sin mostrar o activar ventanas, crear una fuente de presentación ni inyectar entrada. Comprueba el selector de RAM, la visibilidad condicional de mensajes y la acción de carpeta mediante un delegado de prueba; no abre el Explorador. Permite revisar estos cambios sin interrumpir una partida. Los PNG se renderizan en memoria y no sustituyen la revisión visual de la aplicación real.

`PackUpdaterSmoke` utiliza respuestas HTTP en memoria y archivos temporales: comprueba instalación, actualización incremental, ediciones locales, rechazo de descargas corruptas, rutas protegidas y cancelación. No necesita manifiestos públicos ni toca partidas existentes.

La distribución futura de Lite se prepara en [Destiny-Dynasty/Modpack-Lite](https://github.com/Destiny-Dynasty/Modpack-Lite). Su README incluye el orden de publicación y un preparador de manifiestos y archivos para Releases. La primera publicación real habilitará Lite en el launcher sin recompilarlo; actualizar Lite no cambia el feed ni la instalación de Destiny completo.

Los colores y controles compartidos están en `DestinyLauncher/Themes/DestinyTheme.xaml`; los mensajes y acciones según el estado real están en `Models/LauncherPresentation.cs`. Las transiciones breves de `UiMotion.cs` consultan la preferencia de animación de Windows. La selección de variante solo persiste la elección y consulta el manifiesto; la descarga empieza con la acción principal.

Inicio presenta el pack activo, el perfil y la acción principal. La selección de Destiny, Destiny Lite y, con autorización, Destiny Staff está en **Instalación**. Se abre desde la cabecera o pulsando la edición situada encima del botón principal. El reloj junto al perfil abre el historial local de partidas.

**Instalar** y **Actualizar** preparan Java, Minecraft, Fabric, los mods y el mapa según los ajustes. Terminan en **Jugar** sin abrir Minecraft, renovar credenciales ni crear una sesión en el historial. El perfil se pide al pulsar **Jugar** si hace falta.

La cabecera muestra el emblema del árbol a 43 unidades de WPF. Inicio usa la marca Engaste con el árbol y las letras en oro labrado. El vídeo y el fondo estático comparten el mismo paisaje. El marco usa un radio de 18 px, con recorte del contenido y región nativa de `WindowChrome`.

Los originales vectoriales están en [Assets/Brand](DestinyLauncher/Assets/Brand). Al cambiar la marca, exporta `destiny-emblem.svg` (900 × 900) y `destiny-dynasty.svg` (1876 × 1436) como PNG transparentes del mismo nombre en esa carpeta. Windows, Linux y el instalador comparten esas imágenes. Para regenerar el icono de Windows, ejecuta `.\tools\Generate-LauncherIcon.ps1` desde la raíz del repositorio.

La ventana tiene tamaño fijo: 1000 × 620 unidades de WPF, respetando el escalado de Windows. Si el área útil del escritorio es menor, se ajusta una sola vez al abrir y queda bloqueada en ese tamaño. Solo permite mover, minimizar y cerrar; no hay botón de maximizar ni bordes redimensionables. `WindowWorkArea.cs` bloquea también los comandos nativos de maximización y cambio de tamaño, incluido el doble clic en la barra de título. Las herramientas de vista previa conservan el cambio programático de tamaño para verificar distribución y escalado sin afectar a sesiones reales.

La línea bajo la acción principal muestra el estado y la versión. Si hay una actualización, muestra el cambio entre versiones. Durante una descarga, el porcentaje indica el progreso de la etapa que se puede medir. Si se desconoce el total se omite el porcentaje. Instalación ofrece «Abrir carpeta» para la carpeta de juego compartida cuando existe, sin crear directorios. Ajustes conserva etiquetas y validaciones; la barra rápida de RAM incluye divisiones discretas cada 2 GB, sin números ni puntos adicionales, permite pasos de 1 GB y mantiene la entrada manual del rango admitido por el backend. Los iconos de Inicio, Instalación, Ajustes y carpeta usan los SVG de `Assets`, convertidos a geometrías WPF con el color heredado del control.

## Opciones del juego y reparación

El botón de menú junto a Jugar ofrece ajustes, acceso directo en el escritorio, capturas, consulta manual de actualizaciones y reparación. Las capturas se guardan en `screenshots` de la carpeta de juego compartida. El acceso directo abre el launcher con la variante elegida (`--edition Destiny` o `--edition DestinyLite`); si la sesión usa `--data-root`, se conserva también esa raíz para mantener su aislamiento. No inicia Minecraft automáticamente.

La instalación se reconoce por su `destiny-installed.json`. Si desaparece la instancia o ese marcador, figura como no instalada. Borrar mods conservando el marcador no cambia su versión ni dispara una reparación automática. La revisión al abrir continúa siendo únicamente de versiones.

«Reparar modpack» requiere confirmación y consulta el manifiesto actual de la variante. Verifica todos sus archivos oficiales y restaura los que falten o estén modificados, incluidas las configuraciones distribuidas con el modpack. Por defecto conserva archivos externos. La casilla «Borrar mods de terceros» empieza desmarcada; al activarla, elimina únicamente archivos dentro de `mods` que no figuren en el manifiesto, incluidos los de subcarpetas. Mundos, capturas, `options.txt`, servidores y otros datos personales no se incluyen en la reparación. Los archivos oficiales obsoletos se retiran si permanecen sin modificar.

La reparación prepara todas las descargas y comprueba tamaño y SHA-256 antes de reemplazar o borrar archivos. Si falla su aplicación, intenta restaurar los archivos anteriores; si alguna restauración también falla, conserva las copias y muestra su ruta. No recorre enlaces a carpetas externas ni permite reparar archivos oficiales a través de enlaces. Una lista oficial vacía no autoriza la limpieza de mods. La operación no inicia Minecraft.

## Durante la partida

La ventana permanece visible mientras comprueba, descarga y prepara los archivos, y muestra «Iniciando Minecraft» durante la carga inicial de Java y los mods. Solo se oculta cuando el proceso expone una ventana visible; en modo Maximizada la maximiza en ese momento. El observador de arranque termina al encontrarla, al salir el proceso o a los tres minutos (si no apareció, conserva el launcher visible). Después espera el cierre con `Process.WaitForExitAsync`, mediante una notificación del sistema operativo, sin sondeos ni un hilo bloqueado durante la partida. Al cerrar Minecraft, guarda las configuraciones modificadas para ese perfil. Luego vuelve a mostrar y activar la ventana en su tamaño normal; un código de salida distinto de cero se muestra como error y permite reintentar. Un fallo anterior al arranque mantiene el launcher visible.

Mientras está oculto no hay temporizador del carrusel, animación de progreso ni peticiones pendientes de novedades o skins. Los botones de juego e instalación permanecen bloqueados durante esa sesión. Se conserva únicamente una cola de hasta 16.384 caracteres de la salida de error de Java, con lectura asíncrona y sin escribir cada línea al disco. Si el juego termina con error, se guarda en `%LOCALAPPDATA%\DestinyLauncher\logs\minecraft-startup-*.log`, incluso si Minecraft no alcanzó a crear `logs/latest.log`. Minecraft mantiene sus registros habituales en la carpeta de juego compartida. El launcher conserva en memoria la interfaz para recuperarla rápidamente; su consumo de RAM no puede ser cero. No se fuerza el vaciado de memoria de Windows ni se cierra Minecraft si termina el launcher.

`UiSmoke` también comprueba ocultación, espera sin bloquear WPF, retorno normal, salida con error, proceso ya terminado, sesiones consecutivas y pausa del carrusel durante más de cinco segundos. Usa procesos auxiliares propios y datos aislados, sin arrancar Java ni modificar partidas reales. Guarda una muestra de CPU y memoria del proceso de pruebas; no equivale a una medición de una partida real.

La preparación de Fabric instala el perfil de la versión estable seleccionada mediante la sobrecarga explícita `(minecraftVersion, loaderVersion, instance)`, y después ejecuta `MinecraftLauncher.InstallAsync(profile)` para descargar también loader, intermediary, Mixin y ASM antes del arranque. Escribir solamente el JSON de Fabric no instala esas bibliotecas. La siguiente ejecución repara las dependencias que falten sin borrar el modpack ni las partidas.

Ese perfil hereda e instala los archivos base de Minecraft en una sola pasada, sin ejecutar además una instalación redundante de vanilla. Con ambos perfiles locales válidos se reutilizan sus JSON sin descargar el catálogo de Mojang ni regenerar el perfil de Fabric. La selección estable de Fabric se guarda durante 24 horas; después se vuelve a consultar y, si falla, se conserva el fallback del manifiesto o la configuración. Se mantienen las comprobaciones de integridad de las bibliotecas y los assets de Minecraft, sin imponer los mods oficiales del pack al jugar. El log mide por separado la preparación y la espera hasta la primera ventana, para distinguir trabajo del launcher de la carga del propio modpack.

`dotnet run --project tools/MinecraftSmoke/MinecraftSmoke.csproj -c Release -- artifacts/minecraft-smoke --live-fabric` verifica esa secuencia con HTTP simulado y, opcionalmente, descarga las bibliotecas reales de Fabric en una instancia de prueba mínima. No instala ni ejecuta el modpack del usuario. Si encuentra el Java ya instalado, lo usa para reproducir el fallo de clase ausente en una carpeta aislada y comprobar la captura del error.

## Comunidad

En la parte inferior de Inicio se encuentran los enlaces a la [web oficial](https://destinydynasty.site), [Discord](https://dsc.gg/destiny-dynasty-mc), [YouTube](https://www.youtube.com/@destiny_dynasty), [X](https://x.com/DestinyDynasty_) y Tatnik Host. Tienen etiquetas accesibles, foco de teclado y tooltips; no cambian la vista ni la selección del modpack. Los trazados vectoriales proceden de Simple Icons (CC0) y se incluyen directamente en `IconGlyphs.cs`, sin descargas de iconos en tiempo de ejecución.

## Novedades del launcher

El carrusel de Inicio consume [news.json](https://data.destinydynasty.site/news.json). El [repositorio público de datos](https://github.com/Destiny-Dynasty/Static-Data) contiene las noticias, las imágenes y la configuración de conexión. Si falla el transporte HTTPS de Pages o responde con un error 5xx, el launcher intenta leer el mismo archivo de la rama `main` desde GitHub Raw. No se incluyen credenciales.

### Dirección y estado de Minecraft

Edita [launcher/server.json](https://github.com/Destiny-Dynasty/Static-Data/blob/main/launcher/server.json) para cambiar el destino. Con `port: 25565`, el juego y el indicador de Inicio pueden seguir el SRV de Minecraft del dominio público. Para un destino directo usa su puerto real. El indicador hace una consulta de estado de Minecraft Java por minuto mientras Inicio está visible, sin RCON. Un fallo de consulta no impide jugar.

La opción local de entrar automáticamente sigue desactivada por defecto. Solo se aplica cuando `autoJoinEnabled` es verdadero y `maintenance` es falso. La configuración se reutiliza durante cinco minutos. Ante un fallo se admite la última copia válida de hasta 24 horas y se reintenta al minuto. Sin una configuración válida se abre el menú de Minecraft.

La imagen cambia aproximadamente cada cinco segundos. Las flechas están siempre visibles si hay varias noticias. El texto breve aparece al pasar el cursor o dar foco con el teclado. Al avanzar, la imagen nueva entra desde la derecha mientras la anterior sale por la izquierda; al retroceder se invierte el sentido. Ambas recorren el ancho completo y frenan suavemente al final. Los indicadores permiten seleccionar una noticia. Hover, foco, ventana inactiva/minimizada y operaciones del juego pausan el temporizador. Con movimiento reducido del sistema se usa navegación manual sin transiciones.

`Services/NewsFeedService.cs` descarga el feed y sus imágenes en segundo plano. Guarda la última versión válida dentro de `cache/news`, valida HTTPS, tamaño y formato, y limita el contenido a ocho banners con textos de hasta 90 caracteres. Al fallar la red conserva la caché; sin caché incluye tres noticias con sus portadas y enlaces. Un feed válido con `items: []` oculta el carrusel. Las novedades nunca alteran el estado de instalación ni bloquean Jugar.

```powershell
dotnet run --project tools/NewsFeedSmoke/NewsFeedSmoke.csproj -c Release
dotnet run --project tools/NewsFeedSmoke/NewsFeedSmoke.csproj -c Release -- --live
```

La primera prueba usa respuestas HTTP en memoria y datos temporales. `--live` comprueba además el feed público y sus dos muestras actuales. `tools/UiSmoke` comprueba la navegación del carrusel y su separación del logo, perfil y acción principal en los tamaños de ventana de prueba.

## Distribución

El instalador online y su proceso de publicación se mantienen en `installer/` y `tools/`. Este repositorio es público y sirve también para alojar los paquetes en GitHub Releases. El setup descarga `DestinyLauncher-win-x64.zip` desde la última release pública; el archivo debe existir allí antes de distribuir el instalador.

## Modpack compartido y mods propios

Consulta [la guía de variantes](docs/MODPACK_VARIANTS.md) para componer Destiny/Lite/Staff desde una base y publicar mods propios con releases fijas o latest. El código privado de los mods no se distribuye con los JAR.

Vinculación opcional y acceso Staff: [Discord](docs/DISCORD_STAFF.md).
