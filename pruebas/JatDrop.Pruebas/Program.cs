// Pruebas duras del núcleo de JAT Drop. También sirve de "equipo de prueba" para las pruebas cruzadas con la app Android:
//   dotnet run -- recibir <carpeta> <puerto> <cuántos envíos esperar>
//   dotnet run -- enviar <ip> <puerto> <archivo o carpeta>...
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using JatDrop.Core;

if (args.Length > 0 && args[0] == "recibir") return await ModoRecibir(args);
if (args.Length > 0 && args[0] == "enviar") return await ModoEnviar(args);

int ok = 0, mal = 0;
var raiz = Path.Combine(Path.GetTempPath(), "pruebas_jatdrop_" + Guid.NewGuid().ToString("N")[..6]);
int puertoBase = 54000 + Random.Shared.Next(0, 3000);
int siguientePuerto = 0;
int Puerto() => puertoBase + (siguientePuerto++);

async Task Prueba(string nombre, Func<string, Task> accion)
{
    var c = Path.Combine(raiz, $"p{ok + mal:000}");
    Directory.CreateDirectory(c);
    try
    {
        var t = accion(c);
        if (await Task.WhenAny(t, Task.Delay(TimeSpan.FromSeconds(90))) != t) throw new TimeoutException("tardó más de 90 s");
        await t;
        ok++; Console.WriteLine($"OK    {nombre}");
    }
    catch (Exception ex) { mal++; Console.WriteLine($"FALLA {nombre}\n      {ex.GetType().Name}: {ex.Message}"); }
}
void Igual<T>(T e, T r, string q = "") { if (!EqualityComparer<T>.Default.Equals(e, r)) throw new Exception($"{q} esperaba «{e}» y salió «{r}»"); }
void Cierto(bool c, string q) { if (!c) throw new Exception(q); }
string Archivo(string carpeta, string rel, int bytes, int semilla = 1)
{
    var r = Path.Combine(carpeta, rel.Replace('/', Path.DirectorySeparatorChar));
    Directory.CreateDirectory(Path.GetDirectoryName(r)!);
    var b = new byte[bytes]; new Random(semilla).NextBytes(b); File.WriteAllBytes(r, b); return r;
}
string Huella(string r) { using var s = File.OpenRead(r); return Protocolo.Hex(SHA256.HashData(s)); }
var yo = new Identidad("emisor-1", "PC de prueba", "pc");

(Receptor rec, TaskCompletionSource<ResultadoTransferencia> fin) Receptor(string carpeta, int puerto, Func<Oferta, bool>? decidir = null)
{
    var r = new Receptor(carpeta, puerto) { Decidir = (o, _) => Task.FromResult(decidir?.Invoke(o) ?? true) };
    var tcs = new TaskCompletionSource<ResultadoTransferencia>(TaskCreationOptions.RunContinuationsAsynchronously);
    r.Terminado += (_, res) => tcs.TrySetResult(res);
    if (!r.Iniciar()) throw new Exception(r.Error);
    return (r, tcs);
}

// ===================== NOMBRES =====================
await Prueba("Nombres: rutas maliciosas no salen de la carpeta", async c =>
{
    foreach (var malo in new[] { "../../evil.txt", "..\\..\\evil.txt", "/etc/passwd", "C:\\Windows\\x.dll", "a/../../../b.txt", "....//x", "con.txt", "a:b|c?.txt", "", "   ", "./././" })
    {
        var r = Nombres.RutaSegura(c, malo);
        Cierto(Path.GetFullPath(r).StartsWith(Path.GetFullPath(c)), $"«{malo}» salió de la carpeta: {r}");
    }
    Igual("_con.txt", Nombres.Partes("con.txt")[^1], "reservado");
    Igual("a_b_c_.txt", Nombres.Partes("a:b|c?.txt")[^1], "signos");
    await Task.CompletedTask;
});
await Prueba("Nombres: no pisa archivos existentes", async c =>
{
    File.WriteAllText(Path.Combine(c, "foto.jpg"), "x");
    Igual("foto (2).jpg", Path.GetFileName(Nombres.RutaSegura(c, "foto.jpg")));
    await Task.CompletedTask;
});
await Prueba("Nombres: ñ, tildes y emojis se conservan", async c =>
{
    Igual("Año niño 😀.jpg", Path.GetFileName(Nombres.RutaSegura(c, "Año niño 😀.jpg")));
    await Task.CompletedTask;
});

