package ec.jat.drop

import android.annotation.SuppressLint
import android.app.AlertDialog
import android.content.Intent
import android.net.Uri
import android.os.Bundle
import android.os.PowerManager
import android.provider.Settings
import android.view.Gravity
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.Switch
import androidx.activity.result.contract.ActivityResultContracts

/** Pantalla "Ajustes". */
class AjustesActivity : Pantalla() {
    override val pestana = 2

    private val recuperar = registerForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        if (uri == null) return@registerForActivityResult
        val n = try { Historial.recuperar(this, uri) } catch (e: Exception) { -1 }
        AlertDialog.Builder(this).setMessage(if (n >= 0) "Listo: se recuperaron $n movimientos." else "Ese archivo no es un respaldo de JAT Drop.")
            .setPositiveButton("OK", null).show()
    }

    @SuppressLint("UseSwitchCompatOrMaterialCode")
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val c = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(16), dp(12), dp(16), dp(24)) }

        val t1 = tarjeta()
        t1.addView(texto("Nombre de este celular", 18f, TEXTO, true))
        t1.addView(texto("Así lo verán en la PC", 15f, GRIS))
        val nombre = EditText(this).apply { setText(Ajustes.nombre(this@AjustesActivity)); textSize = 20f; isSingleLine = true }
        t1.addView(nombre)
        t1.addView(boton("Guardar nombre", VERDE) {
            if (nombre.text.isNotBlank()) { Ajustes.setNombre(this, nombre.text.toString()); Red.reiniciar(this); aviso("Listo. Ahora te ven como \"${Ajustes.nombre(this)}\".") }
        }, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(8) })
        c.addView(t1)

        val t2 = tarjeta()
        val siempre = Switch(this).apply {
            text = "Recibir siempre (también con la app cerrada y al prender el celular)"; textSize = 17f
            isChecked = Ajustes.recibirSiempre(this@AjustesActivity)
            setOnCheckedChangeListener { _, v -> Ajustes.setRecibirSiempre(this@AjustesActivity, v); if (v) Servicio.iniciar(this@AjustesActivity) else Servicio.detener(this@AjustesActivity) }
        }
        t2.addView(siempre)
        t2.addView(texto("En celulares Xiaomi/Redmi, para que no se apague solo:", 15f, GRIS).apply { setPadding(0, dp(12), 0, dp(6)) })
        t2.addView(boton("🔋 Permitir en segundo plano") { pedirBateria() })
        c.addView(t2, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(12) })

        val t3 = tarjeta()
        val conf = Ajustes.confiables(this)
        t3.addView(texto("Equipos que se aceptan sin preguntar", 18f, TEXTO, true))
        t3.addView(texto(if (conf.isEmpty()) "Ninguno" else conf.values.joinToString("\n") { "• $it" }, 16f, GRIS).apply { setPadding(0, dp(4), 0, dp(8)) })
        if (conf.isNotEmpty()) t3.addView(boton("Volver a preguntar a todos") { Ajustes.olvidarConfiables(this); recreate() })
        c.addView(t3, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(12) })

        val t4 = tarjeta()
        t4.addView(texto("Respaldo", 18f, TEXTO, true))
        t4.addView(texto("El historial se copia en Descargas/JAT Drop/respaldo_historial_jatdrop.json. Si reinstalas la app, recupéralo aquí.", 15f, GRIS).apply { setPadding(0, dp(4), 0, dp(8)) })
        t4.addView(boton("♻ Recuperar historial") { recuperar.launch(arrayOf("application/json", "*/*")) })
        c.addView(t4, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(12) })

        val t5 = tarjeta()
        t5.addView(texto("Versión ${versionApp()}", 18f, TEXTO, true))
        val auto = Switch(this).apply {
            text = "Buscar actualizaciones al abrir"; textSize = 17f; isChecked = Ajustes.autoActualizar(this@AjustesActivity)
            setOnCheckedChangeListener { _, v -> Ajustes.setAutoActualizar(this@AjustesActivity, v) }
        }
        t5.addView(auto)
        t5.addView(boton("⬆ Buscar actualización ahora") {
            Actualizador.buscar(this) { r -> runOnUiThread {
                if (!r.ok) aviso("Sin conexión con GitHub.")
                else if (!r.hay) aviso("Ya tienes la última versión.")
                else AlertDialog.Builder(this).setTitle("Versión ${r.nueva}").setMessage(r.notas.take(500))
                    .setPositiveButton("Actualizar") { _, _ -> Actualizador.descargarEInstalar(this, r.url) {} }.setNegativeButton("Después", null).show()
            } }
        }, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(8) })
        c.addView(t5, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(12) })

        c.addView(firma(), LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(20); gravity = Gravity.CENTER_HORIZONTAL })
        armar("Ajustes", ScrollView(this).apply { addView(c) })
    }

    private fun aviso(t: String) = AlertDialog.Builder(this).setMessage(t).setPositiveButton("OK", null).show()

    @SuppressLint("BatteryLife")
    private fun pedirBateria() {
        val pm = getSystemService(PowerManager::class.java)
        if (pm.isIgnoringBatteryOptimizations(packageName)) { aviso("Ya está permitido. Si es un Redmi, también activa \"Inicio automático\" para JAT Drop en Seguridad › Permisos."); return }
        try { startActivity(Intent(Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS, Uri.parse("package:$packageName"))) }
        catch (_: Exception) { startActivity(Intent(Settings.ACTION_IGNORE_BATTERY_OPTIMIZATION_SETTINGS)) }
    }
}
