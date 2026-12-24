// Terminal real para evidencias: abre cmd o PowerShell en su propia ventana, teclea los comandos, espera a que
// terminen y captura la ventana con marcas numeradas y datos tapados. Las teclas se escriben en la entrada de ESA
// consola (WriteConsoleInput), nunca en la ventana que esté en primer plano: no pueden ir a parar a otro programa.
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

namespace KitInformes
{
    class Consola : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        struct COORD { public short X, Y; public COORD(int x, int y) { X = (short)x; Y = (short)y; } }
        [StructLayout(LayoutKind.Sequential)]
        struct SMALL_RECT { public short Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        struct INFO { public COORD Tamano, Cursor; public ushort Atributos; public SMALL_RECT Vista; public COORD Maximo; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct FUENTE
        {
            public uint Bytes, Indice; public COORD Tamano; public uint Familia, Peso;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Nombre;
        }
        [StructLayout(LayoutKind.Explicit, CharSet = CharSet.Unicode)]
        struct TECLA
        {
            [FieldOffset(0)] public ushort Tipo;
            [FieldOffset(4)] public int Abajo;
            [FieldOffset(8)] public ushort Repeticiones;
            [FieldOffset(10)] public ushort Virtual;
            [FieldOffset(12)] public ushort Fisica;
            [FieldOffset(14)] public char Letra;
            [FieldOffset(16)] public uint Estado;
        }

        [DllImport("kernel32.dll", SetLastError = true)] static extern bool AttachConsole(int pid);
        [DllImport("kernel32.dll")] static extern bool FreeConsole();
        [DllImport("kernel32.dll")] static extern IntPtr GetConsoleWindow();
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr CreateFileW(string nombre, uint acceso, uint compartir, IntPtr seguridad, uint modo, uint atributos, IntPtr plantilla);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")] static extern bool GetConsoleScreenBufferInfo(IntPtr h, out INFO i);
        [DllImport("kernel32.dll")] static extern bool SetConsoleScreenBufferSize(IntPtr h, COORD c);
        [DllImport("kernel32.dll")] static extern bool SetConsoleWindowInfo(IntPtr h, bool absoluto, ref SMALL_RECT r);
        [DllImport("kernel32.dll")] static extern COORD GetLargestConsoleWindowSize(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool SetCurrentConsoleFontEx(IntPtr h, bool max, ref FUENTE f);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool GetCurrentConsoleFontEx(IntPtr h, bool max, ref FUENTE f);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool WriteConsoleInputW(IntPtr h, ref TECLA t, uint n, out uint escritos);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern bool ReadConsoleOutputCharacterW(IntPtr h, [Out] char[] b, uint n, COORD c, out uint leidos);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref Point p);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetSystemMenu(IntPtr h, bool restaurar);
        [DllImport("user32.dll")] static extern bool DeleteMenu(IntPtr menu, uint elemento, uint modo);
        [DllImport("kernel32.dll")] static extern bool SetConsoleCtrlHandler(IntPtr rutina, bool agregar);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int c);
        [DllImport("kernel32.dll")] static extern IntPtr GetStdHandle(int cual);
        [DllImport("kernel32.dll")] static extern int GetFileType(IntPtr h);

        /// <summary>El intérprete volvió a pedir un comando: cmd, PowerShell o diskpart.</summary>
        const string PROMPT = @"^(PS )?[A-Za-z]:\\[^>]*>$|^DISKPART>$";
        const int COLUMNAS = 118, FILAS = 42, BUFER = 9000;
        static readonly IntPtr INVALIDO = new IntPtr(-1);

        readonly Process proceso;
        readonly TextWriter salidaPrevia = Console.Out;
        /// <summary>Lo que se escribe va a un archivo (1) o a otro programa (3): sigue sirviendo aunque se cambie de consola.</summary>
        readonly bool redirigida = GetFileType(GetStdHandle(-11)) % 2 == 1;
        IntPtr salida = INVALIDO, entrada = INVALIDO;
        int filas = FILAS;

        public IntPtr Ventana { get; private set; }
        public string Interprete { get; private set; }

        public Consola(string interprete)
        {
            Interprete = interprete;
            bool ps = interprete == "powershell";
            // UseShellExecute: el intérprete nace con una consola nueva, no hereda la de quien llamó a KitInformes
            proceso = Process.Start(new ProcessStartInfo(ps ? "powershell.exe" : "cmd.exe", ps ? "-NoProfile" : "")
            {
                UseShellExecute = true,
                WorkingDirectory = Elevacion.EsAdministrador ? Environment.SystemDirectory : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            });
            try { Conectar(); } catch { Dispose(); throw; }
        }

