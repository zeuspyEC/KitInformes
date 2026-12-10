// Motor de guiones: ejecuta pasos (abrir, clic por nombre, escribir, verificar…) sobre ventanas reales,
// verifica cada uno con capturas antes/después y redacta el registro en voz impersonal para el informe.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace KitInformes
{
    static class Ventanas
    {
        delegate bool EnumProc(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr l);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int c);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern void keybd_event(byte k, byte s, int f, int e);

        /// <summary>Primera ventana visible cuyo título contiene el texto (sin distinguir mayúsculas).</summary>
        /// <summary>Ventanas visibles de primer nivel de un proceso (la principal y sus ventanas emergentes).</summary>
        public static List<IntPtr> DelProceso(uint pid)
        {
            var lista = new List<IntPtr>();
            EnumWindows((h, l) =>
            {
                uint p;
                Nativo.GetWindowThreadProcessId(h, out p);
                if (p == pid && Nativo.IsWindowVisible(h)) lista.Add(h);
                return true;
            }, IntPtr.Zero);
            return lista;
        }

        public static IntPtr Buscar(string texto)
        {
            IntPtr hallada = IntPtr.Zero;
            string t = texto.ToLowerInvariant();
            EnumWindows((h, l) =>
            {
                if (!Nativo.IsWindowVisible(h)) return true;
                var sb = new StringBuilder(512);
                Nativo.GetWindowText(h, sb, sb.Capacity);
                if (sb.Length > 0 && sb.ToString().ToLowerInvariant().Contains(t)) { hallada = h; return false; }
                return true;
            }, IntPtr.Zero);
            return hallada;
        }

        public static bool Traer(IntPtr h)
        {
            if (h == IntPtr.Zero) return false;
            if (Nativo.IsIconic(h)) ShowWindow(h, 9);
            if (Nativo.GetForegroundWindow() == h) return true;
            keybd_event(0x12, 0, 0, 0); SetForegroundWindow(h); keybd_event(0x12, 0, 2, 0);
            Thread.Sleep(300);
            return Nativo.GetForegroundWindow() == h;
        }

        public static void Maximizar(IntPtr h) { ShowWindow(h, 3); Thread.Sleep(600); }
    }

    class Guion
    {
        class Paso { public int N; public DateTime Hora = DateTime.Now; public string Instruccion, Descripcion, Imagen = ""; public bool Ok; }

        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int c);
        readonly string carpeta, descartar;
        readonly List<Paso> pasos = new List<Paso>();
        IntPtr ventana;
        Consola consola;
        // Marcas de la próxima captura; los datos tapados siguen vigentes hasta abrir otra consola
        readonly List<string> marcar = new List<string>(), tapar = new List<string>();
        readonly List<Rectangle> zonas = new List<Rectangle>();
        Rectangle recorte; // parte útil de la próxima captura de ventana (vacío = completa)
        int filas; // filas de la próxima captura de consola (0 = todas las que tienen texto)

        public Guion(string carpetaBase, string descartar)
        {
            this.descartar = descartar;
            carpeta = Path.Combine(carpetaBase, "guion_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss"));
            Directory.CreateDirectory(carpeta);
        }

        public string Carpeta { get { return carpeta; } }

        static string EscaparSendKeys(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s)
                if ("+^%~(){}[]".IndexOf(c) >= 0) sb.Append('{').Append(c).Append('}'); else sb.Append(c);
            return sb.ToString();
        }

        /// <summary>«ENTER» → {ENTER}; «CTRL+A» → ^a; «CTRL+SHIFT+T» → ^+t; «ALT+F4» → %{F4}.</summary>
        static string Combinacion(string teclas)
        {
            var sb = new StringBuilder();
            string[] partes = teclas.ToUpperInvariant().Split('+');
            for (int i = 0; i < partes.Length - 1; i++)
            {
                string m = partes[i].Trim();
                sb.Append(m == "CTRL" || m == "CONTROL" ? "^" : m == "ALT" ? "%" : m == "SHIFT" || m == "MAYUS" ? "+" : "");
            }
            string k = partes[partes.Length - 1].Trim();
            sb.Append(k.Length == 1 ? k.ToLowerInvariant() : "{" + k + "}");
            return sb.ToString();
        }

        string CapturarVentana(string sufijo)
        {
            if (ventana == IntPtr.Zero) return "";
            using (Bitmap b = Captura.Ventana(ventana))
            {
                if (b == null) return "";
                string f = string.Format("{0:00}_{1}.png", pasos.Count + 1, sufijo);
                b.Save(Path.Combine(carpeta, f), ImageFormat.Png);
                return f;
            }
        }

        List<Elemento> EsperarElemento(string nombre, string tipo, int segundos, out Elemento hallado)
        {
            var reloj = Stopwatch.StartNew();
            List<Elemento> lista;
            do
            {
                lista = Elementos.Listar(ventana);
                hallado = Elementos.Buscar(lista, nombre, tipo);
                if (hallado != null) return lista;
                Thread.Sleep(500);
            } while (reloj.Elapsed.TotalSeconds < segundos);
            return lista;
        }

        static void Separar(string resto, out string nombre, out string tipo)
        {
            int i = resto.IndexOf('|');
            nombre = (i >= 0 ? resto.Substring(0, i) : resto).Trim();
            tipo = i >= 0 ? resto.Substring(i + 1).Trim() : "";
        }

        /// <summary>Ejecuta el guion; se detiene en el primer paso que falla. Devuelve 0 o el número del paso fallido.</summary>
        public int Ejecutar(string archivo) { return Ejecutar(File.ReadAllLines(archivo, Encoding.UTF8), Path.GetFileName(archivo)); }

        public int Ejecutar(IEnumerable<string> lineas, string titulo)
        {
            ventana = Nativo.GetForegroundWindow();
            int fallo = 0;
            foreach (string cruda in lineas)
            {
                string linea = cruda.Trim();
                if (linea.Length == 0 || linea.StartsWith("#")) continue;
                int sp = linea.IndexOf(' ');
                string cmd = (sp < 0 ? linea : linea.Substring(0, sp)).ToLowerInvariant();
                string resto = sp < 0 ? "" : linea.Substring(sp + 1).Trim();
                var p = new Paso { N = pasos.Count + 1, Instruccion = cmd == "escribir-oculto" ? "escribir-oculto ••••" : linea };
                // Antes de cada acción sobre la ventana se cierran ventanas emergentes («Nunca», «No, gracias»…)
                // para que no tapen el clic ni salgan en las capturas
                List<string> cerrados = AccionesQueLimpian.Contains(cmd) ? Limpieza.Descartar(ventana, descartar) : new List<string>();
                try { EjecutarPaso(cmd, resto, p); }
                catch (Exception ex) { p.Ok = false; p.Descripcion = (p.Descripcion ?? "Error en «" + linea + "»") + " (" + ex.Message + ")"; }
                if (cerrados.Count > 0) p.Descripcion = "Se cerró una ventana emergente con «" + string.Join("», «", cerrados.ToArray()) + "». " + p.Descripcion;
                pasos.Add(p);
                if (!p.Ok) { fallo = p.N; break; }
            }
            if (consola != null) { consola.Dispose(); consola = null; }
            EscribirRegistro(titulo, fallo);
            return fallo;
        }

        static readonly HashSet<string> AccionesQueLimpian = new HashSet<string> {
            "clic-nombre", "clic", "escribir", "escribir-oculto", "tecla", "elementos", "analizar", "verificar" };

        void EjecutarPaso(string cmd, string resto, Paso p)
        {
            string nombre, tipo;
            switch (cmd)
            {
                case "abrir":
                {
                    string exe = resto, args = "";
                    if (resto.StartsWith("\"")) { int c = resto.IndexOf('"', 1); exe = resto.Substring(1, c - 1); args = resto.Substring(c + 1).Trim(); }
                    else { int c = resto.IndexOf(' '); if (c > 0) { exe = resto.Substring(0, c); args = resto.Substring(c + 1); } }
                    Process.Start(exe, args);
                    p.Ok = true;
                    p.Descripcion = "Se abrió " + Path.GetFileNameWithoutExtension(exe) + (args.Length > 0 ? " con «" + args + "»" : "") + ".";
                    break;
                }
                case "abrir-sin-elevar":
                {
                    // Programas que piden administrador (p. ej., el Visor de eventos) abiertos solo para consultar
                    int c = resto.IndexOf(' ');
                    var i = new ProcessStartInfo(c < 0 ? resto : resto.Substring(0, c), c < 0 ? "" : resto.Substring(c + 1)) { UseShellExecute = false };
                    i.EnvironmentVariables["__COMPAT_LAYER"] = "RunAsInvoker";
                    Process.Start(i);
                    p.Ok = true;
                    p.Descripcion = "Se abrió «" + resto + "» sin privilegios de administrador.";
                    break;
                }
                case "tamano":
                {
                    string[] v = resto.Split(' ');
                    ShowWindow(ventana, 9);
                    p.Ok = Nativo.SetWindowPos(ventana, IntPtr.Zero, int.Parse(v[0]), int.Parse(v[1]), int.Parse(v[2]), int.Parse(v[3]), Nativo.SWP_NOACTIVATE | 0x4 /* SWP_NOZORDER */);
                    Thread.Sleep(800);
                    p.Descripcion = "Se ajustó la ventana a " + v[2] + " × " + v[3] + " píxeles.";
                    break;
                }
                case "consola":
                {
                    if (consola != null) { consola.Dispose(); consola = null; }
                    marcar.Clear(); tapar.Clear();
                    consola = new Consola(resto.ToLowerInvariant().StartsWith("p") ? "powershell" : "cmd");
                    ventana = consola.Ventana;
                    p.Ok = true;
                    p.Descripcion = "Se abrió " + (consola.Interprete == "cmd" ? "el Símbolo del sistema" : "Windows PowerShell") + (Elevacion.EsAdministrador ? " como administrador." : ".");
                    break;
                }
                case "ejecutar":
                    ExigirConsola().Ejecutar(resto, 600);
                    p.Ok = true;
                    p.Descripcion = "Se ejecutó el comando «" + resto + "».";
                    break;
                case "mostrar":
                {
                    // «mostrar» = inicio · «mostrar texto» · «mostrar -24 texto» deja 24 líneas encima
                    int antes = 2;
                    if (resto.StartsWith("-"))
                    {
                        int c = resto.IndexOf(' ');
                        antes = int.Parse(resto.Substring(1, c - 1));
                        resto = resto.Substring(c + 1);
                    }
                    p.Ok = ExigirConsola().Mostrar(resto, antes);
                    p.Descripcion = !p.Ok ? "No aparece «" + resto + "» en la salida." : resto.Length == 0 ? "Se mostró el inicio de la salida." : "Se desplazó la salida hasta «" + resto + "».";
                    break;
                }
                case "filas":
                    filas = int.Parse(resto); p.Ok = true; p.Descripcion = "Se limitó la captura a las primeras " + resto + " filas de la vista."; break;
                case "marcar":
                    marcar.Add(resto); p.Ok = true;
                    p.Descripcion = "Se señaló «" + resto + "» con el número " + marcar.Count + ".";
                    break;
                case "marcar-zona":
                {
                    string[] v = resto.Split(' ');
                    zonas.Add(new Rectangle(int.Parse(v[0]), int.Parse(v[1]), int.Parse(v[2]), int.Parse(v[3])));
                    p.Ok = true; p.Descripcion = "Se señaló una zona de la ventana con el número " + zonas.Count + ".";
                    break;
                }
                case "recortar":
                {
                    string[] v = resto.Split(' ');
                    recorte = new Rectangle(int.Parse(v[0]), int.Parse(v[1]), int.Parse(v[2]), int.Parse(v[3]));
                    p.Ok = true; p.Descripcion = "Se limitó la captura a la parte útil de la ventana (" + v[2] + " × " + v[3] + " píxeles).";
                    break;
                }
                case "tapar":
                    tapar.Add(resto); p.Ok = true; p.Descripcion = "Se indicó un dato sensible que debe cubrirse."; break;
                case "capturar-consola":
                {
                    string descripcion;
                    NombreCaptura(resto, out nombre, out descripcion);
                    string originales = Originales();
                    var faltan = ExigirConsola().Capturar(Path.Combine(carpeta, nombre + ".png"), Path.Combine(originales, nombre + ".png"), marcar, tapar, filas);
                    File.WriteAllLines(Path.Combine(originales, nombre + ".txt"), consola.Lineas(0).ConvertAll(x => x.TrimEnd()).ToArray(), new UTF8Encoding(false));
                    marcar.Clear(); filas = 0;
                    p.Imagen = nombre + ".png";
                    // Si lo señalado no está a la vista, la captura no demuestra lo que dice el guion
                    p.Ok = faltan.Count == 0;
                    p.Descripcion = (descripcion.Length > 0 ? descripcion : "Se capturó la consola") + "." +
                        (p.Ok ? "" : " No aparece en la captura: «" + string.Join("», «", faltan.ToArray()) + "».");
                    break;
                }
                case "capturar-ventana":
                {
                    string descripcion;
                    NombreCaptura(resto, out nombre, out descripcion);
                    using (Bitmap b = Captura.VentanaCompleta(ventana))
                    {
                        if (b == null) { p.Descripcion = "No se pudo capturar la ventana."; break; }
                        b.Save(Path.Combine(Originales(), nombre + ".png"), ImageFormat.Png);
                        using (Graphics g = Graphics.FromImage(b))
                            for (int i = 0; i < zonas.Count; i++) Marcas.Dibujar(g, zonas[i], i + 1, Math.Min(zonas[i].Right + 6, b.Width - 24), zonas[i].Y);
                        Rectangle util = Rectangle.Intersect(recorte.IsEmpty ? new Rectangle(Point.Empty, b.Size) : recorte, new Rectangle(Point.Empty, b.Size));
                        if (util.IsEmpty) { p.Descripcion = "El recorte queda fuera de la ventana."; break; }
                        using (Bitmap r = b.Clone(util, b.PixelFormat)) r.Save(Path.Combine(carpeta, nombre + ".png"), ImageFormat.Png);
                    }
                    zonas.Clear(); recorte = Rectangle.Empty;
                    p.Imagen = nombre + ".png"; p.Ok = true;
                    p.Descripcion = (descripcion.Length > 0 ? descripcion : "Se capturó la ventana") + ".";
                    break;
                }
                case "cerrar-consola":
                    ExigirConsola().Dispose(); consola = null; ventana = IntPtr.Zero;
                    p.Ok = true; p.Descripcion = "Se cerró la consola."; break;
                case "cerrar-ventana":
                    p.Ok = ventana != IntPtr.Zero && Nativo.PostMessage(ventana, 0x10 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);
                    Thread.Sleep(800);
                    p.Descripcion = p.Ok ? "Se cerró la ventana." : "No había una ventana que cerrar."; break;
                case "ventana":
                {
                    var reloj = Stopwatch.StartNew();
                    IntPtr h;
                    while ((h = Ventanas.Buscar(resto)) == IntPtr.Zero && reloj.Elapsed.TotalSeconds < 20) Thread.Sleep(400);
                    p.Ok = h != IntPtr.Zero && Ventanas.Traer(h);
                    if (h != IntPtr.Zero) ventana = h;
                    p.Descripcion = p.Ok ? "Se trabajó sobre la ventana «" + InfoVentana.De(h).Titulo + "»." : "No se encontró la ventana «" + resto + "».";
                    break;
                }
                case "maximizar":
                    Ventanas.Maximizar(ventana); p.Ok = true; p.Descripcion = "Se maximizó la ventana."; break;
                case "esperar":
                    Thread.Sleep(int.Parse(resto)); p.Ok = true; p.Descripcion = "Se esperó " + resto + " ms."; break;
                case "capturar":
                {
                    // Pantalla limpia: antes de la foto se cierran ventanas emergentes («Nunca», «No, gracias»…)
                    var cerrados = Limpieza.Descartar(ventana, descartar);
                    Ventanas.Traer(ventana); Thread.Sleep(200);
                    p.Imagen = CapturarVentana("captura"); p.Ok = p.Imagen.Length > 0;
                    p.Descripcion = (resto.Length > 0 ? resto : "Se capturó la ventana") + "." +
                        (cerrados.Count > 0 ? " Antes se cerró una ventana emergente con «" + string.Join("», «", cerrados.ToArray()) + "»." : "");
                    break;
                }
                case "limpiar":
                {
                    var cerrados = Limpieza.Descartar(ventana, descartar);
                    p.Ok = true;
                    p.Descripcion = cerrados.Count > 0 ? "Se cerraron ventanas emergentes con «" + string.Join("», «", cerrados.ToArray()) + "»."
                                                       : "No había ventanas emergentes que cerrar.";
                    break;
                }
                case "analizar":
                {
                    Ventanas.Traer(ventana); Thread.Sleep(200);
                    p.Imagen = CapturarVentana("analisis");
                    var r = Analizador.Analizar(ventana, Path.Combine(carpeta, p.Imagen));
                    p.Ok = p.Imagen.Length > 0;
                    p.Descripcion = r.Resumen;
                    break;
                }
                case "elementos":
                {
                    Ventanas.Traer(ventana);
                    var lista = Elementos.Listar(ventana);
                    string csv;
                    p.Imagen = Path.GetFileName(Elementos.Documentar(ventana, lista, carpeta, out csv));
                    p.Ok = lista.Count > 0;
                    p.Descripcion = (lista.Count == 1 ? "Se identificó 1 elemento interactivo" : "Se identificaron " + lista.Count + " elementos interactivos") + " en la ventana (" + Path.GetFileName(csv) + ").";
                    break;
                }
                case "clic-nombre":
                {
                    Separar(resto, out nombre, out tipo);
                    Ventanas.Traer(ventana);
                    Elemento e;
                    EsperarElemento(nombre, tipo, 10, out e);
                    if (e == null) { p.Ok = false; p.Descripcion = "No se encontró «" + nombre + "» en la ventana."; break; }
                    var r = Accion.Ejecutar("clic", e.Centro.X, e.Centro.Y, 1500, carpeta);
                    p.Imagen = Path.GetFileName(r.Marcado);
                    p.Ok = r.Cambio;
                    p.Descripcion = "Se hizo clic en el " + e.Tipo + " «" + e.Nombre + "»" +
                        (r.Cambio ? " y la pantalla cambió (" + r.Global.ToString("0.#") + " %)." : ", pero la pantalla no cambió.");
                    break;
                }
                case "clic-si-existe":
                {
                    // Para diálogos que pueden aparecer o no (p. ej., «¿Guardar la contraseña?» del navegador)
                    Separar(resto, out nombre, out tipo);
                    Ventanas.Traer(ventana);
                    Elemento e;
                    EsperarElemento(nombre, tipo, 3, out e);
                    p.Ok = true;
                    if (e == null) { p.Descripcion = "No apareció «" + nombre + "», por lo que no fue necesario cerrarlo."; break; }
                    var r = Accion.Ejecutar("clic", e.Centro.X, e.Centro.Y, 1000, carpeta);
                    p.Imagen = Path.GetFileName(r.Marcado);
                    p.Ok = r.Cambio;
                    p.Descripcion = "Apareció el " + e.Tipo + " «" + e.Nombre + "» y se hizo clic en él" + (r.Cambio ? "." : ", pero la pantalla no cambió.");
                    break;
                }
                case "clic":
                {
                    string[] xy = resto.Split(' ');
                    Ventanas.Traer(ventana);
                    var r = Accion.Ejecutar("clic", int.Parse(xy[0]), int.Parse(xy[1]), 1200, carpeta);
                    p.Imagen = Path.GetFileName(r.Marcado); p.Ok = r.Cambio;
                    p.Descripcion = "Se hizo clic en (" + xy[0] + ", " + xy[1] + ")" + (r.Cambio ? " y la pantalla cambió." : ", pero la pantalla no cambió.");
                    break;
                }
                case "escribir":
                case "escribir-oculto":
                    if (!Ventanas.Traer(ventana)) { p.Ok = false; p.Descripcion = "La ventana no quedó en primer plano para escribir."; break; }
                    SendKeys.SendWait(EscaparSendKeys(resto)); Thread.Sleep(300);
                    p.Ok = true;
                    p.Descripcion = cmd == "escribir" ? "Se escribió «" + resto + "»." : "Se escribió la contraseña.";
                    break;
                case "tecla":
                    if (!Ventanas.Traer(ventana)) { p.Ok = false; p.Descripcion = "La ventana no quedó en primer plano."; break; }
                    SendKeys.SendWait(Combinacion(resto)); Thread.Sleep(800);
                    p.Ok = true;
                    p.Descripcion = resto.Contains("+") ? "Se presionó la combinación " + resto.ToUpperInvariant() + "." : "Se presionó la tecla " + resto.ToUpperInvariant() + ".";
                    break;
                case "verificar":
                {
                    Separar(resto, out nombre, out tipo);
                    Elemento e;
                    EsperarElemento(nombre, tipo, 15, out e);
                    p.Ok = e != null;
                    p.Imagen = CapturarVentana("verificacion");
                    p.Descripcion = p.Ok ? "Se verificó que aparece el " + e.Tipo + " «" + e.Nombre + "»." : "No apareció «" + nombre + "».";
                    break;
                }
                case "verificar-titulo":
                {
                    var reloj = Stopwatch.StartNew();
                    string titulo;
                    while (!(titulo = InfoVentana.De(ventana).Titulo).ToLowerInvariant().Contains(resto.ToLowerInvariant()) && reloj.Elapsed.TotalSeconds < 15) Thread.Sleep(400);
                    p.Ok = titulo.ToLowerInvariant().Contains(resto.ToLowerInvariant());
                    p.Imagen = CapturarVentana("verificacion");
                    p.Descripcion = p.Ok ? "Se verificó que el título de la ventana es «" + titulo + "»." : "El título «" + titulo + "» no contiene «" + resto + "».";
                    break;
                }
                case "cerrar":
                    Ventanas.Traer(ventana); SendKeys.SendWait("^w"); Thread.Sleep(600);
                    p.Ok = true; p.Descripcion = "Se cerró la pestaña."; break;
                default:
                    p.Ok = false; p.Descripcion = "Instrucción desconocida: «" + cmd + "».";
                    break;
            }
        }

        /// <summary>SHA-256 de la imagen: permite comprobar después que la evidencia no cambió.</summary>
        string Huella(string imagen)
        {
            string ruta = Path.Combine(carpeta, imagen);
            if (imagen.Length == 0 || !File.Exists(ruta)) return "";
            using (var sha = System.Security.Cryptography.SHA256.Create())
            using (var f = File.OpenRead(ruta)) return BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
        }

        Consola ExigirConsola()
        {
            if (consola == null) throw new InvalidOperationException("antes hace falta la instrucción «consola»");
            return consola;
        }

        /// <summary>Carpeta para lo que no se entrega: capturas sin tapar y el texto completo de la consola.</summary>
        string Originales() { return Directory.CreateDirectory(Path.Combine(carpeta, "originales")).FullName; }

        /// <summary>«nombre | descripción» → nombre de archivo seguro y descripción.</summary>
        void NombreCaptura(string resto, out string nombre, out string descripcion)
        {
            Separar(resto, out nombre, out descripcion);
            foreach (char c in Path.GetInvalidFileNameChars()) nombre = nombre.Replace(c, '-');
            if (nombre.Length == 0) nombre = string.Format("{0:00}_captura", pasos.Count + 1);
        }

        void EscribirRegistro(string titulo, int fallo)
        {
            var md = new StringBuilder();
            md.AppendLine("# Registro del guion «" + titulo + "»");
            md.AppendLine();
            md.AppendLine("Fecha: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + " · Resultado: " +
                (fallo == 0 ? "**todos los pasos correctos** (" + pasos.Count + ")" : "**falló el paso " + fallo + "**"));
            md.AppendLine();
            var csv = new StringBuilder("paso;instruccion;resultado;descripcion;imagen;hora;sha256\r\n");
            foreach (var p in pasos)
            {
                md.AppendLine("**Paso " + p.N + ".** " + p.Descripcion + (p.Ok ? "" : " ❌"));
                md.AppendLine();
                if (p.Imagen.Length > 0) { md.AppendLine("![Paso " + p.N + "](" + p.Imagen + ")"); md.AppendLine(); }
                csv.AppendLine(string.Join(";", new[] { p.N.ToString(), "\"" + p.Instruccion.Replace("\"", "\"\"") + "\"", p.Ok ? "OK" : "FALLA",
                    "\"" + p.Descripcion.Replace("\"", "\"\"") + "\"", p.Imagen, p.Hora.ToString("yyyy-MM-dd HH:mm:ss"), Huella(p.Imagen) }));
            }
            File.WriteAllText(Path.Combine(carpeta, "registro.md"), md.ToString(), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(carpeta, "pasos.csv"), csv.ToString(), new UTF8Encoding(true));
        }
    }
}
