package ec.jat.drop

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Assume.assumeTrue
import org.junit.Test
import java.io.File
import java.io.FileInputStream
import java.io.FileOutputStream
import java.net.ServerSocket
import java.security.MessageDigest
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicReference
import kotlin.random.Random

/** Destino de prueba: guarda en una carpeta normal, igual que el programa de PC. */
class DestinoCarpeta(private val base: File) : Destino {
    override fun nuevo(nombreRelativo: String, tamano: Long): Salida {
        var f = File(base, nombreRelativo)
        f.parentFile?.mkdirs()
        var n = 2
        val nombre = f.nameWithoutExtension; val ext = if (f.extension.isEmpty()) "" else "." + f.extension
        while (f.exists()) { f = File(f.parentFile, "$nombre ($n)$ext"); n++ }
        val parcial = File(f.path + ".jatdrop-parcial")
        val final = f
        return object : Salida {
            override val flujo = FileOutputStream(parcial)
            override fun confirmar(): String { parcial.renameTo(final); return final.path }
            override fun descartar() { parcial.delete() }
        }
    }
}

fun huella(f: File): String = Protocolo.hex(MessageDigest.getInstance("SHA-256").digest(f.readBytes()))
fun puertoLibre(): Int = ServerSocket(0).use { it.localPort }
fun archivo(dir: File, nombre: String, bytes: Int, semilla: Int = 1): File {
    val f = File(dir, nombre); f.parentFile?.mkdirs(); f.writeBytes(Random(semilla).nextBytes(bytes)); return f
}
fun fuente(f: File, nombre: String = f.name) = Fuente(nombre, f.length()) { FileInputStream(f) }
val yo = Identidad("kotlin-1", "Redmi de prueba", "celular")

class ProtocoloTest {
    private fun tmp(): File = kotlin.io.path.createTempDirectory("jatdrop").toFile()

    private fun receptor(dir: File, puerto: Int, acepta: Boolean = true): Pair<Receptor, Pair<CountDownLatch, AtomicReference<Resultado>>> {
        val fin = CountDownLatch(1); val res = AtomicReference<Resultado>()
        val r = Receptor(DestinoCarpeta(dir), puerto) { acepta }
        r.alTerminar = { _, x -> res.set(x); fin.countDown() }
        assertTrue(r.error ?: "", r.iniciar())
        return r to (fin to res)
    }

    @Test fun enviaYRecibeVariosArchivosIguales() {
        val t = tmp(); val dest = File(t, "dest"); val p = puertoLibre()
        val a = archivo(t, "uno.jpg", 300_000, 1); val b = archivo(t, "dos.bin", 3_000_000, 2); val c = archivo(t, "vacío.txt", 0, 3)
        val (rec, espera) = receptor(dest, p)
        val r = Emisor.enviar("127.0.0.1", p, yo, listOf(fuente(a), fuente(b, "Carpeta/sub/dos.bin"), fuente(c)))
        assertTrue(r.mensaje, r.ok)
        assertTrue(espera.first.await(20, TimeUnit.SECONDS)); assertTrue(espera.second.get().ok)
        assertEquals(huella(a), huella(File(dest, "uno.jpg")))
        assertEquals(huella(b), huella(File(dest, "Carpeta/sub/dos.bin")))
        assertEquals(0L, File(dest, "vacío.txt").length())
        rec.detener()
    }

    @Test fun rechazoAvisaAlEmisor() {
        val t = tmp(); val p = puertoLibre()
        val (rec, espera) = receptor(File(t, "d"), p, acepta = false)
        val r = Emisor.enviar("127.0.0.1", p, yo, listOf(fuente(archivo(t, "x.txt", 10))))
        assertFalse(r.ok); assertTrue(r.rechazado)
        assertTrue(espera.first.await(10, TimeUnit.SECONDS)); assertTrue(espera.second.get().rechazado)
        rec.detener()
    }

    @Test fun nombresMaliciososQuedanAdentro() {
        assertEquals(listOf("evil.txt"), Nombres.partes("../../evil.txt"))
        assertEquals(listOf("etc", "passwd"), Nombres.partes("/etc/passwd"))
        assertEquals("_con.txt", Nombres.partes("con.txt").last())
        assertEquals("a_b_c_.txt", Nombres.partes("a:b|c?.txt").last())
        assertEquals(listOf("archivo"), Nombres.partes("../.."))
        assertEquals("Año niño 😀.jpg", Nombres.partes("Año niño 😀.jpg").last())
    }