// ===================== ENVÍO =====================
await Prueba("Enviar 3 archivos y una carpeta: llegan iguales (SHA-256)", async c =>
{
    var origen = Path.Combine(c, "origen"); var destino = Path.Combine(c, "destino");
    var a1 = Archivo(origen, "uno.jpg", 300_000, 1);
    var a2 = Archivo(origen, "dos.pdf", 5_000_000, 2);
    var a3 = Archivo(origen, "vacío.txt", 0, 3);
    Archivo(origen, "Carpeta/sub/tres.bin", 70_000, 4);
    Archivo(origen, "Carpeta/cuatro.bin", 1, 5);
    int p = Puerto();
    var (rec, fin) = Receptor(destino, p);
    using var _ = rec;
    var lista = Emisor.Preparar(new[] { a1, a2, a3, Path.Combine(origen, "Carpeta") });
    Igual(5, lista.Count, "archivos preparados");
    var res = await Emisor.Enviar("127.0.0.1", p, yo, lista);
    Cierto(res.Ok, res.Mensaje);
    var r = await fin.Task;
    Cierto(r.Ok, r.Mensaje);
    Igual(Huella(a1), Huella(Path.Combine(destino, "uno.jpg")));
    Igual(Huella(a2), Huella(Path.Combine(destino, "dos.pdf")));
    Igual(0L, new FileInfo(Path.Combine(destino, "vacío.txt")).Length, "archivo vacío");
    Cierto(File.Exists(Path.Combine(destino, "Carpeta", "sub", "tres.bin")), "subcarpetas");
    Cierto(!Directory.EnumerateFiles(destino, "*.jatdrop-parcial", SearchOption.AllDirectories).Any(), "sin parciales");
});
await Prueba("Rechazar: el emisor se entera y no llega nada", async c =>
{
    int p = Puerto();
    var (rec, fin) = Receptor(Path.Combine(c, "d"), p, _ => false);
    using var _ = rec;
    var res = await Emisor.Enviar("127.0.0.1", p, yo, Emisor.Preparar(new[] { Archivo(c, "x.txt", 10) }));
    Cierto(!res.Ok && res.Rechazado, "debía decir rechazado: " + res.Mensaje);
    Cierto((await fin.Task).Rechazado, "receptor rechazó");
    Cierto(!Directory.Exists(Path.Combine(c, "d")) || !Directory.EnumerateFiles(Path.Combine(c, "d")).Any(), "no llegó nada");
});
await Prueba("La oferta trae nombre del equipo, cantidad y tamaño", async c =>
{
    int p = Puerto(); Oferta? vista = null;
    var (rec, fin) = Receptor(Path.Combine(c, "d"), p, o => { vista = o; return true; });
    using var _ = rec;
    await Emisor.Enviar("127.0.0.1", p, yo, Emisor.Preparar(new[] { Archivo(c, "a.txt", 1000), Archivo(c, "b.txt", 24) }));
    await fin.Task;
    Igual("PC de prueba", vista!.NombreEmisor); Igual(2, vista.Archivos.Count); Igual(1024L, vista.Total);
    Igual("2 archivos (1 KB)", vista.Resumen());
});
await Prueba("Huella falsa: el receptor descarta el archivo dañado", async c =>
{
    int p = Puerto(); var destino = Path.Combine(c, "d");
    var (rec, fin) = Receptor(destino, p);
    using var _ = rec;
    // Emisor tramposo: manda bytes y una huella que no coincide
    using var cli = new TcpClient(); await cli.ConnectAsync(IPAddress.Loopback, p);
    var s = cli.GetStream();
    await Protocolo.EscribirLinea(s, new JsonObject { ["tipo"] = "oferta", ["v"] = 1, ["id"] = "x", ["nombre"] = "Malo", ["equipo"] = "pc", ["archivos"] = new JsonArray(new JsonObject { ["nombre"] = "dañado.txt", ["tamano"] = 5 }) }, default);
    Cierto((await Protocolo.LeerLinea(s, default)).Logico("ok"), "aceptó");
    await s.WriteAsync(Encoding.UTF8.GetBytes("hola!"));
    await Protocolo.EscribirLinea(s, new JsonObject { ["tipo"] = "fin", ["sha256"] = new string('0', 64) }, default);
    var r = await Protocolo.LeerLinea(s, default);
    Cierto(!r.Logico("ok"), "debía rechazar la huella");
    var res = await fin.Task;
    Cierto(!res.Ok, "resultado con error");
    Cierto(!Directory.EnumerateFiles(destino, "*", SearchOption.AllDirectories).Any(), "no debe quedar nada guardado");
});
await Prueba("Se corta a la mitad: no queda archivo a medias", async c =>
{
    int p = Puerto(); var destino = Path.Combine(c, "d");
    var (rec, fin) = Receptor(destino, p);
    using var _ = rec;
    using (var cli = new TcpClient())
    {
        await cli.ConnectAsync(IPAddress.Loopback, p);
        var s = cli.GetStream();
        await Protocolo.EscribirLinea(s, new JsonObject { ["tipo"] = "oferta", ["id"] = "x", ["nombre"] = "Corte", ["archivos"] = new JsonArray(new JsonObject { ["nombre"] = "grande.bin", ["tamano"] = 10_000_000 }) }, default);
        await Protocolo.LeerLinea(s, default);
        await s.WriteAsync(new byte[3_000_000]);
    } // se cierra la conexión
    var res = await fin.Task;
    Cierto(!res.Ok, "debía fallar");
    Cierto(!Directory.EnumerateFiles(destino, "*", SearchOption.AllDirectories).Any(), "sin restos");
});
await Prueba("Cancelar desde el emisor: avisa Cancelado y el receptor limpia", async c =>
{
    int p = Puerto(); var destino = Path.Combine(c, "d");
    var (rec, fin) = Receptor(destino, p);
    using var _ = rec;
    var grande = Archivo(c, "grande.bin", 200_000_000, 9);
    var cts = new CancellationTokenSource();
    var prog = new Progress<Avance>(a => { if (a.BytesHechos > 20_000_000) cts.Cancel(); });
    var res = await Emisor.Enviar("127.0.0.1", p, yo, Emisor.Preparar(new[] { grande }), prog, cts.Token);
    Cierto(res.Cancelado, "debía cancelar: " + res.Mensaje);
    var r = await fin.Task;
    Cierto(!r.Ok, "receptor no completó");
    Cierto(!Directory.EnumerateFiles(destino, "*", SearchOption.AllDirectories).Any(), "sin restos");
});
await Prueba("Nombre repetido en el destino: llega como (2) sin pisar", async c =>
{
    int p = Puerto(); var destino = Path.Combine(c, "d");
    Directory.CreateDirectory(destino); File.WriteAllText(Path.Combine(destino, "foto.jpg"), "ORIGINAL");
    var (rec, fin) = Receptor(destino, p);
    using var _ = rec;
    await Emisor.Enviar("127.0.0.1", p, yo, Emisor.Preparar(new[] { Archivo(c, "foto.jpg", 50) }));
    Cierto((await fin.Task).Ok, "recibió");
    Igual("ORIGINAL", File.ReadAllText(Path.Combine(destino, "foto.jpg")));
    Cierto(File.Exists(Path.Combine(destino, "foto (2).jpg")), "(2)");
});
await Prueba("Nombres maliciosos por la red quedan dentro de la carpeta", async c =>
{
    int p = Puerto(); var destino = Path.Combine(c, "d");
    var (rec, fin) = Receptor(destino, p);
    using var _ = rec;
    var a = Archivo(c, "x.txt", 3);
    var res = await Emisor.Enviar("127.0.0.1", p, yo, new[] { new ArchivoAEnviar(a, "../../../escapado.txt", 3) });
    Cierto(res.Ok, res.Mensaje); await fin.Task;
    Cierto(File.Exists(Path.Combine(destino, "escapado.txt")), "quedó adentro");
    Cierto(!File.Exists(Path.Combine(c, "escapado.txt")) && !File.Exists(Path.Combine(raiz, "escapado.txt")), "no escapó");
});
await Prueba("Equipo apagado: mensaje claro y rápido", async c =>
{
    var sw = Stopwatch.StartNew();
    var res = await Emisor.Enviar("127.0.0.1", Puerto(), yo, Emisor.Preparar(new[] { Archivo(c, "x.txt", 3) }));
    Cierto(!res.Ok, "no debía funcionar");
    Cierto(res.Mensaje.Contains("no está recibiendo") || res.Mensaje.Contains("No contesta"), res.Mensaje);
    Cierto(sw.Elapsed.TotalSeconds < 10, "tardó " + sw.Elapsed.TotalSeconds);
});
await Prueba("Oferta basura o vacía no rompe al receptor", async c =>
{
    int p = Puerto();
    var (rec, fin) = Receptor(Path.Combine(c, "d"), p);
    using var _ = rec;
    foreach (var basura in new[] { "hola\n", "{{{\n", "{\"tipo\":\"oferta\",\"archivos\":[]}\n", new string('x', 70_000) + "\n" })
    {
        using var cli = new TcpClient(); await cli.ConnectAsync(IPAddress.Loopback, p);
        try { await cli.GetStream().WriteAsync(Encoding.UTF8.GetBytes(basura)); } catch { }
        await Task.Delay(200);
    }
    // después de la basura, un envío normal funciona
    var fin2 = new TaskCompletionSource<ResultadoTransferencia>();
    rec.Terminado += (_, r) => { if (r.Ok) fin2.TrySetResult(r); };
    var res = await Emisor.Enviar("127.0.0.1", p, yo, Emisor.Preparar(new[] { Archivo(c, "bien.txt", 10) }));
    Cierto(res.Ok, "envío normal después de basura: " + res.Mensaje);
});
await Prueba("Dos envíos a la vez al mismo receptor", async c =>
{
    int p = Puerto(); var destino = Path.Combine(c, "d");
    using var rec = new Receptor(destino, p) { Decidir = (_, _) => Task.FromResult(true) };
    Cierto(rec.Iniciar(), rec.Error ?? "");
    var t1 = Emisor.Enviar("127.0.0.1", p, yo, Emisor.Preparar(new[] { Archivo(c, "a/uno.bin", 4_000_000, 1) }));
    var t2 = Emisor.Enviar("127.0.0.1", p, yo, Emisor.Preparar(new[] { Archivo(c, "b/dos.bin", 4_000_000, 2) }));
    var r = await Task.WhenAll(t1, t2);
    Cierto(r.All(x => x.Ok), string.Join(" / ", r.Select(x => x.Mensaje)));
    Igual(Huella(Path.Combine(c, "a", "uno.bin")), Huella(Path.Combine(destino, "uno.bin")));
});
await Prueba("Velocidad: 300 MB en la misma PC", async c =>
{
    int p = Puerto(); var destino = Path.Combine(c, "d");
    var (rec, fin) = Receptor(destino, p);
    using var _ = rec;
    var grande = Path.Combine(c, "grande.bin");
    using (var fs = File.Create(grande)) { var b = new byte[1 << 20]; new Random(3).NextBytes(b); for (int i = 0; i < 300; i++) fs.Write(b); }
    var res = await Emisor.Enviar("127.0.0.1", p, yo, Emisor.Preparar(new[] { grande }));
    Cierto(res.Ok, res.Mensaje); await fin.Task;
    double mbs = 300 / res.Duracion.TotalSeconds;
    Console.WriteLine($"      (300 MB en {res.Duracion.TotalSeconds:0.0} s = {mbs:0} MB/s; en WiFi el límite es el router)");
    Cierto(mbs > 30, "muy lento: " + mbs);
    Igual(new FileInfo(grande).Length, new FileInfo(Path.Combine(destino, "grande.bin")).Length);
});

