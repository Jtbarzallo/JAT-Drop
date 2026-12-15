using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace JatDrop.Pc;

public partial class App : Application
{
    const string NombreUnico = "JATDrop-JanOceans-unico";
    const string Tubo = "JATDrop-JanOceans-tubo";
    Mutex? _mutex;

    public static string CarpetaDocumentos => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "JAT Drop");

    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, a) =>
        {
            Anotar(a.Exception);
            MessageBox.Show("Algo salió mal, pero JAT Drop sigue funcionando.\n\n" + a.Exception.Message, "JAT Drop", MessageBoxButton.OK, MessageBoxImage.Warning);
            a.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Anotar(a.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, a) => { Anotar(a.Exception); a.SetObserved(); };
        Actualizador.LimpiarRestos();
        base.OnStartup(e);

        bool capturas = e.Args.Length >= 3 && e.Args[0] == "--capturas";
        if (!capturas)
        {
            _mutex = new Mutex(true, NombreUnico, out bool soyElPrimero);
            if (!soyElPrimero)
            {
                // Ya hay un JAT Drop abierto: le paso los archivos (o le pido que se muestre) y me cierro
                PasarAlQueYaEsta(e.Args);
                Shutdown();
                return;
            }
        }

        var w = new MainWindow();
        if (capturas) w.ModoCapturas = (e.Args[1], e.Args[2]);
        bool oculto = e.Args.Contains("--oculto");
        var archivos = e.Args.Where(a => !a.StartsWith("--") && (File.Exists(a) || Directory.Exists(a))).ToList();
        if (!oculto || archivos.Count > 0) w.Show();
        if (archivos.Count > 0) w.PrepararEnvio(archivos);
        if (!capturas) _ = EscucharTubo(w);
    }

    static void PasarAlQueYaEsta(string[] args)
    {
        try
        {
            using var c = new NamedPipeClientStream(".", Tubo, PipeDirection.Out);
            c.Connect(3000);
            var texto = string.Join("\n", args.Length == 0 ? new[] { "--mostrar" } : args);
            var b = Encoding.UTF8.GetBytes(texto);
            c.Write(b, 0, b.Length);
        }
        catch { }
    }

    async Task EscucharTubo(MainWindow w)
    {
        while (true)
        {
            try
            {
                using var s = new NamedPipeServerStream(Tubo, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await s.WaitForConnectionAsync();
                using var r = new StreamReader(s, Encoding.UTF8);
                var lineas = (await r.ReadToEndAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries);
                await Dispatcher.InvokeAsync(() =>
                {
                    var archivos = lineas.Where(a => !a.StartsWith("--") && (File.Exists(a) || Directory.Exists(a))).ToList();
                    w.Mostrar();
                    if (archivos.Count > 0) w.PrepararEnvio(archivos);
                });
            }
            catch (Exception ex) { Anotar(ex); await Task.Delay(1000); }
        }
    }

    public static void Anotar(Exception? ex)
    {
        if (ex == null) return;
        try
        {
            Directory.CreateDirectory(CarpetaDocumentos);
            File.AppendAllText(Path.Combine(CarpetaDocumentos, "errores.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] v{Actualizador.VersionActual} {ex}\n\n");
        }
        catch { }
    }
}
