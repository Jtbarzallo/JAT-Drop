package ec.jat.drop

import android.Manifest
import android.app.AlertDialog
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Color
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.text.InputType
import android.view.Gravity
import android.view.View
import android.widget.CheckBox
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import androidx.activity.result.contract.ActivityResultContracts
import java.io.File
import java.io.FileInputStream
import kotlin.random.Random

/** Pantalla "Equipos": los equipos cerca para enviarles archivos. */
class MainActivity : Pantalla() {
    override val pestana = 0

    private lateinit var lista: LinearLayout
    private lateinit var estado: TextView
    private lateinit var banda: LinearLayout
    private lateinit var bandaTexto: TextView
    private var destinoElegido: Dispositivo? = null
    private var demo = false
    private var dialogoAbierto: AlertDialog? = null
    private val refrescar: () -> Unit = { pintar() }

    private val elegirArchivos = registerForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { uris ->
        val d = destinoElegido ?: return@registerForActivityResult
        if (uris.isNotEmpty()) enviarUris(d, uris)
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val cuerpo = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(16), dp(10), dp(16), dp(10)) }

        estado = texto("", 16f, GRIS)
        cuerpo.addView(estado)

        banda = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL
            background = fondoRedondo(VERDE, dp(14).toFloat()); setPadding(dp(14), dp(12), dp(10), dp(12))
            visibility = View.GONE
        }
        bandaTexto = texto("", 18f, Color.WHITE, true)
        banda.addView(bandaTexto, LinearLayout.LayoutParams(0, -2, 1f))
        banda.addView(texto("✖", 22f, Color.WHITE, true).apply { setPadding(dp(14), 0, dp(6), 0); setOnClickListener { Red.compartidos = null; pintar() } })
        cuerpo.addView(banda, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(10) })

        lista = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        val scroll = ScrollView(this).apply { addView(lista) }
        cuerpo.addView(scroll, LinearLayout.LayoutParams(-1, 0, 1f).apply { topMargin = dp(10) })

        val botones = LinearLayout(this).apply { orientation = LinearLayout.HORIZONTAL }
        botones.addView(boton("🔍 Buscar") { Red.descubridor?.buscar(); estado.text = "🔍 Buscando…" }, LinearLayout.LayoutParams(0, -2, 1f).apply { marginEnd = dp(8) })
        botones.addView(boton("➕ Por IP") { pedirIp() }, LinearLayout.LayoutParams(0, -2, 1f))
        cuerpo.addView(botones, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(8) })

        armar("JAT Drop", cuerpo)

        demo = BuildConfig.DEBUG && intent.getBooleanExtra("demo", false)
        if (!demo) {
            Servicio.iniciar(this)
            if (Build.VERSION.SDK_INT >= 33 && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED)
                requestPermissions(arrayOf(Manifest.permission.POST_NOTIFICATIONS), 1)
        }
        recibirCompartidos(intent)
        pruebasAutomaticas(intent)
        if (!demo && Ajustes.autoActualizar(this)) buscarActualizacion()
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        recibirCompartidos(intent)
        pruebasAutomaticas(intent)
    }

    override fun onResume() {
        super.onResume()
        Red.escuchar(refrescar)
        Red.mostrarOferta = { id, o -> preguntar(id, o) }
        // si quedó una pregunta pendiente (se abrió desde la notificación)
        Red.ofertas.entries.firstOrNull()?.let { preguntar(it.key, it.value) }
        pintar()
    }

    override fun onPause() {
        super.onPause()
        Red.dejarDeEscuchar(refrescar)
        Red.mostrarOferta = null
    }

    /** Fotos o archivos que llegan con "Compartir → JAT Drop" desde la galería, WhatsApp, etc. */
    private fun recibirCompartidos(i: Intent) {
        val uris = mutableListOf<Uri>()
        when (i.action) {
            Intent.ACTION_SEND -> (if (Build.VERSION.SDK_INT >= 33) i.getParcelableExtra(Intent.EXTRA_STREAM, Uri::class.java)
                else @Suppress("DEPRECATION") i.getParcelableExtra(Intent.EXTRA_STREAM))?.let { uris.add(it) }
            Intent.ACTION_SEND_MULTIPLE -> (if (Build.VERSION.SDK_INT >= 33) i.getParcelableArrayListExtra(Intent.EXTRA_STREAM, Uri::class.java)
                else @Suppress("DEPRECATION") i.getParcelableArrayListExtra(Intent.EXTRA_STREAM))?.let { uris.addAll(it) }
        }
        if (uris.isNotEmpty()) { Red.compartidos = uris; pintar() }
    }

    private fun pintar() {
        val ips = Descubridor.misIps().filter { !it.startsWith("10.0.2.") || demo }
        val equipos = if (demo) equiposDemo() else Red.dispositivos
        estado.text = "Este celular: ${if (demo) "Redmi de Jorge" else Ajustes.nombre(this)}" + (if (demo) " · 192.168.1.34" else if (ips.isNotEmpty()) " · " + ips.joinToString(", ") else " · ⚠ sin WiFi") +
            (if (!demo && Red.error != null) "\n⚠ ${Red.error}" else "")

        val comp = Red.compartidos
        if (comp != null || (demo && intent.getStringExtra("pantalla") == "compartir")) {
            val n = comp?.size ?: 3
            bandaTexto.text = "📤 Toca el equipo al que quieres enviar ${if (n == 1) "1 archivo" else "$n archivos"}"
            banda.visibility = View.VISIBLE
        } else banda.visibility = View.GONE

        lista.removeAllViews()
        if (equipos.isEmpty()) {
            val vacio = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; gravity = Gravity.CENTER_HORIZONTAL; setPadding(dp(12), dp(50), dp(12), dp(20)) }
            vacio.addView(texto("🔍", 48f).apply { gravity = Gravity.CENTER })
            vacio.addView(texto("Buscando equipos…", 22f, TEXTO, true).apply { gravity = Gravity.CENTER })
            vacio.addView(texto("Abre JAT Drop en la PC. Tienen que estar en el mismo WiFi.", 17f, GRIS).apply { gravity = Gravity.CENTER; setPadding(0, dp(8), 0, 0) })
            lista.addView(vacio)
            return
        }
        lista.addView(texto("Equipos cerca", 20f, TEXTO, true).apply { setPadding(dp(4), 0, 0, dp(8)) })
        for (d in equipos) lista.addView(tarjetaEquipo(d), LinearLayout.LayoutParams(-1, -2).apply { bottomMargin = dp(10) })

        // envíos en curso, para verlos sin cambiar de pantalla
        val enCurso = Red.actividad.filter { it.enCurso }
        if (enCurso.isNotEmpty() || demo) {
            lista.addView(texto("En curso", 20f, TEXTO, true).apply { setPadding(dp(4), dp(10), 0, dp(8)) })
            val acts = if (demo) listOf(Actividad(1, "⬆", "Enviando a PC de Jorge").apply { detalle = "2 de 5 · IMG_2041.jpg · 6.4 MB/s"; pct = 41 }) else enCurso
            for (a in acts) lista.addView(filaActividad(this, a), LinearLayout.LayoutParams(-1, -2).apply { bottomMargin = dp(8) })
        }
    }

    private fun tarjetaEquipo(d: Dispositivo): View {
        val t = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL; gravity = Gravity.CENTER_VERTICAL
            background = fondoRedondo(TARJETA, dp(18).toFloat()); setPadding(dp(16), dp(14), dp(14), dp(14))
        }
        t.addView(texto(d.icono, 40f).apply { setPadding(0, 0, dp(14), 0) })
        val info = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        info.addView(texto(d.nombre, 20f, TEXTO, true))
        info.addView(texto((if (d.equipo == "celular") "Celular" else "Computadora") + " · " + d.ip, 15f, GRIS))
        t.addView(info, LinearLayout.LayoutParams(0, -2, 1f))
        t.addView(texto("Enviar ›", 18f, Color.WHITE, true).apply {
            background = fondoRedondo(VERDE, dp(12).toFloat()); setPadding(dp(14), dp(10), dp(14), dp(10))
        })
        t.setOnClickListener { tocarEquipo(d) }
        return t
    }

    private fun tocarEquipo(d: Dispositivo) {
        val comp = Red.compartidos
        if (comp != null) { Red.compartidos = null; enviarUris(d, comp); pintar(); return }
        destinoElegido = d
        elegirArchivos.launch(arrayOf("*/*"))
    }

    private fun enviarUris(d: Dispositivo, uris: List<Uri>) {
        estado.text = "Preparando ${uris.size} archivos…"
        kotlin.concurrent.thread {
            val fuentes = try { Fuentes.desdeUris(this, uris) } catch (e: Exception) { emptyList() }
            runOnUiThread {
                if (fuentes.isEmpty()) { estado.text = "⚠ No se pudieron abrir los archivos."; return@runOnUiThread }
                Red.enviar(this, d, fuentes) { r -> estado.text = (if (r.ok) "✔ " else "⚠ ") + r.mensaje }
                pintar()
            }
        }
    }

    private fun pedirIp() {
        val caja = EditText(this).apply { setText("192.168."); inputType = InputType.TYPE_CLASS_PHONE; textSize = 20f; setSelection(text.length) }
        AlertDialog.Builder(this).setTitle("Agregar equipo por IP")
            .setMessage("Escribe la IP que muestra JAT Drop en la PC (arriba, donde dice \"Este equipo\"):")
            .setView(LinearLayout(this).apply { setPadding(dp(20), 0, dp(20), 0); addView(caja, LinearLayout.LayoutParams(-1, -2)) })
            .setPositiveButton("Agregar") { _, _ ->
                val ip = caja.text.toString().trim()
                if (Regex("""^\d{1,3}(\.\d{1,3}){3}$""").matches(ip)) {
                    Red.manuales.add(Dispositivo("manual-$ip", "Equipo $ip", "pc", ip, Protocolo.PUERTO_ENVIO, true, System.currentTimeMillis()))
                    Red.descubridor?.buscarEn(ip)
                    pintar()
                } else estado.text = "⚠ Esa IP no es válida."
            }
            .setNegativeButton("Cancelar", null).show()
    }

    /** "PC de Jorge quiere enviarte 3 archivos" — Aceptar / Rechazar. */
    private fun preguntar(id: Int, o: Oferta) {
        if (dialogoAbierto?.isShowing == true || isFinishing) return
        val v = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(22), dp(18), dp(22), dp(4)) }
        v.addView(texto((if (o.equipoEmisor == "celular") "📱 " else "💻 ") + o.nombreEmisor, 22f, TEXTO, true))
        v.addView(texto("quiere enviarte ${o.resumen()}", 18f, GRIS).apply { setPadding(0, dp(4), 0, dp(10)) })
        for (a in o.archivos.take(5)) v.addView(texto("• ${a.nombre}  (${Protocolo.tamano(a.tamano)})", 16f, TEXTO).apply { maxLines = 2 })
        if (o.archivos.size > 5) v.addView(texto("… y ${o.archivos.size - 5} más", 16f, GRIS))
        val siempre = CheckBox(this).apply { text = "Aceptar siempre de ${o.nombreEmisor}"; textSize = 17f; setPadding(0, dp(10), 0, 0) }
        v.addView(siempre)
        dialogoAbierto = AlertDialog.Builder(this).setView(v).setCancelable(false)
            .setPositiveButton("✔ Aceptar") { _, _ -> Red.responder(this, id, true, siempre.isChecked) }
            .setNegativeButton("✖ Rechazar") { _, _ -> Red.responder(this, id, false) }
            .show()
    }

    // ---------- Actualizaciones ----------
    private fun buscarActualizacion() {
        Actualizador.buscar(this) { r ->
            runOnUiThread {
                if (!r.hay || isFinishing) return@runOnUiThread
                AlertDialog.Builder(this).setTitle("Hay una versión nueva de JAT Drop (${r.nueva})")
                    .setMessage(r.notas.take(500))
                    .setPositiveButton("Actualizar") { _, _ -> Actualizador.descargarEInstalar(this, r.url) { } }
                    .setNegativeButton("Después", null).show()
            }
        }
    }

    // ---------- Solo versión de prueba: capturas y pruebas cruzadas automáticas ----------
    private fun equiposDemo() = listOf(
        Dispositivo("1", "PC de Jorge", "pc", "192.168.1.20", 53531, true, 0),
        Dispositivo("2", "Laptop Marisol", "pc", "192.168.1.41", 53531, true, 0),
        Dispositivo("3", "PC Bodega Tecnodigi", "pc", "192.168.1.57", 53531, true, 0),
    )

    private fun pruebasAutomaticas(i: Intent) {
        if (!BuildConfig.DEBUG) return
        if (i.getBooleanExtra("auto_aceptar", false)) Red.autoAceptarPrueba = true
        if (demo && i.getStringExtra("pantalla") == "pregunta") {
            window.decorView.postDelayed({
                preguntar(-1, Oferta("1", "PC de Jorge", "pc", "192.168.1.20", listOf(
                    ArchivoOferta("Factura 001-001-000123.pdf", 220_000), ArchivoOferta("Egresos semana 50.xlsx", 48_000), ArchivoOferta("Fotos bodega.zip", 12_400_000))))
            }, 600)
        }
        val destino = i.getStringExtra("enviar_a") ?: return   // "10.0.2.2:54531"
        val (ip, puerto) = destino.split(":")
        kotlin.concurrent.thread {
            val f1 = File(cacheDir, "Prueba desde Android ñ.bin").apply { writeBytes(Random(21).nextBytes(3_000_000)) }
            val f2 = File(cacheDir, "nota.txt").apply { writeText("Hola desde el emulador Android") }
            val r = Emisor.enviar(ip, puerto.toInt(), Ajustes.identidad(this), listOf(
                Fuente(f1.name, f1.length()) { FileInputStream(f1) }, Fuente("Carpeta Android/" + f2.name, f2.length()) { FileInputStream(f2) }))
            File(getExternalFilesDir(null), "resultado_envio.txt").writeText((if (r.ok) "OK " else "ERROR ") + r.mensaje + "\n" +
                Protocolo.hex(java.security.MessageDigest.getInstance("SHA-256").digest(f1.readBytes())) + "\n")
        }
    }
}

