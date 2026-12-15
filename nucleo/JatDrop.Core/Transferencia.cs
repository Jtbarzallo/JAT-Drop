using System.IO;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace JatDrop.Core;

/// <summary>Un archivo que voy a enviar.</summary>
public sealed record ArchivoAEnviar(string RutaLocal, string NombreRelativo, long Tamano);

public sealed class ResultadoTransferencia
{
    public bool Ok { get; set; }
    public bool Rechazado { get; set; }
    public bool Cancelado { get; set; }
    public string Mensaje { get; set; } = "";
    public string Otro { get; set; } = "";
    public List<string> Archivos { get; } = new();   // nombres (enviados) o rutas finales (recibidos)
    public long Bytes { get; set; }
    public TimeSpan Duracion { get; set; }
}

/// <summary>Envía archivos a otro equipo (protocolo JAT Drop v1).</summary>
public static class Emisor
{
    /// <summary>Arma la lista a enviar. Las carpetas se envían completas, conservando sus subcarpetas.</summary>
    public static List<ArchivoAEnviar> Preparar(IEnumerable<string> rutas)
    {
        var l = new List<ArchivoAEnviar>();
        foreach (var r in rutas)
        {
            if (File.Exists(r)) { l.Add(new ArchivoAEnviar(r, Path.GetFileName(r), new FileInfo(r).Length)); continue; }
            if (!Directory.Exists(r)) continue;
            var raiz = Path.GetFullPath(r).TrimEnd(Path.DirectorySeparatorChar);
            var nombreCarpeta = Path.GetFileName(raiz);
            foreach (var a in Directory.EnumerateFiles(raiz, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
            {
                var rel = nombreCarpeta + "/" + Path.GetRelativePath(raiz, a).Replace(Path.DirectorySeparatorChar, '/');
                l.Add(new ArchivoAEnviar(a, rel, new FileInfo(a).Length));
            }
        }
        return l;
    }

    public static async Task<ResultadoTransferencia> Enviar(string ip, int puerto, Identidad yo, IReadOnlyList<ArchivoAEnviar> archivos,
        IProgress<Avance>? progreso = null, CancellationToken ct = default, Action? esperandoRespuesta = null)
    {
        var res = new ResultadoTransferencia();
        var reloj = Stopwatch.StartNew();
        if (archivos.Count == 0) { res.Mensaje = "No hay archivos para enviar."; return res; }
        long total = archivos.Sum(a => a.Tamano), hechos = 0;
        try
        {
            using var cli = new TcpClient { NoDelay = true, SendBufferSize = 1 << 20 };
            using (var cc = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                cc.CancelAfter(TimeSpan.FromSeconds(8));
                try { await cli.ConnectAsync(IPAddress.Parse(ip), puerto, cc.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                { throw new IOException("No contesta. Revisa que JAT Drop esté abierto en el otro equipo y en el mismo WiFi."); }
            }
            using var red = cli.GetStream();

            var lista = new JsonArray();
            foreach (var a in archivos) lista.Add(new JsonObject { ["nombre"] = a.NombreRelativo, ["tamano"] = a.Tamano });
            await Protocolo.EscribirLinea(red, new JsonObject
            {
                ["tipo"] = "oferta", ["v"] = Protocolo.Version, ["id"] = yo.Id, ["nombre"] = yo.Nombre, ["equipo"] = yo.Equipo, ["archivos"] = lista,
            }, ct);

            esperandoRespuesta?.Invoke();
            JsonObject resp;
            using (var espera = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                espera.CancelAfter(Protocolo.EsperaRespuesta + TimeSpan.FromSeconds(10));
                try { resp = await Protocolo.LeerLinea(red, espera.Token); }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                { res.Rechazado = true; res.Mensaje = "Nadie aceptó a tiempo en el otro equipo."; return res; }
            }
            if (!resp.Logico("ok"))
            {
                res.Rechazado = true;
                res.Mensaje = "El otro equipo no aceptó" + (resp.Texto("motivo").Length > 0 ? ": " + resp.Texto("motivo") : ".");
                return res;
            }

            var buf = new byte[1 << 20];
            var medidor = Stopwatch.StartNew(); long ultimoAviso = 0;
            for (int i = 0; i < archivos.Count; i++)
            {
                var a = archivos[i];
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using (var fs = new FileStream(a.RutaLocal, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16, FileOptions.SequentialScan | FileOptions.Asynchronous))
                {
                    long restante = a.Tamano;
                    while (restante > 0)
                    {
                        int n = await fs.ReadAsync(buf.AsMemory(0, (int)Math.Min(buf.Length, restante)), ct);
                        if (n == 0) throw new IOException($"\"{a.NombreRelativo}\" cambió de tamaño mientras se enviaba.");
                        sha.AppendData(buf, 0, n);
                        await red.WriteAsync(buf.AsMemory(0, n), ct);
                        restante -= n; hechos += n;
                        if (medidor.ElapsedMilliseconds - ultimoAviso > 150)
                        {
                            ultimoAviso = medidor.ElapsedMilliseconds;
                            progreso?.Report(new Avance(a.NombreRelativo, i, archivos.Count, hechos, total, hechos / Math.Max(0.001, medidor.Elapsed.TotalSeconds)));
                        }
                    }
                }
                await Protocolo.EscribirLinea(red, new JsonObject { ["tipo"] = "fin", ["sha256"] = Protocolo.Hex(sha.GetHashAndReset()) }, ct);
                var ok = await Protocolo.LeerLinea(red, ct);
                if (!ok.Logico("ok")) throw new IOException($"\"{a.NombreRelativo}\" llegó dañado: {ok.Texto("motivo", "no coincide")}.");
                res.Archivos.Add(a.NombreRelativo);
            }
            progreso?.Report(new Avance("", archivos.Count, archivos.Count, total, total, total / Math.Max(0.001, medidor.Elapsed.TotalSeconds)));
            res.Ok = true;
            res.Mensaje = archivos.Count == 1 ? $"Enviado \"{archivos[0].NombreRelativo}\"" : $"Enviados {archivos.Count} archivos";
        }
        catch (OperationCanceledException) { res.Cancelado = true; res.Mensaje = "Cancelado."; }
        catch (Exception ex) when (ex is IOException or SocketException or InvalidDataException or UnauthorizedAccessException)
        {
            res.Mensaje = ex is SocketException se && se.SocketErrorCode == SocketError.ConnectionRefused
                ? "El otro equipo no está recibiendo (abre JAT Drop allá)."
                : ex.Message;
        }
        res.Bytes = hechos;
        res.Duracion = reloj.Elapsed;
        return res;
    }
}

/// <summary>Espera envíos de otros equipos (TCP 53531) y los guarda en la carpeta de recibidos.</summary>
public sealed class Receptor : IDisposable
{
    readonly int _puerto;
    TcpListener? _escucha;
    CancellationTokenSource? _cts;

    /// <summary>Carpeta donde se guardan (ej. Descargas\JAT Drop). Se puede cambiar en cualquier momento.</summary>
    public string Carpeta { get; set; }
    /// <summary>Pregunta a la persona si acepta. Devuelve true = aceptar.</summary>
    public Func<Oferta, CancellationToken, Task<bool>> Decidir { get; set; } = (_, _) => Task.FromResult(false);
    public event Action<Oferta, Avance>? Progreso;
    public event Action<Oferta, ResultadoTransferencia>? Terminado;
    public int Puerto => _puerto;
    public string? Error { get; private set; }
    public int Activas;

    public Receptor(string carpeta, int puerto = Protocolo.PuertoEnvio) { Carpeta = carpeta; _puerto = puerto; }

    public bool Iniciar()
    {
        try
        {
            _escucha = new TcpListener(IPAddress.Any, _puerto);
            _escucha.Start();
        }
        catch (SocketException ex)
        {
            Error = ex.SocketErrorCode == SocketError.AddressAlreadyInUse
                ? "Ya hay otro JAT Drop abierto en este equipo."
                : "No se pudo abrir el puerto de recepción: " + ex.Message;
            return false;
        }
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                TcpClient c;
                try { c = await _escucha.AcceptTcpClientAsync(ct); }
                catch { if (ct.IsCancellationRequested) return; await Task.Delay(200); continue; }
                _ = Task.Run(() => Atender(c, ct));
            }
        });
        return true;
    }

    async Task Atender(TcpClient cli, CancellationToken ct)
    {
        Interlocked.Increment(ref Activas);
        Oferta? oferta = null;
        var res = new ResultadoTransferencia();
        var reloj = Stopwatch.StartNew();
        string? parcial = null;
        try
        {
            using (cli)
            {
                cli.ReceiveBufferSize = 1 << 20;
                using var red = cli.GetStream();
                JsonObject o;
                using (var t = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    t.CancelAfter(TimeSpan.FromSeconds(15));
                    o = await Protocolo.LeerLinea(red, t.Token);
                }
                if (o.Texto("tipo") != "oferta") return;
                var archivos = new List<ArchivoOferta>();
                if (o["archivos"] is JsonArray arr)
                    foreach (var n in arr.OfType<JsonObject>())
                    {
                        long tam = n.Numero("tamano", -1);
                        if (tam < 0) throw new InvalidDataException("Tamaño inválido.");
                        archivos.Add(new ArchivoOferta(n.Texto("nombre", "archivo"), tam));
                    }
                if (archivos.Count == 0 || archivos.Count > 100_000) throw new InvalidDataException("Oferta sin archivos.");
                oferta = new Oferta
                {
                    IdEmisor = o.Texto("id"), NombreEmisor = o.Texto("nombre", "Equipo"), EquipoEmisor = o.Texto("equipo", "pc"),
                    IpEmisor = (cli.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "", Archivos = archivos,
                };
                res.Otro = oferta.NombreEmisor;

                bool acepta;
                using (var t = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    t.CancelAfter(Protocolo.EsperaRespuesta);
                    try { acepta = await Decidir(oferta, t.Token); }
                    catch (OperationCanceledException) { acepta = false; }
                }
                if (!acepta)
                {
                    await Protocolo.EscribirLinea(red, new JsonObject { ["tipo"] = "respuesta", ["ok"] = false, ["motivo"] = "Rechazado" }, ct);
                    res.Rechazado = true; res.Mensaje = "Rechazado";
                    return;
                }
                Directory.CreateDirectory(Carpeta);
                await Protocolo.EscribirLinea(red, new JsonObject { ["tipo"] = "respuesta", ["ok"] = true }, ct);

                long total = oferta.Total, hechos = 0;
                var buf = new byte[1 << 20];
                var medidor = Stopwatch.StartNew(); long ultimo = 0;
                for (int i = 0; i < archivos.Count; i++)
                {
                    var a = archivos[i];
                    string final = Nombres.RutaSegura(Carpeta, a.Nombre);
                    parcial = final + ".jatdrop-parcial";
                    using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    await using (var fs = new FileStream(parcial, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.Asynchronous))
                    {
                        long restante = a.Tamano;
                        while (restante > 0)
                        {
                            int n = await red.ReadAsync(buf.AsMemory(0, (int)Math.Min(buf.Length, restante)), ct);
                            if (n == 0) throw new IOException("Se cortó la conexión a la mitad.");
                            sha.AppendData(buf, 0, n);
                            await fs.WriteAsync(buf.AsMemory(0, n), ct);
                            restante -= n; hechos += n;
                            if (medidor.ElapsedMilliseconds - ultimo > 150)
                            {
                                ultimo = medidor.ElapsedMilliseconds;
                                Progreso?.Invoke(oferta, new Avance(a.Nombre, i, archivos.Count, hechos, total, hechos / Math.Max(0.001, medidor.Elapsed.TotalSeconds)));
                            }
                        }
                    }
                    var fin = await Protocolo.LeerLinea(red, ct);
                    string esperado = fin.Texto("sha256").ToLowerInvariant();
                    string real = Protocolo.Hex(sha.GetHashAndReset());
                    if (esperado != real)
                    {
                        File.Delete(parcial); parcial = null;
                        await Protocolo.EscribirLinea(red, new JsonObject { ["tipo"] = "recibido", ["ok"] = false, ["motivo"] = "La huella no coincide" }, ct);
                        throw new IOException($"\"{a.Nombre}\" llegó dañado y se descartó.");
                    }
                    File.Move(parcial, Nombres.Libre(final)); parcial = null;
                    res.Archivos.Add(final);
                    await Protocolo.EscribirLinea(red, new JsonObject { ["tipo"] = "recibido", ["ok"] = true }, ct);
                }
                Progreso?.Invoke(oferta, new Avance("", archivos.Count, archivos.Count, total, total, total / Math.Max(0.001, medidor.Elapsed.TotalSeconds)));
                res.Bytes = hechos;
                res.Ok = true;
                res.Mensaje = archivos.Count == 1 ? $"Recibido \"{Path.GetFileName(res.Archivos[0])}\"" : $"Recibidos {archivos.Count} archivos";
            }
        }
        catch (OperationCanceledException) { res.Cancelado = true; res.Mensaje = "Cancelado."; }
        catch (Exception ex) { res.Mensaje = ex.Message; }
        finally
        {
            if (parcial != null) try { File.Delete(parcial); } catch { }
            res.Duracion = reloj.Elapsed;
            Interlocked.Decrement(ref Activas);
            if (oferta != null) Terminado?.Invoke(oferta, res);
        }
    }

    public void Dispose()
    {
        _cts?.Cancel();
        try { _escucha?.Stop(); } catch { }
    }
}