// ===================== DESCUBRIMIENTO =====================
await Prueba("Descubrimiento: un emisor encuentra al receptor (pregunta directa)", async c =>
{
    int pu = Puerto();
    using var receptor = new Descubridor(new Identidad("rec-1", "Redmi de Jorge", "celular", 53531), anunciar: true, puertoUdp: pu);
    receptor.Iniciar();
    int pu2 = Puerto();
    using var buscador = new Descubridor(new Identidad("bus-1", "Explorador", "pc", 0, false), anunciar: false, puertoUdp: pu2);
    var visto = new TaskCompletionSource();
    buscador.Cambio += () => { if (buscador.Dispositivos.Any(d => d.Id == "rec-1")) visto.TrySetResult(); };
    buscador.Iniciar();
    // el buscador pregunta directo; el receptor contesta a la IP:puerto de quien preguntó
    for (int i = 0; i < 20 && !visto.Task.IsCompleted; i++) { buscador.BuscarEn(IPAddress.Loopback, pu); await Task.Delay(200); }
    Cierto(visto.Task.IsCompleted, "no lo encontró");
    var d = buscador.Dispositivos.Single();
    Igual("Redmi de Jorge", d.Nombre); Igual("celular", d.Equipo); Igual(53531, d.Puerto); Igual("📱", d.Icono);
    Cierto(receptor.Dispositivos.Count == 0, "el que solo busca no aparece como receptor");
});
await Prueba("Descubrimiento con puerto propio (Explorador JAT junto a JAT Drop en la misma PC)", async c =>
{
    int pu = Puerto();
    using var receptor = new Descubridor(new Identidad("rec-2", "PC de Jorge", "pc"), anunciar: true, puertoUdp: pu);
    receptor.Iniciar();
    using var explorador = new Descubridor(new Identidad("exp-1", "Explorador JAT", "pc", 0, false), anunciar: false, puertoUdp: pu, puertoPropio: true);
    var visto = new TaskCompletionSource();
    explorador.Cambio += () => { if (explorador.Dispositivos.Any(d => d.Id == "rec-2")) visto.TrySetResult(); };
    explorador.Iniciar();
    for (int i = 0; i < 20 && !visto.Task.IsCompleted; i++) { explorador.BuscarEn(IPAddress.Loopback, pu); await Task.Delay(200); }
    Cierto(visto.Task.IsCompleted, "no lo encontró con puerto propio");
});
await Prueba("Descubrimiento: ignora mensajes de otras apps y basura", async c =>
{
    int pu = Puerto();
    using var d = new Descubridor(new Identidad("yo", "Yo", "pc"), true, pu);
    d.Iniciar();
    using var u = new UdpClient();
    foreach (var m in new[] { "basura", "{\"app\":\"Otra\",\"tipo\":\"hola\",\"id\":\"z\"}", "{\"app\":\"JATDrop\",\"tipo\":\"hola\",\"id\":\"yo\"}" })
    { var b = Encoding.UTF8.GetBytes(m); await u.SendAsync(b, b.Length, new IPEndPoint(IPAddress.Loopback, pu)); }
    await Task.Delay(500);
    Igual(0, d.Dispositivos.Count, "no debía agregar nada");
});
await Prueba("Direcciones de difusión incluyen 255.255.255.255", async c =>
{
    Cierto(Descubridor.DireccionesDifusion().Contains(IPAddress.Broadcast), "falta difusión general");
    await Task.CompletedTask;
});

