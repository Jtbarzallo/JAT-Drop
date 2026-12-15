# MEJORAS — JAT Drop

Lista interna: revisarla antes de cada cambio y agregar aquí cada mejora nueva.

## Lluvia de ideas inicial (14 dic 2026)
**Lo que pidió Jorge:** enviar y recibir archivos entre sus PCs y su teléfono, "como AirPlay" (en realidad, como AirDrop).
Eligió: programa para PC + app Android **y** un botón en Explorador JAT. Nombre: **JAT Drop**.

**Decisiones:**
- **Sin internet:** todo va por el WiFi local. Se descartó la nube (lenta, gasta datos, privacidad).
- **Un solo protocolo para todos (PROTOCOLO.md):** los equipos se encuentran por difusión UDP y envían por TCP con verificación SHA-256.
- **TCP propio en vez de HTTP:** en Windows, HttpListener pide permisos de administrador (URL ACL) y TcpListener no.
- **Explorador JAT solo envía:** recibir queda a cargo de JAT Drop PC, para que no peleen por el puerto. El descubrimiento comparte el puerto (ReuseAddress).
- **En Android:**
  - Compartir → JAT Drop desde cualquier app (lo más natural para el usuario).
  - Un servicio en segundo plano recibe aunque la app esté cerrada.
  - La pregunta de aceptar llega como notificación con botones.

**Qué lo volvería lento o frágil (y cómo se evitó):**
- **Leer archivos completos en memoria** → se pasan por partes de 1 MB (en el celular, 256 KB).
- **La huella al final obligaría a leer el archivo dos veces** → se calcula mientras se envía.
- **Windows con varias tarjetas de red difunde por la equivocada** → también se difunde a la dirección de cada red.
- **Xiaomi/Redmi cierra apps en segundo plano** → servicio en primer plano, más un botón para pedir el permiso de batería y una guía para activar "Inicio automático".
- **El router bloquea la difusión** → botón "➕ Por IP".

**Pensado para usuarios sin experiencia:**
- Tarjetas grandes con 📱/💻.
- La X no cierra el programa de PC: queda en la bandeja y avisa una vez dónde está.
- Pregunta clara antes de recibir, con la lista de archivos y una cuenta regresiva.
- Mensajes de error que dicen qué hacer ("abre JAT Drop allá", "mismo WiFi").

**Descartado por ahora:** cifrado de la conexión (red de la casa/oficina; queda como idea), envío a varios equipos a la vez.

## Hecho en v1.0.0
- [x] Núcleo C#: descubrimiento, emisor y receptor con SHA-256, nombres seguros, respaldo de ajustes e historial (20 pruebas duras).
- [x] Programa de PC:
  - Tarjetas de equipos y arrastrar y soltar.
  - Elegir archivos o una carpeta.
  - "Enviar a" del Explorador de Windows.
  - Bandeja del sistema, iniciar con Windows y equipos de confianza.
  - Actualización automática.
  - Firma JanOceans.
- [x] App Android:
  - Equipos, Actividad y Ajustes.
  - Compartir → JAT Drop.
  - Servicio en segundo plano y arranque al prender.
  - Notificación con Aceptar/Rechazar.
  - Guarda en Descargas/JAT Drop.
  - Respaldo del historial y actualización automática.
- [x] Pruebas cruzadas Kotlin ↔ C# en los dos sentidos, más pruebas en un emulador Android contra la PC.
- [x] Capturas automáticas de la PC y del celular.
- [x] Botón "📡 Enviar a…" en Explorador JAT.

## Pendientes / ideas
- [ ] Prueba real de Jorge: su Redmi Note 11 ↔ su PC con Windows 10.
- [ ] Cifrar la conexión (TLS con código de emparejamiento).
- [ ] Enviar texto o enlaces (copiar en el celular → pegar en la PC).
- [ ] Enviar a varios equipos a la vez.
- [ ] Miniaturas de fotos en la pregunta de aceptar.
- [ ] Recibir también en Explorador JAT sin abrir JAT Drop.