        void Conectar()
        {
            FreeConsole();
            var reloj = Stopwatch.StartNew();
            while (!AttachConsole(proceso.Id))
            {
                if (reloj.Elapsed.TotalSeconds > 10) throw new Win32Exception(Marshal.GetLastWin32Error(), "No se pudo conectar con la consola");
                Thread.Sleep(200);
            }
            salida = CreateFileW("CONOUT$", 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            entrada = CreateFileW("CONIN$", 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (salida == INVALIDO || entrada == INVALIDO) throw new InvalidOperationException("No se pudo abrir la consola.");
            Ventana = GetConsoleWindow();
            Thread.Sleep(500);
            if (!Nativo.IsWindowVisible(Ventana))
                throw new InvalidOperationException("La consola no tiene ventana propia: en Windows 11, elija «Host de consola de Windows» como terminal predeterminada.");
            // Al cerrar una consola, Windows termina todos los programas conectados a ella, incluido este: mientras dura
            // el guion se desactiva su botón de cerrar (y se ignora Ctrl+C) para que un clic accidental no lo interrumpa.
            DeleteMenu(GetSystemMenu(Ventana, false), 0xF060 /* SC_CLOSE */, 0);
            SetConsoleCtrlHandler(IntPtr.Zero, true);
            var f = new FUENTE { Bytes = (uint)Marshal.SizeOf(typeof(FUENTE)), Tamano = new COORD(0, 15), Familia = 54, Peso = 400, Nombre = "Consolas" };
            SetCurrentConsoleFontEx(salida, false, ref f);
            filas = Math.Min(FILAS, (int)GetLargestConsoleWindowSize(salida).Y);
            SetConsoleScreenBufferSize(salida, new COORD(COLUMNAS, BUFER));
            Desplazar(0);                                                    // la vista se estrecha…
            SetConsoleScreenBufferSize(salida, new COORD(COLUMNAS, BUFER));  // …y entonces el búfer también puede hacerlo
            EsperarPrompt(30);
        }

        INFO Info() { INFO i; GetConsoleScreenBufferInfo(salida, out i); return i; }

        /// <summary>Texto de la consola desde una fila hasta el cursor.</summary>
        public List<string> Lineas(int desde)
        {
            var lista = new List<string>();
            int fin = Info().Cursor.Y;
            var b = new char[COLUMNAS];
            for (int y = desde; y <= fin; y++)
            {
                uint n;
                ReadConsoleOutputCharacterW(salida, b, COLUMNAS, new COORD(0, y), out n);
                lista.Add(new string(b, 0, (int)n));
            }
            return lista;
        }

        void EsperarPrompt(int segundos)
        {
            var reloj = Stopwatch.StartNew();
            int quieto = 0;
            COORD previo = new COORD(-1, -1);
            while (reloj.Elapsed.TotalSeconds < segundos)
            {
                Thread.Sleep(400);
                if (proceso.HasExited) throw new InvalidOperationException("la consola se cerró");
                COORD c = Info().Cursor;
                quieto = c.X == previo.X && c.Y == previo.Y ? quieto + 1 : 0;
                previo = c;
                if (quieto < 2) continue;
                var ultima = Lineas(c.Y);
                if (ultima.Count > 0 && Regex.IsMatch(ultima[ultima.Count - 1].TrimEnd(), PROMPT)) return;
            }
            throw new TimeoutException("el comando no terminó en " + segundos + " s");
        }

        /// <summary>Teclea el comando letra por letra, pulsa Enter y espera a que el intérprete vuelva a pedir otro.</summary>
        public void Ejecutar(string comando, int segundos)
        {
            foreach (char c in comando + "\r")
            {
                for (int abajo = 1; abajo >= 0; abajo--)
                {
                    uint n;
                    var t = new TECLA { Tipo = 1, Abajo = abajo, Repeticiones = 1, Virtual = (ushort)(c == '\r' ? 13 : 0), Letra = c };
                    if (!WriteConsoleInputW(entrada, ref t, 1, out n)) throw new Win32Exception(Marshal.GetLastWin32Error());
                }
                Thread.Sleep(12);
            }
            EsperarPrompt(segundos);
        }

        void Desplazar(int fila)
        {
            if (IsZoomed(Ventana) || Nativo.IsIconic(Ventana)) { ShowWindow(Ventana, 9); Thread.Sleep(400); }
            fila = Math.Max(0, Math.Min(fila, BUFER - filas));
            var r = new SMALL_RECT { Left = 0, Top = (short)fila, Right = COLUMNAS - 1, Bottom = (short)(fila + filas - 1) };
            SetConsoleWindowInfo(salida, true, ref r);
            Thread.Sleep(400);
        }

        /// <summary>Desplaza la ventana hasta la primera línea que cumple el patrón (vacío = inicio), con «antes» líneas encima.</summary>
        public bool Mostrar(string patron, int antes)
        {
            if (patron.Length == 0) { Desplazar(0); return true; }
            int i = Lineas(0).FindIndex(x => Regex.IsMatch(x, patron));
            if (i < 0) return false;
            Desplazar(i - antes);
            return true;
        }

        /// <summary>
        /// Guarda la captura sin tocar en «original» y la anotada en «destino». Cada patrón de «marcar» recibe un número;
        /// si empieza por «1:» solo se marca la primera coincidencia. Con un grupo entre paréntesis se usa solo ese tramo.
        /// La anotada se recorta a las filas con texto (o a «maximoFilas»); la original conserva la ventana completa.
        /// Devuelve los patrones de marca que no aparecen en la vista.
        /// </summary>
        public List<string> Capturar(string destino, string original, IList<string> marcar, IList<string> tapar, int maximoFilas)
        {
            int visibles = maximoFilas > 0 ? Math.Min(maximoFilas, filas) : filas;
            var faltan = new List<string>();
            using (Bitmap bmp = Captura.VentanaCompleta(Ventana))
            {
                if (bmp == null) throw new InvalidOperationException("no se pudo capturar la consola");
                bmp.Save(original, ImageFormat.Png);
                var f = new FUENTE { Bytes = (uint)Marshal.SizeOf(typeof(FUENTE)) };
                GetCurrentConsoleFontEx(salida, false, ref f);
                int aw = f.Tamano.X, ah = f.Tamano.Y, top = Info().Vista.Top;
                Rectangle marco = Captura.MarcoVentana(Ventana);
                var o = new Point(0, 0);
                ClientToScreen(Ventana, ref o);
                int ox = o.X - marco.Left, oy = o.Y - marco.Top;
                List<string> l = Lineas(0);

                Func<string, List<Rectangle>> celdas = patron =>
                {
                    var r = new List<Rectangle>();
                    for (int y = top; y < Math.Min(top + visibles, l.Count); y++)
                        foreach (Match m in Regex.Matches(l[y], patron))
                        {
                            Group t = m.Groups.Count > 1 && m.Groups[1].Success ? m.Groups[1] : m;
                            if (t.Length > 0) r.Add(new Rectangle(ox + t.Index * aw, oy + (y - top) * ah, t.Length * aw, ah));
                        }
                    return r;
                };

                using (Graphics g = Graphics.FromImage(bmp))
                {
                    using (var gris = new SolidBrush(Color.FromArgb(96, 96, 96)))
                        foreach (string p in tapar)
                            foreach (Rectangle r in celdas(p)) g.FillRectangle(gris, r);
                    for (int n = 0; n < marcar.Count; n++)
                    {
                        bool una = marcar[n].StartsWith("1:");
                        List<Rectangle> c = celdas(una ? marcar[n].Substring(2) : marcar[n]);
                        if (c.Count == 0) { faltan.Add(marcar[n]); continue; }
                        if (una) c = c.GetRange(0, 1);
                        // Las coincidencias en líneas seguidas comparten un solo recuadro
                        var grupos = new List<Rectangle>();
                        foreach (Rectangle r in c)
                        {
                            int u = grupos.Count - 1;
                            if (u >= 0 && r.Top <= grupos[u].Bottom) grupos[u] = Rectangle.Union(grupos[u], r);
                            else grupos.Add(r);
                        }
                        foreach (Rectangle r in grupos)
                        {
                            // El número va después del texto de esas líneas, para no tapar nada
                            int libre = r.Right;
                            for (int y = r.Top; y < r.Bottom; y += ah) libre = Math.Max(libre, ox + l[top + (y - oy) / ah].TrimEnd().Length * aw);
                            int cx = libre + 10, cy = r.Y - 2;
                            if (cx + 40 > bmp.Width)
                            {
                                // Sin espacio a la derecha: en la fila de arriba o de abajo, si ese tramo está vacío
                                cx = Math.Min(r.Right, bmp.Width - 25) - 22;
                                int columna = (cx - ox) / aw, fila = top + (r.Y - oy) / ah, alto = r.Height / ah;
                                Func<int, bool> vacia = y => y >= top && (y >= l.Count || l[y].TrimEnd().Length <= columna);
                                cy = vacia(fila - 1) ? r.Y - 22 : vacia(fila + alto) ? r.Bottom + 3 : r.Y - 2;
                            }
                            Marcas.Dibujar(g, Rectangle.Inflate(r, 4, 2), n + 1, cx, cy);
                        }
                    }
                }
                int ultima = top, ancho = 0;
                for (int y = top; y < Math.Min(top + visibles, l.Count); y++)
                {
                    int largo = l[y].TrimEnd().Length;
                    if (largo > 0) ultima = y;
                    ancho = Math.Max(ancho, largo);
                }
                var util = new Rectangle(0, 0, Math.Min(bmp.Width, Math.Max(560, ox + ancho * aw + 45)), Math.Min(bmp.Height, oy + (ultima - top + 1) * ah + 8));
                using (Bitmap recorte = bmp.Clone(util, bmp.PixelFormat)) recorte.Save(destino, ImageFormat.Png);
            }
            return faltan;
        }

        public void Dispose()
        {
            foreach (IntPtr h in new[] { salida, entrada }) if (h != INVALIDO) CloseHandle(h);
            salida = entrada = INVALIDO;
            SetConsoleCtrlHandler(IntPtr.Zero, false);
            FreeConsole();
            if (!proceso.HasExited)
                using (var p = Process.Start(new ProcessStartInfo("taskkill.exe", "/T /F /PID " + proceso.Id) { UseShellExecute = false, CreateNoWindow = true }))
                    p.WaitForExit(10000);
            proceso.Dispose();
            // Se vuelve a la terminal desde la que se llamó, si la hay. Su salida se abre de nuevo: la de antes dejó de valer al
            // soltar esa consola, y escribir en ella cerraba el programa con error después de haber guardado todo bien.
            bool hay = AttachConsole(-1);
            IntPtr h2 = !redirigida && hay ? CreateFileW("CONOUT$", 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero) : INVALIDO;
            Console.SetOut(redirigida ? salidaPrevia : h2 == INVALIDO ? TextWriter.Null
                : new StreamWriter(new FileStream(new SafeFileHandle(h2, true), FileAccess.Write), new UTF8Encoding(false)) { AutoFlush = true });
        }
    }

    /// <summary>Recuadro rojo con su número, igual en consolas y en ventanas.</summary>
    static class Marcas
    {
        static readonly Color ROJO = Color.FromArgb(230, 30, 30);

        public static void Dibujar(Graphics g, Rectangle r, int numero, int xNumero, int yNumero)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            using (var p = new Pen(ROJO, 2)) g.DrawRectangle(p, Math.Max(1, r.X), r.Y, r.Width, r.Height);
            using (var b = new SolidBrush(ROJO)) g.FillEllipse(b, xNumero, yNumero, 19, 19);
            using (var f = new Font("Arial", 14, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var s = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(numero.ToString(), f, Brushes.White, new RectangleF(xNumero - 4, yNumero + 1, 28, 19), s);
        }
    }

    /// <summary>Ejecución como administrador: Windows muestra su aviso (UAC) y el usuario decide.</summary>
    static class Elevacion
    {
        public static bool EsAdministrador
        {
            get
            {
                using (var id = WindowsIdentity.GetCurrent())
                    return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
        }

        /// <summary>Entrecomilla un argumento con las reglas de Windows (las comillas y barras internas se conservan).</summary>
        static string Entrecomillar(string a)
        {
            a = Regex.Replace(a, @"(\\*)""", "$1$1\\\"");
            return "\"" + Regex.Replace(a, @"(\\+)$", "$1$1") + "\"";
        }

        /// <summary>Vuelve a abrir KitInformes elevado con los mismos argumentos; devuelve su código de salida o -1 si se rechazó el aviso.</summary>
        public static int Relanzar(List<string> args)
        {
            try
            {
                var i = new ProcessStartInfo(Application.ExecutablePath, string.Join(" ", args.ConvertAll(Entrecomillar).ToArray())) { UseShellExecute = true, Verb = "runas" };
                using (var p = Process.Start(i)) { p.WaitForExit(); return p.ExitCode; }
            }
            catch (Win32Exception ex) { if (ex.NativeErrorCode == 1223) return -1; throw; }
        }
    }
}
