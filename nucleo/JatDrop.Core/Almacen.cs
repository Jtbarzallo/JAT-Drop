using System.IO;
using System.Text.Json;

namespace JatDrop.Core;

public sealed class Movimiento
{
    public DateTime Fecha { get; set; } = DateTime.Now;
    public bool Recibido { get; set; }          // true = me llegó; false = lo envié
    public string Otro { get; set; } = "";       // nombre del otro equipo
    public bool Ok { get; set; }
    public string Mensaje { get; set; } = "";
    public List<string> Archivos { get; set; } = new();
    public long Bytes { get; set; }
}

public sealed class Ajustes
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Nombre { get; set; } = "";
    public string Carpeta { get; set; } = "";
    public List<string> Confiables { get; set; } = new();   // ids que se aceptan sin preguntar
    public Dictionary<string, string> NombresConfiables { get; set; } = new();
    public bool IniciarConWindows { get; set; } = true;
    public bool PrimeraVez { get; set; } = true;
    public List<Movimiento> Historial { get; set; } = new();
}

/// <summary>
/// Guarda ajustes e historial en dos lugares (regla fija de respaldo JAT):
/// %AppData%\JAT Drop\ajustes.json  y  Documentos\JAT Drop\respaldo_ajustes.json
/// </summary>
public sealed class Almacen
{
    public string RutaPrincipal { get; }
    public string RutaRespaldo { get; }
    static readonly JsonSerializerOptions Op = new() { WriteIndented = true };
    readonly object _candado = new();
    public const int MaxHistorial = 500;

    public Almacen(string principal, string respaldo) { RutaPrincipal = principal; RutaRespaldo = respaldo; }

    public static Almacen PorDefecto() => new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "JAT Drop", "ajustes.json"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "JAT Drop", "respaldo_ajustes.json"));

    public (Ajustes ajustes, string origen) Cargar()
    {
        foreach (var (r, o) in new[] { (RutaPrincipal, "principal"), (RutaRespaldo, "respaldo") })
        {
            try
            {
                if (!File.Exists(r)) continue;
                var a = JsonSerializer.Deserialize<Ajustes>(File.ReadAllText(r));
                if (a == null || string.IsNullOrWhiteSpace(a.Id)) continue;
                a.Confiables ??= new(); a.Historial ??= new(); a.NombresConfiables ??= new();
                return (a, o);
            }
            catch { }
        }
        return (new Ajustes(), "nueva");
    }

    public List<string> Guardar(Ajustes a)
    {
        lock (_candado)
        {
            if (a.Historial.Count > MaxHistorial) a.Historial.RemoveRange(0, a.Historial.Count - MaxHistorial);
            var json = JsonSerializer.Serialize(a, Op);
            var err = new List<string>();
            foreach (var r in new[] { RutaPrincipal, RutaRespaldo })
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(r)!);
                    File.WriteAllText(r + ".tmp", json);
                    File.Move(r + ".tmp", r, true);
                }
                catch (Exception ex) { err.Add($"{r}: {ex.Message}"); }
            }
            return err;
        }
    }
}
