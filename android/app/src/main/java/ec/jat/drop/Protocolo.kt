package ec.jat.drop

import org.json.JSONArray
import org.json.JSONObject
import java.io.ByteArrayOutputStream
import java.io.IOException
import java.io.InputStream
import java.io.OutputStream
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.Inet4Address
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.NetworkInterface
import java.net.ServerSocket
import java.net.Socket
import java.net.SocketTimeoutException
import java.security.MessageDigest
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.atomic.AtomicBoolean
import kotlin.concurrent.thread

/**
 * Protocolo JAT Drop v1 (igual al programa de PC, ver PROTOCOLO.md).
 * Este archivo no usa nada de Android para poder probarlo en la PC con JUnit.
 */
object Protocolo {
    const val APP = "JATDrop"
    const val VERSION = 1
    const val PUERTO_DESCUBRIMIENTO = 53530
    const val PUERTO_ENVIO = 53531
    const val MAX_LINEA = 64 * 1024
    const val ESPERA_RESPUESTA_MS = 120_000L

    fun escribirLinea(s: OutputStream, j: JSONObject) {
        s.write((j.toString() + "\n").toByteArray(Charsets.UTF_8))
        s.flush()
    }

    /** Lee una línea byte por byte (para no comerse los bytes del archivo que vienen detrás). */
    fun leerLinea(s: InputStream): JSONObject {
        val buf = ByteArrayOutputStream()
        while (true) {
            val b = s.read()
            if (b < 0) throw IOException("El otro equipo cortó la conexión.")
            if (b == '\n'.code) break
            buf.write(b)
            if (buf.size() > MAX_LINEA) throw IOException("Mensaje demasiado largo.")
        }
        return try { JSONObject(buf.toString("UTF-8").trim()) } catch (e: Exception) { throw IOException("Mensaje dañado.") }
    }

    fun hex(b: ByteArray): String = b.joinToString("") { "%02x".format(it) }

    fun tamano(bytes: Long): String {
        val u = arrayOf("bytes", "KB", "MB", "GB", "TB")
        var v = bytes.toDouble(); var i = 0
        while (v >= 1024 && i < u.size - 1) { v /= 1024; i++ }
        return if (i == 0) "$bytes bytes" else String.format(java.util.Locale.US, "%.1f %s", v, u[i]).replace(".0 ", " ")
    }
}

data class Identidad(val id: String, val nombre: String, val equipo: String = "celular", val puerto: Int = Protocolo.PUERTO_ENVIO, val recibe: Boolean = true)

data class Dispositivo(val id: String, val nombre: String, val equipo: String, val ip: String, val puerto: Int, val recibe: Boolean, val visto: Long) {
    val icono get() = if (equipo == "celular") "📱" else "💻"
}

data class ArchivoOferta(val nombre: String, val tamano: Long)

data class Oferta(val idEmisor: String, val nombreEmisor: String, val equipoEmisor: String, val ipEmisor: String, val archivos: List<ArchivoOferta>) {
    val total get() = archivos.sumOf { it.tamano }
    fun resumen(): String {
        val que = if (archivos.size == 1) "\"${archivos[0].nombre}\"" else "${archivos.size} archivos"
        return "$que (${Protocolo.tamano(total)})"
    }
}

data class Avance(val archivo: String, val indice: Int, val cantidad: Int, val hechos: Long, val total: Long, val bytesPorSegundo: Double) {
    val porcentaje get() = if (total == 0L) 100 else ((hechos * 100) / total).toInt()
}

class Resultado {
    var ok = false; var rechazado = false; var cancelado = false
    var mensaje = ""; var otro = ""; var bytes = 0L; var ms = 0L
    val archivos = mutableListOf<String>()
}

/** Algo para enviar: nombre (puede llevar carpetas con "/"), tamaño y cómo abrirlo. */
class Fuente(val nombre: String, val tamano: Long, val abrir: () -> InputStream)

