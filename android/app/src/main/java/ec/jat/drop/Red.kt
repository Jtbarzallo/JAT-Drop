package ec.jat.drop

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.net.Uri
import android.net.wifi.WifiManager
import android.os.Build
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import java.util.concurrent.CompletableFuture
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicInteger
import kotlin.concurrent.thread

/** Una línea en "Actividad" (envío o recepción en curso). */
class Actividad(val id: Int, var icono: String, var titulo: String) {
    var detalle = ""; var pct = 0; var enCurso = true
    var cancelar: AtomicBoolean? = null
    var uri: String? = null
}

/** Estado de la red compartido por el servicio y las pantallas. */
object Red {
    var descubridor: Descubridor? = null; private set
    var receptor: Receptor? = null; private set
    var error: String? = null; private set
    val manuales = CopyOnWriteArrayList<Dispositivo>()
    val actividad = CopyOnWriteArrayList<Actividad>()
    private val oyentes = CopyOnWriteArrayList<() -> Unit>()
    private val principal = Handler(Looper.getMainLooper())
    private val siguienteId = AtomicInteger(100)

    /** Ofertas esperando respuesta: id de notificación → respuesta. */
    val pendientes = ConcurrentHashMap<Int, CompletableFuture<Boolean>>()
    val ofertas = ConcurrentHashMap<Int, Oferta>()
    /** La pantalla visible muestra la pregunta en un cuadro (además de la notificación). */
    var mostrarOferta: ((Int, Oferta) -> Unit)? = null
    /** Archivos que llegaron por "Compartir" y esperan que se elija el equipo. */
    var compartidos: List<Uri>? = null
    /** Solo en la versión de prueba: aceptar sin preguntar (pruebas automáticas). */
    var autoAceptarPrueba = false

    fun escuchar(f: () -> Unit) { oyentes.add(f) }
    fun dejarDeEscuchar(f: () -> Unit) { oyentes.remove(f) }
    fun avisar() = principal.post { oyentes.forEach { it() } }

    val dispositivos: List<Dispositivo>
        get() {
            val d = descubridor?.dispositivos ?: emptyList()
            return d + manuales.filter { m -> d.none { it.ip == m.ip } }
        }

    @Synchronized
    fun iniciar(c: Context) {
        if (receptor != null) return
        val ctx = c.applicationContext
        val r = Receptor(DestinoDescargas(ctx)) { o -> decidir(ctx, o) }
        val acts = ConcurrentHashMap<Oferta, Actividad>()
        r.alAvanzar = { o, a ->
            val act = acts.getOrPut(o) { Actividad(siguienteId.incrementAndGet(), if (o.equipoEmisor == "celular") "📱" else "💻", "Recibiendo de ${o.nombreEmisor}").also { actividad.add(0, it) } }
            act.pct = a.porcentaje
            act.detalle = "${minOf(a.indice + 1, a.cantidad)} de ${a.cantidad} · ${a.archivo.substringAfterLast('/')} · ${Protocolo.tamano(a.bytesPorSegundo.toLong())}/s"
            avisar()
        }
        r.alTerminar = { o, res ->
            val act = acts.remove(o)
            if (act != null || !res.rechazado) {
                val a = act ?: Actividad(siguienteId.incrementAndGet(), "⬇", "").also { actividad.add(0, it) }
                a.enCurso = false; a.icono = if (res.ok) "⬇" else "⚠"
                a.titulo = "De ${o.nombreEmisor}: ${res.mensaje}"
                a.detalle = if (res.ok) "${Protocolo.tamano(res.bytes)} · Descargas/JAT Drop" else ""
                a.uri = res.archivos.firstOrNull()
                Historial.agregar(ctx, Historial.Mov(System.currentTimeMillis(), true, o.nombreEmisor, res.ok, res.mensaje, res.archivos, res.bytes))
                if (res.ok) Avisos.recibido(ctx, o, res)
                avisar()
            }
        }
        val recibe = r.iniciar()
        error = r.error
        receptor = r
        val d = Descubridor(Ajustes.identidad(ctx, recibe), anunciar = recibe)
        d.alCambiar = { avisar() }
        d.iniciar()
        descubridor = d
        if (error == null) error = d.error
        avisar()
    }

    @Synchronized
    fun detener() {
        descubridor?.detener(); receptor?.detener()
        descubridor = null; receptor = null
    }

    /** Reiniciar con el nombre nuevo (después de cambiarlo en Ajustes). */
    fun reiniciar(c: Context) { detener(); iniciar(c) }

