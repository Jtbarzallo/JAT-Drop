package ec.jat.drop

import android.app.DownloadManager
import android.content.Intent
import android.os.Bundle
import android.view.Gravity
import android.widget.LinearLayout
import android.widget.ScrollView
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

/** Pantalla "Actividad": lo que se está enviando/recibiendo y el historial. */
class ActividadActivity : Pantalla() {
    override val pestana = 1
    private lateinit var lista: LinearLayout
    private val refrescar: () -> Unit = { pintar() }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val cuerpo = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(dp(16), dp(10), dp(16), dp(10)) }
        lista = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        cuerpo.addView(ScrollView(this).apply { addView(lista) }, LinearLayout.LayoutParams(-1, 0, 1f))
        cuerpo.addView(boton("📂 Abrir Descargas/JAT Drop") {
            try { startActivity(Intent(DownloadManager.ACTION_VIEW_DOWNLOADS)) } catch (_: Exception) {}
        }, LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(8) })
        armar("Actividad", cuerpo)
    }

    override fun onResume() { super.onResume(); Red.escuchar(refrescar); pintar() }
    override fun onPause() { super.onPause(); Red.dejarDeEscuchar(refrescar) }

    private fun pintar() {
        lista.removeAllViews()
        val demo = BuildConfig.DEBUG && intent.getBooleanExtra("demo", false)
        val enCurso = if (demo) listOf(Actividad(1, "💻", "Recibiendo de PC de Jorge").apply { detalle = "1 de 2 · Egresos semana 50.xlsx · 8.1 MB/s"; pct = 63 })
            else Red.actividad.filter { it.enCurso }
        if (enCurso.isNotEmpty()) {
            lista.addView(texto("En curso", 20f, TEXTO, true).apply { setPadding(dp(4), 0, 0, dp(8)) })
            for (a in enCurso) lista.addView(filaActividad(this, a), LinearLayout.LayoutParams(-1, -2).apply { bottomMargin = dp(8) })
        }
        val hist = if (demo) listOf(
            Historial.Mov(System.currentTimeMillis() - 600_000, true, "PC de Jorge", true, "Recibido \"Factura 001-001-000123.pdf\"", listOf(), 220_000),
            Historial.Mov(System.currentTimeMillis() - 3_600_000, false, "Laptop Marisol", true, "Enviados 12 archivos", listOf(), 38_000_000),
            Historial.Mov(System.currentTimeMillis() - 7_200_000, false, "PC Bodega Tecnodigi", false, "El otro equipo no aceptó.", listOf(), 0),
        ) else Historial.todos(this).reversed()
        lista.addView(texto("Historial", 20f, TEXTO, true).apply { setPadding(dp(4), dp(10), 0, dp(8)) })
        if (hist.isEmpty()) {
            lista.addView(texto("Todavía no enviaste ni recibiste nada.", 17f, GRIS).apply { gravity = Gravity.CENTER; setPadding(0, dp(30), 0, 0) })
            return
        }
        val fmt = SimpleDateFormat("dd/MM HH:mm", Locale.getDefault())
        for (m in hist.take(150)) {
            val a = Actividad(0, if (!m.ok) "⚠" else if (m.recibido) "⬇" else "⬆", (if (m.recibido) "De " else "A ") + m.otro + ": " + m.mensaje)
            a.enCurso = false
            a.detalle = fmt.format(Date(m.fecha)) + (if (m.bytes > 0) " · " + Protocolo.tamano(m.bytes) else "")
            a.uri = if (m.recibido && m.ok) m.archivos.firstOrNull() else null
            lista.addView(filaActividad(this, a), LinearLayout.LayoutParams(-1, -2).apply { bottomMargin = dp(8) })
        }
    }
}
