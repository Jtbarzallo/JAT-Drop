using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Media;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using JatDrop.Core;
using Microsoft.Win32;

namespace JatDrop.Pc;

public sealed class DispositivoVista
{
    public DispositivoVista(Dispositivo d) => D = d;
    public Dispositivo D { get; }
    public string Icono => D.Icono;
    public string Nombre => D.Nombre;
    public string Detalle => (D.Equipo == "celular" ? "Celular" : "Computadora") + " · " + D.Ip;
}

public sealed class ActividadVista : INotifyPropertyChanged
{
    string _titulo = "", _detalle = "", _icono = "⏳"; double _pct; bool _enCurso = true;
    public DateTime Fecha { get; set; } = DateTime.Now;
    public string Hora => Fecha.Date == DateTime.Today ? Fecha.ToString("HH:mm") : Fecha.ToString("dd/MM HH:mm");
    public string Titulo { get => _titulo; set { _titulo = value; Avisar(); } }
    public string Detalle { get => _detalle; set { _detalle = value; Avisar(); } }
    public string Icono { get => _icono; set { _icono = value; Avisar(); } }
    public double Porcentaje { get => _pct; set { _pct = value; Avisar(); } }
    public bool EnCurso { get => _enCurso; set { _enCurso = value; Avisar(); Avisar(nameof(VerProgreso)); Avisar(nameof(VerCancelar)); Avisar(nameof(VerMostrar)); } }
    public Visibility VerProgreso => EnCurso ? Visibility.Visible : Visibility.Collapsed;
    public Visibility VerCancelar => EnCurso && Cancelar != null ? Visibility.Visible : Visibility.Collapsed;
    public Visibility VerMostrar => !EnCurso && RutaMostrar != null ? Visibility.Visible : Visibility.Collapsed;
    public CancellationTokenSource? Cancelar { get; set; }
    public string? RutaMostrar { get; set; }
    public event PropertyChangedEventHandler? PropertyChanged;
    void Avisar([CallerMemberName] string? p = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));
}

public partial class MainWindow : Window
{
    readonly Almacen _almacen = Almacen.PorDefecto();
    Ajustes _aj;
    Identidad _yo;
    Descubridor? _descubridor;
    Receptor? _receptor;
    readonly ObservableCollection<DispositivoVista> _equipos = new();
    readonly ObservableCollection<ActividadVista> _actividad = new();
    readonly List<Dispositivo> _manuales = new();
    List<string>? _preparados;
    System.Windows.Forms.NotifyIcon? _bandeja;
    bool _saliendo, _avisoBandeja;
    Actualizador.Nueva? _nueva;
    readonly DispatcherTimer _reloj;
    public (string demo, string salida)? ModoCapturas;

    public MainWindow()
    {
        InitializeComponent();
        (_aj, var origen) = _almacen.Cargar();
        if (string.IsNullOrWhiteSpace(_aj.Nombre)) _aj.Nombre = "PC " + Environment.MachineName;
        if (string.IsNullOrWhiteSpace(_aj.Carpeta)) _aj.Carpeta = Sistema.CarpetaRecibidosPorDefecto();
        _yo = new Identidad(_aj.Id, _aj.Nombre, "pc");
        Equipos.ItemsSource = _equipos;
        Actividad.ItemsSource = _actividad;
        _equipos.CollectionChanged += (_, _) => ActualizarVacios();
        _actividad.CollectionChanged += (_, _) => ActualizarVacios();

        // Historial guardado (los últimos 30)
        foreach (var m in _aj.Historial.TakeLast(30).Reverse())
            _actividad.Add(new ActividadVista
            {
                Fecha = m.Fecha, EnCurso = false, Icono = !m.Ok ? "⚠" : m.Recibido ? "⬇" : "⬆",
                Titulo = (m.Recibido ? "De " : "A ") + m.Otro + ": " + m.Mensaje,
                Detalle = string.Join(", ", m.Archivos.Take(3).Select(Path.GetFileName)) + (m.Archivos.Count > 3 ? $" y {m.Archivos.Count - 3} más" : ""),
                RutaMostrar = m.Recibido && m.Ok ? m.Archivos.FirstOrDefault() : null,
            });

        _reloj = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _reloj.Tick += (_, _) => RefrescarEquipos();
        Loaded += Cargado;
        Closing += AlCerrar;
        Drop += Ventana_Drop;
        DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
        if (origen == "respaldo") Avisar("♻ Se recuperaron tus ajustes desde el respaldo en Documentos.");
    }

