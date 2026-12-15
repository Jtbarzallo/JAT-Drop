using System.IO;
using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;

namespace JatDrop.Core;

/// <summary>Un equipo encontrado en el WiFi.</summary>
public sealed record Dispositivo(string Id, string Nombre, string Equipo, string Ip, int Puerto, bool Recibe, DateTime Visto)
{
    public string Icono => Equipo == "celular" ? "📱" : "💻";
}

/// <summary>
/// Encuentra a los demás equipos con JAT Drop en la misma red (UDP 53530).
/// Si <c>anunciar</c> es true, además avisa "aquí estoy" cada 3 segundos.
/// </summary>
public sealed class Descubridor : IDisposable
{
    readonly Identidad _yo;
    readonly bool _anunciar;
    readonly int _puertoUdp;
    readonly bool _puertoPropio;
    readonly ConcurrentDictionary<string, Dispositivo> _vistos = new();
    UdpClient? _udp;
    CancellationTokenSource? _cts;
    public static readonly TimeSpan Caducidad = TimeSpan.FromSeconds(10);

    public event Action? Cambio;
    public string? Error { get; private set; }

    /// <param name="puertoPropio">true = escucha en un puerto libre propio y solo recibe respuestas directas
    /// (lo usa Explorador JAT para no pelear el puerto con JAT Drop abierto en la misma PC).</param>
    public Descubridor(Identidad yo, bool anunciar, int puertoUdp = Protocolo.PuertoDescubrimiento, bool puertoPropio = false)
    { _yo = yo; _anunciar = anunciar; _puertoUdp = puertoUdp; _puertoPropio = puertoPropio; }

    public IReadOnlyList<Dispositivo> Dispositivos =>
        _vistos.Values.Where(d => DateTime.UtcNow - d.Visto < Caducidad && d.Recibe)
                      .OrderBy(d => d.Nombre, StringComparer.CurrentCultureIgnoreCase).ToList();

    public void Iniciar()
    {
        _cts = new CancellationTokenSource();
        try
        {
            var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            // Permite que JAT Drop y Explorador JAT escuchen a la vez en el mismo puerto
            s.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            s.EnableBroadcast = true;
            s.Bind(new IPEndPoint(IPAddress.Any, _puertoPropio ? 0 : _puertoUdp));
            _udp = new UdpClient { Client = s };
        }
        catch (Exception ex) { Error = "No se pudo escuchar la red: " + ex.Message; return; }

        var ct = _cts.Token;
        _ = Task.Run(() => Escuchar(ct));
        _ = Task.Run(() => Latido(ct));
    }

    async Task Escuchar(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _udp != null)
        {
            UdpReceiveResult r;
            try { r = await _udp.ReceiveAsync(ct); }
            catch (OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { continue; }
            try { Procesar(r.Buffer, r.RemoteEndPoint); } catch { /* paquete raro: se ignora */ }
        }
    }

    void Procesar(byte[] datos, IPEndPoint origen)
    {
        if (datos.Length > 4096) return;
        if (JsonNode.Parse(Encoding.UTF8.GetString(datos)) is not JsonObject j) return;
        if (j.Texto("app") != Protocolo.App) return;
        string id = j.Texto("id");
        if (id.Length == 0 || id == _yo.Id) return; // ignorar mis propios mensajes
        switch (j.Texto("tipo"))
        {
            case "busco":
                if (_anunciar) Enviar(MensajeHola(), origen);
                break;
            case "hola":
                var d = new Dispositivo(id, Recortar(j.Texto("nombre", "Equipo"), 60), j.Texto("equipo") == "celular" ? "celular" : "pc",
                    origen.Address.ToString(), (int)Math.Clamp(j.Numero("puerto", Protocolo.PuertoEnvio), 1, 65535),
                    j.Logico("recibe", true), DateTime.UtcNow);
                bool nuevo = !_vistos.TryGetValue(id, out var antes) || antes.Ip != d.Ip || antes.Nombre != d.Nombre || antes.Puerto != d.Puerto;
                _vistos[id] = d;
                if (nuevo) Cambio?.Invoke();
                break;
            case "adios":
                if (_vistos.TryRemove(id, out _)) Cambio?.Invoke();
                break;
        }
    }

