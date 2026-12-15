package ec.jat.drop

import android.app.Application
import android.content.ContentValues
import android.content.Context
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.provider.MediaStore
import android.provider.OpenableColumns
import android.webkit.MimeTypeMap
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.io.FileInputStream
import java.io.IOException
import java.io.OutputStream
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import java.util.UUID

/** Guarda los errores inesperados en un archivo (para revisar fallas). */
class App : Application() {
    override fun onCreate() {
        super.onCreate()
        val anterior = Thread.getDefaultUncaughtExceptionHandler()
        Thread.setDefaultUncaughtExceptionHandler { t, e ->
            try {
                val f = File(getExternalFilesDir(null), "errores.txt")
                val hora = SimpleDateFormat("yyyy-MM-dd HH:mm:ss", Locale.US).format(Date())
                f.appendText("\n[$hora]\n" + android.util.Log.getStackTraceString(e))
            } catch (_: Exception) {}
            anterior?.uncaughtException(t, e)
        }
    }
}

const val CARPETA = "JAT Drop"

object Ajustes {
    private fun p(c: Context) = c.getSharedPreferences("ajustes", Context.MODE_PRIVATE)

    fun id(c: Context): String = p(c).getString("id", null) ?: UUID.randomUUID().toString().replace("-", "").also { p(c).edit().putString("id", it).apply() }
    fun nombre(c: Context): String = p(c).getString("nombre", null)?.takeIf { it.isNotBlank() } ?: (Build.MODEL ?: "Celular")
    fun setNombre(c: Context, v: String) = p(c).edit().putString("nombre", v.trim().take(40)).apply()
    fun recibirSiempre(c: Context) = p(c).getBoolean("recibir_siempre", true)
    fun setRecibirSiempre(c: Context, v: Boolean) = p(c).edit().putBoolean("recibir_siempre", v).apply()
    fun autoActualizar(c: Context) = p(c).getBoolean("auto_actualizar", true)
    fun setAutoActualizar(c: Context, v: Boolean) = p(c).edit().putBoolean("auto_actualizar", v).apply()

    fun confiables(c: Context): Map<String, String> {
        val j = JSONObject(p(c).getString("confiables", "{}") ?: "{}")
        return j.keys().asSequence().associateWith { j.optString(it) }
    }
    fun confiar(c: Context, id: String, nombre: String) {
        val j = JSONObject(p(c).getString("confiables", "{}") ?: "{}").put(id, nombre)
        p(c).edit().putString("confiables", j.toString()).apply()
    }
    fun olvidarConfiables(c: Context) = p(c).edit().putString("confiables", "{}").apply()

    fun identidad(c: Context, recibe: Boolean = true) = Identidad(id(c), nombre(c), "celular", Protocolo.PUERTO_ENVIO, recibe)
}

/** Lo que se envió y recibió. Se guarda en la app y en un respaldo dentro de Descargas/JAT Drop. */
object Historial {
    data class Mov(val fecha: Long, val recibido: Boolean, val otro: String, val ok: Boolean, val mensaje: String, val archivos: List<String>, val bytes: Long)

    private fun p(c: Context) = c.getSharedPreferences("historial", Context.MODE_PRIVATE)

    fun todos(c: Context): List<Mov> {
        val arr = try { JSONArray(p(c).getString("lista", "[]")) } catch (e: Exception) { JSONArray() }
        return (0 until arr.length()).mapNotNull {
            val o = arr.optJSONObject(it) ?: return@mapNotNull null
            val a = o.optJSONArray("archivos") ?: JSONArray()
            Mov(o.optLong("fecha"), o.optBoolean("recibido"), o.optString("otro"), o.optBoolean("ok"), o.optString("mensaje"),
                (0 until a.length()).map { i -> a.optString(i) }, o.optLong("bytes"))
        }
    }

    fun agregar(c: Context, m: Mov) {
        val lista = (todos(c) + m).takeLast(300)
        val arr = JSONArray()
        for (x in lista) arr.put(JSONObject().put("fecha", x.fecha).put("recibido", x.recibido).put("otro", x.otro).put("ok", x.ok)
            .put("mensaje", x.mensaje).put("archivos", JSONArray(x.archivos)).put("bytes", x.bytes))
        p(c).edit().putString("lista", arr.toString()).apply()
        respaldar(c, JSONObject().put("app", "JAT Drop").put("historial", arr).put("confiables", JSONObject(Ajustes.confiables(c))).toString(2))
    }

