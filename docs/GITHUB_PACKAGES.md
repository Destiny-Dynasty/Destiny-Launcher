# Distribución y actualización del modpack

El repositorio público `Destiny-Dynasty/Modpack` contiene una base compartida y reglas para Destiny, Lite y la futura edición Staff. No se mantienen tres copias del pack. La guía completa, los ejemplos de manifiestos y los comandos de publicación están en [MODPACK_VARIANTS.md](MODPACK_VARIANTS.md).

## Flujo actual

- `base/manifest.json`: catálogo común.
- `variants/*.json`: herencia, exclusiones, inclusiones y sustituciones.
- `manifests/*.json`: resultados completos, generados juntos y consumidos por el launcher.
- `Destiny-Dynasty/Mod-Releases/channels/*.json`: canales públicos independientes de cada mod propio, conservando el código privado.

`Build-PackVariants.ps1` prepara todas las variantes habilitadas. `Publish-PackVariants.ps1` publica una sola release compartida y después actualiza sus manifiestos juntos. Los archivos sin cambios reutilizan sus URLs; los nuevos assets se verifican y nunca se sobrescriben. `New-PackManifest.ps1` continúa disponible para generar el catálogo base desde una carpeta local.

Las referencias GitHub pueden fijar una release concreta o seguir `latest`. Las fijas se resuelven al publicar. Las flotantes se consultan al pulsar Jugar y se actualizan independientemente de la versión del pack. Para varios mods en el repositorio compartido se indica su `channel`.

## Comprobaciones y datos personales

Al abrir el launcher se consulta el manifiesto para comparar versiones; no se recorren ni se calculan hashes de todos los mods. Al jugar con la misma versión solo se resuelven los mods flotantes. Un cambio de versión del pack aplica diferencias respecto al índice administrado. Se conservan los archivos editados, eliminados voluntariamente y añadidos por el jugador; Reparar permite restaurar explícitamente los oficiales.

Las descargas se preparan en staging, verificando tamaño y SHA-256 antes de aplicarlas con respaldo. Los directorios administrados son `mods`, `config`, `defaultconfigs`, `resourcepacks`, `shaderpacks`, `kubejs` y `scripts`. Saves, capturas y ajustes personales no se convierten en contenido del pack.

## Mapa del mundo (paquetes de datos)

El manifiesto puede llevar un campo opcional `dataPackages` (sin subir `schemaVersion`; los launchers viejos lo ignoran):

```json
"dataPackages": [
  { "id": "map-voiomu", "repository": "Destiny-Dynasty/Destiny-Assets", "channel": "map-voiomu" }
]
```

Al pulsar Jugar, después de aplicar el modpack y antes de preparar Minecraft, `DataPackageService` lee
`raw.githubusercontent.com/<repository>/main/channels/<channel>.json` (con ETag y caché, como los mods flotantes) y deja el paquete en
`<carpeta del juego>/destinydynasty/mappack/<id>/`, sin descomprimir nada: la carpeta de juego compartida por todas las variantes, así
que hay una sola copia. Como los archivos del pack, no se toca con un Minecraft abierto en esa carpeta (`SharedGameDirectoryLock`).
En Linux se baja igual al jugar (`LinuxLauncherService`). El índice del canal:

```json
{ "schemaVersion": 1, "id": "map-voiomu", "kind": "map", "version": "2026.12.02-1",
  "lots": [ { "name": "lote-0-3.zip", "size": 14203311, "sha256": "<64 hex>",
              "url": "https://github.com/Destiny-Dynasty/Destiny-Assets/releases/download/map-voiomu-2026.12.02-1/lote-0-3.zip" } ] }
```

- `id`: `[a-z0-9][a-z0-9_-]{0,63}`, el mismo del manifiesto (nombre de la carpeta). Solo `schemaVersion` 1.
- `name`: nombre plano acabado en `.zip` (`[A-Za-z0-9._-]`), sin repetir. `size` > 0 y `sha256` en hexadecimal.
- `url`: `https://github.com/<repository>/releases/download/<cualquier tag>/…`, sin query. Un lote sin cambios conserva la URL de la
  release en que se publicó.
- Los campos de más (las teselas de cada lote para el juego, etc.) se ignoran.

Orden de una actualización: los lotes nuevos o cambiados se bajan a `<nombre>.part` y se verifican (tamaño y SHA-256, hasta 3
intentos cada uno); solo si todos están bien se mueven sobre su nombre (sustitución atómica; si el juego tiene el lote abierto, que
debe abrirlo con `FileShare.Read | FileShare.Delete`, el viejo se aparta antes como `.old`), se borran los `.zip` que salieron del
índice y los `.part` y `.old` viejos, y lo último se escribe `indice.json` (el canal byte a byte). Un lote que el `indice.json` instalado ya
garantiza (mismo nombre, tamaño y SHA-256) no se vuelve a bajar ni a calcular. Si algo falla, quedan el índice y los lotes de antes.

El mapa nunca impide jugar: un fallo se registra, se avisa («Mapa sin actualizar») y el juego genera lo que falte. Sin conexión se
queda lo instalado. Se desactiva por variante en Ajustes, «Descargar el mapa del mundo precargado»: encendido de serie en Destiny y Staff,
apagado en Lite (`DownloadMapPackages` en `launcher.json`; sin entrada, el valor de serie). Reparar no lo toca, y desinstalar una
variante tampoco: es de la carpeta compartida, como las partidas.

## Pruebas aisladas

```powershell
dotnet run --project tools/PackUpdaterSmoke -c Release
dotnet run --project tools/PackUpdaterSmoke -c Release -- --floating-only artifacts/tests/floating
dotnet run --project tools/PackUpdaterSmoke -c Release -- --data-packages artifacts/tests/data-packages
# Con red: el mapa publicado de verdad (canal y lotes de Destiny-Assets), en una carpeta temporal; 2 lotes, un número o «all».
dotnet run --project tools/PackUpdaterSmoke -c Release -- --live-data-packages artifacts/tests/live-map 2
./tools/Test-PackVariants.ps1
```

Estas pruebas usan fixtures y carpetas independientes de las instalaciones del usuario. Para comprobar una descarga real del canal público sin ejecutar el mod:

```powershell
dotnet run --project tools/PackUpdaterSmoke -c Release -- --live-github-mod artifacts/tests/live-mod
```