    static string Recortar(string s, int n) => s.Length <= n ? s : s[..n];

    async Task Latido(CancellationToken ct)
    {
        int vuelta = 0;
        while (!ct.IsCancellationRequested)
        {
            if (_anunciar) Difundir(MensajeHola());
            if (!_anunciar || vuelta % 3 == 0 || vuelta < 3) Difundir(Mensaje("busco"));
            // quitar los que ya no se oyen
            bool quito = false;
            foreach (var (id, d) in _vistos)
                if (DateTime.UtcNow - d.Visto > Caducidad && _vistos.TryRemove(id, out _)) quito = true;
            if (quito) Cambio?.Invoke();
            vuelta++;
            try { await Task.Delay(TimeSpan.FromSeconds(vuelta < 3 ? 1 : 3), ct); } catch { return; }
        }
    }

    /// <summary>Pregunta "¿quién está?" ahora mismo (botón Buscar).</summary>
    public void Buscar() => Difundir(Mensaje("busco"));

    /// <summary>Pregunta directo a una IP (cuando el router bloquea la difusión, o en pruebas).</summary>
    public void BuscarEn(IPAddress ip, int puertoUdp) => Enviar(Mensaje("busco"), new IPEndPoint(ip, puertoUdp));

    JsonObject Mensaje(string tipo) => new()
    {
        ["app"] = Protocolo.App, ["v"] = Protocolo.Version, ["tipo"] = tipo,
        ["id"] = _yo.Id, ["nombre"] = _yo.Nombre, ["equipo"] = _yo.Equipo,
        ["puerto"] = _yo.Puerto, ["recibe"] = _yo.Recibe && _anunciar,
    };
    JsonObject MensajeHola() => Mensaje("hola");

    void Enviar(JsonObject msg, IPEndPoint destino)
    {
        try { var b = Encoding.UTF8.GetBytes(msg.ToJsonString()); _udp?.Send(b, b.Length, destino); } catch { }
    }

    void Difundir(JsonObject msg)
    {
        foreach (var ip in DireccionesDifusion())
            Enviar(msg, new IPEndPoint(ip, _puertoUdp));
    }

    /// <summary>255.255.255.255 + la difusión de cada red activa (ej. 192.168.1.255).</summary>
    public static List<IPAddress> DireccionesDifusion()
    {
        var l = new List<IPAddress> { IPAddress.Broadcast };
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var u in ni.GetIPProperties().UnicastAddresses)
                {
                    if (u.Address.AddressFamily != AddressFamily.InterNetwork || u.IPv4Mask == null) continue;
                    var ip = u.Address.GetAddressBytes(); var m = u.IPv4Mask.GetAddressBytes();
                    if (m.All(x => x == 0)) continue;
                    var b = new byte[4];
                    for (int i = 0; i < 4; i++) b[i] = (byte)(ip[i] | ~m[i]);
                    var dir = new IPAddress(b);
                    if (!l.Contains(dir)) l.Add(dir);
                }
            }
        }
        catch { }
        return l;
    }

    /// <summary>Mis direcciones IPv4 (para mostrar "Este equipo: 192.168.1.20").</summary>
    public static List<string> MisIps()
    {
        var l = new List<string>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var u in ni.GetIPProperties().UnicastAddresses)
                    if (u.Address.AddressFamily == AddressFamily.InterNetwork) l.Add(u.Address.ToString());
            }
        }
        catch { }
        return l;
    }

    public void Dispose()
    {
        try { if (_anunciar) Difundir(Mensaje("adios")); } catch { }
        _cts?.Cancel();
        _udp?.Dispose();
        _udp = null;
    }
}
