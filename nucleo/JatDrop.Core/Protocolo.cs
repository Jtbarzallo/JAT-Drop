using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace JatDrop.Core;

/// <summary>Reglas comunes del protocolo JAT Drop v1 (ver PROTOCOLO.md).</summary>
public static class Protocolo
{
    public const string App = "JATDrop";
    public const int Version = 1;
    public const int PuertoDescubrimiento = 53530;
    public const int PuertoEnvio = 53531;
    public const int MaxLinea = 64 * 1024;
    public static readonly TimeSpan EsperaRespuesta = TimeSpan.FromSeconds(120);

    /// <summary>Escribe una línea JSON terminada en \n.</summary>
    public static async Task EscribirLinea(Stream s, JsonObject json, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(json.ToJsonString() + "\n");
        await s.WriteAsync(bytes, ct);
        await s.FlushAsync(ct);
    }

    /// <summary>Lee una línea JSON (byte por byte, para no comerse los bytes del archivo que vienen después).</summary>
    public static async Task<JsonObject> LeerLinea(Stream s, CancellationToken ct)
    {
        var buf = new MemoryStream();
        var uno = new byte[1];
        while (true)
        {
            int n = await s.ReadAsync(uno, ct);
            if (n == 0) throw new IOException("El otro equipo cortó la conexión.");
            if (uno[0] == (byte)'\n') break;
            buf.WriteByte(uno[0]);
            if (buf.Length > MaxLinea) throw new InvalidDataException("Mensaje demasiado largo.");
        }
        var texto = Encoding.UTF8.GetString(buf.ToArray()).Trim();
        try
        {
            return JsonNode.Parse(texto) as JsonObject ?? throw new InvalidDataException("Mensaje vacío.");
        }
        catch (JsonException) { throw new InvalidDataException("Mensaje dañado."); }
    }

    public static string Texto(this JsonObject o, string clave, string porDefecto = "") =>
        o.TryGetPropertyValue(clave, out var v) && v is JsonValue jv && jv.TryGetValue<string>(out var s) ? s : porDefecto;

    public static long Numero(this JsonObject o, string clave, long porDefecto = 0)
    {
        if (!o.TryGetPropertyValue(clave, out var v) || v is not JsonValue jv) return porDefecto;
        if (jv.TryGetValue<long>(out var l)) return l;
        if (jv.TryGetValue<int>(out var i)) return i;
        if (jv.TryGetValue<double>(out var d)) return (long)d;
        return porDefecto;
    }

    public static bool Logico(this JsonObject o, string clave, bool porDefecto = false) =>
        o.TryGetPropertyValue(clave, out var v) && v is JsonValue jv && jv.TryGetValue<bool>(out var b) ? b : porDefecto;

    public static string Hex(byte[] hash) => Convert.ToHexString(hash).ToLowerInvariant();
}

/// <summary>Quién soy yo en la red.</summary>
public sealed record Identidad(string Id, string Nombre, string Equipo, int Puerto = Protocolo.PuertoEnvio, bool Recibe = true);

/// <summary>Un archivo de la oferta.</summary>
public sealed record ArchivoOferta(string Nombre, long Tamano);

/// <summary>Lo que alguien quiere enviarme.</summary>
public sealed class Oferta
{
    public required string IdEmisor { get; init; }
    public required string NombreEmisor { get; init; }
    public required string EquipoEmisor { get; init; }
    public required string IpEmisor { get; init; }
    public required IReadOnlyList<ArchivoOferta> Archivos { get; init; }
    public long Total => Archivos.Sum(a => a.Tamano);

    public string Resumen()
    {
        string que = Archivos.Count == 1 ? $"\"{Archivos[0].Nombre}\"" : $"{Archivos.Count} archivos";
        return $"{que} ({Formato.Tamano(Total)})";
    }
}

public static class Formato
{
    public static string Tamano(long bytes)
    {
        string[] u = { "bytes", "KB", "MB", "GB", "TB" };
        double v = bytes; int i = 0;
        while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
        return i == 0 ? $"{bytes} bytes" : $"{v:0.#} {u[i]}";
    }

    public static string Velocidad(double bytesPorSegundo) => Tamano((long)bytesPorSegundo) + "/s";
}

/// <summary>Avance de un envío o una recepción.</summary>
public sealed record Avance(string Archivo, int Indice, int Cantidad, long BytesHechos, long BytesTotal, double BytesPorSegundo)
{
    public double Porcentaje => BytesTotal == 0 ? 100 : BytesHechos * 100.0 / BytesTotal;
}
