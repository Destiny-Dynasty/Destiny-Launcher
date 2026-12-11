# Zonas para Rich Presence

El cliente con el Core Mod envía la dimensión y las coordenadas de bloque al launcher por una conexión local. Discord recibe el texto de actividad.

Edita [rich-presence.json](https://github.com/Destiny-Dynasty/Destiny-Launcher/blob/presence-config/rich-presence.json) en la rama `presence-config` del repositorio del launcher. Con Rich Presence activada, los cambios se aplican al siguiente arranque de Minecraft. Si GitHub no responde o el JSON es inválido, el launcher usa la última copia válida o la configuración incluida.

El archivo define los textos de la pantalla del launcher, preparación, menú y juego. Para el estado dentro del mundo, se evalúan las reglas en este orden.

1. `zones` contiene las zonas por coordenadas, con la dimensión completa, el texto que se muestra y los límites inclusivos `minX`, `maxX`, `minZ` y `maxZ`. Puedes añadir `minY` y `maxY` si importa la altura. Si se superponen, gana la primera coincidencia.
2. `dimensions` contiene textos para IDs completos como `minecraft:the_end`.
3. `namespaces` contiene textos para todas las dimensiones de un mod, como `minecells`.
4. `destinyDimension` admite `{world}` para el nombre de una dimensión de Destiny sin regla propia. Las demás dimensiones usan `game`.

Mantén `schemaVersion` en `1`. La copia en `config/rich-presence.json` de la rama de código se incluye en las compilaciones iniciales. Para los cambios habituales basta con editar el archivo de la rama `presence-config`.