    /** Copia de respaldo en Descargas/JAT Drop (sobrevive si se desinstala la app). */
    private fun respaldar(c: Context, texto: String) {
        try {
            val r = c.contentResolver
            val guardado = p(c).getString("uri_respaldo", null)?.let { Uri.parse(it) }
            val escribir = { u: Uri -> r.openOutputStream(u, "wt")?.use { it.write(texto.toByteArray()) } != null }
            if (guardado != null && try { escribir(guardado) } catch (e: Exception) { false }) return
            val v = ContentValues().apply {
                put(MediaStore.MediaColumns.DISPLAY_NAME, "respaldo_historial_jatdrop.json")
                put(MediaStore.MediaColumns.MIME_TYPE, "application/json")
                put(MediaStore.MediaColumns.RELATIVE_PATH, Environment.DIRECTORY_DOWNLOADS + "/" + CARPETA)
            }
            val u = r.insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, v) ?: return
            escribir(u)
            p(c).edit().putString("uri_respaldo", u.toString()).apply()
        } catch (_: Exception) {}
    }

    /** Recupera un respaldo elegido con el selector de archivos (después de reinstalar). */
    fun recuperar(c: Context, uri: Uri): Int {
        val texto = c.contentResolver.openInputStream(uri)?.use { it.readBytes().toString(Charsets.UTF_8) } ?: return 0
        val j = JSONObject(texto)
        val arr = j.optJSONArray("historial") ?: return 0
        p(c).edit().putString("lista", arr.toString()).apply()
        j.optJSONObject("confiables")?.let { conf -> conf.keys().forEach { Ajustes.confiar(c, it, conf.optString(it)) } }
        return arr.length()
    }
}

/** Guarda lo recibido en Descargas/JAT Drop (se ve en la app Archivos y en la PC por cable). */
class DestinoDescargas(private val c: Context) : Destino {
    override fun nuevo(nombreRelativo: String, tamano: Long): Salida {
        val partes = nombreRelativo.split('/')
        val nombre = partes.last()
        val sub = partes.dropLast(1).joinToString("/")
        val ext = nombre.substringAfterLast('.', "").lowercase()
        val mime = MimeTypeMap.getSingleton().getMimeTypeFromExtension(ext) ?: "application/octet-stream"
        val v = ContentValues().apply {
            put(MediaStore.MediaColumns.DISPLAY_NAME, nombre)
            put(MediaStore.MediaColumns.MIME_TYPE, mime)
            put(MediaStore.MediaColumns.RELATIVE_PATH, Environment.DIRECTORY_DOWNLOADS + "/" + CARPETA + if (sub.isNotEmpty()) "/$sub" else "")
            put(MediaStore.MediaColumns.IS_PENDING, 1)
        }
        val r = c.contentResolver
        val uri = r.insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, v) ?: throw IOException("No se pudo crear \"$nombre\" en Descargas.")
        val out = r.openOutputStream(uri) ?: run { r.delete(uri, null, null); throw IOException("No se pudo escribir \"$nombre\".") }
        return object : Salida {
            override val flujo: OutputStream = out.buffered(1 shl 16)
            override fun confirmar(): String {
                r.update(uri, ContentValues().apply { put(MediaStore.MediaColumns.IS_PENDING, 0) }, null, null)
                return uri.toString()
            }
            override fun descartar() {
                try { flujo.close() } catch (_: Exception) {}
                try { r.delete(uri, null, null) } catch (_: Exception) {}
            }
        }
    }
}

/** Convierte lo que eligió la persona (galería, archivos, compartir) en cosas para enviar. */
object Fuentes {
    fun desdeUris(c: Context, uris: List<Uri>): List<Fuente> {
        val r = c.contentResolver
        val l = mutableListOf<Fuente>()
        for (u in uris) {
            var nombre = "archivo"; var tam = -1L
            try {
                r.query(u, arrayOf(OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE), null, null, null)?.use { cur ->
                    if (cur.moveToFirst()) {
                        cur.getString(0)?.let { nombre = it }
                        if (!cur.isNull(1)) tam = cur.getLong(1)
                    }
                }
            } catch (_: Exception) {}
            if (u.scheme == "file") u.path?.let { val f = File(it); nombre = f.name; tam = f.length() }
            if (tam < 0) {
                // Tamaño desconocido: se copia primero a la memoria temporal
                val tmp = File(c.cacheDir, "envio_" + System.nanoTime() + "_" + nombre)
                r.openInputStream(u)?.use { i -> tmp.outputStream().use { o -> i.copyTo(o) } } ?: continue
                l.add(Fuente(nombre, tmp.length()) { FileInputStream(tmp) })
            } else {
                l.add(Fuente(nombre, tam) { r.openInputStream(u) ?: throw IOException("No se pudo abrir \"$nombre\".") })
            }
        }
        // nombres repetidos (ej. dos "image.jpg" de la galería) → image (2).jpg
        val usados = mutableMapOf<String, Int>()
        return l.map { f ->
            val n = usados.merge(f.nombre.lowercase(), 1, Int::plus)!!
            if (n == 1) f else {
                val base = f.nombre.substringBeforeLast('.'); val ext = f.nombre.substringAfterLast('.', "")
                Fuente(if (ext.isEmpty()) "$base ($n)" else "$base ($n).$ext", f.tamano, f.abrir)
            }
        }
    }
}
