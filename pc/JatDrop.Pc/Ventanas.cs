using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using JatDrop.Core;
using Microsoft.Win32;

namespace JatDrop.Pc;

static class Estilo
{
    public static Brush Pincel(string clave) => (Brush)Application.Current.FindResource(clave);
    public static Style BotonVerde => (Style)Application.Current.FindResource("BotonVerde");
}

/// <summary>"📱 Redmi de Jorge quiere enviarte…" ¿Aceptar o rechazar?</summary>
sealed class VentanaOferta : Window
{
    public bool Aceptado { get; private set; }
    public bool Siempre => _siempre.IsChecked == true;
    readonly CheckBox _siempre;
    int _segundos = (int)Protocolo.EsperaRespuesta.TotalSeconds - 5;

    public VentanaOferta(Oferta o)
    {
        Title = "JAT Drop — te quieren enviar archivos";
        Width = 560; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen; Topmost = true; FontSize = 17;
        Background = Brushes.White;
        var sp = new StackPanel { Margin = new Thickness(22) };
        var cab = new StackPanel { Orientation = Orientation.Horizontal };
        cab.Children.Add(new TextBlock { Text = o.EquipoEmisor == "celular" ? "📱" : "💻", FontSize = 46, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center });
        var t = new TextBlock { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Width = 430 };
        t.Inlines.Add(new Run(o.NombreEmisor) { FontWeight = FontWeights.Bold, FontSize = 21 });
        t.Inlines.Add(new LineBreak());
        t.Inlines.Add(new Run($"quiere enviarte {o.Resumen()}") { Foreground = Brushes.DimGray });
        cab.Children.Add(t);
        sp.Children.Add(cab);

        var lista = new Border { Background = Estilo.Pincel("Fondo"), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 14, 0, 0) };
        var lsp = new StackPanel();
        foreach (var a in o.Archivos.Take(6))
            lsp.Children.Add(new TextBlock { Text = $"• {a.Nombre}   ({Formato.Tamano(a.Tamano)})", TextTrimming = TextTrimming.CharacterEllipsis });
        if (o.Archivos.Count > 6) lsp.Children.Add(new TextBlock { Text = $"… y {o.Archivos.Count - 6} más", Foreground = Brushes.Gray });
        lista.Child = lsp;
        sp.Children.Add(lista);

        _siempre = new CheckBox { Content = $"Aceptar siempre de {o.NombreEmisor} sin preguntar", Margin = new Thickness(2, 14, 0, 0) };
        sp.Children.Add(_siempre);

        var botones = new Grid { Margin = new Thickness(0, 18, 0, 0) };
        botones.ColumnDefinitions.Add(new ColumnDefinition()); botones.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) }); botones.ColumnDefinitions.Add(new ColumnDefinition());
        var si = new Button { Content = "✔ Aceptar", Style = Estilo.BotonVerde, FontSize = 19, Padding = new Thickness(10, 12, 10, 12), IsDefault = true };
        var no = new Button { Content = "✖ Rechazar", FontSize = 19, Padding = new Thickness(10, 12, 10, 12) };
        Grid.SetColumn(no, 2);
        si.Click += (_, _) => { Aceptado = true; Close(); };
        no.Click += (_, _) => { Aceptado = false; Close(); };
        botones.Children.Add(si); botones.Children.Add(no);
        sp.Children.Add(botones);

        var cuenta = new TextBlock { Foreground = Brushes.Gray, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0), FontSize = 14 };
        sp.Children.Add(cuenta);
        var reloj = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        reloj.Tick += (_, _) =>
        {
            _segundos--;
            cuenta.Text = $"Si no contestas, se rechaza solo en {_segundos} s";
            if (_segundos <= 0) { reloj.Stop(); Close(); }
        };
        reloj.Start();
        Closed += (_, _) => reloj.Stop();
        Content = sp;
    }
}

