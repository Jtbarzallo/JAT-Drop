#!/bin/bash
# Pruebas en un celular Android simulado (emulador) contra el programa de prueba de PC, y capturas de pantalla.
set -x
APK="$1"; PR="$2"; PKG=ec.jat.drop.prueba; ACT=ec.jat.drop
FALLAS=0
adb install -r -g "$APK" || exit 1
adb shell settings put global window_animation_scale 0
adb shell settings put global transition_animation_scale 0
adb shell settings put global animator_duration_scale 0

# --- 1) PC → Android: el celular recibe (aceptar automático solo en la versión de prueba) ---
adb shell am start -n $PKG/$ACT.MainActivity --ez auto_aceptar true
sleep 10
adb forward tcp:54540 tcp:53531
mkdir -p "/tmp/emu/Envio PC/sub"
head -c 3000000 /dev/urandom > "/tmp/emu/Envio PC/foto pc ñ.jpg"
echo "nota desde la PC" > "/tmp/emu/Envio PC/sub/nota.txt"
if dotnet "$PR" enviar 127.0.0.1 54540 "/tmp/emu/Envio PC" | tee /tmp/emu_envio.log | grep -q "^ENVIADO"; then
  echo "OK PC → Android (huella SHA-256 verificada por el celular)"
else
  echo "FALLA PC → Android"; cat /tmp/emu_envio.log; FALLAS=$((FALLAS+1))
fi
adb shell ls -la "/sdcard/Download/JAT\ Drop/Envio\ PC/" "/sdcard/Download/JAT\ Drop/Envio\ PC/sub/" || true

# --- 2) Android → PC: el celular envía a la PC (10.0.2.2 = la PC vista desde el emulador) ---
dotnet "$PR" recibir /tmp/emu_rec 54541 1 > /tmp/emu_rec.log 2>&1 &
RP=$!
sleep 4
adb shell am force-stop $PKG
adb shell am start -n $PKG/$ACT.MainActivity --es enviar_a 10.0.2.2:54541
for i in $(seq 1 90); do kill -0 $RP 2>/dev/null || break; sleep 1; done
if kill -0 $RP 2>/dev/null; then kill $RP; CODIGO=9; else wait $RP; CODIGO=$?; fi
cat /tmp/emu_rec.log
if [ $CODIGO -eq 0 ] && [ -f "/tmp/emu_rec/Prueba desde Android ñ.bin" ] && [ -f "/tmp/emu_rec/Carpeta Android/nota.txt" ]; then
  echo "OK Android → PC"
else
  echo "FALLA Android → PC"; FALLAS=$((FALLAS+1))
  adb shell cat /sdcard/Android/data/$PKG/files/resultado_envio.txt || true
fi

# --- 3) Capturas de pantalla con datos de ejemplo ---
pip install --quiet pillow >/dev/null 2>&1 || true
captura() {
  sleep 5
  adb exec-out screencap -p > "/tmp/cap_$1.png"
  python3 -c "
from PIL import Image; import base64, io, sys
im = Image.open('/tmp/cap_$1.png').convert('RGB'); w, h = im.size
im = im.resize((540, int(h * 540 / w))); b = io.BytesIO(); im.save(b, 'JPEG', quality=85)
print('IMG_android_$1:' + base64.b64encode(b.getvalue()).decode())"
  adb shell am force-stop $PKG
}
adb shell am force-stop $PKG
adb shell am start -n $PKG/$ACT.MainActivity --ez demo true --es pantalla equipos; captura 1_equipos
adb shell am start -n $PKG/$ACT.MainActivity --ez demo true --es pantalla compartir; captura 2_compartir
adb shell am start -n $PKG/$ACT.MainActivity --ez demo true --es pantalla pregunta; captura 3_pregunta
adb shell am start -n $PKG/$ACT.ActividadActivity --ez demo true; captura 4_actividad
adb shell am start -n $PKG/$ACT.AjustesActivity; captura 5_ajustes
adb pull /sdcard/Android/data/$PKG/files/errores.txt /tmp/errores_android.txt 2>/dev/null && cat /tmp/errores_android.txt
echo "Pruebas en emulador con fallas: $FALLAS"
exit $FALLAS