/** Dónde guarda el receptor: en Android es la carpeta Descargas/JAT Drop; en las pruebas, una carpeta común. */
interface Destino {
    fun nuevo(nombreRelativo: String, tamano: Long): Salida
}
interface Salida {
    val flujo: OutputStream
    /** El archivo llegó bien: dejarlo con su nombre final. Devuelve dónde quedó (para mostrar). */
    fun confirmar(): String
    /** Llegó mal o se cortó: borrarlo. */
    fun descartar()
}

/** Limpia nombres que llegan por la red. */
object Nombres {
    private val prohibidos = charArrayOf('<', '>', ':', '"', '\\', '|', '?', '*')
    private val reservados = setOf("CON", "PRN", "AUX", "NUL") + (1..9).map { "COM$it" } + (1..9).map { "LPT$it" }

    fun partes(relativo: String): List<String> {
        val l = relativo.replace('\\', '/').split('/').map { limpiar(it) }.filter { it.isNotEmpty() && it != "." && it != ".." }
        val r = if (l.isEmpty()) listOf("archivo") else l
        return if (r.size > 20) r.takeLast(20) else r
    }

    private fun limpiar(s: String): String {
        val sb = StringBuilder()
        for (c in s) sb.append(if (c.code < 32 || c in prohibidos) '_' else c)
        var r = sb.toString().trim().trimEnd('.', ' ')
        if (r == "." || r == "..") return ""
        if (r.isNotEmpty() && r.substringBeforeLast('.').uppercase() in reservados) r = "_$r"
        if (r.length > 200) {
            val ext = r.substringAfterLast('.', "").let { if (it.length in 1..20) ".$it" else "" }
            r = r.take(200 - ext.length) + ext
        }
        return r
    }
}

object Emisor {
    fun enviar(
        ip: String, puerto: Int, yo: Identidad, fuentes: List<Fuente>,
        cancelado: AtomicBoolean = AtomicBoolean(false),
        esperando: () -> Unit = {}, progreso: (Avance) -> Unit = {},
    ): Resultado {
        val r = Resultado()
        val inicio = System.currentTimeMillis()
        if (fuentes.isEmpty()) { r.mensaje = "No hay archivos para enviar."; return r }
        val total = fuentes.sumOf { it.tamano }
        var hechos = 0L
        var sock: Socket? = null
        try {
            sock = Socket()
            sock.tcpNoDelay = true
            sock.sendBufferSize = 1 shl 20
            try { sock.connect(InetSocketAddress(ip, puerto), 8000) }
            catch (e: SocketTimeoutException) { throw IOException("No contesta. Revisa que JAT Drop esté abierto en el otro equipo y en el mismo WiFi.") }
            catch (e: java.net.ConnectException) { throw IOException("El otro equipo no está recibiendo (abre JAT Drop allá).") }
            val sal = sock.getOutputStream().buffered(1 shl 16)
            val ent = sock.getInputStream()
            val lista = JSONArray()
            fuentes.forEach { lista.put(JSONObject().put("nombre", it.nombre).put("tamano", it.tamano)) }
            Protocolo.escribirLinea(sal, JSONObject().put("tipo", "oferta").put("v", Protocolo.VERSION).put("id", yo.id)
                .put("nombre", yo.nombre).put("equipo", yo.equipo).put("archivos", lista))
            esperando()
            sock.soTimeout = (Protocolo.ESPERA_RESPUESTA_MS + 10_000).toInt()
            val resp = try { Protocolo.leerLinea(ent) } catch (e: SocketTimeoutException) {
                r.rechazado = true; r.mensaje = "Nadie aceptó a tiempo en el otro equipo."; return r
            }
            if (!resp.optBoolean("ok", false)) {
                r.rechazado = true
                r.mensaje = "El otro equipo no aceptó" + (resp.optString("motivo", "").let { if (it.isNotEmpty()) ": $it" else "." })
                return r
            }
            sock.soTimeout = 60_000
            val buf = ByteArray(1 shl 18)
            var ultimo = 0L
            for ((i, f) in fuentes.withIndex()) {
                val sha = MessageDigest.getInstance("SHA-256")
                f.abrir().use { inp ->
                    var restante = f.tamano
                    while (restante > 0) {
                        if (cancelado.get()) throw InterruptedException()
                        val n = inp.read(buf, 0, minOf(buf.size.toLong(), restante).toInt())
                        if (n < 0) throw IOException("\"${f.nombre}\" cambió de tamaño mientras se enviaba.")
                        sha.update(buf, 0, n)
                        sal.write(buf, 0, n)
                        restante -= n; hechos += n
                        val ahora = System.currentTimeMillis()
                        if (ahora - ultimo > 200) {
                            ultimo = ahora
                            progreso(Avance(f.nombre, i, fuentes.size, hechos, total, hechos * 1000.0 / maxOf(1L, ahora - inicio)))
                        }
                    }
                }
                Protocolo.escribirLinea(sal, JSONObject().put("tipo", "fin").put("sha256", Protocolo.hex(sha.digest())))
                val ok = Protocolo.leerLinea(ent)
                if (!ok.optBoolean("ok", false)) throw IOException("\"${f.nombre}\" llegó dañado: ${ok.optString("motivo", "no coincide")}.")
                r.archivos.add(f.nombre)
            }
            progreso(Avance("", fuentes.size, fuentes.size, total, total, total * 1000.0 / maxOf(1L, System.currentTimeMillis() - inicio)))
            r.ok = true
            r.mensaje = if (fuentes.size == 1) "Enviado \"${fuentes[0].nombre}\"" else "Enviados ${fuentes.size} archivos"
        } catch (e: InterruptedException) {
            r.cancelado = true; r.mensaje = "Cancelado."
        } catch (e: Exception) {
            r.mensaje = if (cancelado.get()) "Cancelado." else (e.message ?: "Error de conexión")
            r.cancelado = cancelado.get()
        } finally {
            try { sock?.close() } catch (_: Exception) {}
        }
        r.bytes = hechos
        r.ms = System.currentTimeMillis() - inicio
        return r
    }
}

