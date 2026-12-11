# Zonas para Rich Presence

El cliente con el Core Mod envía la dimensión y las coordenadas de bloque al launcher por una conexión local. Discord recibe el texto de actividad.

Guarda el archivo como `config/destinydynasty/launcher-presence-zones.json` dentro de la carpeta de juego. El launcher lo lee al empezar cada partida. Puedes distribuirlo con los archivos de configuración de los modpacks.

```json
[
  {
    "dimension": "destinydynasty:paradei",
    "name": "Sala de ejemplo",
    "minX": 20, "maxX": 40,
    "minY": 5, "maxY": 18,
    "minZ": -100, "maxZ": -75
  },
  {
    "dimension": "destinydynasty:paradei",
    "name": "Ciudad de ejemplo",
    "minX": 0, "maxX": 70,
    "minZ": -140, "maxZ": -60
  }
]
```

Los límites son inclusivos y el rango Y es opcional. Si hay coincidencias superpuestas, gana la primera entrada. Coloca la zona más específica antes de la general. Fuera de las zonas configuradas se muestra el nombre del mundo cuando se reconoce la dimensión. Las coordenadas del ejemplo sirven para probar el formato.
