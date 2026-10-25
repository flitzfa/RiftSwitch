using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace RiftSwitch
{
    /// <summary>
    /// Animaciones cortas con un único temporizador compartido. La curva imita la de flitzfa.com.ar
    /// (cubic-bezier(0.16, 1, 0.3, 1): arranca rápido y se asienta despacio). Con los efectos visuales
    /// de Windows desactivados, todo salta directo al estado final.
    /// </summary>
    internal static class Motion
    {
        static readonly List<Func<float, bool>> active = new List<Func<float, bool>>();
        static readonly Stopwatch clock = Stopwatch.StartNew();
        static Timer timer;
        static long last;
        internal const int Duration = 260;
        internal static bool Enabled { get { try { return SystemInformation.UIEffectsEnabled; } catch { return true; } } }
        internal static float Ease(float t)
        {
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;
            return 1f - (float)Math.Pow(2, -10 * t);
        }
        internal static Color Mix(Color a, Color b, float t)
        {
            t = Math.Max(0f, Math.Min(1f, t));
            return Color.FromArgb((int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }
        internal static Color Alpha(Color c, float a) { return Color.FromArgb(Math.Max(0, Math.Min(255, (int)(255 * a))), c); }
        /// <summary>Acerca un valor a su objetivo a velocidad constante (de 0 a 1 en durationMs).</summary>
        internal static float Toward(float value, float target, float elapsedMs, float durationMs)
        {
            float step = durationMs <= 0 ? 1f : elapsedMs / durationMs;
            return value < target ? Math.Min(target, value + step) : Math.Max(target, value - step);
        }
        /// <summary>Acerca un valor a su objetivo con frenado exponencial (para posiciones y scroll).</summary>
        internal static float Glide(float value, float target, float elapsedMs, float halfLifeMs)
        {
            float k = (float)Math.Pow(0.5, elapsedMs / halfLifeMs);
            float next = target + (value - target) * k;
            return Math.Abs(next - target) < 0.4f ? target : next;
        }
        /// <summary>Registra un paso por cuadro: recibe los ms transcurridos y devuelve true mientras siga animando.</summary>
        internal static void Run(Func<float, bool> step)
        {
            if (!Enabled) { step(100000f); return; }
            if (active.Contains(step)) return;
            active.Add(step);
            if (timer == null) { timer = new Timer { Interval = 15 }; timer.Tick += delegate { Tick(); }; }
            if (!timer.Enabled) { last = clock.ElapsedMilliseconds; timer.Start(); }
        }
        static void Tick()
        {
            long now = clock.ElapsedMilliseconds; float dt = Math.Max(1, Math.Min(64, now - last)); last = now;
            foreach (var step in active.ToArray())
            {
                bool keep;
                try { keep = step(dt); } catch { keep = false; }
                if (!keep) active.Remove(step);
            }
            if (active.Count == 0) timer.Stop();
        }
        /// <summary>Animación de 0 a 1 con la curva de la marca.</summary>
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

    /// <summary>
    /// Tipografías de flitzfa.com.ar incluidas en el ejecutable (licencia SIL OFL, ver src\fonts):
    /// Plus Jakarta Sans para texto y títulos, Space Mono para datos, Newsreader cursiva como acento.
    /// </summary>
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
                    // La memoria queda reservada mientras corre la app: GDI y GDI+ la leen al dibujar.
                    IntPtr memory = Marshal.AllocCoTaskMem(data.Length);
                    Marshal.Copy(data, 0, memory, data.Length);
                    collection.AddMemoryFont(memory, data.Length);
                    try { uint count = 0; AddFontMemResourceEx(memory, (uint)data.Length, IntPtr.Zero, ref count); } catch { /* GDI no disponible (pruebas fuera de Windows). */ }
                }
                catch (Exception ex) { Log.Write("No se pudo cargar la fuente " + name + ": " + ex.Message); }
            }
            foreach (var f in collection.Families) families[f.Name] = f;
        }
        static readonly bool mono = Type.GetType("Mono.Runtime") != null;
        internal static Font Get(string family, float size, string fallback, FontStyle fallbackStyle)
        {
            // Mono (solo para pruebas fuera de Windows) no maneja bien fuentes en memoria: usa las instaladas.
            if (mono)
            {
                try { using (var installed = new FontFamily(family)) return new Font(installed, size, FontStyle.Regular, GraphicsUnit.Point); }
                catch { return new Font(fallback, size, fallbackStyle); }
            }
            Load();
            FontFamily f;
            if (families.TryGetValue(family, out f))
            {
                try { return new Font(f, size, FontStyle.Regular, GraphicsUnit.Point); } catch { }
            }
            return new Font(fallback, size, fallbackStyle);
        }
    }

    internal static class Look
    {
        // Paleta de flitzfa.com.ar.
        internal static readonly Color
            Bg = ColorTranslator.FromHtml("#F4F5ED"),          // --color-bg
            Band = ColorTranslator.FromHtml("#EEF0E6"),        // franja inferior, un tono más
            Surface = ColorTranslator.FromHtml("#FAFBF7"),     // --color-surface
            SurfaceHover = Color.White,
            SurfaceSelected = ColorTranslator.FromHtml("#F1F5EC"),
            Field = Color.White,
            Line = ColorTranslator.FromHtml("#D9DED4"),        // --color-border
            Soft = ColorTranslator.FromHtml("#DCE7D7"),        // --color-soft
            Secondary = ColorTranslator.FromHtml("#A8BFA3"),   // --color-secondary
            Accent = ColorTranslator.FromHtml("#6F8F72"),      // --color-primary (salvia)
            AccentDeep = ColorTranslator.FromHtml("#5A775D"),  // --color-primary-hover
            Forest = ColorTranslator.FromHtml("#263B2B"),      // --color-dark
            ForestHover = ColorTranslator.FromHtml("#334D39"),
            OnDark = ColorTranslator.FromHtml("#F4F5ED"),
            Ink = ColorTranslator.FromHtml("#182019"),         // --color-text-main
            Muted = ColorTranslator.FromHtml("#697069"),       // --color-text-muted
            Faint = ColorTranslator.FromHtml("#9AA197"),
            Alert = ColorTranslator.FromHtml("#B4493C");

        internal static Font Display(float size) { return AppFonts.Get("RS Jakarta ExtraBold", size, "Segoe UI Black", FontStyle.Regular); }
        internal static Font Strong(float size) { return AppFonts.Get("RS Jakarta Bold", size, "Segoe UI", FontStyle.Bold); }
        internal static Font Medium(float size) { return AppFonts.Get("RS Jakarta Medium", size, "Segoe UI Semibold", FontStyle.Regular); }
        internal static Font Text(float size) { return AppFonts.Get("RS Jakarta", size, "Segoe UI", FontStyle.Regular); }
        internal static Font Mono(float size) { return AppFonts.Get("RS Mono", size, "Consolas", FontStyle.Regular); }
        internal static Font MonoBold(float size) { return AppFonts.Get("RS Mono Bold", size, "Consolas", FontStyle.Bold); }
        internal static Font Serif(float size) { return AppFonts.Get("RS Serif Italic", size, "Georgia", FontStyle.Italic); }
        internal static readonly Font Body = Text(10f);
        internal static readonly Font Small = Text(9f);
        internal static readonly Font Data = Mono(8.5f);

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        static int ColorRef(Color c) { return c.R | (c.G << 8) | (c.B << 16); }
        /// <summary>Barra de título del color del fondo (Windows 11) y esquinas redondeadas.</summary>
        internal static void TitleBar(Form f)
        {
            try
            {
                int off = 0; DwmSetWindowAttribute(f.Handle, 20, ref off, 4);
                int caption = ColorRef(Bg); DwmSetWindowAttribute(f.Handle, 35, ref caption, 4);
                int text = ColorRef(Ink); DwmSetWindowAttribute(f.Handle, 36, ref text, 4);
                int border = ColorRef(Line); DwmSetWindowAttribute(f.Handle, 34, ref border, 4);
                int round = 2; DwmSetWindowAttribute(f.Handle, 33, ref round, 4);
            }
            catch { }
        }

        internal static void Form(Form f, string title, int width, int height)
        {
            f.Text = title; f.Font = Body; f.BackColor = Bg; f.ForeColor = Ink;
            f.AutoScaleDimensions = new SizeF(96, 96); f.AutoScaleMode = AutoScaleMode.Dpi;
            f.ClientSize = new Size(width, height); f.StartPosition = FormStartPosition.CenterParent;
            f.MinimumSize = f.Size; f.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            f.HandleCreated += delegate { TitleBar(f); };
            f.Load += delegate { Theme(f); if (Motion.Enabled) f.Opacity = 0; };
            // Las ventanas aparecen con un fundido corto en vez de saltar.
            f.Shown += delegate { if (Motion.Enabled && f.Opacity < 1) Motion.Play(220, delegate(float t) { if (!f.IsDisposed) f.Opacity = t; }); };
        }
        /// <summary>Aplica la paleta a los controles estándar de un formulario.</summary>
        internal static void Theme(Control root)
        {
            foreach (Control c in root.Controls)
            {
                if (c is TextBox) { c.BackColor = Field; c.ForeColor = Ink; ((TextBox)c).BorderStyle = BorderStyle.FixedSingle; if (c.Font == Body || c.Font == root.Font) c.Font = Text(10.5f); }
                else if (c is ComboBox) Combo((ComboBox)c);
                else if (c is CheckBox) { var cb = (CheckBox)c; cb.ForeColor = Ink; cb.FlatStyle = FlatStyle.Flat; cb.FlatAppearance.BorderColor = Secondary; cb.FlatAppearance.CheckedBackColor = Soft; }
                Theme(c);
            }
        }
        /// <summary>Desplegable dibujado a mano. Si Tag es Func&lt;object, Color?&gt;, cada opción lleva un punto de ese color.</summary>
        internal static void Combo(ComboBox cb)
        {
            cb.FlatStyle = FlatStyle.Flat; cb.BackColor = Field; cb.ForeColor = Ink;
            if (cb.DrawMode != DrawMode.Normal) return;
            cb.DrawMode = DrawMode.OwnerDrawFixed;
            using (var g = cb.CreateGraphics()) cb.ItemHeight = (int)(26 * g.DpiY / 96f);
            cb.DrawItem += delegate(object sender, DrawItemEventArgs e)
            {
                if (e.Index < 0) return;
                bool edit = (e.State & DrawItemState.ComboBoxEdit) != 0, hot = (e.State & DrawItemState.Selected) != 0 && !edit;
                using (var b = new SolidBrush(hot ? Soft : Field)) e.Graphics.FillRectangle(b, e.Bounds);
                object item = cb.Items[e.Index];
                int x = e.Bounds.X + 8;
                var dot = cb.Tag as Func<object, Color?>;
                Color? color = dot == null ? null : dot(item);
                if (color.HasValue)
                {
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    int d = (int)(8 * e.Graphics.DpiY / 96f);
                    using (var b = new SolidBrush(color.Value)) e.Graphics.FillEllipse(b, x, e.Bounds.Y + (e.Bounds.Height - d) / 2, d, d);
                    x += d + 8;
                }
                TextRenderer.DrawText(e.Graphics, Convert.ToString(item), cb.Font, new Rectangle(x, e.Bounds.Y, e.Bounds.Right - x, e.Bounds.Height), hot ? Forest : Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            };
        }
        internal static GraphicsPath Round(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            radius = Math.Min(radius, Math.Min(r.Width, r.Height) / 2f);
            float d = radius * 2;
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure(); return p;
        }
        /// <summary>Sombra suave y difusa debajo de una forma redondeada.</summary>
        internal static void Shadow(Graphics g, RectangleF r, float radius, float strength, float scale)
        {
            if (strength <= 0.01f) return;
            for (int i = 4; i >= 1; i--)
            {
                float grow = i * 2.5f * scale;
                var layer = new RectangleF(r.X - grow / 2, r.Y + (2 + i * 1.6f) * scale, r.Width + grow, r.Height);
                using (var path = Round(layer, radius + grow / 2))
                using (var b = new SolidBrush(Color.FromArgb((int)(9 * strength), 38, 59, 43))) g.FillPath(b, path);
            }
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
        { return new Label { Text = text, AutoSize = true, ForeColor = Ink, Font = Display(size), Margin = new Padding(0, 0, 0, 10) }; }
        internal static Label FieldLabel(string text)
        { return new Label { Text = text, AutoSize = true, ForeColor = Muted, Font = Medium(9f), Margin = new Padding(0, 12, 0, 5) }; }
        internal static FlowLayoutPanel Row()
        { return new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true, Margin = new Padding(0, 6, 0, 0), Padding = Padding.Empty }; }
        internal static TableLayoutPanel Stack(Control parent, int padding)
        {
            var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, Padding = new Padding(padding, padding - 4, padding, padding), AutoScroll = true };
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
            Dialog.Info(owner, "No se pudo completar", text);
        }
        internal static void Run(IWin32Window owner, Action action) { try { action(); } catch (Exception ex) { Error(owner, ex); } }
        internal static ContextMenuStrip Menu()
        {
            return new ContextMenuStrip { Renderer = new MenuRenderer(), Font = Text(9.75f), ShowImageMargin = false, ShowCheckMargin = true, Padding = new Padding(4) };
        }
    }

    /// <summary>Botón píldora: bosque (principal), superficie con borde (secundario), solo texto (discreto) o rojo (peligro).</summary>
    internal sealed class FlatButton : Button
    {
        internal enum Kind { Primary, Secondary, Quiet, Danger }
        readonly Kind kind;
        bool hover, down, toggled;
        float hot, press, on;
        readonly Func<float, bool> animate;
        /// <summary>Opción elegida dentro de un grupo (orden de la lista).</summary>
        internal bool Toggled { get { return toggled; } set { if (toggled == value) return; toggled = value; Kick(); } }
        void Kick() { if (IsHandleCreated) Motion.Run(animate); else { hot = hover ? 1 : 0; press = down ? 1 : 0; on = toggled ? 1 : 0; Invalidate(); } }
        internal FlatButton(Kind kind)
        {
            this.kind = kind;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; UseVisualStyleBackColor = false;
            AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink; Cursor = Cursors.Hand;
            Font = kind == Kind.Quiet ? Look.Medium(9.5f) : Look.Strong(10f);
            Padding = kind == Kind.Quiet ? new Padding(10, 0, 10, 0) : new Padding(18, 2, 18, 2);
            MinimumSize = new Size(kind == Kind.Quiet ? 0 : 92, kind == Kind.Quiet ? 32 : 42);
            Margin = new Padding(0, 0, 8, 6);
            animate = delegate(float dt)
            {
                if (IsDisposed) return false;
                hot = Motion.Toward(hot, hover ? 1 : 0, dt, Motion.Duration);
                press = Motion.Toward(press, down ? 1 : 0, dt, 90);
                on = Motion.Toward(on, toggled ? 1 : 0, dt, Motion.Duration);
                Invalidate();
                return hot != (hover ? 1 : 0) || press != (down ? 1 : 0) || on != (toggled ? 1 : 0);
            };
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Kick(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = down = false; Kick(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Kick(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Kick(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            Color back = Parent != null ? Parent.BackColor : Look.Bg;
            g.Clear(back);
            float s = g.DpiY / 96f;
            float h = Enabled ? Motion.Ease(hot) : 0, pr = Enabled ? press : 0, o = Motion.Ease(on);
            // Al presionar, el botón se achica un poquito.
            float inset = 0.5f + pr * 1.5f * s;
            var r = new RectangleF(inset, inset, Width - 1 - inset * 2, Height - 1 - inset * 2);
            Color fill, text, border = Color.Empty;
            switch (kind)
            {
                case Kind.Primary:
                    fill = Enabled ? Motion.Mix(Look.Forest, Look.ForestHover, h) : Motion.Mix(Look.Forest, back, 0.6f);
                    text = Look.OnDark; break;
                case Kind.Danger:
                    fill = Enabled ? Motion.Mix(Look.Alert, ControlPaint.Dark(Look.Alert, 0.05f), h) : Motion.Mix(Look.Alert, back, 0.6f);
                    text = Color.White; break;
                case Kind.Secondary:
                    fill = Motion.Mix(Look.Surface, Look.SurfaceHover, h);
                    border = Motion.Mix(Look.Line, Look.Secondary, h);
                    text = Enabled ? Look.Ink : Look.Faint; break;
                default:
                    fill = Motion.Mix(Motion.Mix(back, Look.Surface, h), Look.Forest, o);
                    border = o > 0.01f ? Color.Empty : h > 0.01f ? Motion.Alpha(Look.Line, h) : Color.Empty;
                    text = !Enabled ? Look.Faint : Motion.Mix(Motion.Mix(Look.Muted, Look.Ink, h), Look.OnDark, o); break;
            }
            if (kind == Kind.Primary && Enabled) Look.Shadow(g, r, r.Height / 2, 0.6f + h * 0.8f, s);
            using (var path = Look.Round(r, r.Height / 2))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                if (border != Color.Empty) using (var p = new Pen(border)) g.DrawPath(p, path);
            }
            if (Focused && ShowFocusCues)
                using (var p = new Pen(Look.Accent, 2f))
                using (var path = Look.Round(RectangleF.Inflate(r, -3f * s, -3f * s), r.Height / 2)) g.DrawPath(p, path);
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>Menús contextuales claros, con la paleta de la app.</summary>
    internal sealed class MenuRenderer : ToolStripProfessionalRenderer
    {
        sealed class Colors : ProfessionalColorTable
        {
            public override Color ToolStripDropDownBackground { get { return Look.Surface; } }
            public override Color MenuBorder { get { return Look.Line; } }
            public override Color MenuItemBorder { get { return Look.Soft; } }
            public override Color MenuItemSelected { get { return Look.Soft; } }
            public override Color MenuItemSelectedGradientBegin { get { return Look.Soft; } }
            public override Color MenuItemSelectedGradientEnd { get { return Look.Soft; } }
            public override Color ImageMarginGradientBegin { get { return Look.Surface; } }
            public override Color ImageMarginGradientMiddle { get { return Look.Surface; } }
            public override Color ImageMarginGradientEnd { get { return Look.Surface; } }
            public override Color SeparatorDark { get { return Look.Line; } }
            public override Color SeparatorLight { get { return Look.Surface; } }
            public override Color CheckBackground { get { return Look.Surface; } }
            public override Color CheckSelectedBackground { get { return Look.Soft; } }
            public override Color CheckPressedBackground { get { return Look.Soft; } }
        }
        internal MenuRenderer() : base(new Colors()) { RoundedEdges = true; }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = !e.Item.Enabled ? Look.Faint : e.Item.Tag as string == "danger" ? Look.Alert : Look.Ink;
            base.OnRenderItemText(e);
        }
        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = e.ImageRectangle; int d = Math.Min(r.Width, r.Height) / 2;
            using (var b = new SolidBrush(Look.Accent)) g.FillEllipse(b, r.X + (r.Width - d) / 2, r.Y + (r.Height - d) / 2, d, d);
        }
    }

    /// <summary>Diálogos con el estilo de la app, en lugar de los cuadros de Windows.</summary>
    internal sealed class Dialog : Form
    {
        Dialog(string title, string text, string[][] sections, string primary, string secondary, bool danger)
        {
            Look.Form(this, title, 420, 10);
            MinimumSize = Size.Empty; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            FormBorderStyle = FormBorderStyle.FixedDialog; MinimizeBox = false; MaximizeBox = false; ShowInTaskbar = false;
            var root = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(30, 26, 30, 24), Margin = Padding.Empty };
            Controls.Add(root);
            var head = Look.Heading(title, 16); head.Margin = new Padding(0, 0, 0, 10); root.Controls.Add(head);
            if (!String.IsNullOrEmpty(text))
                root.Controls.Add(new Label { Text = text, AutoSize = true, MaximumSize = new Size(400, 0), ForeColor = Look.Muted, Font = Look.Text(10.5f), Margin = new Padding(0, 0, 0, 6) });
            if (sections != null)
                foreach (var section in sections)
                {
                    root.Controls.Add(new Label { Text = section[0], AutoSize = true, ForeColor = Look.Forest, Font = Look.Strong(11), Margin = new Padding(0, 12, 0, 4) });
                    root.Controls.Add(new Label { Text = section[1], AutoSize = true, MaximumSize = new Size(440, 0), ForeColor = Look.Muted, Font = Look.Text(9.5f), Margin = new Padding(0, 0, 0, 2) });
                }
            var row = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Dock = DockStyle.Fill, Margin = new Padding(0, 20, 0, 0) };
            var main = Look.Button(primary, delegate { DialogResult = DialogResult.Yes; Close(); }, danger ? FlatButton.Kind.Danger : FlatButton.Kind.Primary);
            main.Margin = Padding.Empty; row.Controls.Add(main); AcceptButton = main;
            if (secondary != null)
            {
                var other = Look.Button(secondary, delegate { DialogResult = DialogResult.No; Close(); }, FlatButton.Kind.Secondary);
                other.Margin = new Padding(0, 0, 8, 0); row.Controls.Add(other); CancelButton = other;
                // En acciones destructivas, Enter no confirma por accidente.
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
}

namespace RiftSwitch
{
    /// <summary>
    /// Selector en forma de píldora (reemplaza al desplegable de Windows): etiqueta en mono, valor elegido con su
    /// imagen y una flecha que gira al abrir. Las opciones se muestran en un menú con el estilo de la app.
    /// </summary>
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
        readonly Font labelFont = Look.Mono(8f), valueFont = Look.Strong(9.5f);
        readonly Func<float, bool> animate;
        bool hover, open;
        float hot, turn;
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
            menu.ShowImageMargin = true; menu.ShowCheckMargin = false; menu.ImageScalingSize = new Size(20, 20);
            menu.Closed += delegate { open = false; Kick(); };
            animate = delegate(float dt)
            {
                if (IsDisposed) return false;
                hot = Motion.Toward(hot, hover || open ? 1 : 0, dt, Motion.Duration);
                turn = Motion.Toward(turn, open ? 1 : 0, dt, 200);
                Invalidate();
                return hot != (hover || open ? 1 : 0) || turn != (open ? 1 : 0);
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
                var item = new ToolStripMenuItem(o.Text, o.Image == null ? null : o.Image(), delegate { Choose(option.Key); });
                if (item.Image == null && o.Dot.HasValue) item.Image = DotImage(o.Dot.Value);
                if (o.Key == selected) item.Font = new Font(item.Font, FontStyle.Bold);
                item.ImageScaling = ToolStripItemImageScaling.SizeToFit;
                item.Padding = new Padding(2, 3, 2, 3);
                menu.Items.Add(item);
                if (o.Key == "") menu.Items.Add(new ToolStripSeparator());
            }
            open = true; Kick();
            menu.MinimumSize = new Size(Width, 0);
            menu.Show(this, new Point(0, Height + 4));
        }
        static Image DotImage(Color color)
        {
            var bmp = new Bitmap(20, 20);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var p = new Pen(color, 1.6f)) g.DrawEllipse(p, 5, 5, 10, 10);
            }
            return bmp;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            Color back = Parent != null ? Parent.BackColor : Look.Bg;
            g.Clear(back);
            float s = g.DpiY / 96f, h = Motion.Ease(hot);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using (var path = Look.Round(r, r.Height / 2))
            {
                using (var b = new SolidBrush(Motion.Mix(Look.Surface, Look.SurfaceHover, h))) g.FillPath(b, path);
                using (var p = new Pen(Motion.Mix(Look.Line, Look.Secondary, h))) g.DrawPath(p, path);
            }
            if (Focused && ShowFocusCues)
                using (var p = new Pen(Look.Accent, 1.6f)) using (var path = Look.Round(RectangleF.Inflate(r, -2.5f * s, -2.5f * s), r.Height / 2)) g.DrawPath(p, path);
            float x = 14 * s;
            if (caption.Length > 0)
            {
                var size = TextRenderer.MeasureText(caption, labelFont);
                TextRenderer.DrawText(g, caption, labelFont, new Rectangle((int)x, 0, size.Width + 2, Height), Look.Faint, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                x += size.Width + 4 * s;
            }
            var current = Current;
            var image = current == null || current.Image == null ? null : current.Image();
            if (image != null)
            {
                float d = 20 * s;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(image, new RectangleF(x, (Height - d) / 2, d, d));
                x += d + 6 * s;
            }
            float chevron = 8 * s, cx = Width - 16 * s - chevron / 2, cy = Height / 2f;
            TextRenderer.DrawText(g, current == null ? "" : current.Text, valueFont, new Rectangle((int)x, 0, (int)Math.Max(10, cx - chevron - x), Height), Look.Ink, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            // Flecha que gira media vuelta al abrir el menú.
            var state = g.Save();
            g.TranslateTransform(cx, cy); g.RotateTransform(180 * Motion.Ease(turn));
            using (var p = new Pen(Look.Muted, 1.6f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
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
