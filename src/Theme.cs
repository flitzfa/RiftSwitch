using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace RiftSwitch
{
    /// <summary>
    /// Motor de animaciones Binary Telemetry sincronizado con VSync (DwmFlush) a 60+ FPS reales:
    /// señales continuas a 60 FPS y snaps secos (80-140 ms, sin rebotes) en controles de UI.
    /// </summary>
    internal static class Motion
    {
        [DllImport("dwmapi.dll")] static extern int DwmFlush();

        static readonly List<Func<float, bool>> active = new List<Func<float, bool>>();
        static readonly List<Control> dirtyControls = new List<Control>();
        static readonly ManualResetEventSlim wake = new ManualResetEventSlim(false);
        static SynchronizationContext ui;
        static Thread vsyncThread;
        static volatile bool running;
        static int pendingDispatch;
        static long lastTicks;
        static readonly double ticksToMs = 1000.0 / Stopwatch.Frequency;

        internal const int Duration = 120;
        internal static bool SuspendUpdate;
        internal static bool Enabled { get { try { return SystemInformation.UIEffectsEnabled; } catch { return true; } } }

        internal static void Attach(SynchronizationContext context)
        {
            if (context != null) ui = context;
        }

        internal static float Ease(float t)
        {
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;
            // Curva seca y precisa tipo cubic-bezier(0.2, 0.8, 0.2, 1).
            float inv = 1f - t;
            return 1f - inv * inv * inv;
        }

        internal static Color Mix(Color a, Color b, float t)
        {
            t = Math.Max(0f, Math.Min(1f, t));
            return Color.FromArgb((int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }
        internal static Color Alpha(Color c, float a) { return Color.FromArgb(Math.Max(0, Math.Min(255, (int)(255 * a))), c); }
        internal static float Lerp(float a, float b, float t) { return a + (b - a) * t; }

        /// <summary>Integrador críticamente amortiguado (snappy, sin rebotes infantiles).</summary>
        internal static bool SpringStep(ref float value, ref float velocity, float target, float dtMs, float stiffness, float damping, float epsilon)
        {
            if (!Enabled || dtMs >= 1000f) { value = target; velocity = 0f; return false; }
            float remaining = Math.Min(dtMs, 40f) / 1000f;
            const float maxStep = 0.008f;
            while (remaining > 0f)
            {
                float step = remaining > maxStep ? maxStep : remaining;
                remaining -= step;
                float force = (target - value) * stiffness - velocity * damping;
                velocity += force * step;
                value += velocity * step;
            }
            if (Math.Abs(target - value) < epsilon && Math.Abs(velocity) < epsilon * 14f)
            {
                value = target; velocity = 0f;
                return false;
            }
            return true;
        }

        /// <summary>Snap rápido de instrumento (~90 ms, amortiguación crítica).</summary>
        internal static bool Snap(ref float value, ref float velocity, float target, float dtMs)
        { return SpringStep(ref value, ref velocity, target, dtMs, 680f, 52f, 0.002f); }

        /// <summary>Desplazamiento preciso de coordenadas en píxeles (~130 ms, sin rebote).</summary>
        internal static bool SpatialPx(ref float value, ref float velocity, float target, float dtMs)
        { return SpringStep(ref value, ref velocity, target, dtMs, 460f, 43f, 0.2f); }

        /// <summary>Transición suave para entradas de paneles y medidores (~180 ms).</summary>
        internal static bool Gentle(ref float value, ref float velocity, float target, float dtMs)
        { return SpringStep(ref value, ref velocity, target, dtMs, 300f, 35f, 0.002f); }

        internal static float Toward(float value, float target, float elapsedMs, float durationMs)
        {
            float step = durationMs <= 0 ? 1f : elapsedMs / durationMs;
            return value < target ? Math.Min(target, value + step) : Math.Max(target, value - step);
        }
        internal static float Glide(float value, float target, float elapsedMs, float halfLifeMs)
        {
            float k = (float)Math.Pow(0.5, elapsedMs / halfLifeMs);
            float next = target + (value - target) * k;
            return Math.Abs(next - target) < 0.2f ? target : next;
        }

        static void EnsureThread()
        {
            if (vsyncThread != null) return;
            vsyncThread = new Thread(VsyncLoop) { IsBackground = true, Name = "RiftSwitch-VSync" };
            vsyncThread.Start();
        }

        static void VsyncLoop()
        {
            while (true)
            {
                wake.Wait();
                if (!running) { wake.Reset(); continue; }
                bool flushed = false;
                try { flushed = DwmFlush() == 0; } catch { flushed = false; }
                if (!flushed) Thread.Sleep(16);
                if (!running) continue;
                var ctx = ui;
                if (ctx == null) continue;
                if (Interlocked.Exchange(ref pendingDispatch, 1) == 0)
                {
                    try { ctx.Post(DispatchTick, null); }
                    catch { Interlocked.Exchange(ref pendingDispatch, 0); }
                }
            }
        }

        static void DispatchTick(object state)
        {
            Interlocked.Exchange(ref pendingDispatch, 0);
            Tick();
        }

        internal static void Run(Func<float, bool> step)
        {
            if (!Enabled) { step(100000f); return; }
            if (ui == null) ui = SynchronizationContext.Current;
            if (active.Contains(step)) return;
            active.Add(step);
            if (!running)
            {
                lastTicks = Stopwatch.GetTimestamp();
                running = true;
                EnsureThread();
                wake.Set();
            }
        }

        internal static void Invalidate(Control c)
        {
            if (c != null && !c.IsDisposed && c.Visible && c.IsHandleCreated && !dirtyControls.Contains(c))
                dirtyControls.Add(c);
        }

        static void Tick()
        {
            if (active.Count == 0) { running = false; wake.Reset(); return; }
            long now = Stopwatch.GetTimestamp();
            float dt = (float)((now - lastTicks) * ticksToMs);
            lastTicks = now;
            if (dt < 0.5f) dt = 0.5f;
            if (dt > 33.3f) dt = 33.3f;
            dirtyControls.Clear();
            for (int i = active.Count - 1; i >= 0; i--)
            {
                var step = active[i];
                bool keep;
                try { keep = step(dt); } catch { keep = false; }
                if (!keep) active.RemoveAt(i);
            }
            bool allowUpdate = !SuspendUpdate && (Control.MouseButtons & MouseButtons.Right) == 0;
            for (int i = 0; i < dirtyControls.Count; i++)
            {
                var c = dirtyControls[i];
                if (!c.IsDisposed && c.Visible && c.IsHandleCreated)
                {
                    c.Invalidate();
                    if (allowUpdate) c.Update();
                }
            }
            dirtyControls.Clear();
            if (active.Count == 0) { running = false; wake.Reset(); }
        }

        internal static void Play(int durationMs, Action<float> frame)
        {
            float t = 0;
            Run(delegate(float dt)
            {
                t = Math.Min(1f, t + dt / durationMs);
                frame(Ease(t));
                return t < 1f;
            });
        }
    }

    /// <summary>Caché de sprites pre-escalados en Format32bppPArgb para blits sub-milisegundo a 60+ FPS.</summary>
    internal static class SpriteCache
    {
        static readonly Dictionary<string, Bitmap> cache = new Dictionary<string, Bitmap>();

        internal static Bitmap Get(Image source, int width, int height, bool circle)
        {
            if (source == null || width <= 0 || height <= 0) return null;
            string key = source.GetHashCode() + "|" + width + "x" + height + "|" + (circle ? "C" : "S");
            Bitmap cached;
            if (cache.TryGetValue(key, out cached)) return cached;
            if (cache.Count > 220)
            {
                foreach (var bmp in cache.Values) bmp.Dispose();
                cache.Clear();
            }
            var result = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(result))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                var rect = new RectangleF(0, 0, width, height);
                if (circle)
                {
                    using (var path = new GraphicsPath())
                    {
                        path.AddEllipse(rect);
                        g.SetClip(path);
                        g.DrawImage(source, rect);
                    }
                }
                else
                {
                    g.DrawImage(source, rect);
                }
            }
            cache[key] = result;
            return result;
        }
    }

    /// <summary>Tipografías embebidas Binary Telemetry (SIL OFL): Silkscreen (HUD pixel) y JetBrains Mono (tabular).</summary>
    internal static class AppFonts
    {
        [DllImport("gdi32.dll")] static extern IntPtr AddFontMemResourceEx(IntPtr data, uint length, IntPtr reserved, ref uint fonts);
        static readonly PrivateFontCollection collection = new PrivateFontCollection();
        static readonly Dictionary<string, FontFamily> families = new Dictionary<string, FontFamily>(StringComparer.OrdinalIgnoreCase);
        static bool loaded;
        static void Load()
        {
            if (loaded) return;
            loaded = true;
            var assembly = typeof(AppFonts).Assembly;
            foreach (string name in assembly.GetManifestResourceNames())
            {
                if (!name.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    byte[] data;
                    using (var s = assembly.GetManifestResourceStream(name))
                    using (var ms = new MemoryStream()) { s.CopyTo(ms); data = ms.ToArray(); }
                    IntPtr memory = Marshal.AllocCoTaskMem(data.Length);
                    Marshal.Copy(data, 0, memory, data.Length);
                    collection.AddMemoryFont(memory, data.Length);
                    try { uint count = 0; AddFontMemResourceEx(memory, (uint)data.Length, IntPtr.Zero, ref count); } catch { }
                }
                catch (Exception ex) { Log.Write("No se pudo cargar la fuente " + name + ": " + ex.Message); }
            }
            foreach (var f in collection.Families) families[f.Name] = f;
        }
        static readonly bool mono = Type.GetType("Mono.Runtime") != null;
        internal static Font Get(string family, float size, FontStyle style, string fallback, FontStyle fallbackStyle)
        {
            if (mono)
            {
                try { using (var installed = new FontFamily(family)) return new Font(installed, size, style, GraphicsUnit.Point); }
                catch { return new Font(fallback, size, fallbackStyle); }
            }
            Load();
            FontFamily f;
            if (families.TryGetValue(family, out f))
            {
                try
                {
                    FontStyle chosen = f.IsStyleAvailable(style) ? style : FontStyle.Regular;
                    return new Font(f, size, chosen, GraphicsUnit.Point);
                }
                catch { }
            }
            return new Font(fallback, size, fallbackStyle);
        }
    }

    /// <summary>
    /// Sistema de diseño Binary Telemetry: 90% vacío obsidiana (#000000), 10% señal espectral,
    /// geometría afilada de 0px, bordes hairline de 1px, ticks de regla y medidores LED segmentados.
    /// </summary>
    internal static class Look
    {
        // Superficies obsidiana
        internal static readonly Color
            Bg = ColorTranslator.FromHtml("#000000"),            // surface.void
            Band = ColorTranslator.FromHtml("#0A0A0C"),          // surface.panel
            SurfaceLow = ColorTranslator.FromHtml("#0A0A0C"),    // surface.panel
            Surface = ColorTranslator.FromHtml("#101014"),       // surface.card
            SurfaceControl = ColorTranslator.FromHtml("#18181E"),// surface.control
            SurfaceHover = ColorTranslator.FromHtml("#24242C"),  // surface.controlHover
            SurfaceSelected = ColorTranslator.FromHtml("#14141A"),
            Field = ColorTranslator.FromHtml("#0A0A0C"),
            // Bordes técnicos y retículas
            Line = ColorTranslator.FromHtml("#24242A"),          // border.hairline
            Tick = ColorTranslator.FromHtml("#484852"),          // border.tick
            BorderStrong = ColorTranslator.FromHtml("#70707C"),  // border.strong
            BorderActive = ColorTranslator.FromHtml("#F0F0F4"),  // border.active
            // Tinta tipográfica
            Ink = ColorTranslator.FromHtml("#F4F4F6"),           // text.primary
            Muted = ColorTranslator.FromHtml("#9A9AA6"),         // text.secondary
            Faint = ColorTranslator.FromHtml("#5C5C68"),         // text.muted
            Disabled = ColorTranslator.FromHtml("#34343C"),      // text.disabled
            // Paleta espectral (SOLO para señales, LEDs, ondas y estados activos)
            Cyan = ColorTranslator.FromHtml("#00CCF0"),
            Green = ColorTranslator.FromHtml("#00E040"),
            Yellow = ColorTranslator.FromHtml("#F0D800"),
            Orange = ColorTranslator.FromHtml("#F08000"),
            Red = ColorTranslator.FromHtml("#F03020"),
            Cobalt = ColorTranslator.FromHtml("#2850F0"),
            Violet = ColorTranslator.FromHtml("#9030F0"),
            Magenta = ColorTranslator.FromHtml("#F038B0");

        internal static Color TierColor(string tier) { return LeagueText.Color(tier, true); }

        // Tipografías HUD: Silkscreen (títulos pixel) + JetBrains Mono (interfaz, datos y contadores tabulares).
        internal static Font Display(float size) { return AppFonts.Get("Silkscreen", size, FontStyle.Bold, "Consolas", FontStyle.Bold); }
        internal static Font Pixel(float size) { return AppFonts.Get("Silkscreen", size, FontStyle.Regular, "Consolas", FontStyle.Regular); }
        internal static Font Strong(float size) { return AppFonts.Get("JetBrains Mono", size, FontStyle.Bold, "Consolas", FontStyle.Bold); }
        internal static Font Medium(float size) { return AppFonts.Get("JetBrains Mono Medium", size, FontStyle.Regular, "Consolas", FontStyle.Regular); }
        internal static Font Text(float size) { return AppFonts.Get("JetBrains Mono", size, FontStyle.Regular, "Consolas", FontStyle.Regular); }
        internal static Font Mono(float size) { return AppFonts.Get("JetBrains Mono", size, FontStyle.Regular, "Consolas", FontStyle.Regular); }
        internal static Font MonoBold(float size) { return AppFonts.Get("JetBrains Mono", size, FontStyle.Bold, "Consolas", FontStyle.Bold); }
        internal static readonly Font Body = Text(9.5f);
        internal static readonly Font Small = Text(8.5f);
        internal static readonly Font Data = Mono(8.25f);

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        static int ColorRef(Color c) { return c.R | (c.G << 8) | (c.B << 16); }

        /// <summary>Barra de título obsidiana (#000000), borde hairline y esquinas rectas (0px) en Windows 11.</summary>
        internal static void TitleBar(Form f)
        {
            if (f == null || !f.IsHandleCreated) return;
            try
            {
                int dark = 1; DwmSetWindowAttribute(f.Handle, 20, ref dark, 4);
                int caption = ColorRef(Bg); DwmSetWindowAttribute(f.Handle, 35, ref caption, 4);
                int text = ColorRef(Ink); DwmSetWindowAttribute(f.Handle, 36, ref text, 4);
                int border = ColorRef(Line); DwmSetWindowAttribute(f.Handle, 34, ref border, 4);
                int sharp = 1; DwmSetWindowAttribute(f.Handle, 33, ref sharp, 4); // DWMWCP_DONOTROUND
            }
            catch { }
        }

        internal static void Form(Form f, string title, int width, int height)
        {
            f.Text = title; f.Font = Body; f.BackColor = Bg; f.ForeColor = Ink;
            f.AutoScaleDimensions = new SizeF(96, 96); f.AutoScaleMode = AutoScaleMode.Dpi;
            f.ClientSize = new Size(width, height); f.StartPosition = FormStartPosition.CenterParent;
            f.MinimumSize = f.Size; f.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            f.HandleCreated += delegate { Motion.Attach(SynchronizationContext.Current); TitleBar(f); };
            f.Load += delegate { Theme(f); };
        }

        internal static void Theme(Control root)
        {
            foreach (Control c in root.Controls)
            {
                if (c is ExpressiveInput) ((ExpressiveInput)c).RefreshTheme();
                else if (c is TextBox)
                {
                    c.BackColor = Field; c.ForeColor = Ink;
                    if (c.Font == Body || c.Font == root.Font) c.Font = Text(9.5f);
                }
                else if (c is ComboBox) Combo((ComboBox)c);
                Theme(c);
            }
        }

        internal static void Combo(ComboBox cb)
        {
            cb.FlatStyle = FlatStyle.Flat; cb.BackColor = SurfaceControl; cb.ForeColor = Ink;
            if (cb.DrawMode != DrawMode.Normal) return;
            cb.DrawMode = DrawMode.OwnerDrawFixed;
            using (var g = cb.CreateGraphics()) cb.ItemHeight = (int)(28 * g.DpiY / 96f);
            cb.DrawItem += delegate(object sender, DrawItemEventArgs e)
            {
                if (e.Index < 0) return;
                bool edit = (e.State & DrawItemState.ComboBoxEdit) != 0, hot = (e.State & DrawItemState.Selected) != 0 && !edit;
                using (var b = new SolidBrush(hot ? SurfaceHover : SurfaceControl)) e.Graphics.FillRectangle(b, e.Bounds);
                if (hot) using (var b = new SolidBrush(Cyan)) e.Graphics.FillRectangle(b, e.Bounds.X, e.Bounds.Y, 2, e.Bounds.Height);
                object item = cb.Items[e.Index];
                TextRenderer.DrawText(e.Graphics, Convert.ToString(item).ToUpperInvariant(), cb.Font, new Rectangle(e.Bounds.X + 10, e.Bounds.Y, e.Bounds.Width - 14, e.Bounds.Height), hot ? Cyan : Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            };
        }

        /// <summary>Marcas de regla de instrumento (4px menores cada 8px, 8px mayores cada 32px).</summary>
        internal static void DrawRulerTicks(Graphics g, float x1, float x2, float y, bool upward, float s)
        {
            float step = 8f * s;
            int idx = 0;
            using (var minor = new Pen(Line, 1f))
            using (var major = new Pen(Tick, 1f))
            {
                for (float x = x1; x <= x2; x += step, idx++)
                {
                    bool isMajor = (idx % 4) == 0;
                    float len = (isMajor ? 7f : 3.5f) * s;
                    float y2 = upward ? y - len : y + len;
                    g.DrawLine(isMajor ? major : minor, x, y, x, y2);
                }
            }
        }

        /// <summary>Guía punteada técnica (2px trazo, 4px espacio).</summary>
        internal static void DrawDashedLine(Graphics g, float x1, float y1, float x2, float y2, Color color, float s)
        {
            using (var p = new Pen(color, 1f * s) { DashPattern = new[] { 2f, 4f } })
                g.DrawLine(p, x1, y1, x2, y2);
        }

        /// <summary>Corchetes de precisión en las 4 esquinas de un módulo activo/seleccionado.</summary>
        internal static void DrawCornerBrackets(Graphics g, RectangleF r, float len, Color color, float s)
        {
            using (var p = new Pen(color, 1.5f * s))
            {
                g.DrawLine(p, r.X, r.Y, r.X + len, r.Y); g.DrawLine(p, r.X, r.Y, r.X, r.Y + len);
                g.DrawLine(p, r.Right - len, r.Y, r.Right, r.Y); g.DrawLine(p, r.Right, r.Y, r.Right, r.Y + len);
                g.DrawLine(p, r.X, r.Bottom, r.X + len, r.Bottom); g.DrawLine(p, r.X, r.Bottom - len, r.X, r.Bottom);
                g.DrawLine(p, r.Right - len, r.Bottom, r.Right, r.Bottom); g.DrawLine(p, r.Right, r.Bottom - len, r.Right, r.Bottom);
            }
        }

        /// <summary>Retícula circular científica con 4 marcas cardinales (uso exclusivo para nodos/avatares activos).</summary>
        internal static void DrawReticle(Graphics g, RectangleF circle, Color color, float s)
        {
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new Pen(color, 1.2f * s))
            {
                g.DrawEllipse(p, circle);
                float cx = circle.X + circle.Width / 2f, cy = circle.Y + circle.Height / 2f;
                float t = 4f * s;
                g.DrawLine(p, cx, circle.Y - t, cx, circle.Y + 1f);
                g.DrawLine(p, cx, circle.Bottom - 1f, cx, circle.Bottom + t);
                g.DrawLine(p, circle.X - t, cy, circle.X + 1f, cy);
                g.DrawLine(p, circle.Right - 1f, cy, circle.Right + t, cy);
            }
            g.SmoothingMode = old;
        }

        /// <summary>
        /// Medidor LED segmentado discreto (Binary Telemetry): bloques rectangulares de 0px.
        /// En modo espectral recorre verde -> amarillo -> naranja -> rojo; en modo canal usa un color + pico blanco.
        /// </summary>
        internal static void DrawLedMeter(Graphics g, RectangleF track, float fraction, bool spectralRamp, Color singleColor, float s)
        {
            fraction = Math.Max(0f, Math.Min(1f, fraction));
            float segW = Math.Max(3f, (float)Math.Round(4f * s));
            float gap = Math.Max(1.5f, (float)Math.Round(2f * s));
            float pitch = segW + gap;
            int total = Math.Max(1, (int)((track.Width + gap) / pitch));
            int lit = (int)Math.Round(total * fraction);
            if (fraction > 0.01f && lit == 0) lit = 1;

            using (var offBrush = new SolidBrush(SurfaceControl))
            using (var bGreen = new SolidBrush(Green))
            using (var bYellow = new SolidBrush(Yellow))
            using (var bOrange = new SolidBrush(Orange))
            using (var bRed = new SolidBrush(Red))
            using (var bSingle = new SolidBrush(singleColor))
            using (var bPeak = new SolidBrush(Ink))
            {
                for (int i = 0; i < total; i++)
                {
                    float x = track.X + i * pitch;
                    if (x + segW > track.Right + 0.5f) break;
                    Brush brush;
                    if (i >= lit) brush = offBrush;
                    else if (!spectralRamp) brush = (i == lit - 1 && lit > 1) ? bPeak : bSingle;
                    else
                    {
                        float pos = (float)(i + 1) / total;
                        brush = pos <= 0.55f ? bGreen : pos <= 0.78f ? bYellow : pos <= 0.92f ? bOrange : bRed;
                    }
                    g.FillRectangle(brush, x, track.Y, segW, track.Height);
                }
            }
        }

        /// <summary>Onda espectral multicapa a 60 FPS sobre negro puro para el estado de cambio en curso.</summary>
        internal static void DrawSpectralWave(Graphics g, RectangleF track, float phase, float s)
        {
            using (var bg = new SolidBrush(Bg)) g.FillRectangle(bg, track);
            using (var border = new Pen(Line, 1f)) g.DrawRectangle(border, track.X, track.Y, track.Width, track.Height);
            float cy = track.Y + track.Height / 2f;
            DrawDashedLine(g, track.X + 2, cy, track.Right - 2, cy, Tick, 1f);

            int samples = Math.Max(16, (int)(track.Width / (3f * s)));
            var pts1 = new PointF[samples + 1];
            var pts2 = new PointF[samples + 1];
            float amp = track.Height * 0.36f;
            for (int i = 0; i <= samples; i++)
            {
                float u = (float)i / samples;
                float x = track.X + 2 + (track.Width - 4) * u;
                float env = (float)Math.Sin(u * Math.PI);
                double a1 = (u * 5.0 - phase * 4.0) * Math.PI * 2.0;
                double a2 = (u * 3.0 + phase * 3.0) * Math.PI * 2.0;
                pts1[i] = new PointF(x, cy + (float)(Math.Sin(a1) * amp * env));
                pts2[i] = new PointF(x, cy + (float)(Math.Cos(a2) * amp * 0.65f * env));
            }
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p2 = new Pen(Cobalt, 1.3f * s)) g.DrawLines(p2, pts2);
            using (var p1 = new Pen(Cyan, 1.6f * s)) g.DrawLines(p1, pts1);
            // Marcador de fase espectral en magenta.
            float mx = track.X + 2 + (track.Width - 4) * phase;
            using (var pm = new Pen(Magenta, 1.2f * s)) g.DrawLine(pm, mx, track.Y + 1, mx, track.Bottom - 1);
            g.SmoothingMode = old;
        }

        /// <summary>Íconos geométricos nítidos de 1.5px para botones HUD.</summary>
        internal static void DrawIcon(Graphics g, string name, RectangleF r, Color color, float s)
        {
            if (String.IsNullOrEmpty(name)) return;
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
            float u = Math.Min(r.Width, r.Height) / 2f;
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(color, 1.5f * s) { StartCap = LineCap.Square, EndCap = LineCap.Square, LineJoin = LineJoin.Miter })
            using (var brush = new SolidBrush(color))
            {
                switch (name)
                {
                    case "play":
                        var tri = new[] { new PointF(cx - u * 0.42f, cy - u * 0.58f), new PointF(cx + u * 0.62f, cy), new PointF(cx - u * 0.42f, cy + u * 0.58f) };
                        g.FillPolygon(brush, tri);
                        break;
                    case "stop":
                        g.FillRectangle(brush, cx - u * 0.48f, cy - u * 0.48f, u * 0.96f, u * 0.96f);
                        break;
                    case "power":
                        g.DrawArc(pen, cx - u * 0.60f, cy - u * 0.52f, u * 1.20f, u * 1.20f, -50, 280);
                        g.DrawLine(pen, cx, cy - u * 0.78f, cx, cy - u * 0.10f);
                        break;
                    case "plus":
                        g.DrawLine(pen, cx - u * 0.6f, cy, cx + u * 0.6f, cy);
                        g.DrawLine(pen, cx, cy - u * 0.6f, cx, cy + u * 0.6f);
                        break;
                    case "settings":
                        // Sliders de instrumento (3 líneas horizontales con perillas cuadradas).
                        float yTop = cy - u * 0.50f, yMid = cy, yBot = cy + u * 0.50f;
                        g.DrawLine(pen, cx - u * 0.68f, yTop, cx + u * 0.68f, yTop);
                        g.DrawLine(pen, cx - u * 0.68f, yMid, cx + u * 0.68f, yMid);
                        g.DrawLine(pen, cx - u * 0.68f, yBot, cx + u * 0.68f, yBot);
                        float kd = Math.Max(3f, 3.4f * s);
                        g.FillRectangle(brush, cx - u * 0.28f - kd / 2f, yTop - kd / 2f, kd, kd);
                        g.FillRectangle(brush, cx + u * 0.28f - kd / 2f, yMid - kd / 2f, kd, kd);
                        g.FillRectangle(brush, cx - u * 0.12f - kd / 2f, yBot - kd / 2f, kd, kd);
                        break;
                    case "help":
                        g.DrawRectangle(pen, cx - u * 0.68f, cy - u * 0.68f, u * 1.36f, u * 1.36f);
                        g.DrawArc(pen, cx - u * 0.25f, cy - u * 0.38f, u * 0.50f, u * 0.42f, 195, 235);
                        g.FillRectangle(brush, cx - 1f * s, cy + u * 0.26f, 2f * s, 2f * s);
                        break;
                    case "check":
                        g.DrawLines(pen, new[] { new PointF(cx - u * 0.55f, cy + u * 0.02f), new PointF(cx - u * 0.14f, cy + u * 0.44f), new PointF(cx + u * 0.62f, cy - u * 0.44f) });
                        break;
                    case "accounts":
                        g.DrawRectangle(pen, cx - u * 0.65f, cy - u * 0.55f, u * 1.30f, u * 0.34f);
                        g.DrawRectangle(pen, cx - u * 0.65f, cy + u * 0.12f, u * 1.30f, u * 0.34f);
                        break;
                    case "stats":
                        g.DrawLine(pen, cx - u * 0.52f, cy + u * 0.55f, cx - u * 0.52f, cy + u * 0.05f);
                        g.DrawLine(pen, cx, cy + u * 0.55f, cx, cy - u * 0.55f);
                        g.DrawLine(pen, cx + u * 0.52f, cy + u * 0.55f, cx + u * 0.52f, cy - u * 0.20f);
                        break;
                    case "external":
                        g.DrawLine(pen, cx - u * 0.45f, cy + u * 0.45f, cx + u * 0.52f, cy - u * 0.52f);
                        g.DrawLines(pen, new[] { new PointF(cx - u * 0.02f, cy - u * 0.52f), new PointF(cx + u * 0.52f, cy - u * 0.52f), new PointF(cx + u * 0.52f, cy + u * 0.02f) });
                        break;
                    case "edit":
                        g.DrawLine(pen, cx - u * 0.52f, cy + u * 0.52f, cx + u * 0.46f, cy - u * 0.46f);
                        g.DrawLine(pen, cx - u * 0.52f, cy + u * 0.52f, cx - u * 0.18f, cy + u * 0.52f);
                        break;
                    case "shortcut":
                        g.DrawLine(pen, cx - u * 0.52f, cy + u * 0.35f, cx - u * 0.52f, cy - u * 0.12f);
                        g.DrawLine(pen, cx - u * 0.52f, cy - u * 0.12f, cx + u * 0.52f, cy - u * 0.12f);
                        g.DrawLines(pen, new[] { new PointF(cx + u * 0.16f, cy - u * 0.45f), new PointF(cx + u * 0.55f, cy - u * 0.12f), new PointF(cx + u * 0.16f, cy + u * 0.20f) });
                        break;
                }
            }
            g.SmoothingMode = old;
        }

        internal static Button Button(string text, EventHandler action, bool primary)
        { return Button(text, action, primary ? FlatButton.Kind.Primary : FlatButton.Kind.Secondary); }
        internal static Button Button(string text, EventHandler action, FlatButton.Kind kind)
        {
            var b = new FlatButton(kind) { Text = text };
            if (action != null) b.Click += action;
            return b;
        }
        internal static Label Label(string text, bool muted)
        { return new Label { Text = text, AutoSize = true, ForeColor = muted ? Muted : Ink, Font = muted ? Small : Body, Margin = new Padding(0, 4, 0, 6) }; }
        internal static Label Heading(string text, float size)
        { return new Label { Text = (text ?? "").ToUpperInvariant(), AutoSize = true, ForeColor = Ink, Font = Display(Math.Min(15f, size * 0.85f)), Margin = new Padding(0, 0, 0, 10) }; }
        internal static Label FieldLabel(string text)
        { return new Label { Text = (text ?? "").ToUpperInvariant(), AutoSize = true, ForeColor = Muted, Font = MonoBold(8f), Margin = new Padding(0, 12, 0, 5) }; }
        internal static FlowLayoutPanel Row()
        { return new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Margin = new Padding(0, 8, 0, 0), Padding = Padding.Empty }; }
        internal static TableLayoutPanel Stack(Control parent, int padding)
        {
            var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(padding, padding - 4, padding, padding), AutoScroll = true, BackColor = parent.BackColor };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); parent.Controls.Add(t); return t;
        }
        internal static void Add(TableLayoutPanel table, Control control)
        {
            int row = table.RowCount++; table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            control.Dock = DockStyle.Top; table.Controls.Add(control, 0, row);
        }
        internal static void Error(IWin32Window owner, Exception error)
        {
            string text = error is UnauthorizedAccessException ? "Windows no permitió guardar los datos. Usá tu sesión habitual, sin elevación, y revisá el acceso a la carpeta local." :
                error is IOException ? "No se pudo guardar o leer el archivo local. Revisá el espacio y los permisos.\n\n" + error.Message : error.Message;
            Dialog.Info(owner, "ERROR DE OPERACIÓN", text);
        }
        internal static void Run(IWin32Window owner, Action action) { try { action(); } catch (Exception ex) { Error(owner, ex); } }
        internal static ContextMenuStrip Menu()
        {
            return new ContextMenuStrip { Renderer = new MenuRenderer(), Font = Text(9f), ShowImageMargin = false, ShowCheckMargin = true, Padding = new Padding(2), DropShadowEnabled = false };
        }
    }

    /// <summary>
    /// Botón HUD cuantizado de 0px (Binary Telemetry): respuestas secas (80-120ms), borde 1px hairline,
    /// texto en mayúsculas mono y CTA primario blanco -> cian (#00CCF0) en hover.
    /// </summary>
    internal sealed class FlatButton : Button
    {
        internal enum Kind { Primary, Tonal, Secondary, Quiet, Danger, Icon }
        readonly Kind kind;
        bool hover, down, toggled;
        float hot, hotV, press, pressV, on, onV;
        string iconName;
        readonly Func<float, bool> animate;

        internal bool Toggled { get { return toggled; } set { if (toggled == value) return; toggled = value; Kick(); } }
        internal string IconName { get { return iconName; } set { if (iconName == value) return; iconName = value; AdjustSize(); Invalidate(); } }

        void Kick() { if (IsHandleCreated) Motion.Run(animate); else { hot = hover ? 1 : 0; press = down ? 1 : 0; on = toggled ? 1 : 0; hotV = pressV = onV = 0; Invalidate(); } }

        void AdjustSize()
        {
            if (kind == Kind.Icon)
            {
                AutoSize = false; Size = new Size(34, 34); MinimumSize = new Size(34, 34); Padding = Padding.Empty;
                return;
            }
            int leftPad = !String.IsNullOrEmpty(iconName) ? 24 : (kind == Kind.Quiet ? 10 : 14);
            Padding = new Padding(leftPad, 2, kind == Kind.Quiet ? 10 : 14, 2);
        }

        internal FlatButton(Kind kind)
        {
            this.kind = kind;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; UseVisualStyleBackColor = false;
            AutoSize = kind != Kind.Icon; AutoSizeMode = AutoSizeMode.GrowAndShrink; Cursor = Cursors.Hand;
            Font = kind == Kind.Quiet ? Look.Medium(8.75f) : Look.Strong(9f);
            MinimumSize = kind == Kind.Icon ? new Size(34, 34) : new Size(kind == Kind.Quiet ? 0 : 88, kind == Kind.Quiet ? 32 : 36);
            Margin = new Padding(0, 0, 8, 6);
            AdjustSize();
            animate = delegate(float dt)
            {
                if (IsDisposed) return false;
                bool m1 = Motion.Snap(ref hot, ref hotV, hover ? 1f : 0f, dt);
                bool m2 = Motion.Snap(ref press, ref pressV, down ? 1f : 0f, dt);
                bool m3 = Motion.Snap(ref on, ref onV, toggled ? 1f : 0f, dt);
                Motion.Invalidate(this);
                return m1 || m2 || m3;
            };
        }

        public override Size GetPreferredSize(Size proposedSize)
        {
            if (kind == Kind.Icon) return Size;
            var baseSize = base.GetPreferredSize(proposedSize);
            if (!String.IsNullOrEmpty(iconName)) baseSize.Width += 16;
            return baseSize;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Kick(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = down = false; Kick(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Kick(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Kick(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Color back = Parent != null ? Parent.BackColor : Look.Bg;
            g.Clear(back);
            float s = g.DpiY / 96f;
            float h = Enabled ? Math.Max(0f, Math.Min(1f, hot)) : 0f;
            float pr = Enabled ? Math.Max(0f, Math.Min(1f, press)) : 0f;
            float o = Math.Max(0f, Math.Min(1f, on));

            var r = new RectangleF(0, 0, Width - 1, Height - 1);
            Color fill, text, border;
            switch (kind)
            {
                case Kind.Primary:
                    fill = !Enabled ? Look.SurfaceControl : Motion.Mix(Motion.Mix(Look.Ink, Look.Cyan, h), Look.Bg, pr * 0.15f);
                    border = !Enabled ? Look.Line : fill;
                    text = !Enabled ? Look.Disabled : Look.Bg;
                    break;
                case Kind.Danger:
                    fill = !Enabled ? Look.SurfaceControl : Motion.Mix(Look.SurfaceControl, Look.Red, h);
                    border = !Enabled ? Look.Line : Look.Red;
                    text = !Enabled ? Look.Disabled : Motion.Mix(Look.Red, Look.Bg, h);
                    break;
                case Kind.Icon:
                    fill = Motion.Mix(Motion.Mix(Look.SurfaceControl, Look.SurfaceHover, h), Look.SurfaceHover, o);
                    border = Motion.Mix(Motion.Mix(Look.Line, Look.BorderStrong, h), Look.Cyan, o);
                    text = !Enabled ? Look.Disabled : Motion.Mix(Motion.Mix(Look.Muted, Look.Ink, h), Look.Cyan, o);
                    break;
                case Kind.Quiet:
                    fill = Motion.Mix(Motion.Mix(back, Look.SurfaceControl, h), Look.SurfaceControl, o);
                    border = o > 0.05f ? Look.Cyan : (h > 0.05f ? Motion.Mix(Look.Line, Look.BorderStrong, h) : Look.Line);
                    text = !Enabled ? Look.Disabled : Motion.Mix(Motion.Mix(Look.Muted, Look.Ink, h), Look.Cyan, o);
                    break;
                default: // Tonal / Secondary
                    fill = !Enabled ? Look.Surface : Motion.Mix(Look.SurfaceControl, Look.SurfaceHover, h);
                    border = !Enabled ? Look.Line : Motion.Mix(Look.Line, Look.BorderStrong, h);
                    text = !Enabled ? Look.Disabled : Motion.Mix(Look.Ink, Look.Cyan, pr * 0.5f);
                    break;
            }

            using (var b = new SolidBrush(fill)) g.FillRectangle(b, r);
            using (var p = new Pen(border, 1f)) g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
            if (Focused && ShowFocusCues)
                using (var p = new Pen(Look.BorderActive, 1f)) g.DrawRectangle(p, 2, 2, Width - 5, Height - 5);

            if (kind == Kind.Icon)
            {
                float id = 14f * s;
                Look.DrawIcon(g, iconName, new RectangleF((Width - id) / 2f, (Height - id) / 2f, id, id), text, s);
                return;
            }

            string label = (Text ?? "").ToUpperInvariant();
            if (!String.IsNullOrEmpty(iconName))
            {
                var textSize = TextRenderer.MeasureText(g, label, Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                float id = 13f * s, gap = 7f * s;
                float totalW = id + gap + textSize.Width;
                float startX = Math.Max(8 * s, (Width - totalW) / 2f);
                Look.DrawIcon(g, iconName, new RectangleF(startX, (Height - id) / 2f, id, id), text, s);
                var tr = new Rectangle((int)(startX + id + gap), 0, Math.Max(10, (int)(Width - (startX + id + gap) - 6 * s)), Height);
                TextRenderer.DrawText(g, label, Font, tr, text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }
            else
            {
                TextRenderer.DrawText(g, label, Font, ClientRectangle, text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }
        }
    }

    /// <summary>Selector segmentado HUD de 0px con indicador cian deslizante de respuesta seca.</summary>
    internal sealed class SegmentedControl : Control
    {
        internal sealed class Item { internal string Text, Icon; }
        readonly List<Item> items = new List<Item>();
        readonly bool connectedStyle;
        readonly Font itemFont, activeFont;
        readonly Func<float, bool> animate;
        int selected, hover = -1;
        float indicatorX, indicatorXV, indicatorW, indicatorWV, targetX, targetW;
        bool initialized;
        float[] segWidths = new float[0], segLefts = new float[0];
        float[] segActive = new float[0], segActiveV = new float[0];
        float[] segHover = new float[0], segHoverV = new float[0];

        internal event EventHandler SelectedIndexChanged;
        internal int SelectedIndex
        {
            get { return selected; }
            set
            {
                if (value < 0 || value >= items.Count || value == selected) return;
                selected = value;
                SyncTargets(true);
                if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
            }
        }

        internal SegmentedControl(bool connected)
        {
            connectedStyle = connected;
            itemFont = Look.Mono(8.5f);
            activeFont = Look.MonoBold(8.5f);
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            Cursor = Cursors.Hand; TabStop = true;
            Height = 34;
            animate = delegate(float dt)
            {
                if (IsDisposed) return false;
                bool moving = false;
                moving |= Motion.SpatialPx(ref indicatorX, ref indicatorXV, targetX, dt);
                moving |= Motion.SpatialPx(ref indicatorW, ref indicatorWV, targetW, dt);
                for (int i = 0; i < segActive.Length; i++)
                {
                    moving |= Motion.Snap(ref segActive[i], ref segActiveV[i], i == selected ? 1f : 0f, dt);
                    moving |= Motion.Snap(ref segHover[i], ref segHoverV[i], i == hover ? 1f : 0f, dt);
                }
                Motion.Invalidate(this);
                return moving;
            };
        }

        internal void SetItems(IEnumerable<Item> list)
        {
            items.Clear(); items.AddRange(list);
            int n = items.Count;
            segActive = new float[n]; segActiveV = new float[n];
            segHover = new float[n]; segHoverV = new float[n];
            if (selected >= 0 && selected < n) segActive[selected] = 1f;
            ComputeLayout();
            SyncTargets(false);
            Invalidate();
        }

        float S { get { using (var g = CreateGraphics()) return g.DpiY / 96f; } }

        void ComputeLayout()
        {
            if (items.Count == 0) { segWidths = new float[0]; segLefts = new float[0]; return; }
            float s = IsHandleCreated ? S : 1f;
            segWidths = new float[items.Count];
            segLefts = new float[items.Count];
            float x = 1f;
            for (int i = 0; i < items.Count; i++)
            {
                string label = items[i].Text.ToUpperInvariant();
                var sz = TextRenderer.MeasureText(label, activeFont, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                float iconW = !String.IsNullOrEmpty(items[i].Icon) ? 16f * s : 0f;
                float w = sz.Width + iconW + (connectedStyle ? 22f : 24f) * s;
                segLefts[i] = x; segWidths[i] = w;
                x += w;
            }
            int totalW = (int)Math.Ceiling(x + 1f);
            int targetH = (int)Math.Ceiling(34f * s);
            if (Width != totalW || Height != targetH) Size = new Size(totalW, targetH);
        }

        void SyncTargets(bool anim)
        {
            if (selected < 0 || selected >= segWidths.Length) return;
            targetX = segLefts[selected]; targetW = segWidths[selected];
            if (!initialized || !anim || !IsHandleCreated || !Motion.Enabled)
            {
                indicatorX = targetX; indicatorW = targetW; indicatorXV = indicatorWV = 0;
                for (int i = 0; i < segActive.Length; i++) { segActive[i] = i == selected ? 1f : 0f; segActiveV[i] = 0; }
                initialized = true; Invalidate();
            }
            else Motion.Run(animate);
        }

        void Kick() { if (IsHandleCreated) Motion.Run(animate); else Invalidate(); }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); ComputeLayout(); SyncTargets(false); }

        int HitTest(Point p)
        {
            for (int i = 0; i < segWidths.Length; i++)
                if (p.X >= segLefts[i] && p.X <= segLefts[i] + segWidths[i]) return i;
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = HitTest(e.Location);
            if (h != hover) { hover = h; Kick(); }
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; Kick(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Focus();
            int h = HitTest(e.Location);
            if (h >= 0) SelectedIndex = h;
            Kick();
        }

        protected override bool IsInputKey(Keys keyData)
        {
            var k = keyData & Keys.KeyCode;
            return k == Keys.Left || k == Keys.Right || base.IsInputKey(keyData);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Left && selected > 0) { SelectedIndex = selected - 1; e.Handled = true; }
            else if (e.KeyCode == Keys.Right && selected < items.Count - 1) { SelectedIndex = selected + 1; e.Handled = true; }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Look.Band);
            if (items.Count == 0 || segWidths.Length != items.Count) return;
            float s = g.DpiY / 96f;

            // Fondo y separadores internos 1px hairline.
            using (var p = new Pen(Look.Line, 1f))
            {
                g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
                for (int i = 1; i < items.Count; i++)
                    g.DrawLine(p, segLefts[i], 1, segLefts[i], Height - 2);
            }

            // Hover por celda.
            for (int i = 0; i < items.Count; i++)
            {
                float h = Math.Max(0f, Math.Min(1f, segHover[i])) * (1f - Math.Max(0f, Math.Min(1f, segActive[i])));
                if (h > 0.01f)
                    using (var b = new SolidBrush(Motion.Alpha(Look.SurfaceHover, h)))
                        g.FillRectangle(b, segLefts[i], 1, segWidths[i], Height - 2);
            }

            // Celda activa deslizante + barra láser cian de 2px abajo.
            using (var b = new SolidBrush(Look.SurfaceControl))
                g.FillRectangle(b, indicatorX, 1, Math.Max(4, indicatorW), Height - 2);
            using (var b = new SolidBrush(Look.Cyan))
                g.FillRectangle(b, indicatorX, Height - 2 * s - 1, Math.Max(4, indicatorW), 2 * s);

            for (int i = 0; i < items.Count; i++)
            {
                float act = Math.Max(0f, Math.Min(1f, segActive[i]));
                float h = Math.Max(0f, Math.Min(1f, segHover[i]));
                Color fg = Motion.Mix(Motion.Mix(Look.Muted, Look.Ink, h), Look.Cyan, act);
                var font = act > 0.5f ? activeFont : itemFont;
                var seg = new RectangleF(segLefts[i], 0, segWidths[i], Height - 2);
                string label = items[i].Text.ToUpperInvariant();
                if (!String.IsNullOrEmpty(items[i].Icon))
                {
                    var sz = TextRenderer.MeasureText(g, label, font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                    float id = 12f * s, gap = 6f * s;
                    float sx = seg.X + (seg.Width - (id + gap + sz.Width)) / 2f;
                    Look.DrawIcon(g, items[i].Icon, new RectangleF(sx, seg.Y + (seg.Height - id) / 2f, id, id), fg, s);
                    TextRenderer.DrawText(g, label, font, new Rectangle((int)(sx + id + gap), (int)seg.Y, sz.Width + 4, (int)seg.Height), fg, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }
                else
                {
                    TextRenderer.DrawText(g, label, font, Rectangle.Round(seg), fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { itemFont.Dispose(); activeFont.Dispose(); }
            base.Dispose(disposing);
        }
    }

    /// <summary>Campo de texto HUD de 0px con borde hairline que ilumina en cian al enfocar.</summary>
    internal sealed class ExpressiveInput : Panel
    {
        internal readonly TextBox Inner;
        bool focused;
        float focusT, focusV;
        readonly Func<float, bool> animate;

        internal ExpressiveInput(TextBox inner)
        {
            Inner = inner;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Padding = new Padding(10, 8, 10, 8);
            Height = 36;
            Margin = new Padding(0, 0, 0, 4);
            inner.BorderStyle = BorderStyle.None;
            inner.Dock = DockStyle.Fill;
            inner.Font = Look.Text(9.5f);
            animate = delegate(float dt)
            {
                if (IsDisposed) return false;
                bool keep = Motion.Snap(ref focusT, ref focusV, focused ? 1f : 0f, dt);
                Motion.Invalidate(this);
                return keep;
            };
            inner.GotFocus += delegate { focused = true; if (IsHandleCreated) Motion.Run(animate); else { focusT = 1f; Invalidate(); } };
            inner.LostFocus += delegate { focused = false; if (IsHandleCreated) Motion.Run(animate); else { focusT = 0f; Invalidate(); } };
            Controls.Add(inner);
            RefreshTheme();
        }

        internal void RefreshTheme()
        {
            BackColor = Parent != null ? Parent.BackColor : Look.Bg;
            Inner.BackColor = Inner.ReadOnly ? Look.Surface : Look.Field;
            Inner.ForeColor = Look.Ink;
            Invalidate();
        }

        protected override void OnParentChanged(EventArgs e) { base.OnParentChanged(e); RefreshTheme(); }
        protected override void OnClick(EventArgs e) { base.OnClick(e); Inner.Focus(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float f = Math.Max(0f, Math.Min(1f, focusT));
            Color fill = Inner.ReadOnly ? Look.Surface : Look.Field;
            Color border = Motion.Mix(Look.Line, Look.Cyan, f);
            using (var b = new SolidBrush(fill)) g.FillRectangle(b, 0, 0, Width, Height);
            using (var p = new Pen(border, 1f)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            if (f > 0.05f)
                using (var b = new SolidBrush(Motion.Alpha(Look.Cyan, f))) g.FillRectangle(b, 0, 0, 2, Height);
        }
    }

    /// <summary>Interruptor de instrumento 0px (actuador deslizante cuadrado + LED verde/apagado).</summary>
    internal sealed class ExpressiveSwitch : Control
    {
        bool check, hover;
        float pos, posV, hot, hotV;
        readonly Func<float, bool> animate;
        internal event EventHandler CheckedChanged;

        internal bool Checked
        {
            get { return check; }
            set
            {
                if (check == value) return;
                check = value;
                Kick();
                if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
            }
        }

        void Kick() { if (IsHandleCreated) Motion.Run(animate); else { pos = check ? 1 : 0; hot = hover ? 1 : 0; Invalidate(); } }

        internal ExpressiveSwitch(string text, bool initial)
        {
            Text = text; check = initial; pos = initial ? 1f : 0f;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            Cursor = Cursors.Hand; TabStop = true; Font = Look.Text(9f); Height = 34;
            Margin = new Padding(0, 4, 0, 4);
            animate = delegate(float dt)
            {
                if (IsDisposed) return false;
                bool m1 = Motion.Snap(ref pos, ref posV, check ? 1f : 0f, dt);
                bool m2 = Motion.Snap(ref hot, ref hotV, hover ? 1f : 0f, dt);
                Motion.Invalidate(this);
                return m1 || m2;
            };
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Kick(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Kick(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { Focus(); Checked = !Checked; } }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { Checked = !Checked; e.Handled = true; }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Color back = Parent != null ? Parent.BackColor : Look.Bg;
            g.Clear(back);
            float s = g.DpiY / 96f;
            float t = Math.Max(0f, Math.Min(1f, pos));
            float h = Math.Max(0f, Math.Min(1f, hot));

            float tw = 40f * s, th = 20f * s;
            var track = new RectangleF(0, (Height - th) / 2f, tw, th);
            using (var b = new SolidBrush(Look.SurfaceControl)) g.FillRectangle(b, track);
            using (var p = new Pen(Motion.Mix(Motion.Mix(Look.Line, Look.BorderStrong, h), Look.Green, t), 1f))
                g.DrawRectangle(p, track.X, track.Y, track.Width, track.Height);

            float kw = 14f * s, kh = th - 6f * s;
            float kx = Motion.Lerp(track.X + 3f * s, track.Right - 3f * s - kw, t);
            using (var b = new SolidBrush(Motion.Mix(Look.Faint, Look.Green, t)))
                g.FillRectangle(b, kx, track.Y + 3f * s, kw, kh);

            int textX = (int)(track.Right + 12 * s);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(textX, 0, Math.Max(10, Width - textX), Height), Look.Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>Menús contextuales Binary Telemetry de 0px con borde hairline y marcador cian a la izquierda.</summary>
    internal sealed class MenuRenderer : ToolStripProfessionalRenderer
    {
        sealed class Colors : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return Look.Band; } }
            public override Color MenuBorder { get { return Look.Line; } }
            public override Color MenuItemBorder { get { return Color.Transparent; } }
            public override Color MenuItemSelected { get { return Look.SurfaceControl; } }
            public override Color MenuItemSelectedGradientBegin { get { return Look.SurfaceControl; } }
            public override Color MenuItemSelectedGradientEnd { get { return Look.SurfaceControl; } }
            public override Color ImageMarginGradientBegin { get { return Look.Band; } }
            public override Color ImageMarginGradientMiddle { get { return Look.Band; } }
            public override Color ImageMarginGradientEnd { get { return Look.Band; } }
            public override Color SeparatorDark { get { return Look.Line; } }
            public override Color SeparatorLight { get { return Look.Band; } }
            public override Color CheckBackground { get { return Look.Band; } }
            public override Color CheckSelectedBackground { get { return Look.SurfaceControl; } }
            public override Color CheckPressedBackground { get { return Look.SurfaceControl; } }
        }
        internal MenuRenderer() : base(new Colors()) { RoundedEdges = false; }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (e.Item.Selected && e.Item.Enabled)
            {
                using (var b = new SolidBrush(Look.SurfaceControl))
                    e.Graphics.FillRectangle(b, 1, 0, e.Item.Width - 2, e.Item.Height);
                Color bar = e.Item.Tag as string == "danger" ? Look.Red : Look.Cyan;
                using (var b = new SolidBrush(bar))
                    e.Graphics.FillRectangle(b, 1, 0, 2, e.Item.Height);
            }
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = !e.Item.Enabled ? Look.Disabled : e.Item.Tag as string == "danger" ? Look.Red : (e.Item.Selected ? Look.Cyan : Look.Ink);
            base.OnRenderItemText(e);
        }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var r = e.ImageRectangle; int d = 6;
            using (var b = new SolidBrush(Look.Green)) e.Graphics.FillRectangle(b, r.X + (r.Width - d) / 2, r.Y + (r.Height - d) / 2, d, d);
        }
    }

    /// <summary>Diálogos Binary Telemetry con marco 1px hairline y tipografía HUD.</summary>
    internal sealed class Dialog : Form
    {
        Dialog(string title, string text, string[][] sections, string primary, string secondary, bool danger)
        {
            Look.Form(this, title, 450, 10);
            BackColor = Look.Band;
            MinimumSize = Size.Empty; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            FormBorderStyle = FormBorderStyle.FixedDialog; MinimizeBox = false; MaximizeBox = false; ShowInTaskbar = false;
            var root = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(24, 22, 24, 22), Margin = Padding.Empty, BackColor = Look.Band };
            Controls.Add(root);
            var head = Look.Heading(title, 15); head.Margin = new Padding(0, 0, 0, 10); root.Controls.Add(head);
            if (!String.IsNullOrEmpty(text))
                root.Controls.Add(new Label { Text = text, AutoSize = true, MaximumSize = new Size(410, 0), ForeColor = Look.Muted, Font = Look.Text(9.25f), Margin = new Padding(0, 0, 0, 6) });
            if (sections != null)
                foreach (var section in sections)
                {
                    root.Controls.Add(new Label { Text = section[0].ToUpperInvariant(), AutoSize = true, ForeColor = Look.Cyan, Font = Look.MonoBold(8.75f), Margin = new Padding(0, 12, 0, 4) });
                    root.Controls.Add(new Label { Text = section[1], AutoSize = true, MaximumSize = new Size(450, 0), ForeColor = Look.Muted, Font = Look.Text(8.75f), Margin = new Padding(0, 0, 0, 2) });
                }
            var row = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Dock = DockStyle.Fill, Margin = new Padding(0, 20, 0, 0) };
            var main = Look.Button(primary, delegate { DialogResult = DialogResult.Yes; Close(); }, danger ? FlatButton.Kind.Danger : FlatButton.Kind.Primary);
            main.Margin = Padding.Empty; row.Controls.Add(main); AcceptButton = main;
            if (secondary != null)
            {
                var other = Look.Button(secondary, delegate { DialogResult = DialogResult.No; Close(); }, FlatButton.Kind.Secondary);
                other.Margin = new Padding(0, 0, 8, 0); row.Controls.Add(other); CancelButton = other;
                if (danger) { AcceptButton = other; Shown += delegate { other.Focus(); }; }
            }
            else CancelButton = main;
            root.Controls.Add(row);
        }
        static DialogResult Present(IWin32Window owner, Dialog d)
        {
            using (d)
            {
                if (owner == null) d.StartPosition = FormStartPosition.CenterScreen;
                return d.ShowDialog(owner);
            }
        }
        internal static void Info(IWin32Window owner, string title, string text) { Present(owner, new Dialog(title, text, null, "Entendido", null, false)); }
        internal static bool Confirm(IWin32Window owner, string title, string text, string yes, string no, bool danger)
        { return Present(owner, new Dialog(title, text, null, yes, no, danger)) == DialogResult.Yes; }
        internal static void Guide(IWin32Window owner, string title, string[][] sections) { Present(owner, new Dialog(title, null, sections, "Entendido", null, false)); }
    }

    /// <summary>Selector desplegable HUD de 0px con etiqueta mono, emblema y LED cian cuando hay filtro activo.</summary>
    internal sealed class PillSelect : Control
    {
        internal sealed class Option
        {
            internal string Key, Text;
            internal Func<Image> Image;
            internal Color? Dot;
        }
        readonly List<Option> options = new List<Option>();
        readonly ContextMenuStrip menu = Look.Menu();
        readonly Font labelFont = Look.MonoBold(7.5f), valueFont = Look.MonoBold(8.5f);
        readonly Func<float, bool> animate;
        bool hover, open;
        float hot, hotV, turn, turnV;
        string selected = "";
        string caption = "";

        internal event EventHandler SelectedChanged;
        internal string Caption { get { return caption; } set { caption = value ?? ""; Invalidate(); } }
        internal string SelectedKey
        {
            get { return selected; }
            set { value = value ?? ""; if (selected == value) return; selected = value; Invalidate(); }
        }
        internal PillSelect()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            Cursor = Cursors.Hand; TabStop = true; AccessibleRole = AccessibleRole.ComboBox;
            menu.ShowImageMargin = true; menu.ShowCheckMargin = false; menu.ImageScalingSize = new Size(18, 18);
            menu.Opening += delegate { Motion.SuspendUpdate = true; };
            menu.Closed += delegate { Motion.SuspendUpdate = false; open = false; Kick(); };
            animate = delegate(float dt)
            {
                if (IsDisposed) return false;
                bool m1 = Motion.Snap(ref hot, ref hotV, hover || open ? 1f : 0f, dt);
                bool m2 = Motion.Snap(ref turn, ref turnV, open ? 1f : 0f, dt);
                Motion.Invalidate(this);
                return m1 || m2;
            };
        }
        internal void SetOptions(IEnumerable<Option> items) { options.Clear(); options.AddRange(items); Invalidate(); }
        Option Current { get { foreach (var o in options) if (o.Key == selected) return o; return options.Count > 0 ? options[0] : null; } }
        void Kick() { if (IsHandleCreated) Motion.Run(animate); else Invalidate(); }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Kick(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Kick(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { Focus(); Open(); } }
        protected override bool IsInputKey(Keys keyData) { var k = keyData & Keys.KeyCode; return k == Keys.Up || k == Keys.Down || base.IsInputKey(keyData); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            int i = options.IndexOf(Current);
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter || (e.Alt && e.KeyCode == Keys.Down)) { Open(); e.Handled = true; }
            else if (e.KeyCode == Keys.Down && i < options.Count - 1) { Choose(options[i + 1].Key); e.Handled = true; }
            else if (e.KeyCode == Keys.Up && i > 0) { Choose(options[i - 1].Key); e.Handled = true; }
        }
        void Choose(string key)
        {
            if (selected == key) return;
            selected = key; Invalidate();
            if (SelectedChanged != null) SelectedChanged(this, EventArgs.Empty);
        }
        void Open()
        {
            menu.Items.Clear();
            foreach (var o in options)
            {
                var option = o;
                var item = new ToolStripMenuItem(o.Text.ToUpperInvariant(), o.Image == null ? null : o.Image(), delegate { Choose(option.Key); });
                if (item.Image == null && o.Dot.HasValue) item.Image = DotImage(o.Dot.Value);
                if (o.Key == selected) item.Font = Look.MonoBold(9f);
                item.ImageScaling = ToolStripItemImageScaling.SizeToFit;
                item.Padding = new Padding(2, 3, 4, 3);
                menu.Items.Add(item);
                if (o.Key == "") menu.Items.Add(new ToolStripSeparator());
            }
            open = true; Kick();
            menu.MinimumSize = new Size(Width, 0);
            menu.Show(this, new Point(0, Height + 2));
        }
        static Image DotImage(Color color)
        {
            var bmp = new Bitmap(18, 18);
            using (var g = Graphics.FromImage(bmp))
            using (var b = new SolidBrush(color)) g.FillRectangle(b, 5, 5, 8, 8);
            return bmp;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float s = g.DpiY / 96f;
            float h = Math.Max(0f, Math.Min(1f, hot));
            bool filtered = !String.IsNullOrEmpty(selected);
            Color fill = Motion.Mix(Look.SurfaceControl, Look.SurfaceHover, h);
            Color border = filtered ? Look.Cyan : Motion.Mix(Look.Line, Look.BorderStrong, h);
            using (var b = new SolidBrush(fill)) g.FillRectangle(b, 0, 0, Width, Height);
            using (var p = new Pen(border, 1f)) g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            if (filtered) using (var b = new SolidBrush(Look.Cyan)) g.FillRectangle(b, 0, 0, 2, Height);

            float x = 10 * s;
            if (caption.Length > 0)
            {
                string cap = caption.ToUpperInvariant() + ":";
                var size = TextRenderer.MeasureText(g, cap, labelFont);
                TextRenderer.DrawText(g, cap, labelFont, new Rectangle((int)x, 0, size.Width + 2, Height), filtered ? Look.Cyan : Look.Faint, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                x += size.Width + 4 * s;
            }
            var current = Current;
            var image = current == null || current.Image == null ? null : current.Image();
            if (image != null)
            {
                int d = Math.Max(1, (int)Math.Round(18 * s));
                var sprite = SpriteCache.Get(image, d, d, false);
                if (sprite != null) g.DrawImageUnscaled(sprite, (int)Math.Round(x), (int)Math.Round((Height - d) / 2f));
                x += d + 6 * s;
            }
            float chevron = 7 * s, cx = Width - 14 * s - chevron / 2, cy = Height / 2f;
            string val = current == null ? "" : current.Text.ToUpperInvariant();
            TextRenderer.DrawText(g, val, valueFont, new Rectangle((int)x, 0, (int)Math.Max(10, cx - chevron - x), Height), filtered ? Look.Cyan : Look.Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(cx, cy); g.RotateTransform(180 * turn);
            using (var p = new Pen(filtered ? Look.Cyan : Look.Muted, 1.5f * s))
                g.DrawLines(p, new[] { new PointF(-chevron / 2, -chevron / 4), new PointF(0, chevron / 4), new PointF(chevron / 2, -chevron / 4) });
            g.Restore(state);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { menu.Dispose(); labelFont.Dispose(); valueFont.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
