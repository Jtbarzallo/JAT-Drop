# JAT Drop

Pasa archivos por WiFi entre tus PCs con Windows y tu celular Android. No usa cable, internet ni datos. Funciona como AirDrop.

## Descargar
En **Releases**:
- **JATDrop.exe**: para la PC (Windows 10 y 11). Ábrelo y listo: queda junto al reloj para recibir.
- **JATDrop.apk**: para el celular Android. Tócalo para instalarlo.

La primera vez:
- **Windows** pregunta por el Firewall: marca **Redes privadas** y toca **Permitir acceso**.
- **Android** pide permiso para mostrar avisos: toca **Permitir**.

## Cómo se usa
- **Enviar desde la PC:** arrastra archivos sobre el equipo. También puedes tocar 📄 Archivos o 📁 Carpeta, o hacer clic derecho en un archivo → Enviar a → JAT Drop.
- **Enviar desde el celular:** en la galería o en WhatsApp toca **Compartir → JAT Drop** y elige la PC. O abre JAT Drop, toca el equipo y elige los archivos.
- **Recibir:** sale un aviso preguntando si aceptas. Lo recibido queda en **Descargas/JAT Drop**.
- **Explorador JAT** también tiene un botón **📡 Enviar a…**.

## Seguridad
- Siempre pregunta antes de recibir. Puedes marcar "Aceptar siempre de este equipo".
- Revisa que cada archivo llegue completo y sin daños (huella SHA-256). Si llega dañado, lo descarta.
- Nunca pisa un archivo que ya existe y nunca escribe fuera de la carpeta JAT Drop.

## Respaldo
- **En la PC:** ajustes e historial se guardan en `%AppData%\JAT Drop` y también en `Documentos\JAT Drop\respaldo_ajustes.json`.
- **En el celular:** se guardan en `Descargas/JAT Drop/respaldo_historial_jatdrop.json` (Ajustes → Recuperar historial).

## Cómo se arma
GitHub Actions hace todo esto antes de publicar:
1. Corre las pruebas duras del núcleo en C# y en Kotlin.
2. Prueba que el celular y la PC se entienden en los dos sentidos: primero sin emulador y después con un celular Android simulado.
3. Saca capturas de pantalla.
4. Publica **JATDrop.exe** y **JATDrop.apk**.

El protocolo está en [PROTOCOLO.md](PROTOCOLO.md).

---
〰 **Jan**Oceans · JAT – Jorge Andrés Toledo · Cuenca, Ecuador · diciembre 2026
