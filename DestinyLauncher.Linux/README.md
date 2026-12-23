# Destiny Launcher para Linux

El proyecto Linux usa Avalonia y comparte modelos, configuración, rutas, recursos visuales y reglas de instalación con la edición WPF de Windows.

## Instalación con el asistente de Destiny

En Debian o Ubuntu, descarga el archivo `.run` de tu arquitectura (`dpkg --print-architecture`). Desde la carpeta de descarga, sustituye VERSION por el número publicado y ejecuta `sh ./destiny-launcher_VERSION_amd64.run` o `sh ./destiny-launcher_VERSION_arm64.run`. También puedes darle permiso de ejecución y abrirlo desde el explorador si tu escritorio lo permite.

Abre el asistente con tu usuario habitual. Al pulsar «Instalar launcher», el sistema solicita autorización para que APT instale el paquete y sus dependencias. Necesitas X11 o XWayland, un directorio temporal que permita ejecutar programas, pkexec y un agente gráfico de Polkit. Si falta alguno, instala el archivo `.deb` con `sudo apt install ./destiny-launcher_VERSION_amd64.deb` o su equivalente ARM64.

El asistente contiene el mismo paquete Debian que las actualizaciones. Puedes comprobar la descarga completa con el SHA-256 de la publicación antes de ejecutarla.

## Estado

- La barra superior da acceso a Inicio, Instalación, Ajustes, Tiempo de juego y el perfil. La portada, el selector de ediciones, las novedades y los medallones usan los mismos recursos que Windows.
- En Ajustes, Juego controla la resolución, el modo de ventana, la entrada automática, el sonido y la descarga del mapa por edición. Rendimiento reúne la memoria y los argumentos de Java. Cuentas y Discord permite gestionar multicuentas, vinculación y presencia.
- La descarga admite pausa y reanudación. Al cancelar se pueden conservar los archivos verificados para el siguiente intento. El arranque sigue siendo cancelable hasta detectar la ventana del proceso de Minecraft.
- Aurora comparte con Windows la secuencia de 156 fotogramas a 60 fps y un fundido de 450 ms al abrir el launcher. LibVLC reproduce Destello si está disponible y la opción **Sonido de inicio del launcher** está activa en Ajustes. El MP4 `reino-rayos-v6.mp4` se reproduce con LibVLC y conserva el póster si falla. Al minimizar, el reproductor se pausa; al ocultar la ventana o preparar el juego, se libera.
- Rutas XDG para datos, configuración, caché y registros; `--data-root` mantiene un modo aislado para desarrollo.
- Lee los manifiestos HTTPS públicos de Destiny y Destiny Lite, guarda la edición seleccionada e instala o actualiza sus archivos gestionados.
- El inicio preliminar de Microsoft abre el navegador predeterminado, recibe el callback por loopback y guarda credenciales en Secret Service. El redirect aún debe probarse con el client ID Xbox/Minecraft real.
- En X11 y XWayland, `wmctrl` identifica la ventana del proceso de Java y aplica el modo maximizado. Cuando el compositor oculta la lista de ventanas, el launcher utiliza señales del renderizador en el registro de la partida. El compositor puede limitar el maximizado.
- Java Temurin se descarga para Linux x64 o ARM64, se valida por checksum y se guarda en la caché del launcher.

## Dependencias

Requiere el SDK .NET 10 para desarrollo. La publicación autocontenida no necesita que el usuario instale .NET. La lista anotada de dependencias de ejecución y los requisitos para el instalador están en [`docs/LINUX-INSTALLER-DEPENDENCIES.md`](../docs/LINUX-INSTALLER-DEPENDENCIES.md).

El paquete `.deb` declara las dependencias de interfaz, integración de escritorio, Secret Service y video para que APT pueda resolverlas. Para preparar manualmente el Ubuntu de pruebas:

```sh
sudo apt install libx11-6 libice6 libsm6 libfontconfig1 fonts-liberation wmctrl xdg-utils libsecret-tools gnome-keyring libvlc5 libvlccore9 vlc-plugin-base vlc-plugin-video-output pkexec dpkg apt
```

En Instalación, «Mis instalaciones» permite abrir las carpetas y desinstalar cada modpack con confirmación explícita y abrir la desinstalación del paquete Debian. La desinstalación del launcher solicita autorización al sistema y conserva los perfiles, ajustes y modpacks; también puede hacerse desde el gestor de aplicaciones.

Desde la 1.3.1, el paquete Debian comprueba actualizaciones estables al abrir el launcher y muestra la versión, el tamaño y las novedades. Al pulsar «Actualizar», descarga y verifica el paquete firmado, solicita autorización administrativa con Polkit y usa APT para instalarlo sobre la versión anterior. Después vuelve a abrir el launcher con la cuenta del usuario. Los perfiles, ajustes, modpacks y mundos se conservan. Si hay una partida o una edición de ajustes en curso, el aviso espera hasta que el launcher pueda mostrarlo. El menú de los tres puntos también permite comprobar la versión del launcher instalado.

Para pasar de la 1.3.0 o anterior a la 1.3.1, instala el nuevo paquete encima una vez con `sudo apt install ./destiny-launcher_1.3.1_amd64.deb` (o el archivo ARM64 si corresponde).

## Desarrollo

```sh
dotnet run --project DestinyLauncher.Linux/DestinyLauncher.Linux.csproj
```

Para crear el paquete `.deb` y el asistente `.run` en Ubuntu, con .NET SDK 10 y `dpkg-deb` instalados:

```sh
bash tools/package-linux.sh linux-x64
```

Para ARM64, usa `bash tools/package-linux.sh linux-arm64`. Los paquetes se generan bajo `artifacts/linux/`. Los datos de usuario y las instalaciones del juego quedan fuera del paquete y se conservan al desinstalarlo.

## Comprobaciones en Linux

Con Xvfb instalado, ejecuta las pruebas sin abrir ventanas en el escritorio.

```sh
xvfb-run -a dotnet run --project tools/LinuxSmoke -c Release -- /tmp/destiny-linux-tests
xvfb-run -a dotnet run --project tools/LinuxSmoke -c Release -- /tmp/destiny-linux-tests --update-ui-only
xvfb-run -a dotnet run --project tools/LinuxSmoke -c Release -- /tmp/destiny-linux-tests --video-only
xvfb-run -a dotnet run --project DestinyLauncher.Linux -c Release -- --render-preview /tmp/destiny-home.png --page home --size 1000x620
```

Las pruebas de cuentas utilizan credenciales en memoria. La prueba de vídeo usa LibVLC. La comprobación de actualizaciones de la interfaz simula la descarga y la autorización. Para validar APT se usa un entorno desechable con su propia base de paquetes.

Otras vistas disponibles con `--page` incluyen `installation`, `manager`, `discord`, `settings`, `performance`, `connections`, `profile`, `accounts`, `account-menu`, `download`, `sessions` y `update`.