    private fun decidir(c: Context, o: Oferta): Boolean {
        if (autoAceptarPrueba && BuildConfig.DEBUG) return true
        if (Ajustes.confiables(c).containsKey(o.idEmisor)) return true
        val id = siguienteId.incrementAndGet()
        val fut = CompletableFuture<Boolean>()
        pendientes[id] = fut; ofertas[id] = o
        Avisos.oferta(c, id, o)
        principal.post { mostrarOferta?.invoke(id, o) }
        return try { fut.get(Protocolo.ESPERA_RESPUESTA_MS - 5000, TimeUnit.MILLISECONDS) } catch (e: Exception) { false }
        finally { pendientes.remove(id); ofertas.remove(id); Avisos.quitar(c, id) }
    }

    fun responder(c: Context, id: Int, acepta: Boolean, siempre: Boolean = false) {
        val o = ofertas[id]
        if (acepta && siempre && o != null) Ajustes.confiar(c, o.idEmisor, o.nombreEmisor)
        pendientes[id]?.complete(acepta)
        Avisos.quitar(c, id)
    }

    /** Envía en segundo plano; el avance se ve en Actividad. */
    fun enviar(c: Context, d: Dispositivo, fuentes: List<Fuente>, alTerminar: (Resultado) -> Unit = {}) {
        val ctx = c.applicationContext
        val cancelar = AtomicBoolean(false)
        val act = Actividad(siguienteId.incrementAndGet(), "⬆", "Enviando a ${d.nombre}").apply { detalle = "Conectando…"; this.cancelar = cancelar }
        actividad.add(0, act); avisar()
        thread(name = "JATDrop-envio") {
            val r = Emisor.enviar(d.ip, d.puerto, Ajustes.identidad(ctx, receptor != null), fuentes, cancelar,
                esperando = { act.detalle = "Esperando que acepten en ${d.nombre}…"; avisar() },
                progreso = { a -> act.pct = a.porcentaje; act.detalle = "${minOf(a.indice + 1, a.cantidad)} de ${a.cantidad} · ${a.archivo.substringAfterLast('/')} · ${Protocolo.tamano(a.bytesPorSegundo.toLong())}/s"; avisar() })
            act.enCurso = false; act.cancelar = null
            act.icono = if (r.ok) "✔" else if (r.cancelado) "✖" else "⚠"
            act.titulo = "A ${d.nombre}: ${r.mensaje}"
            act.detalle = if (r.ok) "${Protocolo.tamano(r.bytes)} en ${"%.1f".format(r.ms / 1000.0)} s" else ""
            Historial.agregar(ctx, Historial.Mov(System.currentTimeMillis(), false, d.nombre, r.ok, r.mensaje, fuentes.map { it.nombre }, r.bytes))
            avisar()
            principal.post { alTerminar(r) }
        }
    }
}

/** Notificaciones: servicio activo, "te quieren enviar…", "llegaron archivos". */
object Avisos {
    const val CANAL_SERVICIO = "servicio"
    const val CANAL_OFERTAS = "ofertas"
    const val CANAL_LISTOS = "listos"
    const val ID_SERVICIO = 1

    fun crearCanales(c: Context) {
        val nm = c.getSystemService(NotificationManager::class.java)
        nm.createNotificationChannel(NotificationChannel(CANAL_SERVICIO, "JAT Drop listo para recibir", NotificationManager.IMPORTANCE_MIN))
        nm.createNotificationChannel(NotificationChannel(CANAL_OFERTAS, "Te quieren enviar archivos", NotificationManager.IMPORTANCE_HIGH))
        nm.createNotificationChannel(NotificationChannel(CANAL_LISTOS, "Archivos recibidos", NotificationManager.IMPORTANCE_DEFAULT))
    }

    private fun abrirApp(c: Context, codigo: Int = 0) = PendingIntent.getActivity(c, codigo,
        Intent(c, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK or Intent.FLAG_ACTIVITY_SINGLE_TOP), PendingIntent.FLAG_IMMUTABLE)

    fun servicio(c: Context): Notification = Notification.Builder(c, CANAL_SERVICIO)
        .setSmallIcon(android.R.drawable.stat_sys_download_done)
        .setContentTitle("JAT Drop listo para recibir")
        .setContentText("Los archivos llegan a Descargas/JAT Drop")
        .setContentIntent(abrirApp(c))
        .setOngoing(true)
        .build()

