using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace JatDrop.Pc;

/// <summary>Cosas de Windows: iniciar con Windows, "Enviar a", abrir carpetas.</summary>
static class Sistema
{
    const string ClaveInicio = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string NombreInicio = "JAT Drop";

    public static string Exe => Environment.ProcessPath ?? "";

    public static void IniciarConWindows(bool si)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(ClaveInicio, true) ?? Registry.CurrentUser.CreateSubKey(ClaveInicio);
            if (si && Exe.Length > 0) k.SetValue(NombreInicio, $"\"{Exe}\" --oculto");
            else if (k.GetValue(NombreInicio) != null) k.DeleteValue(NombreInicio);
        }
        catch (Exception ex) { App.Anotar(ex); }
    }

    public static string CarpetaEnviarA => Environment.GetFolderPath(Environment.SpecialFolder.SendTo);
    public static string AccesoEnviarA => Path.Combine(CarpetaEnviarA, "JAT Drop.lnk");

    /// <summary>Agrega "JAT Drop" al menú clic derecho → Enviar a, del Explorador de Windows.</summary>
    public static bool CrearEnviarA()
    {
        try
        {
            if (Exe.Length == 0) return false;
            var tipo = Type.GetTypeFromProgID("WScript.Shell");
            if (tipo == null) return false;
            dynamic shell = Activator.CreateInstance(tipo)!;
            dynamic acceso = shell.CreateShortcut(AccesoEnviarA);
            acceso.TargetPath = Exe;
            acceso.WorkingDirectory = Path.GetDirectoryName(Exe);
            acceso.IconLocation = Exe + ",0";
            acceso.Description = "Enviar con JAT Drop al celular u otra PC";
            acceso.Save();
            return true;
        }
        catch (Exception ex) { App.Anotar(ex); return false; }
    }

    public static void AbrirCarpeta(string carpeta)
    {
        try { Directory.CreateDirectory(carpeta); Process.Start("explorer.exe", $"\"{carpeta}\""); } catch { }
    }

    public static void MostrarArchivo(string ruta)
    {
        try
        {
            if (File.Exists(ruta)) Process.Start("explorer.exe", $"/select,\"{ruta}\"");
            else AbrirCarpeta(Path.GetDirectoryName(ruta) ?? ruta);
        }
        catch { }
    }

    public static void Abrir(string ruta)
    {
        try { Process.Start(new ProcessStartInfo(ruta) { UseShellExecute = true }); } catch { }
    }

    public static string CarpetaRecibidosPorDefecto() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "JAT Drop");
}