/// <summary>Ajustes: nombre del equipo, carpeta, iniciar con Windows, equipos de confianza.</summary>
sealed class VentanaAjustes : Window
{
    public VentanaAjustes(Window dueno, Ajustes aj)
    {
        Title = "Ajustes — JAT Drop"; Width = 620; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; FontSize = dueno.FontSize; ShowInTaskbar = false;
        var sp = new StackPanel { Margin = new Thickness(20) };
        sp.Children.Add(new TextBlock { Text = "Nombre de este equipo (así lo verán los demás)", FontWeight = FontWeights.Bold });
        var nombre = new TextBox { Text = aj.Nombre, MaxLength = 40 };
        sp.Children.Add(nombre);

        sp.Children.Add(new TextBlock { Text = "Carpeta donde llegan los archivos", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 14, 0, 0) });
        var fila = new DockPanel();
        var cambiar = new Button { Content = "Cambiar…" };
        DockPanel.SetDock(cambiar, Dock.Right);
        var carpeta = new TextBox { Text = aj.Carpeta, IsReadOnly = true };
        cambiar.Click += (_, _) =>
        {
            var d = new OpenFolderDialog { Title = "Elige dónde guardar lo que recibes", InitialDirectory = aj.Carpeta };
            if (d.ShowDialog(this) == true) carpeta.Text = d.FolderName;
        };
        fila.Children.Add(cambiar); fila.Children.Add(carpeta);
        sp.Children.Add(fila);

        var inicio = new CheckBox { Content = "Abrir JAT Drop al prender la PC (para poder recibir siempre)", IsChecked = aj.IniciarConWindows, Margin = new Thickness(0, 14, 0, 0) };
        sp.Children.Add(inicio);

        var enviarA = new Button { Content = "Agregar \"JAT Drop\" al clic derecho → Enviar a", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 0) };
        enviarA.Click += (_, _) => MessageBox.Show(this, Sistema.CrearEnviarA()
            ? "Listo. En el Explorador de Windows: clic derecho en un archivo → Enviar a → JAT Drop."
            : "No se pudo crear el acceso.", "JAT Drop");
        sp.Children.Add(enviarA);

        sp.Children.Add(new TextBlock { Text = "Equipos que se aceptan sin preguntar", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 16, 0, 0) });
        var confiables = new ListBox { Height = 110 };
        foreach (var id in aj.Confiables) confiables.Items.Add(new ListBoxItem { Content = aj.NombresConfiables.GetValueOrDefault(id, id), Tag = id });
        sp.Children.Add(confiables);
        var quitar = new Button { Content = "Quitar el elegido", HorizontalAlignment = HorizontalAlignment.Left };
        quitar.Click += (_, _) => { if (confiables.SelectedItem is ListBoxItem i) confiables.Items.Remove(i); };
        sp.Children.Add(quitar);

        var botones = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        var ok = new Button { Content = "Guardar", Style = Estilo.BotonVerde, MinWidth = 110, IsDefault = true };
        var cancelar = new Button { Content = "Cancelar", MinWidth = 110, IsCancel = true };
        ok.Click += (_, _) =>
        {
            var n = nombre.Text.Trim();
            if (n.Length == 0) { MessageBox.Show(this, "Escribe un nombre para este equipo.", "JAT Drop"); return; }
            aj.Nombre = n;
            aj.Carpeta = carpeta.Text;
            aj.IniciarConWindows = inicio.IsChecked == true;
            aj.Confiables = confiables.Items.OfType<ListBoxItem>().Select(i => (string)i.Tag).ToList();
            DialogResult = true;
        };
        botones.Children.Add(ok); botones.Children.Add(cancelar);
        sp.Children.Add(botones);
        Content = sp;
    }
}

