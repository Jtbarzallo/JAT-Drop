# Protocolo JAT Drop v1

Lo hablan igual el programa de PC (C#), la app Android (Kotlin) y Explorador JAT.
Todo va por la red WiFi de la casa/oficina: no usa internet ni servidores.

## 1. Encontrarse (UDP, puerto 53530)
Mensajes JSON en UTF-8, un mensaje por paquete:

```json
{"app":"JATDrop","v":1,"tipo":"hola","id":"<uuid>","nombre":"PC de Jorge","equipo":"pc","puerto":53531,"recibe":true}
```

- `tipo`: `hola` (estoy aquí), `busco` (¿quién está?), `adios` (me voy).
- `equipo`: `pc` o `celular`.
- Quien puede recibir manda `hola` por difusión cada 3 s y responde `hola` directo a quien manda `busco`.
- Quien solo envía (Explorador JAT) manda `busco` y escucha.
- Un equipo que no se oye en 10 s se quita de la lista.
- La difusión se manda a 255.255.255.255 **y** a la dirección de difusión de cada red (ej. 192.168.1.255), porque Windows con varias tarjetas de red a veces no usa la correcta.

## 2. Enviar (TCP, puerto 53531)
Líneas JSON terminadas en `\n` (máximo 64 KB por línea) y, entre ellas, los bytes de cada archivo.

1. Emisor → `{"tipo":"oferta","v":1,"id":"…","nombre":"Redmi de Jorge","equipo":"celular","archivos":[{"nombre":"Fotos/playa.jpg","tamano":123456}]}`
   - `nombre` puede llevar carpetas con `/` (para enviar carpetas completas).
2. Receptor (después de que la persona acepta, máximo 120 s) → `{"tipo":"respuesta","ok":true}` o `{"tipo":"respuesta","ok":false,"motivo":"Rechazado"}`
3. Por cada archivo, en orden:
   - Emisor → exactamente `tamano` bytes.
   - Emisor → `{"tipo":"fin","sha256":"<hex en minúsculas>"}`
   - Receptor → `{"tipo":"recibido","ok":true}` o `{"tipo":"recibido","ok":false,"motivo":"…"}` (si la huella no coincide, el receptor borra ese archivo).
4. Se cierra la conexión.

Cancelar = cerrar la conexión. El receptor borra el archivo a medias.

## 3. Reglas de seguridad del receptor
- Siempre pregunta antes de recibir, salvo que la persona marcó "Aceptar siempre de este equipo".
- Limpia los nombres: quita `..`, rutas absolutas, signos prohibidos de Windows y nombres reservados (CON, PRN…).
- Nunca pisa un archivo: si existe, usa `nombre (2).ext`.
- Escribe primero con un nombre temporal y solo lo deja con su nombre final si la huella SHA-256 coincide.
