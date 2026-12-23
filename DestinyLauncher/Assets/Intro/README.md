# Aurora

Windows y Linux incluyen `emblem.zip` en el ejecutable. Contiene 156 PNG RGBA
de 512 × 512, numerados de `0000.png` a `0155.png`, que se reproducen a 60 fps.
El exterior es transparente, los destellos tienen alfa variable y el centro
de obsidiana permanece opaco. El sonido se puede desactivar en Ajustes → Juego. El emblema se reproduce
durante 2,60 segundos. El fundido con la ventana ocupa los 450 ms siguientes
y completa una secuencia de 3,05 segundos. La duración del fundido se define
en `IntroTiming`.

## Regenerar la secuencia

El [generador](../../../tools/Aurora/aurora.cjs) usa los grupos `obsidiana`,
`arbol` y `marco` del [emblema Engaste](../Brand/destiny-emblem.svg). Los
puntos de giro de las hojas corresponden al dibujo de 900 × 900 unidades.
Solo se necesita Node.js para regenerar los fotogramas. Desde la raíz del
repositorio, ejecuta

```sh
npm ci --prefix tools/Aurora
npm run --prefix tools/Aurora render
```

El resultado queda en `artifacts/aurora/emblem.zip`. Para adoptarlo, copia
ese archivo a esta carpeta. En Windows, comprueba la transparencia, la
duración, la omisión y el cierre con

```sh
dotnet run -c Release --project tools/UiSmoke -- artifacts/aurora/checks --intro-only
```

## Sonido de inicio

Windows y Linux incluyen `Dorado-Suave.wav` en el ejecutable con el identificador
interno `DestinyLauncher.Intro.Destello.wav`. La mezcla estéreo de 48 kHz y
3,05 segundos procede de `Destiny-Dorado-Suave.zip` y se reproduce desde
el primer fotograma sin normalizarla ni añadir otras capas. El interruptor
**Ajustes → Juego → Sonido de inicio del launcher** guarda la preferencia
`IntroSoundEnabled` en `launcher.json`. Su valor predeterminado es `true`.
Al desactivarlo se conserva la animación. Al saltar la intro se detiene el audio.

El [sintetizador](../../../tools/Aurora/sound.cjs) regenera la pista anterior
`Destello.wav` sin modificar Dorado Suave. No se necesita Node.js para compilar
o ejecutar el launcher.

### Mezclas de prueba

Para generar Lucero, Savia, Polvo de oro y Boreal sin modificar el sonido
instalado, usa Python con NumPy, SciPy y FFmpeg en el PATH.

```sh
python tools/Aurora/estrellas.py "ruta/Tatnik-Estrellitas.zip"
```

El generador lee las muestras WAV de la carpeta `orchestra` del ZIP de
referencia, atribuidas en su guía a VS Chamber Orchestra Community Edition
(Versilian Studios y colaboradores, CC0). Adapta el arpa, los armónicos de
cristal, las campanillas y la reverberación de la guía a la animación de
Destiny. Genera cuatro WAV en `artifacts/redesign/preflight-release/estrellas`
de 3,05 segundos, PCM estéreo de 16 bits a 48 kHz y −25,4 LUFS integrados.

Para comparar cinco campanas sintetizadas con los efectos de Savia, ejecuta
`python tools/Aurora/savia.py "ruta/Tatnik-Estrellitas.zip"`. Las pruebas
quedan en `artifacts/redesign/preflight-release/savia`. El generador de
Savia mantiene la semilla y los niveles de referencia, excluye la pista
musical y añade una única percusión tonal. El final de los cinco WAV
coincide muestra por muestra desde el inicio del reflejo.