/// <summary>Cómo se usa + firma JanOceans.</summary>
sealed class VentanaAyuda : Window
{
    public VentanaAyuda(Window dueno, string respaldo)
    {
        Owner = dueno; Title = "Ayuda — JAT Drop"; Width = 640; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner; FontSize = dueno.FontSize; ShowInTaskbar = false;
        var verde = Estilo.Pincel("Verde"); var azul = Estilo.Pincel("Azul");
        var sp = new StackPanel { Margin = new Thickness(22) };
        var titulo = new TextBlock { FontSize = 30, FontWeight = FontWeights.Bold };
        titulo.Inlines.Add(new Run("JAT") { Foreground = azul }); titulo.Inlines.Add(new Run(" Drop") { Foreground = verde });
        sp.Children.Add(titulo);
        sp.Children.Add(new TextBlock { Text = $"Versión {Actualizador.VersionActual.ToString(3)} · Windows 10 y 11 · Android", Foreground = Brushes.Gray, Margin = new Thickness(0, 0, 0, 12) });
        foreach (var (a, b) in new[]
        {
            ("1. Mismo WiFi", "La PC y el celular tienen que estar en la misma red WiFi. No usa internet ni datos."),
            ("2. Enviar", "Arrastra archivos sobre un equipo, o toca 📄 Archivos / 📁 Carpeta. También: clic derecho en un archivo → Enviar a → JAT Drop."),
            ("3. Recibir", "Te sale una ventana preguntando si aceptas. Lo recibido va a Descargas\\JAT Drop."),
            ("4. Siempre listo", "La X no cierra el programa: queda junto al reloj para seguir recibiendo."),
            ("Si no aparece un equipo", "Toca 🔍 Buscar. Si sigue sin aparecer, usa ➕ Por IP. La primera vez Windows pregunta por el Firewall: marca \"Redes privadas\" y toca Permitir acceso."),
        })
        {
            sp.Children.Add(new TextBlock { Text = a, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 6, 0, 0) });
            sp.Children.Add(new TextBlock { Text = b, TextWrapping = TextWrapping.Wrap });
        }
        sp.Children.Add(new TextBlock { Text = "Tus ajustes e historial se guardan también como respaldo en:\n" + respaldo, Foreground = Brushes.Gray, FontSize = FontSize * 0.85, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) });
        var firma = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 0) };
        firma.Children.Add(new TextBlock { Text = "〰〰〰", Foreground = verde, FontSize = FontSize * 1.4, HorizontalAlignment = HorizontalAlignment.Center });
        var marca = new TextBlock { FontSize = FontSize * 1.5, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center };
        marca.Inlines.Add(new Run("Jan") { Foreground = verde }); marca.Inlines.Add(new Run("Oceans") { Foreground = azul });
        firma.Children.Add(marca);
        firma.Children.Add(new TextBlock { Text = "JAT – Jorge Andrés Toledo · Cuenca, Ecuador · diciembre 2026", Foreground = Brushes.Gray, HorizontalAlignment = HorizontalAlignment.Center });
        sp.Children.Add(firma);
        sp.Children.Add(new Button { Content = "Cerrar", IsCancel = true, IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right, MinWidth = 100, Margin = new Thickness(0, 14, 0, 0) });
        Content = sp;
    }
}

static class Pedir
{
    public static string? Texto(Window dueno, string titulo, string mensaje, string valor)
    {
        var w = new Window
        {
            Owner = dueno, Title = titulo, Width = 520, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, FontSize = dueno.FontSize, ShowInTaskbar = false,
        };
        var sp = new StackPanel { Margin = new Thickness(16) };
        sp.Children.Add(new TextBlock { Text = mensaje, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        var caja = new TextBox { Text = valor };
        sp.Children.Add(caja);
        var b = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var ok = new Button { Content = "Aceptar", IsDefault = true, Style = Estilo.BotonVerde, MinWidth = 100 };
        ok.Click += (_, _) => w.DialogResult = true;
        b.Children.Add(ok); b.Children.Add(new Button { Content = "Cancelar", IsCancel = true, MinWidth = 100 });
        sp.Children.Add(b);
        w.Content = sp;
        w.Loaded += (_, _) => { caja.Focus(); caja.CaretIndex = caja.Text.Length; };
        return w.ShowDialog() == true ? caja.Text : null;
    }
}