/** Espera envíos (TCP 53531). */
class Receptor(
    private val destino: Destino,
    private val puerto: Int = Protocolo.PUERTO_ENVIO,
    /** Pregunta a la persona. Bloquea hasta que conteste (máx. 120 s). */
    var decidir: (Oferta) -> Boolean = { false },
) {
    var alAvanzar: (Oferta, Avance) -> Unit = { _, _ -> }
    var alTerminar: (Oferta, Resultado) -> Unit = { _, _ -> }
    var error: String? = null
    private var servidor: ServerSocket? = null
    @Volatile private var activo = false

    fun iniciar(): Boolean {
        return try {
            servidor = ServerSocket().apply { reuseAddress = true; bind(InetSocketAddress(puerto)) }
            activo = true
            thread(name = "JATDrop-receptor", isDaemon = true) {
                while (activo) {
                    val c = try { servidor?.accept() } catch (e: Exception) { if (!activo) break else null } ?: continue
                    thread(name = "JATDrop-conexion", isDaemon = true) { atender(c) }
                }
            }
            true
        } catch (e: Exception) {
            error = if (e is java.net.BindException) "Ya hay otro JAT Drop recibiendo en este equipo." else "No se pudo abrir el puerto: ${e.message}"
            false
        }
    }

    fun detener() {
        activo = false
        try { servidor?.close() } catch (_: Exception) {}
    }

    private fun atender(c: Socket) {
        var oferta: Oferta? = null
        val r = Resultado()
        val inicio = System.currentTimeMillis()
        var salida: Salida? = null
        try {
            c.use { s ->
                s.receiveBufferSize = 1 shl 20
                s.soTimeout = 15_000
                val ent = s.getInputStream().buffered(1 shl 16)
                val sal = s.getOutputStream()
                val o = Protocolo.leerLinea(ent)
                if (o.optString("tipo") != "oferta") return
                val arr = o.optJSONArray("archivos") ?: JSONArray()
                val archivos = (0 until arr.length()).map {
                    val a = arr.getJSONObject(it)
                    val t = a.optLong("tamano", -1)
                    if (t < 0) throw IOException("Tamaño inválido.")
                    ArchivoOferta(a.optString("nombre", "archivo"), t)
                }
                if (archivos.isEmpty() || archivos.size > 100_000) throw IOException("Oferta sin archivos.")
                oferta = Oferta(o.optString("id"), o.optString("nombre", "Equipo"), o.optString("equipo", "pc"),
                    s.inetAddress?.hostAddress ?: "", archivos)
                r.otro = oferta!!.nombreEmisor
                val acepta = try { decidir(oferta!!) } catch (e: Exception) { false }
                if (!acepta) {
                    Protocolo.escribirLinea(sal, JSONObject().put("tipo", "respuesta").put("ok", false).put("motivo", "Rechazado"))
                    r.rechazado = true; r.mensaje = "Rechazado"
                    return
                }
                Protocolo.escribirLinea(sal, JSONObject().put("tipo", "respuesta").put("ok", true))
                s.soTimeout = 60_000
                val total = oferta!!.total
                var hechos = 0L
                val buf = ByteArray(1 shl 18)
                var ultimo = 0L
                for ((i, a) in archivos.withIndex()) {
                    val nombre = Nombres.partes(a.nombre).joinToString("/")
                    salida = destino.nuevo(nombre, a.tamano)
                    val sha = MessageDigest.getInstance("SHA-256")
                    salida!!.flujo.use { f ->
                        var restante = a.tamano
                        while (restante > 0) {
                            val n = ent.read(buf, 0, minOf(buf.size.toLong(), restante).toInt())
                            if (n < 0) throw IOException("Se cortó la conexión a la mitad.")
                            sha.update(buf, 0, n)
                            f.write(buf, 0, n)
                            restante -= n; hechos += n
                            val ahora = System.currentTimeMillis()
                            if (ahora - ultimo > 200) {
                                ultimo = ahora
                                alAvanzar(oferta!!, Avance(a.nombre, i, archivos.size, hechos, total, hechos * 1000.0 / maxOf(1L, ahora - inicio)))
                            }
                        }
                    }
                    val fin = Protocolo.leerLinea(ent)
                    if (fin.optString("sha256").lowercase() != Protocolo.hex(sha.digest())) {
                        salida!!.descartar(); salida = null
                        Protocolo.escribirLinea(sal, JSONObject().put("tipo", "recibido").put("ok", false).put("motivo", "La huella no coincide"))
                        throw IOException("\"${a.nombre}\" llegó dañado y se descartó.")
                    }
                    r.archivos.add(salida!!.confirmar()); salida = null
                    Protocolo.escribirLinea(sal, JSONObject().put("tipo", "recibido").put("ok", true))
                }
                alAvanzar(oferta!!, Avance("", archivos.size, archivos.size, total, total, total * 1000.0 / maxOf(1L, System.currentTimeMillis() - inicio)))
                r.bytes = hechos
                r.ok = true
                r.mensaje = if (archivos.size == 1) "Recibido \"${archivos[0].nombre.substringAfterLast('/')}\"" else "Recibidos ${archivos.size} archivos"
            }
        } catch (e: Exception) {
            r.mensaje = e.message ?: "Error"
        } finally {
            try { salida?.descartar() } catch (_: Exception) {}
            r.ms = System.currentTimeMillis() - inicio
            oferta?.let { alTerminar(it, r) }
        }
    }
}

