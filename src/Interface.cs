using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace RiftSwitch
{
    internal sealed class PasswordInput : TextBox
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextLength(IntPtr hwnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, [Out] char[] text, int max);
        internal PasswordInput() { UseSystemPasswordChar = true; MaxLength = 1280; AutoCompleteMode = AutoCompleteMode.None; }
        internal char[] Take()
        {
            int length = GetWindowTextLength(Handle);
            char[] buffer = new char[length + 1];
            try
            {
                int count = GetWindowText(Handle, buffer, buffer.Length);
                char[] result = new char[count]; Array.Copy(buffer, result, count); Clear(); return result;
            }
            finally { Array.Clear(buffer, 0, buffer.Length); }
        }
    }

    internal sealed class EditForm : Form
    {
        internal EditForm(Store store, Account previous, Action<string> saved)
        {
            Look.Form(this, previous == null ? "AGREGAR CUENTA" : "EDITAR CUENTA", 470, 490);
            MaximizeBox = false;
            var t = Look.Stack(this, 24);
            Look.Add(t, Look.Heading(previous == null ? "NUEVA CUENTA" : previous.Alias, 16));
            var alias = new TextBox { MaxLength = 60, Text = previous == null ? "" : previous.Alias, AccessibleName = "Alias" };
            var username = new TextBox { MaxLength = 200, Text = previous == null ? "" : previous.Username, AccessibleName = "Usuario de Riot" };
            var password = new PasswordInput { AccessibleName = "Contraseña nueva" };
            Look.Add(t, Look.FieldLabel("Nombre para reconocerla")); Look.Add(t, new ExpressiveInput(alias));
            Look.Add(t, Look.FieldLabel("Usuario de inicio de sesión (no el Riot ID)")); Look.Add(t, new ExpressiveInput(username));
            Look.Add(t, Look.FieldLabel(previous == null ? "Contraseña" : "Contraseña nueva (vacía para conservar)")); Look.Add(t, new ExpressiveInput(password));
            Look.Add(t, Look.FieldLabel("Al entrar, abrir"));
            var game = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Juego al entrar" };
            string[] gameIds = { "", Games.League, Games.Valorant };
            foreach (string g in gameIds) game.Items.Add(Games.Name(g));
            game.SelectedIndex = Math.Max(0, Array.IndexOf(gameIds, previous == null ? "" : (previous.Game ?? "")));
            Look.Add(t, game);
            var note = Look.Label("La contraseña queda en el Administrador de credenciales de Windows y solo se usa cuando no hay sesión guardada.", true);
            note.MaximumSize = new Size(406, 0); note.Margin = new Padding(0, 12, 0, 6); Look.Add(t, note);
            var row = Look.Row();
            var save = Look.Button(previous == null ? "Agregar cuenta" : "Guardar cambios", delegate
            {
                if (String.IsNullOrWhiteSpace(alias.Text) || String.IsNullOrWhiteSpace(username.Text))
                { Dialog.Info(this, "FALTAN DATOS", "Completá el nombre para reconocerla y el usuario de inicio de sesión."); return; }
                char[] secret = password.Take();
                try
                {
                    if (previous == null && secret.Length == 0) throw new InvalidOperationException("Ingresá una contraseña.");
                    bool sameUser = previous != null && String.Equals(previous.Username, username.Text.Trim(), StringComparison.OrdinalIgnoreCase);
                    var a = new Account { Id = previous == null ? Guid.NewGuid().ToString("N") : previous.Id,
                        Alias = alias.Text.Trim(), Username = username.Text.Trim(), StaySignedIn = true,
                        Game = gameIds[Math.Max(0, game.SelectedIndex)], Puuid = sameUser ? previous.Puuid : null };
                    string result = store.Put(previous, a, secret.Length == 0 ? null : secret);
                    if (previous != null && !sameUser)
                    {
                        try { SessionVault.Delete(a.Id); } catch { }
                        if (store.Data.ActiveAccountId == a.Id) { store.Data.ActiveAccountId = null; try { store.Save(); } catch { } }
                    }
                    saved(result); DialogResult = DialogResult.OK; Close();
                }
                catch (Exception ex) { Look.Error(this, ex); }
                finally { Array.Clear(secret, 0, secret.Length); }
            }, FlatButton.Kind.Primary);
            var cancel = Look.Button("Cancelar", delegate { Close(); }, FlatButton.Kind.Secondary);
            row.Controls.Add(save); row.Controls.Add(cancel); Look.Add(t, row);
            AcceptButton = save; CancelButton = cancel;
            FormClosed += delegate { password.Clear(); };
        }
    }

    internal sealed class AssistForm : Form
    {
        readonly SecretClipboard clipboard;
        readonly Timer revealTimer = new Timer { Interval = 10000 };
        readonly Label copyState;
        readonly TextBox reveal;
        readonly ExpressiveInput revealWrap;
        readonly Button revealButton;
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "SetWindowTextW")]
        static extern bool SetNativeText(IntPtr hwnd, IntPtr text);
        internal void HideSecret() { reveal.Clear(); revealTimer.Stop(); revealWrap.Visible = false; revealButton.Text = "Ver durante 10 s"; }
        internal AssistForm(Account account, bool logout, Func<Task> open, SecretClipboard shared)
        {
            clipboard = shared;
            Look.Form(this, logout ? "CERRAR SESIÓN :: ASISTIDO" : "INICIAR SESIÓN :: ASISTIDO", 530, logout ? 320 : 580);
            MaximizeBox = false;
            var t = Look.Stack(this, 24);
            var title = Look.Heading(logout ? "CERRÁ LA SESIÓN DESDE RIOT" : account.Alias, 16);
            Look.Add(t, title);
            var instruction = Look.Label(logout ?
                "Abrí el menú de perfil del cliente y elegí «Cerrar sesión»\no «Sign out», si está disponible.\n\nSi solo ves el formulario de ingreso, ya no hay una\nsesión abierta. Rift Switch no puede confirmarlo." :
                "No se pudo entrar solo (captcha, código o sesión vencida).\nCompletá el formulario de Riot con estos datos y dejá\n«Stay signed in» marcado: la próxima vez entra directo.", true);
            Look.Add(t, instruction);
            var status = Look.Label("", true);
            var openButton = new FlatButton(FlatButton.Kind.Primary) { Text = "Mostrar / abrir Riot Client", IconName = "play" };
            openButton.Click += async delegate
            {
                openButton.Enabled = false;
                try { GameGuard.Check(); await open(); status.Text = "Cliente abierto. Volvé aquí para copiar tus datos."; }
                catch (Exception ex) { status.Text = "Podés abrirlo desde su acceso directo oficial."; Look.Error(this, ex); }
                finally { if (!IsDisposed) openButton.Enabled = true; }
            };
            Look.Add(t, openButton); Look.Add(t, status);
            copyState = Look.Label("", true);
            reveal = new TextBox { ReadOnly = true, ShortcutsEnabled = false, ContextMenu = new ContextMenu(), AccessibleName = "Contraseña temporal" };
            revealWrap = new ExpressiveInput(reveal) { Visible = false };
            revealButton = Look.Button("Ver durante 10 s", null, FlatButton.Kind.Secondary);
            if (!logout)
            {
                var userRow = Look.Row();
                userRow.Controls.Add(Look.Button("Copiar usuario", delegate { Look.Run(this, delegate { GameGuard.Check(); CopyUsername(account.Username); status.Text = "Usuario copiado. Pegálo en el campo USERNAME."; }); }, FlatButton.Kind.Secondary));
                var user = Look.Label(account.Username, true); user.MaximumSize = new Size(270, 0); user.Margin = new Padding(6, 10, 0, 0); userRow.Controls.Add(user); Look.Add(t, userRow);
                Look.Add(t, Look.FieldLabel("Contraseña"));
                var passwordRow = Look.Row();
                passwordRow.Controls.Add(Look.Button("Copiar por 12 s", delegate
                {
                    Look.Run(this, delegate
                    {
                        GameGuard.Check(); HideSecret(); char[] secret = Vault.Read(account.CredentialId);
                        try { clipboard.Copy(Handle, secret); } finally { Array.Clear(secret, 0, secret.Length); }
                    });
                }, FlatButton.Kind.Secondary));
                revealButton.Click += delegate
                {
                    Look.Run(this, delegate
                    {
                        if (revealWrap.Visible) { HideSecret(); return; }
                        GameGuard.Check(); char[] secret = Vault.Read(account.CredentialId);
                        var buffer = Marshal.AllocHGlobal((secret.Length + 1) * 2);
                        try
                        {
                            Vault.Zero(buffer, (secret.Length + 1) * 2); Marshal.Copy(secret, 0, buffer, secret.Length);
                            SetNativeText(reveal.Handle, buffer); revealWrap.Visible = true; revealButton.Text = "Ocultar"; revealTimer.Start();
                        }
                        finally { Vault.Zero(buffer, (secret.Length + 1) * 2); Marshal.FreeHGlobal(buffer); Array.Clear(secret, 0, secret.Length); }
                    });
                };
                passwordRow.Controls.Add(revealButton); Look.Add(t, passwordRow); Look.Add(t, revealWrap); Look.Add(t, copyState);
                Look.Add(t, Look.Label("La copia excluye el historial y la nube de Windows.\nOtros programas de portapapeles podrían capturarla.\n«Ver» permite escribirla a mano sin copiarla.", true));
                var preference = Look.Label("EN RIOT, DEJÁ MARCADO «STAY SIGNED IN».", false); preference.ForeColor = Look.Cyan;
                Look.Add(t, preference);
                Look.Add(t, Look.Label("Revisá la casilla y pulsá la flecha de ingreso en Riot.\nCompletá MFA o CAPTCHA allí si se solicita.", true));
            }
            var close = Look.Button("Listo", delegate { Close(); }, FlatButton.Kind.Secondary); Look.Add(t, close); CancelButton = close;
            revealTimer.Tick += delegate { HideSecret(); };
            Deactivate += delegate { HideSecret(); };
            clipboard.Changed += ClipboardChanged;
            FormClosing += delegate(object sender, FormClosingEventArgs e)
            {
                HideSecret();
                if (!clipboard.Clear()) { e.Cancel = true; copyState.Text = "Portapapeles ocupado: esperá un momento y volvé a cerrar."; }
            };
            FormClosed += delegate { clipboard.Changed -= ClipboardChanged; revealTimer.Dispose(); };
            Shown += delegate { openButton.PerformClick(); };
        }
        void ClipboardChanged()
        {
            if (!IsDisposed) copyState.Text = clipboard.Pending ? "Pegála en PASSWORD. Borrado en " + clipboard.Seconds + " s." : "La copia temporal ya no está en el portapapeles.";
        }
        void CopyUsername(string user)
        {
            if (!clipboard.Clear()) throw new InvalidOperationException("El portapapeles está ocupado.");
            Clipboard.SetText(user);
        }
    }

    /// <summary>Ficha completa de perfil Binary Telemetry (0px, medidores LED, retícula).</summary>
    internal sealed class ProfileForm : Form
    {
        static readonly System.Globalization.CultureInfo Number = new System.Globalization.CultureInfo("es-AR");
        static string N(int n) { return n.ToString("N0", Number); }
        static Label Line(string text, Font font, Color color, Padding margin)
        { return new Label { Text = text, AutoSize = true, Font = font, ForeColor = color, Margin = margin, BackColor = Color.Transparent }; }

        static Control RankBlock(string title, RankInfo r)
        {
            var panel = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Dock = DockStyle.Fill, BackColor = Look.Surface, Padding = new Padding(14, 12, 14, 14), Margin = new Padding(0, 0, 8, 0) };
            panel.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (var p = new Pen(Look.Line, 1f)) e.Graphics.DrawRectangle(p, 0, 0, panel.Width - 1, panel.Height - 1);
            };
            bool ranked = r != null && r.Ranked;
            var emblem = ranked ? EmblemCache.Get(r.Tier) : null;
            if (emblem != null)
            {
                var pic = new PictureBox { Image = emblem, SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(38, 38), Margin = new Padding(0, 0, 0, 4), BackColor = Color.Transparent };
                panel.Controls.Add(pic);
            }
            panel.Controls.Add(Line(title.ToUpperInvariant(), Look.MonoBold(7.25f), Look.Faint, new Padding(0, 0, 0, 4)));
            panel.Controls.Add(Line((ranked ? LeagueText.Tier(r.Tier, r.Division) : "SIN CLASIF.").ToUpperInvariant(), Look.Pixel(12f), ranked ? Look.TierColor(r.Tier) : Look.Faint, new Padding(0, 0, 0, 2)));
            if (ranked)
            {
                panel.Controls.Add(Line(r.Lp + " LP", Look.MonoBold(9.5f), Look.Ink, new Padding(0, 2, 0, 6)));
                int pct = r.Games > 0 ? (int)Math.Round(100.0 * r.Wins / r.Games) : 0;
                panel.Controls.Add(Line(r.Wins + "V / " + r.Losses + "D · " + pct + "%", Look.Mono(8f), Look.Muted, new Padding(0, 0, 0, 0)));
            }
            else if (r != null && r.Games > 0)
                panel.Controls.Add(Line("CLASIFICACIÓN: " + r.Games, Look.Small, Look.Muted, new Padding(0, 4, 0, 0)));
            if (r != null && LeagueText.IsRanked(r.PreviousTier))
                panel.Controls.Add(Line("ANT: " + LeagueText.Tier(r.PreviousTier, r.PreviousDivision).ToUpperInvariant(), Look.Mono(7.75f), Look.Faint, new Padding(0, 6, 0, 0)));
            return panel;
        }

        internal ProfileForm(Account a, AccountStats st)
        {
            Look.Form(this, "PERFIL :: " + a.Alias.ToUpperInvariant(), 540, 720); MaximizeBox = false;
            var t = Look.Stack(this, 24);
            var header = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Margin = new Padding(0, 0, 0, 14) };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            var icon = st == null ? null : IconCache.Get(st.IconId);
            if (icon != null)
            {
                var pic = new Panel { Size = new Size(64, 64), Margin = new Padding(0, 0, 16, 0), BackColor = Look.Bg };
                pic.Paint += delegate(object sender, PaintEventArgs e)
                {
                    var sprite = SpriteCache.Get(icon, 52, 52, true);
                    if (sprite != null) e.Graphics.DrawImageUnscaled(sprite, 6, 6);
                    Look.DrawReticle(e.Graphics, new RectangleF(4, 4, 56, 56), Look.Cyan, e.Graphics.DpiY / 96f);
                };
                header.Controls.Add(pic, 0, 0);
            }
            var names = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Margin = Padding.Empty, Anchor = AnchorStyles.Left };
            var head = Look.Heading(a.Alias, 16); head.Margin = new Padding(0, 0, 0, 0); names.Controls.Add(head);
            string region = st == null ? "" : LeagueText.RegionName(st.Region).ToUpperInvariant();
            string who = st != null && st.RiotId != null ? st.RiotId : a.Username;
            names.Controls.Add(Line(who + (region.Length > 0 ? " · " + region : ""), Look.Mono(8.5f), Look.Muted, new Padding(0, 4, 0, 0)));
            header.Controls.Add(names, icon != null ? 1 : 0, 0);
            Look.Add(t, header);

            if (st == null)
            {
                var none = Look.Label("Todavía no hay datos de esta cuenta. Entrá con esta cuenta, abrí LoL y en unos segundos aparecen acá.", false);
                none.MaximumSize = new Size(460, 0); Look.Add(t, none);
            }
            else
            {
                Look.Add(t, Line("LV." + st.Level.ToString("D3"), Look.Display(12f), Look.Ink, new Padding(0, 0, 0, 6)));
                var bar = new Panel { Height = 10, Margin = new Padding(0, 0, 0, 6), BackColor = Look.Bg };
                int progress = st.LevelProgress;
                bar.Paint += delegate(object sender, PaintEventArgs e)
                {
                    Look.DrawLedMeter(e.Graphics, new RectangleF(0, 0, bar.Width - 1, bar.Height - 1), progress / 100f, false, Look.Cyan, e.Graphics.DpiY / 96f);
                };
                Look.Add(t, bar);
                Look.Add(t, Line(progress + "% -> LV." + (st.Level + 1), Look.Mono(8f), Look.Cyan, new Padding(0, 0, 0, 16)));

                var ranks = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Margin = new Padding(0, 0, 0, 14) };
                ranks.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); ranks.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
                ranks.Controls.Add(RankBlock("Solo/Dúo", st.Solo), 0, 0);
                var flex = RankBlock("Flexible", st.Flex); flex.Margin = new Padding(8, 0, 0, 0); ranks.Controls.Add(flex, 1, 0);
                Look.Add(t, ranks);

                if (st.RecentWins + st.RecentLosses > 0)
                {
                    Look.Add(t, Look.FieldLabel("Últimas " + (st.RecentWins + st.RecentLosses) + " partidas"));
                    Look.Add(t, Line(st.RecentWins + "V / " + st.RecentLosses + "D", Look.MonoBold(9.5f), st.RecentWins >= st.RecentLosses ? Look.Green : Look.Ink, new Padding(0, 0, 0, 6)));
                }
                if (st.TopChampions != null && st.TopChampions.Count > 0)
                {
                    Look.Add(t, Look.FieldLabel("Campeones con más maestría"));
                    int i = 1;
                    foreach (var c in st.TopChampions)
                        Look.Add(t, Line(i++.ToString("D2") + "  " + c.Name.ToUpperInvariant() + "  M" + c.Level + " · " + N(c.Points) + " PTS", Look.Mono(8.5f), Look.Ink, new Padding(0, 0, 0, 3)));
                }
                var wallet = new List<string>();
                if (st.BlueEssence >= 0) wallet.Add(N(st.BlueEssence) + " BE");
                if (st.Rp >= 0) wallet.Add(N(st.Rp) + " RP");
                if (st.HonorLevel >= 0) wallet.Add("HONOR " + st.HonorLevel);
                if (wallet.Count > 0)
                {
                    Look.Add(t, Look.FieldLabel("Cuenta"));
                    Look.Add(t, Line(String.Join("  ·  ", wallet.ToArray()), Look.Mono(8.75f), Look.Ink, new Padding(0, 0, 0, 6)));
                }
                var updated = Look.Label("SYNC // " + LeagueText.Ago(st.Updated).ToUpperInvariant() + " · LECTURA LOCAL LCU.", true);
                updated.ForeColor = Look.Faint;
                updated.MaximumSize = new Size(460, 0); updated.Margin = new Padding(0, 12, 0, 4); Look.Add(t, updated);
            }

            var row = Look.Row(); row.Margin = new Padding(0, 12, 0, 0);
            string url = LeagueText.OpggUrl(st);
            if (url != null)
            {
                var openOpgg = new FlatButton(FlatButton.Kind.Primary) { Text = "Ver en OP.GG", IconName = "external" };
                openOpgg.Click += delegate { Look.Run(this, delegate { Process.Start(url); }); };
                row.Controls.Add(openOpgg);
            }
            var close = Look.Button("Cerrar", delegate { Close(); }, url == null ? FlatButton.Kind.Primary : FlatButton.Kind.Secondary); row.Controls.Add(close); CancelButton = close;
            Look.Add(t, row);
        }
    }

    /// <summary>
    /// Encabezado HUD Binary Telemetry: título pixel Silkscreen en mayúsculas, bloque cursor cian,
    /// barra de estado en vivo con LED verde pulsante y micro-telemetría hexadecimal.
    /// </summary>
    internal sealed class BrandHeader : Control
    {
        readonly Font title = Look.Display(17f), label = Look.MonoBold(7.5f), aliasFont = Look.MonoBold(9f), hexFont = Look.Mono(7.25f);
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly Timer pulse = new Timer { Interval = 33 };
        float dpi = 96f;
        string active;
        internal string Active
        {
            get { return active; }
            set { active = value; Invalidate(); if (active != null && Motion.Enabled) pulse.Start(); else pulse.Stop(); }
        }
        internal BrandHeader()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Look.Band;
            pulse.Tick += delegate
            {
                if (IsDisposed || active == null || !Visible) return;
                if ((clock.ElapsedMilliseconds % 2000) < 1200)
                {
                    float s = dpi / 96f;
                    Invalidate(new Rectangle(0, (int)(36 * s), (int)(34 * s), (int)(34 * s)));
                }
            };
        }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            using (var g = CreateGraphics()) dpi = g.DpiY;
            if (active != null && Motion.Enabled) pulse.Start();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Look.Band);
            float s = g.DpiY / 96f;
            const TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            var size = TextRenderer.MeasureText(g, "RIFT SWITCH", title, Size.Empty, flags);
            TextRenderer.DrawText(g, "RIFT SWITCH", title, new Point(0, 2), Look.Ink, flags);
            // Bloque cursor cian estilo terminal científico.
            using (var b = new SolidBrush(Look.Cyan))
                g.FillRectangle(b, size.Width + 6 * s, 5 * s, 7 * s, size.Height - 8 * s);

            // Micro-telemetría hexadecimal junto al título si hay ancho.
            float hx = size.Width + 24 * s;
            if (hx + 110 * s < Width)
            {
                string[] bytes = { "88", "BF", "89", "C1" };
                int litIdx = active != null ? (int)((clock.ElapsedMilliseconds / 1800) % 4) : -1;
                for (int i = 0; i < bytes.Length; i++)
                {
                    TextRenderer.DrawText(g, bytes[i], hexFont, new Point((int)hx, (int)(8 * s)), i == litIdx ? Look.Yellow : Look.Disabled, flags);
                    hx += 22 * s;
                }
            }

            // Franja de estado 0px con LED verde pulsante.
            float stripY = size.Height + 10 * s, stripH = 24 * s;
            string tag = active != null ? "EN USO ::" : "IDLE ::";
            var tagSize = TextRenderer.MeasureText(g, tag, label, Size.Empty, flags);
            string display = active != null ? active.ToUpperInvariant() : "SIN CUENTA ACTIVA";
            var valSize = TextRenderer.MeasureText(g, display, aliasFont, Size.Empty, flags);
            float dot = 6 * s;
            float stripW = Math.Min(Width - 2, 10 * s + dot + 8 * s + tagSize.Width + 8 * s + valSize.Width + 12 * s);
            var strip = new RectangleF(0, stripY, Math.Max(40 * s, stripW), stripH);
            using (var b = new SolidBrush(Look.Bg)) g.FillRectangle(b, strip);
            using (var p = new Pen(active != null ? Look.Green : Look.Line, 1f)) g.DrawRectangle(p, strip.X, strip.Y, strip.Width, strip.Height);

            float cx = strip.X + 9 * s + dot / 2f, cy = strip.Y + stripH / 2f;
            if (active != null && Motion.Enabled)
            {
                float t = (clock.ElapsedMilliseconds % 2000) / 1100f;
                if (t < 1f)
                {
                    float r = dot / 2f + 5f * s * Motion.Ease(t);
                    using (var p = new Pen(Motion.Alpha(Look.Green, 0.55f * (1f - t)), 1f))
                        g.DrawRectangle(p, cx - r, cy - r, r * 2, r * 2);
                }
            }
            using (var b = new SolidBrush(active != null ? Look.Green : Look.Faint)) g.FillRectangle(b, cx - dot / 2f, cy - dot / 2f, dot, dot);

            int x = (int)(cx + dot / 2f + 8 * s);
            TextRenderer.DrawText(g, tag, label, new Point(x, (int)(cy - tagSize.Height / 2f)), active != null ? Look.Green : Look.Faint, flags);
            int ax = x + tagSize.Width + (int)(6 * s);
            TextRenderer.DrawText(g, display, aliasFont, new Rectangle(ax, (int)(cy - valSize.Height / 2f), Math.Max(10, (int)(strip.Right - ax - 8 * s)), valSize.Height + 2), active != null ? Look.Ink : Look.Muted, flags | TextFormatFlags.EndEllipsis);
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { pulse.Dispose(); title.Dispose(); label.Dispose(); aliasFont.Dispose(); hexFont.Dispose(); }
            base.Dispose(disposing);
        }
    }

    internal sealed class MainForm : Form, ISwitchHost
    {
        readonly Store store;
        readonly SecretClipboard clipboard = new SecretClipboard();
        readonly AccountList list = new AccountList();
        readonly Label count, status, empty, hint;
        readonly BrandHeader brand;
        readonly DetailPanel detail = new DetailPanel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        readonly StatsPanel statsView = new StatsPanel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        readonly SegmentedControl navTabs, sortControl;
        readonly FlatButton switchButton, closeRiot;
        readonly ToolTip tips = new ToolTip();
        TableLayoutPanel body, footer, header, filters, middle;
        FlowLayoutPanel links, filterRow;
        bool wide, compact;
        readonly ContextMenuStrip cardMenu;
        readonly Font menuBoldFont = Look.MonoBold(9f);
        readonly WheelFilter wheelFilter;
        readonly Func<float, bool> busyStep;
        readonly PillSelect tierFilter = new PillSelect { AccessibleName = "Filtrar por liga", Size = new Size(216, 34) };
        readonly Timer statsTimer = new Timer { Interval = 45000 };
        readonly StatsStore stats;
        bool collecting; DateTime fastUntil = DateTime.MinValue;
        readonly List<Control> selectionActions = new List<Control>();
        readonly List<Control> busyLocked = new List<Control>();
        readonly NotifyIcon tray = new NotifyIcon();
        readonly ContextMenuStrip trayMenu = Look.Menu();
        readonly string startAccount;
        bool busy, exiting;
        SwitchEngine running;
        internal const int CopyDataTag = 0x52534657; // "RSFW"

        internal MainForm(Store model, string startWith)
        {
            store = model; startAccount = startWith;
            stats = new StatsStore(Path.GetDirectoryName(store.FilePath));
            list.StatsFor = delegate(string id) { return stats.Get(id); };
            Look.Form(this, "Rift Switch", 580, 740); StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(470, 540);
            RestoreWindow();
            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty, Padding = Padding.Empty, BackColor = Look.Bg };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); root.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); root.RowStyles.Add(new RowStyle(SizeType.AutoSize)); Controls.Add(root);

            // Encabezado HUD (#0A0A0C) con borde 1px hairline y ticks de regla.
            header = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, RowCount = 2, Padding = new Padding(24, 18, 22, 12), Margin = Padding.Empty, BackColor = Look.Band };
            header.Paint += delegate(object sender, PaintEventArgs e)
            {
                float s = e.Graphics.DpiY / 96f;
                using (var p = new Pen(Look.Line, 1f)) e.Graphics.DrawLine(p, 0, header.Height - 1, header.Width, header.Height - 1);
                Look.DrawRulerTicks(e.Graphics, 16 * s, header.Width - 16 * s, header.Height - 1, true, s);
            };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            brand = new BrandHeader { Height = 68, Dock = DockStyle.Fill, Margin = Padding.Empty };
            links = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 0), Anchor = AnchorStyles.Top | AnchorStyles.Right, BackColor = Look.Band };

            navTabs = new SegmentedControl(false) { Margin = new Padding(0, 0, 10, 0), AccessibleName = "Vista" };
            navTabs.SetItems(new[] {
                new SegmentedControl.Item { Text = "Cuentas", Icon = "accounts" },
                new SegmentedControl.Item { Text = "Estadísticas", Icon = "stats" }
            });
            navTabs.SelectedIndexChanged += delegate { ShowStats(navTabs.SelectedIndex == 1); };
            links.Controls.Add(navTabs);

            var settings = new FlatButton(FlatButton.Kind.Icon) { IconName = "settings", Margin = new Padding(0, 0, 6, 0), AccessibleName = "Ajustes" };
            settings.Click += delegate { Configure(); };
            tips.SetToolTip(settings, "Ajustes");
            links.Controls.Add(settings); busyLocked.Add(settings);

            var help = new FlatButton(FlatButton.Kind.Icon) { IconName = "help", Margin = Padding.Empty, AccessibleName = "Ayuda" };
            help.Click += delegate { Help(); };
            tips.SetToolTip(help, "Cómo se usa");
            links.Controls.Add(help);

            header.Controls.Add(brand, 0, 0); header.Controls.Add(links, 1, 0);
            root.Controls.Add(header, 0, 0);

            // Lista de cuentas sobre vacío obsidiana (#000000).
            middle = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(22, 12, 18, 4), ColumnCount = 2, RowCount = 4, Margin = Padding.Empty, BackColor = Look.Bg };
            middle.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); middle.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            middle.RowStyles.Add(new RowStyle(SizeType.AutoSize)); middle.RowStyles.Add(new RowStyle(SizeType.AutoSize)); middle.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); middle.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            count = new Label { AutoSize = true, ForeColor = Look.Ink, Font = Look.Pixel(10f), Margin = new Padding(2, 8, 0, 8), Text = "CUENTAS" };
            var add = new FlatButton(FlatButton.Kind.Tonal) { Text = "Agregar cuenta", IconName = "plus", Margin = new Padding(0, 0, 0, 8) };
            add.Click += delegate { Edit(null); };
            busyLocked.Add(add);
            middle.Controls.Add(count, 0, 0); middle.Controls.Add(add, 1, 0);

            var holder = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 0), BackColor = Look.Bg };
            list.Dock = DockStyle.Fill; holder.Controls.Add(list);
            empty = new Label { Text = "SIN CUENTAS REGISTRADAS.\n\nAGREGÁ LA PRIMERA PARA ENTRAR CON DOBLE CLIC.", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Look.Muted, BackColor = Look.Bg, Font = Look.Mono(8.75f) };
            holder.Controls.Add(empty); empty.BringToFront();

            sortControl = new SegmentedControl(true) { Margin = new Padding(0, 0, 0, 6), AccessibleName = "Ordenar cuentas" };
            sortControl.SetItems(new[] {
                new SegmentedControl.Item { Text = "Mi orden" },
                new SegmentedControl.Item { Text = "SoloQ" },
                new SegmentedControl.Item { Text = "Flex" },
                new SegmentedControl.Item { Text = "Nivel" }
            });
            sortControl.SelectedIndexChanged += delegate { SetSort(sortControl.SelectedIndex); };

            filterRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 6), Anchor = AnchorStyles.Right, BackColor = Look.Bg };
            tierFilter.Margin = Padding.Empty;
            tierFilter.SelectedChanged += delegate { SetTierFilter(); };
            RebuildTierOptions();
            filterRow.Controls.Add(tierFilter);

            filters = new TableLayoutPanel { ColumnCount = 2, RowCount = 2, AutoSize = true, Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = Look.Bg };
            filters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); filters.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            filters.Controls.Add(sortControl, 0, 0); filters.Controls.Add(filterRow, 1, 0);
            middle.Controls.Add(filters, 0, 1); middle.SetColumnSpan(filters, 2);
            middle.Controls.Add(holder, 0, 2); middle.SetColumnSpan(holder, 2);
            hint = new Label { AutoSize = true, ForeColor = Look.Faint, Font = Look.Mono(7.75f), Margin = new Padding(2, 4, 0, 4),
                Text = "DOBLE CLIC: ENTRAR // CLIC DERECHO: PERFIL, EDITAR U ORDENAR" };
            middle.Controls.Add(hint, 0, 3); middle.SetColumnSpan(hint, 2);

            body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty, Padding = Padding.Empty, BackColor = Look.Bg };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 0));
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            body.Controls.Add(middle, 0, 0); body.Controls.Add(detail, 1, 0);
            detail.Visible = false;
            detail.OpggClicked += delegate { var url = Current == null ? null : LeagueText.OpggUrl(stats.Get(Current.Id)); if (url != null) Look.Run(this, delegate { Process.Start(url); }); };
            detail.EditClicked += delegate { if (Current != null && !busy) Edit(Current); };
            detail.ShortcutClicked += delegate { CreateShortcut(); };
            var views = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = Look.Bg };
            statsView.Visible = false;
            views.Controls.Add(statsView); views.Controls.Add(body);
            root.Controls.Add(views, 0, 1);

            // Barra inferior HUD (#0A0A0C) con borde 1px hairline y CTA primario blanco -> cian.
            footer = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(22, 14, 22, 14), ColumnCount = 3, BackColor = Look.Band, Margin = Padding.Empty };
            footer.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (var p = new Pen(Look.Line, 1f)) e.Graphics.DrawLine(p, 0, 0, footer.Width, 0);
            };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            switchButton = new FlatButton(FlatButton.Kind.Primary) { Text = "Entrar", IconName = "play", Dock = DockStyle.Fill, AutoSize = false, Height = 40, Margin = new Padding(0, 0, 8, 0) };
            switchButton.Click += delegate { if (busy) CancelSwitch(); else SwitchTo(Current); };
            closeRiot = new FlatButton(FlatButton.Kind.Secondary) { Text = "Cerrar Riot", IconName = "power", Margin = Padding.Empty, MinimumSize = new Size(134, 40) };
            closeRiot.Click += delegate { CloseRiot(); };
            busyLocked.Add(closeRiot);
            footer.Controls.Add(switchButton, 0, 0); footer.SetColumnSpan(switchButton, 2); footer.Controls.Add(closeRiot, 2, 0);
            status = new Label { AutoSize = false, Dock = DockStyle.Fill, Height = 20, AutoEllipsis = true, ForeColor = Look.Muted, Font = Look.Mono(8f), Margin = new Padding(2, 8, 0, 0),
                Text = "SYS:OK // AL MINIMIZAR, RIFT SWITCH QUEDA EN LA BANDEJA." };
            footer.Controls.Add(status, 0, 1); footer.SetColumnSpan(status, 3);
            root.Controls.Add(footer, 0, 2);

            // Menú contextual de la tarjeta.
            cardMenu = Look.Menu(); cardMenu.ShowCheckMargin = false;
            cardMenu.Opening += delegate(object sender, System.ComponentModel.CancelEventArgs e)
            {
                if (Current == null || busy) { e.Cancel = true; return; }
                Motion.SuspendUpdate = true;
                BuildCardMenu();
            };
            cardMenu.Closed += delegate { Motion.SuspendUpdate = false; };
            list.ContextMenuStrip = cardMenu;
            wheelFilter = new WheelFilter(this);
            Application.AddMessageFilter(wheelFilter);
            list.SelectedIndexChanged += delegate { UpdateSelection(); UpdateDetail(); };
            list.DoubleClick += delegate { if (Current != null && !busy) SwitchTo(Current); };
            list.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (Current == null || busy) return;
                if (e.KeyCode == Keys.Enter) { e.Handled = true; SwitchTo(Current); }
                else if (e.KeyCode == Keys.F2) { e.Handled = true; Edit(Current); }
                else if (e.KeyCode == Keys.Space) { e.Handled = true; e.SuppressKeyPress = true; ShowProfile(Current); }
                else if (e.KeyCode == Keys.Delete) { e.Handled = true; Delete(); }
                else if (e.Alt && e.KeyCode == Keys.Up) { e.Handled = true; MoveAccount(-1); }
                else if (e.Alt && e.KeyCode == Keys.Down) { e.Handled = true; MoveAccount(1); }
            };
            statsTimer.Tick += delegate { PollStats(); }; statsTimer.Start();
            Shown += delegate { list.Reveal(); PollStats(); FetchMissingIcons(); };
            busyStep = delegate(float dt)
            {
                if (IsDisposed || !busy || list.BusyId == null) return false;
                list.BusyPhase = (list.BusyPhase + dt * 0.001f) % 1f;
                list.InvalidateBusy();
                return true;
            };

            tray.Icon = Icon; tray.Text = "Rift Switch"; tray.ContextMenuStrip = trayMenu; tray.Visible = true;
            tray.DoubleClick += delegate { ShowFromTray(); };
            trayMenu.Opening += delegate { Motion.SuspendUpdate = true; BuildTrayMenu(); };
            trayMenu.Closed += delegate { Motion.SuspendUpdate = false; };
            Resize += delegate { if (WindowState == FormWindowState.Minimized) { Hide(); return; } UpdateLayoutMode(); };
            Shown += delegate { UpdateLayoutMode(); };
            Shown += delegate { list.Focus(); };

            SystemEvents.SessionSwitch += SessionChanged;
            FormClosing += delegate(object sender, FormClosingEventArgs e)
            {
                if (busy && !exiting) { e.Cancel = true; SetStatus("Esperá a que termine el cambio de cuenta, o cancelalo."); return; }
                RememberWindow();
                if (!clipboard.Clear()) { e.Cancel = true; SetStatus("Portapapeles ocupado. Esperá un momento antes de cerrar."); }
            };
            FormClosed += delegate { Application.RemoveMessageFilter(wheelFilter); SystemEvents.SessionSwitch -= SessionChanged; clipboard.Dispose(); statsTimer.Dispose(); tips.Dispose(); menuBoldFont.Dispose(); tray.Visible = false; tray.Dispose(); trayMenu.Dispose(); cardMenu.Dispose(); };
            Shown += delegate
            {
                if (startAccount == null) return;
                var a = Find(startAccount);
                if (a == null) { Look.Error(this, new Exception("No hay ninguna cuenta «" + startAccount + "» en Rift Switch.")); return; }
                WindowState = FormWindowState.Minimized; SwitchTo(a);
            };
            RefreshAccounts(store.Data.ActiveAccountId);
        }

        void RebuildTierOptions()
        {
            var options = new List<PillSelect.Option> { new PillSelect.Option { Key = "", Text = "Todas las ligas" } };
            foreach (string t in LeagueText.TierKeys)
            {
                string tier = t;
                options.Add(new PillSelect.Option { Key = tier, Text = LeagueText.TierName(tier), Image = delegate { return EmblemCache.Get(tier); }, Dot = Look.TierColor(tier) });
            }
            options.Add(new PillSelect.Option { Key = "UNRANKED", Text = "Sin clasificar", Dot = Look.Faint });
            tierFilter.SetOptions(options);
        }

        sealed class WheelFilter : IMessageFilter
        {
            readonly MainForm form;
            internal WheelFilter(MainForm owner) { form = owner; }
            public bool PreFilterMessage(ref Message m)
            {
                if (m.Msg != 0x020A || form.IsDisposed || !form.Visible) return false;
                if (Form.ActiveForm != null && Form.ActiveForm != form) return false;
                int delta = (short)((m.WParam.ToInt64() >> 16) & 0xFFFF);
                if (delta == 0) return false;
                Point pt = Cursor.Position;
                if (form.statsView.Visible && form.statsView.RectangleToScreen(form.statsView.ClientRectangle).Contains(pt))
                { form.statsView.ScrollWheel(delta); return true; }
                if (form.detail.Visible && form.detail.RectangleToScreen(form.detail.ClientRectangle).Contains(pt))
                { form.detail.ScrollWheel(delta); return true; }
                if (form.list.Visible && form.list.RectangleToScreen(form.list.ClientRectangle).Contains(pt))
                { form.list.ScrollWheel(delta); return true; }
                return false;
            }
        }

        void BuildCardMenu()
        {
            cardMenu.Items.Clear();
            var a = Current;
            var enter = new ToolStripMenuItem(a.Id == store.Data.ActiveAccountId ? "ABRIR RIOT CON ESTA CUENTA" : "ENTRAR CON ESTA CUENTA", null, delegate { SwitchTo(Current); });
            enter.Font = menuBoldFont; enter.ShortcutKeyDisplayString = "Enter";
            cardMenu.Items.Add(enter);
            cardMenu.Items.Add(new ToolStripMenuItem("VER PERFIL Y RANGOS…", null, delegate { ShowProfile(Current); }) { ShortcutKeyDisplayString = "Espacio" });
            string url = LeagueText.OpggUrl(stats.Get(a.Id));
            cardMenu.Items.Add(new ToolStripMenuItem("ABRIR EN OP.GG", null, delegate { Look.Run(this, delegate { Process.Start(url); }); }) { Enabled = url != null });
            cardMenu.Items.Add(new ToolStripSeparator());
            cardMenu.Items.Add(new ToolStripMenuItem("EDITAR…", null, delegate { Edit(Current); }) { ShortcutKeyDisplayString = "F2" });
            int index = store.Data.Accounts.IndexOf(a);
            bool manual = store.Data.SortMode == 0 && String.IsNullOrEmpty(store.Data.TierFilter);
            cardMenu.Items.Add(new ToolStripMenuItem("SUBIR", null, delegate { MoveAccount(-1); }) { Enabled = manual && index > 0, ShortcutKeyDisplayString = "Alt+↑" });
            cardMenu.Items.Add(new ToolStripMenuItem("BAJAR", null, delegate { MoveAccount(1); }) { Enabled = manual && index < store.Data.Accounts.Count - 1, ShortcutKeyDisplayString = "Alt+↓" });
            cardMenu.Items.Add(new ToolStripMenuItem("CREAR ACCESO DIRECTO", null, delegate { CreateShortcut(); }));
            cardMenu.Items.Add(new ToolStripMenuItem("INGRESO ASISTIDO…", null, delegate { Assist(); }));
            cardMenu.Items.Add(new ToolStripSeparator());
            cardMenu.Items.Add(new ToolStripMenuItem("ELIMINAR…", null, delegate { Delete(); }) { Tag = "danger", ShortcutKeyDisplayString = "Supr" });
        }

        public void Progress(string text)
        {
            if (IsDisposed) return;
            BeginInvoke((Action)delegate { SetStatus(text); list.BusyText = text; list.InvalidateBusy(); tray.Text = Trim("Rift Switch: " + text, 63); });
        }
        public void SetActive(string id)
        {
            Invoke((Action)delegate
            {
                store.Data.ActiveAccountId = id;
                try { store.Save(); } catch (Exception ex) { Log.Write("No se pudo guardar la cuenta activa: " + ex.Message); }
                list.ActiveId = id; list.Invalidate(); UpdateNowPlaying(); UpdateDetail();
            });
        }
        public void SetPuuid(string id, string puuid)
        {
            Invoke((Action)delegate
            {
                var a = store.Data.Accounts.FirstOrDefault(x => x.Id == id);
                if (a == null || a.Puuid == puuid) return;
                a.Puuid = puuid;
                try { store.Save(); } catch (Exception ex) { Log.Write("No se pudo guardar el PUUID: " + ex.Message); }
            });
        }

        static string Trim(string text, int max) { return text.Length <= max ? text : text.Substring(0, max - 1) + "…"; }
        Account Find(string key)
        {
            return store.Data.Accounts.FirstOrDefault(a => String.Equals(a.Id, key, StringComparison.OrdinalIgnoreCase)) ??
                store.Data.Accounts.FirstOrDefault(a => String.Equals(a.Alias, key, StringComparison.OrdinalIgnoreCase));
        }
        void ShowFromTray() { Show(); if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal; Activate(); }
        void BuildTrayMenu()
        {
            trayMenu.Items.Clear();
            foreach (var a in store.Data.Accounts)
            {
                var account = a;
                var item = new ToolStripMenuItem((account.Alias + (String.IsNullOrEmpty(account.Game) ? "" : " [" + Games.Short(account.Game) + "]")).ToUpperInvariant());
                item.Checked = account.Id == store.Data.ActiveAccountId; item.Enabled = !busy;
                item.Click += delegate { SwitchTo(account); };
                trayMenu.Items.Add(item);
            }
            if (store.Data.Accounts.Count > 0) trayMenu.Items.Add(new ToolStripSeparator());
            if (running != null) trayMenu.Items.Add(new ToolStripMenuItem("CANCELAR CAMBIO", null, delegate { CancelSwitch(); }));
            var close = new ToolStripMenuItem("CERRAR RIOT"); close.Enabled = !busy; close.Click += delegate { CloseRiot(); }; trayMenu.Items.Add(close);
            trayMenu.Items.Add(new ToolStripMenuItem("ABRIR RIFT SWITCH", null, delegate { ShowFromTray(); }));
            trayMenu.Items.Add(new ToolStripMenuItem("SALIR", null, delegate { if (busy) { tray.ShowBalloonTip(3000, "Rift Switch", "Esperá a que termine el cambio de cuenta.", ToolTipIcon.Info); return; } exiting = true; Close(); }) { Tag = "danger" });
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x004A)
            {
                var data = (CopyData)Marshal.PtrToStructure(m.LParam, typeof(CopyData));
                if (data.dwData == (IntPtr)CopyDataTag)
                {
                    string key = data.cbData > 0 ? Marshal.PtrToStringUni(data.lpData, Math.Min(data.cbData / 2, 200)) : "";
                    BeginInvoke((Action)delegate
                    {
                        if (key.Length == 0) { ShowFromTray(); return; }
                        var a = Find(key);
                        if (a == null) { ShowFromTray(); SetStatus("No hay ninguna cuenta «" + key + "»."); } else SwitchTo(a);
                    });
                    m.Result = (IntPtr)1; return;
                }
            }
            base.WndProc(ref m);
        }
        [StructLayout(LayoutKind.Sequential)] internal struct CopyData { public IntPtr dwData; public int cbData; public IntPtr lpData; }

        void SessionChanged(object sender, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionLock && IsHandleCreated && !IsDisposed)
                BeginInvoke((Action)delegate { clipboard.Clear(); foreach (var f in OwnedForms) { var a = f as AssistForm; if (a != null) a.HideSecret(); } });
        }
        internal Account Current { get { return list.SelectedItem as Account; } }
        void AddAction(FlowLayoutPanel row, string name, EventHandler action) { var b = Look.Button(name, action, false); row.Controls.Add(b); selectionActions.Add(b); }
        void SetStatus(string message)
        {
            string upper = (message ?? "").ToUpperInvariant();
            if (status.Text == upper) return;
            status.Text = upper;
            if (Motion.Enabled) Motion.Play(140, delegate(float t) { if (!status.IsDisposed) status.ForeColor = Motion.Mix(Look.Cyan, Look.Muted, t); });
        }
        bool FilterOnFlex { get { return store.Data.SortMode == 2; } }
        RankInfo QueueOf(Account a, bool flex) { var st = stats.Get(a.Id); return st == null ? null : flex ? st.Flex : st.Solo; }
        List<Account> View()
        {
            IEnumerable<Account> view = store.Data.Accounts;
            string tier = store.Data.TierFilter ?? "";
            bool flex = FilterOnFlex;
            if (tier.Length > 0)
                view = view.Where(a =>
                {
                    var r = QueueOf(a, flex);
                    if (stats.Get(a.Id) == null) return false;
                    return tier == "UNRANKED" ? (r == null || !r.Ranked) : (r != null && r.Ranked && String.Equals(r.Tier, tier, StringComparison.OrdinalIgnoreCase));
                });
            var order = store.Data.Accounts;
            switch (store.Data.SortMode)
            {
                case 1: case 2:
                    bool byFlex = store.Data.SortMode == 2;
                    view = view.OrderByDescending(a => LeagueText.Score(QueueOf(a, byFlex)))
                        .ThenByDescending(a => { var st = stats.Get(a.Id); return st == null ? -1 : st.Level; })
                        .ThenBy(a => order.IndexOf(a));
                    break;
                case 3:
                    view = view.OrderByDescending(a => { var st = stats.Get(a.Id); return st == null ? -1 : st.Level; }).ThenBy(a => order.IndexOf(a));
                    break;
            }
            return view.ToList();
        }
        void SetSort(int mode)
        {
            if (store.Data.SortMode == mode) return;
            int old = store.Data.SortMode; store.Data.SortMode = mode;
            try { store.Save(); } catch (Exception ex) { store.Data.SortMode = old; Look.Error(this, ex); return; }
            RefreshAccounts(Current == null ? null : Current.Id, true);
        }
        void SetTierFilter()
        {
            string value = tierFilter.SelectedKey ?? "";
            if ((store.Data.TierFilter ?? "") == value) return;
            string old = store.Data.TierFilter; store.Data.TierFilter = value;
            try { store.Save(); } catch (Exception ex) { store.Data.TierFilter = old; Look.Error(this, ex); return; }
            RefreshAccounts(Current == null ? null : Current.Id, true);
        }
        void UpdateFilterControls()
        {
            sortControl.SelectedIndex = Math.Max(0, Math.Min(3, store.Data.SortMode));
            tierFilter.Caption = FilterOnFlex ? "flex" : "soloq";
            tierFilter.SelectedKey = store.Data.TierFilter ?? "";
        }
        void RefreshAccounts(string selected) { RefreshAccounts(selected, false); }
        void RefreshAccounts(string selected, bool reveal)
        {
            var view = View();
            list.ActiveId = store.Data.ActiveAccountId; list.Sessions = SessionVault.All();
            list.SetItems(view, selected, reveal);
            int total = store.Data.Accounts.Count;
            empty.Text = total == 0 ? "SIN CUENTAS REGISTRADAS.\n\nAGREGÁ LA PRIMERA PARA ENTRAR CON DOBLE CLIC." : "NINGUNA CUENTA COINCIDE CON EL FILTRO.\n\nELEGÍ «TODAS LAS LIGAS» PARA VERLAS.";
            empty.Visible = list.Count == 0; hint.Visible = list.Count > 0;
            count.Text = list.Count == total ? ("CUENTAS [" + total.ToString("D2") + "]") : ("CUENTAS [" + list.Count.ToString("D2") + "/" + total.ToString("D2") + "]");
            UpdateFilterControls(); UpdateSelection(); UpdateNowPlaying(); UpdateDetail();
        }
        void UpdateDetail()
        {
            var a = Current;
            detail.Display(a, a == null ? null : stats.Get(a.Id), a != null && a.Id == store.Data.ActiveAccountId, a != null && list.Sessions.Contains(a.Id));
        }
        void UpdateLayoutMode()
        {
            if (body == null) return;
            float s; using (var g = CreateGraphics()) s = g.DpiX / 96f;
            bool small = ClientSize.Width < 730 * s;
            if (small != compact)
            {
                compact = small;
                header.SuspendLayout(); filters.SuspendLayout();
                header.SetCellPosition(links, new TableLayoutPanelCellPosition(compact ? 0 : 1, compact ? 1 : 0));
                header.SetColumnSpan(brand, compact ? 2 : 1);
                links.Anchor = compact ? AnchorStyles.Top | AnchorStyles.Left : AnchorStyles.Top | AnchorStyles.Right;
                links.Margin = compact ? new Padding(0, 8, 0, 2) : new Padding(0, 4, 0, 0);
                filters.SetCellPosition(filterRow, new TableLayoutPanelCellPosition(compact ? 0 : 1, compact ? 1 : 0));
                filterRow.Anchor = compact ? AnchorStyles.Left : AnchorStyles.Right;
                filters.ResumeLayout(true); header.ResumeLayout(true);
            }
            bool next = ClientSize.Width >= 980 * s;
            float width = Math.Min(480 * s, Math.Max(400 * s, ClientSize.Width * 0.34f));
            if (next == wide && (!wide || Math.Abs(body.ColumnStyles[1].Width - width) < 1)) return;
            wide = next;
            body.SuspendLayout();
            body.ColumnStyles[1].Width = wide ? width : 0;
            detail.Visible = wide;
            body.ResumeLayout(true);
            footer.SuspendLayout();
            if (wide)
            {
                footer.SetCellPosition(status, new TableLayoutPanelCellPosition(0, 0)); footer.SetColumnSpan(status, 1);
                status.Margin = new Padding(2, 11, 12, 0);
                footer.SetCellPosition(closeRiot, new TableLayoutPanelCellPosition(1, 0)); closeRiot.Margin = new Padding(0, 0, 8, 0);
                footer.SetCellPosition(switchButton, new TableLayoutPanelCellPosition(2, 0)); footer.SetColumnSpan(switchButton, 1);
                switchButton.Dock = DockStyle.None; switchButton.Width = (int)(360 * s); switchButton.Margin = Padding.Empty;
            }
            else
            {
                footer.SetCellPosition(switchButton, new TableLayoutPanelCellPosition(0, 0)); footer.SetColumnSpan(switchButton, 2);
                switchButton.Dock = DockStyle.Fill; switchButton.Margin = new Padding(0, 0, 8, 0);
                footer.SetCellPosition(closeRiot, new TableLayoutPanelCellPosition(2, 0)); closeRiot.Margin = Padding.Empty;
                footer.SetCellPosition(status, new TableLayoutPanelCellPosition(0, 1)); footer.SetColumnSpan(status, 3);
                status.Margin = new Padding(2, 8, 0, 0);
            }
            footer.ResumeLayout(true);
            hint.Text = wide ? "DOBLE CLIC: ENTRAR // FLECHAS: NAVEGAR // CLIC DERECHO: ACCIONES" : "DOBLE CLIC: ENTRAR // CLIC DERECHO: PERFIL, EDITAR U ORDENAR";
            if (wide) UpdateDetail();
        }
        void RestoreWindow()
        {
            var area = Screen.PrimaryScreen.WorkingArea;
            int w = store.Data.WindowWidth, h = store.Data.WindowHeight;
            if (w < MinimumSize.Width || h < MinimumSize.Height || w > area.Width || h > area.Height)
            {
                float s; using (var g = CreateGraphics()) s = g.DpiX / 96f;
                w = area.Width >= 1300 * s ? (int)(1200 * s) : Size.Width;
                h = Math.Min(area.Height - 40, (int)(820 * s));
            }
            Size = new Size(w, h);
            if (store.Data.WindowMaximized) WindowState = FormWindowState.Maximized;
        }
        void RememberWindow()
        {
            var bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            if (bounds.Width < MinimumSize.Width || bounds.Height < MinimumSize.Height) return;
            store.Data.WindowWidth = bounds.Width; store.Data.WindowHeight = bounds.Height;
            store.Data.WindowMaximized = WindowState == FormWindowState.Maximized || (!Visible && store.Data.WindowMaximized);
            try { store.Save(); } catch { }
        }
        void UpdateSelection()
        {
            foreach (var c in selectionActions) c.Enabled = Current != null && !busy;
            foreach (var c in busyLocked) c.Enabled = !busy;
            switchButton.Enabled = busy ? running != null : Current != null;
            switchButton.IconName = busy ? "stop" : "play";
            switchButton.Text = busy ? (running != null ? "Cancelar cambio" : "Cerrando Riot…") : Current == null ? "Elegí una cuenta" :
                Current.Id == store.Data.ActiveAccountId ? "Abrir Riot · " + Current.Alias : "Entrar · " + Current.Alias;
        }
        void SetBusy(bool value)
        {
            busy = value;
            if (!busy) { list.BusyId = null; list.BusyText = null; list.Invalidate(); }
            UpdateSelection();
        }
        void UpdateNowPlaying()
        {
            var active = store.Data.Accounts.FirstOrDefault(a => a.Id == store.Data.ActiveAccountId);
            brand.Active = active == null ? null : active.Alias;
        }

        string RiotPathOrExplain()
        {
            string path = RiotClient.Detect(store.Data.RiotPath);
            if (path == null) throw new InvalidOperationException("No se encontró Riot Client. Elegí RiotClientServices.exe desde Ajustes….");
            return path;
        }

        async void SwitchTo(Account account)
        {
            if (account == null || busy) return;
            string path;
            try
            {
                path = RiotPathOrExplain();
                if (GameGuard.GameRunning()) throw new InvalidOperationException("Hay una partida abierta (LoL, VALORANT o 2XKO). Terminála y cerrá el juego antes de cambiar de cuenta.");
                if (GameGuard.LeagueClientRunning() && !store.Data.SkipLeagueCloseConfirm && account.Id != store.Data.ActiveAccountId)
                {
                    if (!Visible) ShowFromTray();
                    if (!Dialog.Confirm(this, "¿CERRAR EL CLIENTE DE LOL?", "Para entrar con " + account.Alias + " hay que cerrar League of Legends. Si estás en selección de campeones, cuenta como abandono.", "Cerrar y cambiar", "Ahora no", false)) return;
                }
            }
            catch (Exception ex) { if (!Visible) ShowFromTray(); Look.Error(this, ex); return; }

            SwitchOutcome outcome = SwitchOutcome.NeedsManual; Exception failure = null;
            var engine = new SwitchEngine(this, path, !store.Data.DisableAutoType, new List<Account>(store.Data.Accounts), store.Data.ActiveAccountId);
            running = engine; list.BusyId = account.Id; list.BusyText = "Preparando…"; list.BusyPhase = 0; SetBusy(true); Motion.Run(busyStep);
            try
            {
                await Task.Run(delegate { RiotClient.Verify(path); });
                outcome = await Task.Run(delegate { return engine.Run(account); });
            }
            catch (SwitchCanceledException) { running = null; SetBusy(false); tray.Text = "Rift Switch"; RefreshAccounts(account.Id); SetStatus("Cambio cancelado. Riot quedó como está."); return; }
            catch (Exception ex) { failure = ex; Log.Write("Error: " + ex.Message); }
            finally { running = null; SetBusy(false); tray.Text = "Rift Switch"; RefreshAccounts(account.Id); }

            if (failure != null) { if (!Visible) ShowFromTray(); SetStatus("No se completó el cambio."); Look.Error(this, failure); return; }
            if (outcome == SwitchOutcome.LoggedIn)
            {
                SetStatus("OK :: sesión activa -> " + account.Alias);
                list.Flash(account.Id);
                fastUntil = DateTime.Now.AddMinutes(4); statsTimer.Interval = 5000;
                if (!Visible) tray.ShowBalloonTip(3000, "Rift Switch", "Entraste con " + account.Alias + ".", ToolTipIcon.Info);
                return;
            }
            SetStatus("Hace falta completar el ingreso en Riot. La próxima vez entra solo.");
            if (!Visible) ShowFromTray();
            Assist(account);
        }

        async void FetchMissingIcons()
        {
            if (EmblemCache.Missing())
            {
                int emblems = await Task.Run(delegate { return EmblemCache.FetchAll(GameGuard.LeagueClientRunning() ? LeagueStats.Open() : null); });
                if (emblems > 0 && !IsDisposed) { list.Invalidate(); detail.Invalidate(); tierFilter.Invalidate(); }
            }
            var ids = store.Data.Accounts.Select(a => stats.Get(a.Id)).Where(st => st != null && st.IconId > 0 && !IconCache.Has(st.IconId)).Select(st => st.IconId).Distinct().ToList();
            if (ids.Count > 0)
            {
                int got = await Task.Run(delegate { int n = 0; foreach (int id in ids) if (IconCache.FromDataDragon(id)) n++; return n; });
                if (got > 0 && !IsDisposed) { list.Invalidate(); detail.Invalidate(); statsView.Invalidate(); }
            }
            FetchGameArt();
        }

        void ShowStats(bool show)
        {
            if (statsView.Visible == show) return;
            navTabs.SelectedIndex = show ? 1 : 0;
            if (show) statsView.SetData(store.Data.Accounts, delegate(string id) { return stats.Get(id); }, store.Data.ActiveAccountId);
            statsView.Visible = show; body.Visible = !show;
            if (show) { statsView.Animate(); statsView.Focus(); } else { list.Reveal(); list.Focus(); }
        }

        async void FetchGameArt()
        {
            var all = store.Data.Accounts.Select(a => stats.Get(a.Id)).Where(st => st != null).ToList();
            if (all.Count == 0) return;
            bool lolOpen = GameGuard.LeagueClientRunning();
            bool needIds = all.Any(st => st.TopChampions != null && st.TopChampions.Any(c => c.Id <= 0));
            var namesToIds = await Task.Run(delegate
            {
                if (!needIds) return null;
                try { return LeagueStats.ChampionIdsByName(lolOpen ? LeagueStats.Open() : null); } catch { return null; }
            });
            if (namesToIds != null)
                foreach (var st in all)
                {
                    bool changed = false;
                    foreach (var c in st.TopChampions ?? new List<ChampionMastery>())
                    {
                        int id;
                        if (c.Id <= 0 && c.Name != null && namesToIds.TryGetValue(c.Name, out id)) { c.Id = id; changed = true; }
                    }
                    if (changed) stats.Put(st);
                }
            var keys = new List<string> { GameArt.BlueEssence, GameArt.RiotPoints };
            foreach (var st in all)
            {
                if (st.HonorLevel >= 0) keys.Add(GameArt.Honor(st.HonorLevel));
                foreach (var c in st.TopChampions ?? new List<ChampionMastery>()) if (c.Id > 0) keys.Add(GameArt.Champion(c.Id));
            }
            keys = keys.Where(k => !GameArt.Has(k)).Distinct().ToList();
            if (keys.Count == 0) return;
            int got = await Task.Run(delegate { return GameArt.FetchMany(keys, lolOpen ? LeagueStats.Open() : null); });
            if (got > 0 && !IsDisposed) { detail.Invalidate(); statsView.Invalidate(); }
        }

        void ShowProfile(Account a)
        {
            if (a == null) return;
            using (var f = new ProfileForm(a, stats.Get(a.Id))) f.ShowDialog(this);
        }

        async void PollStats()
        {
            if (collecting || busy) return;
            if (statsTimer.Interval != 45000 && DateTime.Now > fastUntil) statsTimer.Interval = 45000;
            collecting = true;
            AccountStats result = null;
            try
            {
                result = await Task.Run(delegate
                {
                    if (!GameGuard.LeagueClientRunning() || GameGuard.GameRunning()) return null;
                    var lcu = LeagueStats.Open();
                    var collected = lcu == null ? null : LeagueStats.Collect(lcu);
                    if (collected != null)
                    {
                        IconCache.FromClient(lcu, collected.IconId);
                        var art = new List<string> { GameArt.BlueEssence, GameArt.RiotPoints, GameArt.Honor(Math.Max(0, collected.HonorLevel)) };
                        foreach (var c in collected.TopChampions) if (c.Id > 0) art.Add(GameArt.Champion(c.Id));
                        GameArt.FetchMany(art, lcu);
                    }
                    return collected;
                });
            }
            catch (Exception ex) { Log.Write("No se pudieron leer los datos de LoL: " + ex.Message); }
            finally { collecting = false; }
            if (result == null || IsDisposed) return;
            var owner = store.Data.Accounts.FirstOrDefault(x => String.Equals(x.Puuid, result.Puuid, StringComparison.OrdinalIgnoreCase));
            if (owner == null)
            {
                var active = store.Data.Accounts.FirstOrDefault(x => x.Id == store.Data.ActiveAccountId);
                if (active != null && String.IsNullOrEmpty(active.Puuid))
                {
                    owner = active; active.Puuid = result.Puuid;
                    try { store.Save(); } catch (Exception ex) { Log.Write("No se pudo guardar el PUUID: " + ex.Message); }
                }
            }
            if (owner == null) { Log.Write("LoL está abierto con una cuenta que no está en Rift Switch: no se guardan sus datos."); return; }
            result.AccountId = owner.Id;
            stats.Put(result);
            fastUntil = DateTime.MinValue; statsTimer.Interval = 45000;
            if (busy) { list.Invalidate(); UpdateDetail(); } else RefreshAccounts(Current == null ? null : Current.Id);
            if (statsView.Visible) statsView.SetData(store.Data.Accounts, delegate(string id) { return stats.Get(id); }, store.Data.ActiveAccountId);
        }

        void CancelSwitch()
        {
            if (running == null) return;
            running.Cancel(); SetStatus("Cancelando…");
        }

        async void CloseRiot()
        {
            if (busy) return;
            SetBusy(true);
            var engine = new SwitchEngine(this, null, false, new List<Account>(store.Data.Accounts), store.Data.ActiveAccountId);
            try { await Task.Run(delegate { engine.CloseAndSave(false); }); SetStatus("Riot cerrado. Sesión guardada."); }
            catch (Exception ex) { Look.Error(this, ex); }
            finally { SetBusy(false); RefreshAccounts(Current == null ? null : Current.Id); }
        }

        void Edit(Account account)
        {
            using (var form = new EditForm(store, account, SetStatus))
                if (form.ShowDialog(this) == DialogResult.OK)
                {
                    if (account != null)
                    {
                        var updated = store.Data.Accounts.FirstOrDefault(x => x.Id == account.Id);
                        if (updated != null && updated.Puuid == null && account.Puuid != null) stats.Remove(account.Id);
                    }
                    RefreshAccounts(account == null ? store.Data.Accounts.Last().Id : account.Id);
                }
        }
        void MoveAccount(int delta)
        {
            if (store.Data.SortMode != 0 || !String.IsNullOrEmpty(store.Data.TierFilter)) { SetStatus("Para ordenar a mano, elegí «Mi orden» y «Todas las ligas»."); return; }
            MoveAccountManual(delta);
        }
        void MoveAccountManual(int delta) { Look.Run(this, delegate { if (Current == null) return; string id = Current.Id; store.Move(Current, delta); RefreshAccounts(id, true); }); }
        void Delete()
        {
            var a = Current; if (a == null) return;
            if (!Dialog.Confirm(this, "¿ELIMINAR " + a.Alias.ToUpperInvariant() + "?", "Se borran de este equipo su contraseña, su sesión guardada y sus estadísticas. Tu cuenta de Riot no se toca.", "Eliminar", "Cancelar", true)) return;
            Look.Run(this, delegate
            {
                store.Remove(a);
                try { SessionVault.Delete(a.Id); } catch { }
                stats.Remove(a.Id);
                if (store.Data.ActiveAccountId == a.Id) { store.Data.ActiveAccountId = null; store.Save(); }
                RefreshAccounts(null); SetStatus("Cuenta, credencial y sesión eliminadas.");
            });
        }
        void CreateShortcut()
        {
            var a = Current; if (a == null) return;
            Look.Run(this, delegate
            {
                string safe = new string(a.Alias.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray()).Trim();
                string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Riot · " + safe + ".lnk");
                Shortcut.Create(file, Application.ExecutablePath, "--cuenta " + a.Id, "Entrar a Riot con " + a.Alias);
                SetStatus("Acceso directo creado: «Riot · " + safe + "».");
            });
        }
        void Assist() { Assist(Current); }
        void Assist(Account account)
        {
            Look.Run(this, delegate
            {
                if (account == null) return;
                GameGuard.Check();
                string path = RiotClient.Detect(store.Data.RiotPath);
                using (var f = new AssistForm(account, false, async delegate
                {
                    if (path == null) throw new InvalidOperationException("No se encontró Riot Client. Configurá su ruta desde Ajustes… o abrílo manualmente.");
                    await Task.Run(delegate { RiotClient.Open(path); });
                }, clipboard)) f.ShowDialog(this);
            });
        }
        void Configure()
        {
            using (var f = new Form())
            {
                Look.Form(f, "AJUSTES", 560, 500); f.MaximizeBox = false;
                var t = Look.Stack(f, 24);
                Look.Add(t, Look.Heading("AJUSTES", 16));

                var autoType = new ExpressiveSwitch("Si la sesión venció, escribir usuario y contraseña solo", !store.Data.DisableAutoType);
                var skipAsk = new ExpressiveSwitch("Cerrar el cliente de LoL sin preguntar", store.Data.SkipLeagueCloseConfirm);
                EventHandler saveFlags = delegate
                {
                    bool oldType = store.Data.DisableAutoType, oldAsk = store.Data.SkipLeagueCloseConfirm;
                    store.Data.DisableAutoType = !autoType.Checked; store.Data.SkipLeagueCloseConfirm = skipAsk.Checked;
                    try { store.Save(); } catch (Exception ex) { store.Data.DisableAutoType = oldType; store.Data.SkipLeagueCloseConfirm = oldAsk; Look.Error(f, ex); }
                };
                autoType.CheckedChanged += saveFlags; skipAsk.CheckedChanged += saveFlags;
                Look.Add(t, autoType); Look.Add(t, skipAsk);

                Look.Add(t, Look.FieldLabel("Ejecutable de Riot Client"));
                var path = new TextBox { Text = RiotClient.Detect(store.Data.RiotPath) ?? "", ReadOnly = true, AccessibleName = "Ruta del cliente" };
                Look.Add(t, new ExpressiveInput(path));
                Look.Add(t, Look.Label("Se comprueba la firma de Riot antes de abrirlo.", true));
                var row = Look.Row();
                row.Controls.Add(Look.Button("Elegir archivo…", delegate
                {
                    using (var picker = new OpenFileDialog { Filter = "Riot Client|RiotClientServices.exe", CheckFileExists = true, Title = "Elegí RiotClientServices.exe" })
                        if (picker.ShowDialog(f) == DialogResult.OK) path.Text = picker.FileName;
                }, FlatButton.Kind.Secondary));
                var verify = Look.Button("Verificar y guardar", null, FlatButton.Kind.Primary);
                var result = Look.Label("", true);
                verify.Click += async delegate
                {
                    string candidate = path.Text; verify.Enabled = false;
                    try
                    {
                        string version = await Task.Run(delegate { return RiotClient.Verify(candidate); });
                        string old = store.Data.RiotPath; store.Data.RiotPath = candidate;
                        try { store.Save(); } catch { store.Data.RiotPath = old; throw; }
                        result.Text = "FIRMA VÁLIDA :: v" + version + " · RUTA GUARDADA.";
                    }
                    catch (Exception ex) { Look.Error(f, ex); }
                    finally { if (!f.IsDisposed) verify.Enabled = true; }
                };
                row.Controls.Add(verify); Look.Add(t, row); Look.Add(t, result);
                var tools = Look.Row();
                tools.Controls.Add(Look.Button("Ver registro", delegate
                {
                    Look.Run(f, delegate { if (!File.Exists(Log.FilePath)) throw new InvalidOperationException("Todavía no hay registro."); Process.Start("notepad.exe", "\"" + Log.FilePath + "\""); });
                }, FlatButton.Kind.Secondary));
                tools.Controls.Add(Look.Button("Credenciales", delegate { Credentials(); }, FlatButton.Kind.Secondary));
                var close = Look.Button("Listo", delegate { f.Close(); }, FlatButton.Kind.Primary); tools.Controls.Add(close); f.CancelButton = close;
                Look.Add(t, tools);
                f.ShowDialog(this);
            }
        }
        void Credentials()
        {
            Look.Run(this, delegate
            {
                var own = Vault.OwnIds(); var refs = new HashSet<string>(store.Data.Accounts.Select(a => a.CredentialId), StringComparer.OrdinalIgnoreCase);
                var orphan = own.Where(id => !refs.Contains(id)).ToList(); int missing = refs.Count(id => !own.Contains(id));
                string message = "Credenciales de Rift Switch: " + own.Count + "\nCuentas sin contraseña disponible: " + missing + "\nCredenciales huérfanas: " + orphan.Count +
                    "\nSesiones guardadas: " + SessionVault.All().Count +
                    "\n\nPara cambiar una contraseña: seleccioná la cuenta > Editar.\nPara eliminarla: seleccioná la cuenta > Eliminar.\nSolo se consultan entradas RiftSwitch/account/.";
                if (orphan.Count == 0) Dialog.Info(this, "CREDENCIALES", message);
                else if (Dialog.Confirm(this, "CREDENCIALES", message + "\n\n¿Limpiar las credenciales huérfanas de Rift Switch?", "Limpiar", "Dejar como están", true))
                { foreach (string id in orphan) Vault.Delete(id); SetStatus("Credenciales huérfanas eliminadas."); }
            });
        }
        void Help()
        {
            Dialog.Guide(this, "CÓMO SE USA", new[] {
                new[] { "Cambiar de cuenta", "Doble clic en una tarjeta, Enter o el menú del ícono junto al reloj. Rift Switch cierra Riot, guarda la sesión de la cuenta que estaba y abre Riot ya adentro con la nueva. Si elegiste un juego para esa cuenta, lo abre también." },
                new[] { "Primera vez con cada cuenta", "Sin sesión guardada, Rift Switch escribe usuario y contraseña en el formulario de Riot. Si aparece captcha o código, completalo vos y dejá marcado «Stay signed in». Desde ahí entra directo." },
                new[] { "Nivel, rango y perfil", "Se leen del cliente de LoL cuando está abierto con esa cuenta. Clic derecho o Espacio sobre una tarjeta abre la ficha completa." },
                new[] { "Ordenar y filtrar", "Arriba de la lista: tu orden, SoloQ, Flex o nivel, y un filtro por liga." },
                new[] { "Atajos", "Enter entra, Espacio abre el perfil, F2 edita, Supr elimina, Alt+flechas cambia el orden. «Atajo» crea un ícono en el escritorio por cuenta." },
                new[] { "Tus datos", "Contraseñas en el Administrador de credenciales de Windows; sesiones cifradas para tu usuario en %LOCALAPPDATA%\\RiftSwitch. Con una partida abierta no se toca nada. Aplicación independiente, sin afiliación con Riot Games." } });
        }
    }

    /// <summary>Accesos directos .lnk mediante IShellLink, sin dependencias.</summary>
    internal static class Shortcut
    {
        [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLink { }
        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder file, int max, IntPtr data, int flags);
            void GetIDList(out IntPtr list);
            void SetIDList(IntPtr list);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder name, int max);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder dir, int max);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder args, int max);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey(out short hotkey);
            void SetHotkey(short hotkey);
            void GetShowCmd(out int cmd);
            void SetShowCmd(int cmd);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder path, int max, out int icon);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int icon);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, int reserved);
            void Resolve(IntPtr hwnd, int flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
        }
        internal static void Create(string file, string target, string arguments, string description)
        {
            var link = (IShellLinkW)new ShellLink();
            try
            {
                link.SetPath(target); link.SetArguments(arguments); link.SetDescription(description);
                link.SetWorkingDirectory(Path.GetDirectoryName(target)); link.SetIconLocation(target, 0);
                ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Save(file, true);
            }
            finally { Marshal.ReleaseComObject(link); }
        }
    }
}
