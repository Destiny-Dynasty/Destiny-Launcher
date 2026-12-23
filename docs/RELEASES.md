# Distribución y actualizaciones

Para usuarios, compartir únicamente `DestinyLauncherSetup.exe` del instalador offline.
Incluye el programa autocontenido, dependencias y avisos; no necesita un ZIP junto a él.
Instala por usuario en `%LOCALAPPDATA%\Programs\Destiny Launcher`, registra la
desinstalación en Windows y conserva juegos y preferencias al actualizar.

## Java administrado

Cada manifiesto del modpack admite `javaVersion` (entero, 21 por defecto para feeds
anteriores). `tools/New-PackManifest.ps1 -JavaVersion 21` conserva ese requisito.
Se descarga el JRE Windows x64 oficial de Eclipse Temurin, se comprueba su SHA-256,
se extrae con límites de tamaño y rutas, y se prueba `java -version` antes de activarlo.
Los archivos `legal` y avisos originales se mantienen. No se modifica PATH ni Java global.

Los runtimes se guardan en `%LOCALAPPDATA%\DestinyLauncher\cache\java`, compartidos
entre variantes con la misma versión principal. La primera preparación ocurre al
instalar/jugar, nunca en el arranque del launcher. Un runtime válido se reutiliza
sin consultas durante siete días. Después se comprueban parches de esa versión;
si falla la conexión se conserva el instalado. No se cambia de versión principal
sin cambiar el requisito del modpack. El marcador de instalación conserva la versión
principal para partidas sin acceso al manifiesto.

## Release oficial

La 2.0.0 se prepara como versión estable. El número del modpack es independiente.

### Canales de actualización del launcher

En Ajustes → Juego, «Recibir versiones beta del launcher» está desactivado por defecto. La preferencia `BetaUpdates` se guarda en launcher.json y se aplica al reiniciar. Las instalaciones existentes sin este campo siguen en el canal estable. Las portables de prueba no instalan actualizaciones.

- Estable consulta `/releases/latest` y solo acepta etiquetas públicas `vX.Y.Z` fuera de prelanzamiento.
- Beta consulta las 20 publicaciones más recientes y compara estables y prelanzamientos públicos `vX.Y.Z-beta.N`. El índice empieza en 1 y se compara como número. Se ignoran borradores, otras etiquetas y combinaciones incoherentes de etiqueta y estado.
- La versión estable tiene prioridad frente a cualquier beta del mismo número. Desactivar el canal no degrada la instalación. Se deja de ofrecer software de prueba y se espera una estable posterior a la versión instalada.
- Ambas rutas verifican el manifiesto firmado, la versión exacta, la arquitectura, el origen del instalador y su integridad.

Para preparar una beta futura en Prepare launcher release, indica por ejemplo `2.1.0-beta.1` y activa `prerelease`. Para la estable indica `2.1.0` y desactiva `prerelease`. El flujo prepara un borrador. Publica cada compilación con su propia etiqueta y su propio manifiesto firmado. La versión interna de Debian usa `2.1.0~beta.1` para que APT acepte la transición a `2.1.0`. Los archivos, la interfaz, la etiqueta y el manifiesto siguen usando el guion.

### Firma y publicación desde Actions

En **Prepare launcher release**, selecciona `main`, introduce la versión y marca
`prerelease` únicamente si lleva el sufijo `-beta.N`. Deja `publish` desactivado
para revisar el borrador en GitHub o actívalo para publicar tras verificar los 14
archivos. El modo `packages_only` genera solo los paquetes Linux y no se combina
con `publish`. SignPath es opcional e independiente de la firma del actualizador.

Antes de aprobar el entorno `launcher-release`, revisa el commit, el número de
versión y si el trabajo indica que se va a publicar. El trabajo protegido recibe
`LAUNCHER_UPDATE_PRIVATE_KEY` solo en el paso de firma y no ejecuta los instaladores.
**Verify launcher signing key** comprueba la correspondencia con la clave pública
mediante un reto en memoria, sin publicar nada. La clave de Actions no sustituye
a la copia de seguridad externa.

Las pruebas normales no suben archivos. Para descargar capturas o instaladores
de prueba, selecciona `keep_previews` al ejecutar **Build and test launcher**
manualmente. Al terminar se eliminan los archivos intermedios de publicación y
las exportaciones manuales anteriores del mismo tipo. Todos los artefactos
tienen un día de retención como respaldo. Las descargas de Releases son independientes.
Si el trabajo de firma queda pendiente más de un día, vuelve a ejecutar el flujo completo.

### Firma local de las actualizaciones

La 1.3.0 se firmó localmente. Para repetir el proceso con PowerShell 7, guarda
solo la ruta absoluta del PEM privado en `.launcher-signing-path`, en la raíz
del proyecto. Git ignora ese archivo. También puedes indicar `-SigningKeyPath`
explícitamente. Mantén el PEM fuera del
repositorio y de las carpetas de publicación.

Comprueba la clave antes de generar los paquetes desde una copia de confianza
del proyecto. Esta prueba firma un reto aleatorio en memoria y no genera archivos.

    ./tools/New-LauncherReleaseManifest.ps1 -CheckKeyOnly

