using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;

namespace JatDrop.Pc;

/// <summary>Busca versiones nuevas en GitHub (Jtbarzallo/JAT-Drop) y se reemplaza solo.</summary>
static class Actualizador
{
    const string Api = "https://api.github.com/repos/Jtbarzallo/JAT-Drop/releases/latest";
    public const string PaginaDescargas = "https://github.com/Jtbarzallo/JAT-Drop/releases/latest";

    public static Version VersionActual =>
        Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);

    public sealed record Nueva(Version Version, string UrlExe, string Notas);

    public static async Task<Nueva?> Buscar()
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("JATDrop");
        var json = await http.GetStringAsync(Api);
        using var doc = JsonDocument.Parse(json);
        var tag = doc.RootElement.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var v)) return null;
        var actual = VersionActual;
        if (new Version(v.Major, v.Minor, Math.Max(0, v.Build)) <= new Version(actual.Major, actual.Minor, Math.Max(0, actual.Build))) return null;
        string url = "";
        foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
        {
            var n = a.GetProperty("name").GetString() ?? "";
            if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) { url = a.GetProperty("browser_download_url").GetString() ?? ""; break; }
        }
        if (url.Length == 0) return null;
        string notas = doc.RootElement.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
        return new Nueva(v, url, notas);
    }

    /// <summary>Baja el .exe nuevo, cierra este programa y lo reemplaza. Devuelve false si no pudo.</summary>
    public static async Task<bool> Instalar(Nueva nueva, IProgress<int>? progreso)
    {
        string actual = Environment.ProcessPath ?? "";
        if (actual.Length == 0 || !File.Exists(actual)) return false;
        string carpeta = Path.GetDirectoryName(actual)!;
        string nuevo = Path.Combine(carpeta, "JATDrop.nuevo.exe");

        using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) })
        {
            http.DefaultRequestHeaders.UserAgent.ParseAdd("JATDrop");
            using var resp = await http.GetAsync(nueva.UrlExe, HttpCompletionOption.ResponseHeadersRead);
            resp.EnsureSuccessStatusCode();
            long total = resp.Content.Headers.ContentLength ?? 0;
            await using var entrada = await resp.Content.ReadAsStreamAsync();
            await using var salida = File.Create(nuevo);
            var buf = new byte[81920]; long leidos = 0; int n;
            while ((n = await entrada.ReadAsync(buf)) > 0)
            {
                await salida.WriteAsync(buf.AsMemory(0, n));
                leidos += n;
                if (total > 0) progreso?.Report((int)(leidos * 100 / total));
            }
        }
        if (new FileInfo(nuevo).Length < 1_000_000) { File.Delete(nuevo); return false; }

        // Un .cmd espera a que este programa se cierre, cambia el .exe y lo vuelve a abrir
        string cmd = Path.Combine(Path.GetTempPath(), "actualizar_jat_drop.cmd");
        File.WriteAllText(cmd,
            "@echo off\r\nsetlocal enabledelayedexpansion\r\n" +
            "set n=0\r\n:esperar\r\ntimeout /t 1 /nobreak >nul\r\n" +
            $"move /y \"{nuevo}\" \"{actual}\" >nul 2>&1\r\n" +
            "if errorlevel 1 (\r\n  set /a n+=1\r\n  if !n! lss 30 goto esperar\r\n)\r\n" +
            $"start \"\" \"{actual}\"\r\n" +
            "del \"%~f0\"\r\n");
        Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{cmd}\"") { CreateNoWindow = true, UseShellExecute = false });
        return true;
    }

    public static void LimpiarRestos()
    {
        try
        {
            var actual = Environment.ProcessPath;
            if (actual == null) return;
            var resto = Path.Combine(Path.GetDirectoryName(actual)!, "JATDrop.nuevo.exe");
            if (File.Exists(resto)) File.Delete(resto);
        }
        catch { }
    }
}