    @Test fun cancelarDejaSinRestos() {
        val t = tmp(); val dest = File(t, "d"); val p = puertoLibre()
        val (rec, espera) = receptor(dest, p)
        val grande = archivo(t, "grande.bin", 50_000_000, 7)
        val cancelar = AtomicBoolean(false)
        // se cancela apenas el otro acepta (en la misma PC 50 MB pasan en milisegundos)
        val r = Emisor.enviar("127.0.0.1", p, yo, listOf(fuente(grande)), cancelar, esperando = { Thread { Thread.sleep(30); cancelar.set(true) }.start() })
        assertTrue(r.mensaje, r.cancelado)
        assertTrue(espera.first.await(20, TimeUnit.SECONDS)); assertFalse(espera.second.get().ok)
        assertTrue("sin restos", dest.walk().none { it.isFile })
        rec.detener()
    }

    @Test fun equipoApagadoDaMensajeClaro() {
        val r = Emisor.enviar("127.0.0.1", puertoLibre(), yo, listOf(Fuente("x", 1) { "x".byteInputStream() }))
        assertFalse(r.ok)
        assertTrue(r.mensaje, r.mensaje.contains("no está recibiendo") || r.mensaje.contains("No contesta"))
    }

    @Test fun descubrimientoPorPreguntaDirecta() {
        val pu1 = puertoLibre(); val pu2 = puertoLibre()
        val receptor = Descubridor(Identidad("rec", "PC de Jorge", "pc"), anunciar = true, puertoUdp = pu1)
        receptor.iniciar()
        val buscador = Descubridor(Identidad("bus", "Redmi", "celular", 0, false), anunciar = false, puertoUdp = pu2)
        val visto = CountDownLatch(1)
        buscador.alCambiar = { if (buscador.dispositivos.any { it.id == "rec" }) visto.countDown() }
        buscador.iniciar()
        repeat(20) { if (visto.count > 0) { buscador.buscarEn("127.0.0.1", pu1); Thread.sleep(250) } }
        assertTrue("no lo encontró", visto.await(5, TimeUnit.SECONDS))
        assertEquals("PC de Jorge", buscador.dispositivos.single().nombre)
        receptor.detener(); buscador.detener()
    }

    // ===== Pruebas cruzadas con el programa de PC (C#). Solo corren en GitHub cuando se pasan las variables. =====

    /** Kotlin → C#: JATDROP_ENVIAR_A=127.0.0.1:54531 */
    @Test fun cruzadaEnviarAlProgramaDePc() {
        val destino = System.getenv("JATDROP_ENVIAR_A"); assumeTrue(destino != null)
        val (ip, puerto) = destino!!.split(":")
        val t = tmp()
        val a = archivo(t, "Desde Android ñ.jpg", 2_500_000, 11)
        val b = archivo(t, "doc.pdf", 123_457, 12)
        val r = Emisor.enviar(ip, puerto.toInt(), yo, listOf(fuente(a), fuente(b, "Carpeta Android/doc.pdf")))
        assertTrue(r.mensaje, r.ok)
        File(System.getenv("JATDROP_HUELLAS") ?: "/tmp/huellas_kotlin.txt").writeText(huella(a) + "\n" + huella(b) + "\n")
    }

    /** C# → Kotlin: JATDROP_RECIBIR_EN=54532, JATDROP_ESPERADO=<carpeta con los archivos que manda la PC> */
    @Test fun cruzadaRecibirDelProgramaDePc() {
        val puerto = System.getenv("JATDROP_RECIBIR_EN"); assumeTrue(puerto != null)
        val esperado = File(System.getenv("JATDROP_ESPERADO")!!)
        val dest = tmp()
        val (rec, espera) = receptor(dest, puerto!!.toInt())
        File(System.getenv("JATDROP_LISTO") ?: "/tmp/kotlin_listo").writeText("listo")
        assertTrue("no llegó nada en 120 s", espera.first.await(120, TimeUnit.SECONDS))
        assertTrue(espera.second.get().mensaje, espera.second.get().ok)
        for (f in esperado.walk().filter { it.isFile }) {
            val rel = f.relativeTo(esperado.parentFile).path
            val llego = File(dest, rel)
            assertTrue("falta $rel", llego.exists())
            assertEquals("huella de $rel", huella(f), huella(llego))
        }
        rec.detener()
    }
}