/** Fila de "Actividad" (se usa en Equipos y en Actividad). */
fun filaActividad(c: android.content.Context, a: Actividad): View {
    val f = LinearLayout(c).apply { orientation = LinearLayout.VERTICAL; background = fondoRedondo(TARJETA, c.dp(14).toFloat()); setPadding(c.dp(14), c.dp(12), c.dp(14), c.dp(12)) }
    f.addView(c.texto("${a.icono}  ${a.titulo}", 17f, TEXTO, true))
    if (a.detalle.isNotEmpty()) f.addView(c.texto(a.detalle, 15f, GRIS))
    if (a.enCurso) {
        val barra = android.widget.ProgressBar(c, null, android.R.attr.progressBarStyleHorizontal).apply {
            max = 100; progress = a.pct
            progressTintList = android.content.res.ColorStateList.valueOf(VERDE)
        }
        f.addView(barra, LinearLayout.LayoutParams(-1, c.dp(14)).apply { topMargin = c.dp(6) })
        a.cancelar?.let { cancelar -> f.addView(c.texto("✖ Cancelar", 16f, ROJO, true).apply { setPadding(0, c.dp(6), 0, 0); setOnClickListener { cancelar.set(true) } }) }
    } else a.uri?.let { u ->
        f.setOnClickListener {
            try {
                val uri = Uri.parse(u)
                c.startActivity(Intent(Intent.ACTION_VIEW).setDataAndType(uri, c.contentResolver.getType(uri)).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION))
            } catch (_: Exception) {}
        }
    }
    return f
}