// ===================== RESPALDO =====================
await Prueba("Ajustes e historial: se guardan en dos lugares y se recuperan del respaldo", async c =>
{
    var al = new Almacen(Path.Combine(c, "app", "a.json"), Path.Combine(c, "docs", "r.json"));
    var a = new Ajustes { Nombre = "PC de Jorge" }; a.Confiables.Add("tel-1");
    a.Historial.Add(new Movimiento { Otro = "Redmi", Ok = true, Archivos = { "foto.jpg" } });
    Igual(0, al.Guardar(a).Count);
    File.Delete(al.RutaPrincipal);
    var (l, origen) = al.Cargar();
    Igual("respaldo", origen); Igual("PC de Jorge", l.Nombre); Igual(a.Id, l.Id); Igual("tel-1", l.Confiables[0]); Igual("foto.jpg", l.Historial[0].Archivos[0]);
    File.WriteAllText(al.RutaPrincipal, "{{basura"); File.WriteAllText(al.RutaRespaldo, "null");
    Igual("nueva", al.Cargar().origen, "dañados");
    await Task.CompletedTask;
});
await Prueba("Historial guarda máximo 500 movimientos", async c =>
{
    var al = new Almacen(Path.Combine(c, "a.json"), Path.Combine(c, "r.json"));
    var a = new Ajustes();
    for (int i = 0; i < 700; i++) a.Historial.Add(new Movimiento { Mensaje = i.ToString() });
    al.Guardar(a);
    Igual(500, al.Cargar().ajustes.Historial.Count); Igual("699", al.Cargar().ajustes.Historial[^1].Mensaje);
    await Task.CompletedTask;
});