/** Encuentra equipos en el WiFi (UDP 53530). */
class Descubridor(private val yo: Identidad, private val anunciar: Boolean, private val puertoUdp: Int = Protocolo.PUERTO_DESCUBRIMIENTO) {
    private val vistos = ConcurrentHashMap<String, Dispositivo>()
    private var udp: DatagramSocket? = null
    @Volatile private var activo = false
    var alCambiar: () -> Unit = {}
    var error: String? = null

    val dispositivos: List<Dispositivo>
        get() = vistos.values.filter { System.currentTimeMillis() - it.visto < 10_000 && it.recibe }.sortedBy { it.nombre.lowercase() }

    fun iniciar() {
        try {
            udp = DatagramSocket(null).apply { reuseAddress = true; broadcast = true; bind(InetSocketAddress(puertoUdp)) }
        } catch (e: Exception) { error = "No se pudo escuchar la red: ${e.message}"; return }
        activo = true
        thread(name = "JATDrop-udp", isDaemon = true) {
            val buf = ByteArray(4096)
            while (activo) {
                try {
                    val p = DatagramPacket(buf, buf.size)
                    udp?.receive(p) ?: break
                    procesar(String(p.data, 0, p.length, Charsets.UTF_8), p.address, p.port)
                } catch (e: Exception) { if (!activo) break }
            }
        }
        thread(name = "JATDrop-latido", isDaemon = true) {
            var vuelta = 0
            while (activo) {
                if (anunciar) difundir(mensaje("hola"))
                if (vuelta < 3 || vuelta % 3 == 0) difundir(mensaje("busco"))
                val ahora = System.currentTimeMillis()
                var quito = false
                for ((id, d) in vistos) if (ahora - d.visto > 10_000) { vistos.remove(id); quito = true }
                if (quito) alCambiar()
                vuelta++
                try { Thread.sleep(if (vuelta < 3) 1000 else 3000) } catch (_: InterruptedException) { break }
            }
        }
    }

