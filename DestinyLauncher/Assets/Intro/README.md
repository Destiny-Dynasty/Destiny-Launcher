# Aurora

Windows y Linux incluyen `emblem.zip` en el ejecutable. Contiene 183 PNG RGBA
de 512 × 512, numerados de `0000.png` a `0182.png`, que se reproducen a 60 fps.
El exterior es transparente, los destellos tienen alfa variable y el centro
de obsidiana permanece opaco. La animación es silenciosa.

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
