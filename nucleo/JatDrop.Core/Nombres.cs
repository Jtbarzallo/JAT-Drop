using System.IO;
using System.Text;

namespace JatDrop.Core;

/// <summary>Limpia los nombres que llegan por la red para que nunca escriban fuera de la carpeta de recibidos.</summary>
public static class Nombres
{
    static readonly char[] Prohibidos = { '<', '>', ':', '"', '\\', '|', '?', '*' };
    static readonly HashSet<string> Reservados = new(StringComparer.OrdinalIgnoreCase)
    { "CON","PRN","AUX","NUL","COM1","COM2","COM3","COM4","COM5","COM6","COM7","COM8","COM9",
      "LPT1","LPT2","LPT3","LPT4","LPT5","LPT6","LPT7","LPT8","LPT9" };

    /// <summary>Convierte "Fotos/../../x:y.jpg" en partes seguras: ["Fotos", "x_y.jpg"]. Nunca devuelve vacío.</summary>
    public static List<string> Partes(string nombreRelativo)
    {
        var partes = new List<string>();
        foreach (var crudo in nombreRelativo.Replace('\\', '/').Split('/'))
        {
            var p = Limpiar(crudo);
            if (p.Length == 0 || p == "." || p == "..") continue;
            partes.Add(p);
        }
        if (partes.Count == 0) partes.Add("archivo");
        if (partes.Count > 20) partes = partes.Skip(partes.Count - 20).ToList(); // carpetas demasiado profundas
        return partes;
    }

    static string Limpiar(string s)
    {
        var sb = new StringBuilder();
        foreach (var c in s)
            sb.Append(c < 32 || Array.IndexOf(Prohibidos, c) >= 0 ? '_' : c);
        var r = sb.ToString().Trim().TrimEnd('.', ' ');
        if (r == "." || r == "..") return "";
        if (r.Length > 0 && Reservados.Contains(Path.GetFileNameWithoutExtension(r))) r = "_" + r;
        if (r.Length > 200)
        {
            var ext = Path.GetExtension(r);
            if (ext.Length > 20) ext = "";
            r = r[..(200 - ext.Length)] + ext;
        }
        return r;
    }

    /// <summary>Ruta final segura dentro de la carpeta base, sin pisar archivos existentes.</summary>
    public static string RutaSegura(string carpetaBase, string nombreRelativo)
    {
        var partes = Partes(nombreRelativo);
        string carpeta = Path.GetFullPath(carpetaBase);
        for (int i = 0; i < partes.Count - 1; i++) carpeta = Path.Combine(carpeta, partes[i]);
        string baseCompleta = Path.GetFullPath(carpetaBase).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string candidata = Path.GetFullPath(Path.Combine(carpeta, partes[^1]));
        if (!candidata.StartsWith(baseCompleta, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Nombre de archivo no permitido.");
        Directory.CreateDirectory(carpeta);
        return Libre(candidata);
    }

    /// <summary>"foto.jpg" ocupado → "foto (2).jpg".</summary>
    public static string Libre(string ruta)
    {
        if (!File.Exists(ruta) && !Directory.Exists(ruta)) return ruta;
        string dir = Path.GetDirectoryName(ruta)!;
        string baseN = Path.GetFileNameWithoutExtension(ruta), ext = Path.GetExtension(ruta);
        for (int n = 2; ; n++)
        {
            var r = Path.Combine(dir, $"{baseN} ({n}){ext}");
            if (!File.Exists(r) && !Directory.Exists(r)) return r;
        }
    }
}