Una vez compilados los instaladores definitivos, ejecuta desde la raíz del proyecto
con la distribución de carpetas del workflow y las notas en `$notas`.

    $version = '2.0.0'
    $out = 'artifacts/release/installers'
    $linux = @("artifacts/release/linux/destiny-launcher_${version}_amd64.deb", "artifacts/release/linux/destiny-launcher_${version}_arm64.deb")
    ./tools/New-LauncherReleaseManifest.ps1 -Version $version -SetupPath "$out/DestinyLauncherSetup.exe" -LinuxPackagePaths $linux -OutputPath $out -Changelog $notas

Comprueba que se han generado tres pares de archivos JSON y SIG. Si cambia
algún instalador, vuelve a generar sus metadatos antes de publicar. La firma
local no requiere configurar secretos en GitHub y no publica la versión.

### Preparación de una estable

1. Aumentar versión X.Y.Z y compilar con `tools/Publish-Launcher.ps1`.
2. Crear instalador offline con `tools/Build-Installer.ps1 -Offline -OutputPath ...`.
3. Firmar metadatos con `tools/New-LauncherReleaseManifest.ps1`. La clave privada
   permanece fuera del repositorio. La clave pública se incorpora al ejecutable.
4. Publicar una release **estable**, etiqueta `vX.Y.Z`, con `DestinyLauncherSetup.exe`,
   `launcher-update.json` y `launcher-update.sig`. Si se distribuye el web setup,
   añadir también `DestinyLauncher-win-x64.zip` y `DestinyLauncherWebSetup.exe`.
5. El launcher instalado en el canal estable consulta `/releases/latest`, autentica el manifiesto,
   descarga y verifica el instalador y, con la aceptación del jugador, se cierra,
   actualiza en su directorio y vuelve a abrirse. La actualización se muestra en su
   propia ventana. En una beta, «Ahora no» permite volver al launcher. En una actualización
   estable de Windows, Cancelar o X cierran la aplicación y, si hay
   una descarga activa, esperan su cancelación y limpieza. Los portables y las instalaciones experimentales no reciben
   actualizaciones automáticas. No se publican contraseñas ni claves en las releases.

La firma RSA del canal de actualización no es una firma Authenticode de Windows.
SmartScreen puede seguir mostrando un editor desconocido hasta disponer de una
firma de editor reconocida y reputación suficiente.

El changelog se incluye en los metadatos firmados mediante
`New-LauncherReleaseManifest.ps1 -Changelog @('Primer cambio.', 'Segundo cambio.')`.
Admite hasta ocho notas de 240 caracteres. Los manifiestos antiguos siguen siendo
compatibles y ocultan la sección si no contienen notas. El workflow de release ofrece
el campo `changelog`, con una nota por línea.

## Distribución Windows y Linux desde 1.2.0

La versión 1.2.0 publica Windows y Linux en una misma release estable, por indicación
del propietario. Se conserva el contrato de actualización Windows: `launcher-update.json`,
`launcher-update.sig` y `DestinyLauncherSetup.exe`. Linux utiliza manifiestos y firmas
por plataforma (`launcher-update-linux-x64` y `launcher-update-linux-arm64`) y paquetes
Debian separados. El código fuente de la etiqueta corresponde a los paquetes publicados.
Las notas históricas siguientes describen el plan anterior y quedan sustituidas por
esta distribución conjunta.

## Plan histórico de compatibilidad Linux

La versión Windows puede publicarse antes del port Linux sin necesitar otra
actualización para incorporar ese port. Se mantiene su contrato actual: este
repositorio distribuye el canal Windows mediante `/releases/latest`, con
`launcher-update.json`, `launcher-update.sig`, plataforma `win-x64` y
`DestinyLauncherSetup.exe`. No cambiar esos nombres, esquema ni clave de firma
para introducir Linux.

La distribución Linux tendrá un repositorio/canal de releases independiente,
que se creará durante el port. No publicar releases exclusivas de Linux como
Latest de `Destiny-Dynasty/Destiny-Launcher`: el cliente Windows consulta esa
release y espera los metadatos e instalador Windows. El repositorio de código
puede seguir siendo compartido; separar distribución no exige duplicar código.

Los manifiestos del modpack y el acceso Discord se pueden reutilizar en Linux.
Mantener el contrato consumido por Windows; cualquier recurso específico de Linux
se resolverá desde el cliente Linux o mediante un manifiesto separado, sin
introducir binarios nativos Linux en la lista de archivos común. Los JAR también
deben validarse en Linux: compartir manifiesto no garantiza compatibilidad de
todos los mods con ambos sistemas.

La adaptación de interfaz, Java, rutas, credenciales, login y actualización Linux
se hará en el port. No incorporar dependencias ni payloads Linux al instalador
Windows. Esto deja preparada la distribución; no supone que exista ya un cliente
Linux funcional. No publicar ninguna release sin autorización del propietario.

## Prueba repetible aislada

`tools/UpdatePreview` utiliza el diálogo y descargador de producción y un transporte
HTTP de prueba con una clave efímera. Resuelve una release firmada, muestra progreso,
ejecuta un instalador experimental real y reinicia el launcher instalado. No introduce
URLs de prueba ni excepciones de firma en la aplicación distribuida.

Las carpetas `artifacts/release-validation/update-demo/old` y `new` deben contener los
instaladores de origen y destino compilados con `-Experimental -Offline` y el mismo `-DataRoot`
aislado. El programa solo acepta destinos dentro de `artifacts`; se puede repetir
para volver a observar el aviso y el proceso completo. No compartir esta herramienta
con los jugadores: distribuir el instalador oficial.