    async void Cargado(object? s, RoutedEventArgs e)
    {
        if (ModoCapturas is { } mc) { await SacarCapturas(mc.demo, mc.salida); return; }
        IniciarRed();
        CrearBandeja();
        if (_aj.PrimeraVez)
        {
            _aj.PrimeraVez = false;
            Sistema.IniciarConWindows(_aj.IniciarConWindows);
            Sistema.CrearEnviarA();
            Guardar();
        }
        _reloj.Start();
        await Task.Delay(5000);
        try
        {
            _nueva = await Actualizador.Buscar();
            if (_nueva != null) { BtnActualizar.Content = $"⬆ Versión {_nueva.Version.ToString(3)}"; BtnActualizar.Visibility = Visibility.Visible; }
        }
        catch { }
    }

    void Guardar()
    {
        if (ModoCapturas != null) return;
        var err = _almacen.Guardar(_aj);
        if (err.Count > 0) App.Anotar(new IOException(string.Join("\n", err)));
    }

    // ===================== RED =====================
    void IniciarRed()
    {
        _receptor?.Dispose(); _descubridor?.Dispose();
        _receptor = new Receptor(_aj.Carpeta) { Decidir = Decidir };
        _receptor.Progreso += (o, a) => Dispatcher.BeginInvoke(() => ProgresoRecepcion(o, a));
        _receptor.Terminado += (o, r) => Dispatcher.BeginInvoke(() => FinRecepcion(o, r));
        bool recibe = _receptor.Iniciar();
        _yo = new Identidad(_aj.Id, _aj.Nombre, "pc", Protocolo.PuertoEnvio, recibe);
        _descubridor = new Descubridor(_yo, anunciar: recibe);
        _descubridor.Cambio += () => Dispatcher.BeginInvoke(RefrescarEquipos);
        _descubridor.Iniciar();
        var ips = Descubridor.MisIps();
        EsteEquipo.Text = $"Este equipo: {_aj.Nombre}" + (ips.Count > 0 ? "  ·  " + string.Join(", ", ips) : "  ·  ⚠ sin red");
        if (!recibe) Avisar("⚠ " + _receptor.Error);
        else if (_descubridor.Error != null) Avisar("⚠ " + _descubridor.Error);
        else Avisar($"✔ Listo para recibir. Los archivos llegan a: {_aj.Carpeta}");
    }

    void RefrescarEquipos()
    {
        if (_descubridor == null) return;
        var lista = _descubridor.Dispositivos.Concat(_manuales.Where(m => _descubridor.Dispositivos.All(d => d.Ip != m.Ip))).ToList();
        var ids = lista.Select(d => d.Id + d.Ip + d.Nombre).ToList();
        var actuales = _equipos.Select(v => v.D.Id + v.D.Ip + v.D.Nombre).ToList();
        if (ids.SequenceEqual(actuales)) return;
        _equipos.Clear();
        foreach (var d in lista) _equipos.Add(new DispositivoVista(d));
    }

