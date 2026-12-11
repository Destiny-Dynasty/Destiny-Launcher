# Abrir el launcher desde la web

El botón de Discord usa `https://destinydynasty.site/?abrir-launcher=1`. Nginx sirve `index.html` internamente y conserva esa URL en el navegador. La página intenta abrir el protocolo y deja disponible el botón **Abrir launcher** si el navegador requiere un clic.

Coloca una copia de `index.html` en `/var/www/destiny/abrir-launcher.html`. Este bloque va dentro del servidor HTTPS de `destinydynasty.site`.

```nginx
if ($request_uri ~ "^/[?]([^&]*&)*abrir-launcher=1(&|$)") {
    rewrite ^/$ /abrir-launcher last;
}

location = /abrir-launcher {
    alias /var/www/destiny/abrir-launcher.html;
    default_type text/html;
}
```

Comprueba la configuración con `nginx -t` y recarga Nginx. La portada se sigue sirviendo normalmente al visitar `/`. Las secciones disponibles para `?seccion=` son `inicio`, `instalacion`, `ajustes` y `sesiones`.

El instalador registra `destiny-launcher:` en el sistema. Para probar la misma ruta sin instalar, abre la portable y ejecuta `DestinyLauncher.exe destiny-launcher://inicio` desde otra consola en su carpeta.