Console.WriteLine($"\nResultado: {ok} bien, {mal} mal");
try { Directory.Delete(raiz, true); } catch { }
return mal == 0 ? 0 : 1;

// ===================== MODOS PARA PRUEBAS CRUZADAS =====================
static async Task<int> ModoRecibir(string[] a)
{
    string carpeta = a[1]; int puerto = int.Parse(a[2]); int esperar = a.Length > 3 ? int.Parse(a[3]) : 1;
    int hechos = 0, buenos = 0; var listo = new TaskCompletionSource();
    using var r = new Receptor(carpeta, puerto) { Decidir = (o, _) => { Console.WriteLine($"OFERTA de {o.NombreEmisor}: {o.Resumen()}"); return Task.FromResult(true); } };
    r.Terminado += (o, res) =>
    {
        Console.WriteLine($"{(res.Ok ? "RECIBIDO" : "ERROR")} {res.Mensaje} ({string.Join(", ", res.Archivos.Select(Path.GetFileName))})");
        hechos++; if (res.Ok) buenos++;
        if (hechos >= esperar) listo.TrySetResult();
    };
    if (!r.Iniciar()) { Console.WriteLine(r.Error); return 2; }
    Console.WriteLine($"ESCUCHANDO en {puerto}");
    await Task.WhenAny(listo.Task, Task.Delay(TimeSpan.FromMinutes(5)));
    return buenos == esperar ? 0 : 1;
}

static async Task<int> ModoEnviar(string[] a)
{
    var res = await Emisor.Enviar(a[1], int.Parse(a[2]), new Identidad("pc-prueba", "PC de prueba", "pc"), Emisor.Preparar(a.Skip(3)));
    Console.WriteLine((res.Ok ? "ENVIADO " : "ERROR ") + res.Mensaje);
    return res.Ok ? 0 : 1;
}