    private fun procesar(texto: String, origen: InetAddress, puertoOrigen: Int) {
        val j = try { JSONObject(texto) } catch (e: Exception) { return }
        if (j.optString("app") != Protocolo.APP) return
        val id = j.optString("id")
        if (id.isEmpty() || id == yo.id) return
        when (j.optString("tipo")) {
            "busco" -> if (anunciar) enviar(mensaje("hola"), origen, puertoOrigen)
            "hola" -> {
                val d = Dispositivo(id, j.optString("nombre", "Equipo").take(60), if (j.optString("equipo") == "celular") "celular" else "pc",
                    origen.hostAddress ?: "", j.optInt("puerto", Protocolo.PUERTO_ENVIO).coerceIn(1, 65535), j.optBoolean("recibe", true), System.currentTimeMillis())
                val antes = vistos[id]
                vistos[id] = d
                if (antes == null || antes.ip != d.ip || antes.nombre != d.nombre) alCambiar()
            }
            "adios" -> if (vistos.remove(id) != null) alCambiar()
        }
    }

    fun buscar() = thread { difundir(mensaje("busco")) }
    fun buscarEn(ip: String, puerto: Int = puertoUdp) = thread { try { enviar(mensaje("busco"), InetAddress.getByName(ip), puerto) } catch (_: Exception) {} }

    private fun mensaje(tipo: String) = JSONObject().put("app", Protocolo.APP).put("v", Protocolo.VERSION).put("tipo", tipo)
        .put("id", yo.id).put("nombre", yo.nombre).put("equipo", yo.equipo).put("puerto", yo.puerto).put("recibe", yo.recibe && anunciar)

    private fun enviar(j: JSONObject, ip: InetAddress, puerto: Int) {
        try { val b = j.toString().toByteArray(Charsets.UTF_8); udp?.send(DatagramPacket(b, b.size, ip, puerto)) } catch (_: Exception) {}
    }

    private fun difundir(j: JSONObject) { for (ip in direccionesDifusion()) enviar(j, ip, puertoUdp) }

    fun detener() {
        try { if (anunciar) difundir(mensaje("adios")) } catch (_: Exception) {}
        activo = false
        try { udp?.close() } catch (_: Exception) {}
    }

    companion object {
        fun direccionesDifusion(): List<InetAddress> {
            val l = mutableListOf<InetAddress>(InetAddress.getByName("255.255.255.255"))
            try {
                for (ni in NetworkInterface.getNetworkInterfaces()) {
                    if (!ni.isUp || ni.isLoopback) continue
                    for (ia in ni.interfaceAddresses) {
                        val b = ia.broadcast ?: continue
                        if (ia.address is Inet4Address && b !in l) l.add(b)
                    }
                }
            } catch (_: Exception) {}
            return l
        }

        fun misIps(): List<String> {
            val l = mutableListOf<String>()
            try {
                for (ni in NetworkInterface.getNetworkInterfaces()) {
                    if (!ni.isUp || ni.isLoopback) continue
                    for (a in ni.inetAddresses) if (a is Inet4Address) a.hostAddress?.let { l.add(it) }
                }
            } catch (_: Exception) {}
            return l
        }
    }
}
