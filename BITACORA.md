# Bitácora — JAT Drop

## 14 dic 2026 — v1.0.0 (creación)
- **Pedido:** Jorge pidió "un AirPlay" para enviar y recibir archivos entre sus PCs y su teléfono.
- **Lo que eligió:** programa de PC + app Android + botón en Explorador JAT. Nombre: JAT Drop.
- **Repositorio:** Jtbarzallo/JAT-Drop (lo creó Jorge).
- **Protocolo propio (PROTOCOLO.md):**
  - Los equipos se encuentran por UDP en el puerto 53530.
  - Los archivos se envían por TCP en el puerto 53531.
  - Cada archivo se revisa con SHA-256.
- **Núcleo C#:** 20 pruebas duras. Entre ellas:
  - Nombres maliciosos, huella falsa, corte a la mitad y cancelación.
  - Dos envíos a la vez y 300 MB en 1 s dentro de la misma PC.
  - Descubrimiento, y respaldo dañado o borrado.
- **Regla de respaldo:**
  - En la PC: ajustes e historial en AppData + Documentos.
  - En el celular: preferencias + archivo en Descargas/JAT Drop.
- **GitHub Actions:**
  - PC: pruebas, el .exe, prueba de arranque (revisa que quede escuchando en el puerto 53531) y capturas.
  - Android: pruebas Kotlin, pruebas cruzadas Kotlin ↔ C#, el APK, y luego emulador Android ↔ PC en los dos sentidos con capturas.
  - Al final, publica el .exe y el .apk juntos en Releases.
