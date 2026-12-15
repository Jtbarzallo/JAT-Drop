package ec.jat.drop

import android.app.DownloadManager
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Environment
import android.os.Handler
import android.os.Looper
import android.provider.Settings
import org.json.JSONObject
import java.io.File
import java.net.HttpURLConnection
import java.net.URL
import kotlin.concurrent.thread

/** Busca la última versión en GitHub (Releases de JAT-Drop), la descarga y abre el instalador. */
object Actualizador {
    private const val API = "https://api.github.com/repos/Jtbarzallo/JAT-Drop/releases/latest"
    private const val ARCHIVO = "JATDrop-actualizacion.apk"

    data class Respuesta(val ok: Boolean, val hay: Boolean, val nueva: String, val url: String, val notas: String)

    private fun codigo(v: String): Int {
        val p = v.removePrefix("v").split(".").map { it.toIntOrNull() ?: 0 } + listOf(0, 0, 0)
        return p[0] * 10000 + p[1] * 100 + p[2]
    }

    fun buscar(c: Context, respuesta: (Respuesta) -> Unit) {
        thread {
            val r = try {
                val con = URL(API).openConnection() as HttpURLConnection
                con.setRequestProperty("Accept", "application/vnd.github+json")
                con.setRequestProperty("User-Agent", "JATDrop")
                con.connectTimeout = 10000; con.readTimeout = 15000
                val j = JSONObject(con.inputStream.bufferedReader().use { it.readText() })
                val etiqueta = j.optString("tag_name", "")
                var url = ""
                val a = j.optJSONArray("assets")
                if (a != null) for (i in 0 until a.length()) {
                    val x = a.getJSONObject(i)
                    if (x.optString("name").endsWith(".apk")) { url = x.optString("browser_download_url"); break }
                }
                val actual = c.packageManager.getPackageInfo(c.packageName, 0).longVersionCode
                Respuesta(true, codigo(etiqueta) > actual && url.isNotEmpty(), etiqueta.removePrefix("v"), url, j.optString("body", ""))
            } catch (e: Exception) { Respuesta(false, false, "", "", "") }
            respuesta(r)
        }
    }

    fun descargarEInstalar(c: Context, url: String, progreso: (Int) -> Unit) {
        if (!c.packageManager.canRequestPackageInstalls()) {
            c.startActivity(Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:" + c.packageName)).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
            return
        }
        val destino = File(c.getExternalFilesDir(Environment.DIRECTORY_DOWNLOADS), ARCHIVO)
        if (destino.exists()) destino.delete()
        val dm = c.getSystemService(Context.DOWNLOAD_SERVICE) as DownloadManager
        val id = dm.enqueue(DownloadManager.Request(Uri.parse(url))
            .setTitle("Actualización de JAT Drop")
            .setMimeType("application/vnd.android.package-archive")
            .setNotificationVisibility(DownloadManager.Request.VISIBILITY_VISIBLE)
            .setDestinationInExternalFilesDir(c, Environment.DIRECTORY_DOWNLOADS, ARCHIVO))
        val h = Handler(Looper.getMainLooper())
        h.post(object : Runnable {
            override fun run() {
                val cur = dm.query(DownloadManager.Query().setFilterById(id))
                if (cur == null || !cur.moveToFirst()) { cur?.close(); return }
                val st = cur.getInt(cur.getColumnIndexOrThrow(DownloadManager.COLUMN_STATUS))
                val hecho = cur.getLong(cur.getColumnIndexOrThrow(DownloadManager.COLUMN_BYTES_DOWNLOADED_SO_FAR))
                val total = cur.getLong(cur.getColumnIndexOrThrow(DownloadManager.COLUMN_TOTAL_SIZE_BYTES))
                cur.close()
                when (st) {
                    DownloadManager.STATUS_SUCCESSFUL -> {
                        progreso(100)
                        val uri = androidx.core.content.FileProvider.getUriForFile(c, c.packageName + ".archivos", destino)
                        c.startActivity(Intent(Intent.ACTION_VIEW).setDataAndType(uri, "application/vnd.android.package-archive")
                            .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK))
                    }
                    DownloadManager.STATUS_FAILED -> progreso(-1)
                    else -> { progreso(if (total > 0) ((hecho * 100) / total).toInt() else 0); h.postDelayed(this, 500) }
                }
            }
        })
    }
}