    fun oferta(c: Context, id: Int, o: Oferta) {
        crearCanales(c)
        fun accion(acepta: Boolean) = PendingIntent.getBroadcast(c, id * 2 + if (acepta) 1 else 0,
            Intent(c, RespuestaReceiver::class.java).putExtra("id", id).putExtra("acepta", acepta), PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
        val n = Notification.Builder(c, CANAL_OFERTAS)
            .setSmallIcon(android.R.drawable.stat_sys_download)
            .setContentTitle("${o.nombreEmisor} quiere enviarte archivos")
            .setContentText(o.resumen())
            .setStyle(Notification.BigTextStyle().bigText(o.resumen() + "\n" + o.archivos.take(5).joinToString("\n") { "• " + it.nombre }))
            .setContentIntent(abrirApp(c, id))
            .setCategory(Notification.CATEGORY_MESSAGE)
            .setAutoCancel(true)
            .addAction(Notification.Action.Builder(null, "✔ Aceptar", accion(true)).build())
            .addAction(Notification.Action.Builder(null, "✖ Rechazar", accion(false)).build())
            .build()
        try { c.getSystemService(NotificationManager::class.java).notify(id, n) } catch (_: SecurityException) {}
    }

    fun quitar(c: Context, id: Int) = c.getSystemService(NotificationManager::class.java).cancel(id)

    fun recibido(c: Context, o: Oferta, r: Resultado) {
        crearCanales(c)
        val ver = r.archivos.firstOrNull()?.let { Uri.parse(it) }
        val pi = if (ver != null && r.archivos.size == 1)
            PendingIntent.getActivity(c, ver.hashCode(), Intent(Intent.ACTION_VIEW).setDataAndType(ver, c.contentResolver.getType(ver))
                .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK), PendingIntent.FLAG_IMMUTABLE)
        else PendingIntent.getActivity(c, 7, Intent(c, ActividadActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK), PendingIntent.FLAG_IMMUTABLE)
        val n = Notification.Builder(c, CANAL_LISTOS)
            .setSmallIcon(android.R.drawable.stat_sys_download_done)
            .setContentTitle("${r.mensaje}")
            .setContentText("De ${o.nombreEmisor} · Toca para ver")
            .setContentIntent(pi)
            .setAutoCancel(true)
            .build()
        try { c.getSystemService(NotificationManager::class.java).notify(o.hashCode(), n) } catch (_: SecurityException) {}
    }
}

/** Botones Aceptar/Rechazar de la notificación. */
class RespuestaReceiver : BroadcastReceiver() {
    override fun onReceive(c: Context, i: Intent) {
        Red.responder(c, i.getIntExtra("id", -1), i.getBooleanExtra("acepta", false))
    }
}

/** Al prender el celular, vuelve a quedar listo para recibir (si está activado). */
class ArranqueReceiver : BroadcastReceiver() {
    override fun onReceive(c: Context, i: Intent) {
        if (Ajustes.recibirSiempre(c)) Servicio.iniciar(c)
    }
}

/** Mantiene JAT Drop escuchando en segundo plano (aunque cierres la app). */
class Servicio : Service() {
    private var multicast: WifiManager.MulticastLock? = null
    private var wifi: WifiManager.WifiLock? = null

    override fun onCreate() {
        super.onCreate()
        Avisos.crearCanales(this)
        val n = Avisos.servicio(this)
        if (Build.VERSION.SDK_INT >= 29) startForeground(Avisos.ID_SERVICIO, n, ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC)
        else startForeground(Avisos.ID_SERVICIO, n)
        val wm = applicationContext.getSystemService(WifiManager::class.java)
        // Sin esto Android no deja oír los mensajes "aquí estoy" de los demás equipos
        multicast = wm.createMulticastLock("JATDrop").apply { setReferenceCounted(false); acquire() }
        @Suppress("DEPRECATION")
        wifi = wm.createWifiLock(WifiManager.WIFI_MODE_FULL_HIGH_PERF, "JATDrop").apply { setReferenceCounted(false); acquire() }
        Red.iniciar(this)
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int = START_STICKY

    override fun onDestroy() {
        Red.detener()
        try { multicast?.release() } catch (_: Exception) {}
        try { wifi?.release() } catch (_: Exception) {}
        super.onDestroy()
    }

    override fun onBind(intent: Intent?): IBinder? = null

    companion object {
        fun iniciar(c: Context) {
            try { c.startForegroundService(Intent(c, Servicio::class.java)) } catch (_: Exception) { }
        }
        fun detener(c: Context) { c.stopService(Intent(c, Servicio::class.java)) }
    }
}