    void ActualizarVacios()
    {
        SinEquipos.Visibility = _equipos.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SinActividad.Visibility = _actividad.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void Buscar_Click(object s, RoutedEventArgs e) { _descubridor?.Buscar(); Avisar("🔍 Buscando…"); }

    void PorIp_Click(object s, RoutedEventArgs e)
    {
        var ip = Pedir.Texto(this, "Agregar equipo por IP", "Escribe la dirección IP que muestra JAT Drop en el otro equipo (ej. 192.168.1.25):", "192.168.");
        if (ip == null) return;
        if (!System.Net.IPAddress.TryParse(ip.Trim(), out var dir)) { MessageBox.Show(this, "Esa no es una dirección IP válida.", "JAT Drop"); return; }
        _manuales.Add(new Dispositivo("manual-" + dir, "Equipo " + dir, "pc", dir.ToString(), Protocolo.PuertoEnvio, true, DateTime.UtcNow));
        _descubridor?.BuscarEn(dir, Protocolo.PuertoDescubrimiento);
        RefrescarEquipos();
    }

    // ===================== RECIBIR =====================
    readonly Dictionary<Oferta, ActividadVista> _recibiendo = new();

    async Task<bool> Decidir(Oferta o, CancellationToken ct)
    {
        if (_aj.Confiables.Contains(o.IdEmisor)) return true;
        var tcs = new TaskCompletionSource<bool>();
        await Dispatcher.InvokeAsync(() =>
        {
            SystemSounds.Asterisk.Play();
            var v = new VentanaOferta(o);
            if (IsVisible) v.Owner = this;
            v.Closed += (_, _) =>
            {
                if (v.Aceptado && v.Siempre && !_aj.Confiables.Contains(o.IdEmisor))
                {
                    _aj.Confiables.Add(o.IdEmisor);
                    _aj.NombresConfiables[o.IdEmisor] = o.NombreEmisor;
                    Guardar();
                }
                tcs.TrySetResult(v.Aceptado);
            };
            ct.Register(() => Dispatcher.BeginInvoke(() => { if (v.IsVisible) v.Close(); }));
            v.Show();
            v.Activate();
        });
        return await tcs.Task;
    }

    void ProgresoRecepcion(Oferta o, Avance a)
    {
        if (!_recibiendo.TryGetValue(o, out var act))
        {
            act = new ActividadVista { Icono = o.EquipoEmisor == "celular" ? "📱" : "💻", Titulo = $"Recibiendo de {o.NombreEmisor}" };
            _recibiendo[o] = act;
            _actividad.Insert(0, act);
        }
        act.Porcentaje = a.Porcentaje;
        act.Detalle = $"{a.Indice + 1} de {a.Cantidad} · {Path.GetFileName(a.Archivo)} · {Formato.Velocidad(a.BytesPorSegundo)}";
    }

    void FinRecepcion(Oferta o, ResultadoTransferencia r)
    {
        if (!_recibiendo.Remove(o, out var act))
        {
            if (r.Rechazado) return; // rechazado sin empezar: no hace falta mostrarlo
            act = new ActividadVista();
            _actividad.Insert(0, act);
        }
        act.EnCurso = false;
        act.Icono = r.Ok ? "⬇" : "⚠";
        act.Titulo = $"De {o.NombreEmisor}: {r.Mensaje}";
        act.Detalle = r.Ok ? $"{Formato.Tamano(r.Bytes)} en {r.Duracion.TotalSeconds:0.#} s · {Path.GetFileName(r.Archivos.FirstOrDefault() ?? "")}" : "";
        act.RutaMostrar = r.Ok ? r.Archivos.FirstOrDefault() : null;
        act.EnCurso = false;
        _aj.Historial.Add(new Movimiento { Recibido = true, Otro = o.NombreEmisor, Ok = r.Ok, Mensaje = r.Mensaje, Archivos = r.Archivos.ToList(), Bytes = r.Bytes });
        Guardar();
        if (r.Ok)
        {
            Avisar($"⬇ {r.Mensaje} de {o.NombreEmisor}");
            Globo("Llegaron archivos", $"{r.Mensaje} de {o.NombreEmisor}. Toca aquí para verlos.", r.Archivos.FirstOrDefault());
        }
    }

    // ===================== ENVIAR =====================
    public void PrepararEnvio(List<string> rutas)
    {
        _preparados = rutas;
        var l = Emisor.Preparar(rutas);
        BandaTexto.Text = $"📤 Toca el equipo al que quieres enviar {(l.Count == 1 ? "\"" + Path.GetFileName(l[0].RutaLocal) + "\"" : l.Count + " archivos")} ({Formato.Tamano(l.Sum(x => x.Tamano))})";
        Banda.Visibility = Visibility.Visible;
        Mostrar();
    }

    void CancelarPreparado_Click(object s, RoutedEventArgs e) { _preparados = null; Banda.Visibility = Visibility.Collapsed; }

    void Tarjeta_Click(object s, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && EsBoton(d)) return;
        if ((s as FrameworkElement)?.Tag is not DispositivoVista v) return;
        if (_preparados != null) { var p = _preparados; CancelarPreparado_Click(this, e); _ = Enviar(v.D, p); }
        else ElegirArchivos(v.D);
    }

    static bool EsBoton(DependencyObject d)
    {
        for (var x = d; x != null; x = VisualTreeHelper.GetParent(x)) if (x is Button) return true;
        return false;
    }

    void ElegirArchivos_Click(object s, RoutedEventArgs e) { if ((s as FrameworkElement)?.Tag is DispositivoVista v) ElegirArchivos(v.D); }
    void ElegirCarpeta_Click(object s, RoutedEventArgs e)
    {
        if ((s as FrameworkElement)?.Tag is not DispositivoVista v) return;
        var dlg = new OpenFolderDialog { Title = $"Elige la carpeta para enviar a {v.Nombre}" };
        if (dlg.ShowDialog(this) == true) _ = Enviar(v.D, new List<string> { dlg.FolderName });
    }

    void ElegirArchivos(Dispositivo d)
    {
        var dlg = new OpenFileDialog { Multiselect = true, Title = $"Elige los archivos para enviar a {d.Nombre}" };
        if (dlg.ShowDialog(this) == true) _ = Enviar(d, dlg.FileNames.ToList());
    }

    void Tarjeta_DragEnter(object s, DragEventArgs e) { if (s is Border b) b.BorderBrush = (Brush)FindResource("Verde"); }
    void Tarjeta_DragLeave(object s, DragEventArgs e) { if (s is Border b) b.BorderBrush = (Brush)FindResource("Borde"); }
    void Tarjeta_Drop(object s, DragEventArgs e)
    {
        Tarjeta_DragLeave(s, e);
        if ((s as FrameworkElement)?.Tag is not DispositivoVista v || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        _ = Enviar(v.D, ((string[])e.Data.GetData(DataFormats.FileDrop)).ToList());
        e.Handled = true;
    }

    void Ventana_Drop(object s, DragEventArgs e)
    {
        if (e.Handled || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        PrepararEnvio(((string[])e.Data.GetData(DataFormats.FileDrop)).ToList());
    }

    async Task Enviar(Dispositivo d, List<string> rutas)
    {
        var lista = await Task.Run(() => Emisor.Preparar(rutas));
        if (lista.Count == 0) { Avisar("⚠ No hay archivos para enviar (las carpetas vacías no se envían)."); return; }
        var cts = new CancellationTokenSource();
        var act = new ActividadVista { Icono = "⬆", Titulo = $"Enviando a {d.Nombre}", Detalle = "Conectando…", Cancelar = cts };
        _actividad.Insert(0, act);
        var prog = new Progress<Avance>(a =>
        {
            act.Porcentaje = a.Porcentaje;
            act.Detalle = $"{Math.Min(a.Indice + 1, a.Cantidad)} de {a.Cantidad} · {Path.GetFileName(a.Archivo)} · {Formato.Velocidad(a.BytesPorSegundo)}";
        });
        var r = await Emisor.Enviar(d.Ip, d.Puerto, _yo, lista, prog, cts.Token,
            () => Dispatcher.BeginInvoke(() => act.Detalle = $"Esperando que acepten en {d.Nombre}…"));
        act.Cancelar = null;
        act.EnCurso = false;
        act.Icono = r.Ok ? "✔" : r.Cancelado ? "✖" : "⚠";
        act.Titulo = $"A {d.Nombre}: {r.Mensaje}";
        act.Detalle = r.Ok ? $"{Formato.Tamano(r.Bytes)} en {r.Duracion.TotalSeconds:0.#} s" : "";
        _aj.Historial.Add(new Movimiento { Recibido = false, Otro = d.Nombre, Ok = r.Ok, Mensaje = r.Mensaje, Archivos = lista.Select(x => x.NombreRelativo).ToList(), Bytes = r.Bytes });
        Guardar();
        Avisar((r.Ok ? "✔ " : "⚠ ") + r.Mensaje);
    }

    void CancelarTransferencia_Click(object s, RoutedEventArgs e) => ((s as FrameworkElement)?.Tag as ActividadVista)?.Cancelar?.Cancel();
    void Mostrar_Click(object s, RoutedEventArgs e) { if ((s as FrameworkElement)?.Tag is ActividadVista a && a.RutaMostrar != null) Sistema.MostrarArchivo(a.RutaMostrar); }
    void AbrirRecibidos_Click(object s, RoutedEventArgs e) => Sistema.AbrirCarpeta(_aj.Carpeta);

    // ===================== BANDEJA =====================
    void CrearBandeja()
    {
        _bandeja = new System.Windows.Forms.NotifyIcon
        {
            Text = "JAT Drop — listo para recibir",
            Visible = true,
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Sistema.Exe) ?? System.Drawing.SystemIcons.Application,
        };
        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("Abrir JAT Drop", null, (_, _) => Dispatcher.Invoke(Mostrar));
        menu.Items.Add("Abrir carpeta de recibidos", null, (_, _) => Sistema.AbrirCarpeta(_aj.Carpeta));
        menu.Items.Add("-");
        menu.Items.Add("Salir (deja de recibir)", null, (_, _) => Dispatcher.Invoke(Salir));
        _bandeja.ContextMenuStrip = menu;
        _bandeja.DoubleClick += (_, _) => Dispatcher.Invoke(Mostrar);
        _bandeja.BalloonTipClicked += (_, _) => { if (_bandeja?.Tag is string r) Sistema.MostrarArchivo(r); else Dispatcher.Invoke(Mostrar); };
    }

    void Globo(string titulo, string texto, string? ruta = null)
    {
        if (_bandeja == null) return;
        _bandeja.Tag = ruta;
        _bandeja.ShowBalloonTip(5000, titulo, texto, System.Windows.Forms.ToolTipIcon.Info);
    }

    public void Mostrar()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    void AlCerrar(object? s, CancelEventArgs e)
    {
        if (_saliendo || ModoCapturas != null) return;
        // La X no cierra: JAT Drop sigue en la bandeja para poder recibir
        e.Cancel = true;
        Hide();
        if (!_avisoBandeja)
        {
            _avisoBandeja = true;
            Globo("JAT Drop sigue recibiendo", "Está junto al reloj (abajo a la derecha). Clic derecho → Salir para cerrarlo del todo.");
        }
    }

    void Salir()
    {
        _saliendo = true;
        Guardar();
        _descubridor?.Dispose(); _receptor?.Dispose();
        if (_bandeja != null) { _bandeja.Visible = false; _bandeja.Dispose(); }
        Application.Current.Shutdown();
    }

    // ===================== AJUSTES / AYUDA =====================
    void Ajustes_Click(object s, RoutedEventArgs e)
    {
        var v = new VentanaAjustes(this, _aj) { Owner = this };
        if (v.ShowDialog() != true) return;
        Sistema.IniciarConWindows(_aj.IniciarConWindows);
        Guardar();
        IniciarRed();
    }

    void Ayuda_Click(object s, RoutedEventArgs e) => new VentanaAyuda(this, _almacen.RutaRespaldo).ShowDialog();

    void Avisar(string t) => Estado.Text = t;

    async void Actualizar_Click(object s, RoutedEventArgs e)
    {
        if (_nueva == null) return;
        if (MessageBox.Show(this, $"Hay una versión nueva: {_nueva.Version.ToString(3)}\n\n¿Descargarla e instalarla ahora? JAT Drop se cerrará y se volverá a abrir solo.",
                "Actualizar JAT Drop", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        BtnActualizar.IsEnabled = false;
        try
        {
            var p = new Progress<int>(x => Avisar($"Descargando actualización… {x}%"));
            if (await Actualizador.Instalar(_nueva, p)) Salir();
            else Sistema.Abrir(Actualizador.PaginaDescargas);
        }
        catch (Exception ex) { App.Anotar(ex); Sistema.Abrir(Actualizador.PaginaDescargas); }
        finally { BtnActualizar.IsEnabled = true; }
    }

    // ===================== CAPTURAS AUTOMÁTICAS (solo en GitHub) =====================
    async Task SacarCapturas(string demo, string salida)
    {
        try
        {
            Directory.CreateDirectory(salida);
            Width = 1100; Height = 700;
            EsteEquipo.Text = "Este equipo: PC de Jorge  ·  192.168.1.20";
            foreach (var d in new[]
            {
                new Dispositivo("1", "Redmi de Jorge", "celular", "192.168.1.34", 53531, true, DateTime.UtcNow),
                new Dispositivo("2", "Laptop Marisol", "pc", "192.168.1.41", 53531, true, DateTime.UtcNow),
                new Dispositivo("3", "PC Bodega Tecnodigi", "pc", "192.168.1.57", 53531, true, DateTime.UtcNow),
            }) _equipos.Add(new DispositivoVista(d));
            _actividad.Clear();
            _actividad.Add(new ActividadVista { Icono = "📱", Titulo = "Recibiendo de Redmi de Jorge", Detalle = "3 de 8 · IMG_2041.jpg · 6.2 MB/s", Porcentaje = 38, Cancelar = new CancellationTokenSource() });
            _actividad.Add(new ActividadVista { Fecha = DateTime.Now.AddMinutes(-12), EnCurso = false, Icono = "✔", Titulo = "A Laptop Marisol: Enviados 2 archivos", Detalle = "4.8 MB en 1.2 s" });
            _actividad.Add(new ActividadVista { Fecha = DateTime.Now.AddMinutes(-40), EnCurso = false, Icono = "⬇", Titulo = "De Redmi de Jorge: Recibido \"Factura 123.pdf\"", Detalle = "220 KB en 0.3 s", RutaMostrar = "x" });
            Avisar(@"✔ Listo para recibir. Los archivos llegan a: C:\Users\Jorge\Downloads\JAT Drop");
            await Task.Delay(1500);
            Capturar(this, Path.Combine(salida, "1_pc_principal.png"));

            // Enviar a… (llegó desde clic derecho → Enviar a → JAT Drop)
            BandaTexto.Text = "📤 Toca el equipo al que quieres enviar 3 archivos (12.4 MB)";
            Banda.Visibility = Visibility.Visible;
            await Task.Delay(800);
            Capturar(this, Path.Combine(salida, "2_pc_elegir_equipo.png"));
            Banda.Visibility = Visibility.Collapsed;

            // La pregunta al recibir
            var oferta = new Oferta
            {
                IdEmisor = "1", NombreEmisor = "Redmi de Jorge", EquipoEmisor = "celular", IpEmisor = "192.168.1.34",
                Archivos = new[] { new ArchivoOferta("IMG_2041.jpg", 3_400_000), new ArchivoOferta("IMG_2042.jpg", 2_900_000), new ArchivoOferta("Video cumpleaños.mp4", 48_000_000), new ArchivoOferta("Factura 123.pdf", 220_000) },
            };
            var v = new VentanaOferta(oferta) { WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0 };
            v.Show();
            await Task.Delay(1200);
            Capturar(v, Path.Combine(salida, "3_pc_pregunta.png"));
            v.Close();
        }
        catch (Exception ex) { App.Anotar(ex); }
        Application.Current.Shutdown();
    }

    static void Capturar(Window w, string ruta)
    {
        w.UpdateLayout();
        var el = (FrameworkElement)w.Content;
        int ancho = (int)Math.Ceiling(el.ActualWidth), alto = (int)Math.Ceiling(el.ActualHeight);
        if (ancho < 10 || alto < 10) return;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(w.Background ?? Brushes.White, null, new Rect(0, 0, ancho, alto));
            dc.DrawRectangle(new VisualBrush(el), null, new Rect(0, 0, ancho, alto));
        }
        var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(ancho, alto, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
        using var fs = File.Create(ruta);
        png.Save(fs);
    }
}
