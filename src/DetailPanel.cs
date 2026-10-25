using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RiftSwitch
{
    /// <summary>
    /// Panel lateral (ventana ancha o maximizada) con todo sobre la cuenta seleccionada: nivel, rangos,
    /// forma reciente, maestrías y cartera. Al cambiar de cuenta, el contenido entra con un fundido.
    /// </summary>
    internal sealed class DetailPanel : Control
    {
        static readonly System.Globalization.CultureInfo Number = new System.Globalization.CultureInfo("es-AR");
        static string N(int n) { return n.ToString("N0", Number); }

        readonly Font aliasFont = Look.Display(20f), monoFont = Look.Mono(9f), labelFont = Look.MonoBold(7.5f), strongFont = Look.Strong(11f),
            bigFont = Look.Strong(14f), tierFont = Look.Serif(19f), textFont = Look.Text(9.5f), initialsFont = Look.Display(24f), smallMono = Look.Mono(8f);
        readonly FlowLayoutPanel actions;
        readonly Button opgg, edit, shortcut;
        readonly Func<float, bool> step;
        Account account; AccountStats stats; bool active, saved;
        float reveal = 1f, scroll, scrollTarget, contentHeight;
        float dpi = 96;

        internal event EventHandler OpggClicked, EditClicked, ShortcutClicked;

        internal DetailPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Look.Surface;
            actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Look.Surface, Padding = new Padding(22, 12, 12, 14), WrapContents = false };
            opgg = Look.Button("Ver en OP.GG", delegate { if (OpggClicked != null) OpggClicked(this, EventArgs.Empty); }, FlatButton.Kind.Secondary);
            edit = Look.Button("Editar", delegate { if (EditClicked != null) EditClicked(this, EventArgs.Empty); }, FlatButton.Kind.Quiet);
            shortcut = Look.Button("Crear atajo", delegate { if (ShortcutClicked != null) ShortcutClicked(this, EventArgs.Empty); }, FlatButton.Kind.Quiet);
            actions.Controls.Add(opgg); actions.Controls.Add(edit); actions.Controls.Add(shortcut);
            actions.Paint += delegate(object sender, PaintEventArgs e) { using (var p = new Pen(Look.Line)) e.Graphics.DrawLine(p, 0, 0, actions.Width, 0); };
            Controls.Add(actions);
            step = Step;
        }
        float S { get { return dpi / 96f; } }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); using (var g = CreateGraphics()) dpi = g.DpiY; }

        /// <summary>Muestra una cuenta. Si es otra distinta de la actual, el contenido entra con un fundido.</summary>
        internal void Display(Account a, AccountStats st, bool isActive, bool hasSession)
        {
            bool changed = account == null || a == null || account.Id != a.Id;
            account = a; stats = st; active = isActive; saved = hasSession;
            opgg.Enabled = LeagueText.OpggUrl(st) != null;
            actions.Visible = a != null;
            if (changed) { scroll = scrollTarget = 0; if (Motion.Enabled && IsHandleCreated) { reveal = 0; Motion.Run(step); } else reveal = 1; }
            Invalidate();
        }
        bool Step(float dt)
        {
            if (IsDisposed) return false;
            reveal = Motion.Toward(reveal, 1, dt, 320);
            scroll = Motion.Glide(scroll, scrollTarget, dt, 55);
            Invalidate();
            return reveal < 1 || scroll != scrollTarget;
        }
        float ViewHeight { get { return Height - (actions.Visible ? actions.Height : 0); } }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            float max = Math.Max(0, contentHeight - ViewHeight);
            scrollTarget = Math.Max(0, Math.Min(max, scrollTarget - e.Delta / 120f * 60 * S));
            Motion.Run(step);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var p = new Pen(Look.Line)) g.DrawLine(p, 0, 0, 0, Height);
            float view = ViewHeight;
            if (reveal >= 0.999f) { DrawContent(g, -scroll); }
            else
            {
                // El contenido nuevo aparece subiendo unos píxeles mientras se vuelve opaco.
                int w = Math.Max(1, Width), h = Math.Max(1, (int)view);
                using (var bmp = new Bitmap(w, h))
                {
                    bmp.SetResolution(g.DpiX, g.DpiY);
                    using (var bg = Graphics.FromImage(bmp)) { bg.Clear(BackColor); bg.SmoothingMode = SmoothingMode.AntiAlias; DrawContent(bg, -scroll); }
                    float t = Motion.Ease(reveal);
                    var matrix = new System.Drawing.Imaging.ColorMatrix { Matrix33 = t };
                    using (var attributes = new System.Drawing.Imaging.ImageAttributes())
                    {
                        attributes.SetColorMatrix(matrix);
                        g.DrawImage(bmp, new Rectangle(0, (int)((1 - t) * 14 * S), w, h), 0, 0, w, h, GraphicsUnit.Pixel, attributes);
                    }
                }
            }
            using (var p = new Pen(Look.Line)) g.DrawLine(p, 0, 0, 0, Height);
            if (contentHeight > view + 1 && scroll < contentHeight - view - 1)
                using (var b = new LinearGradientBrush(new RectangleF(0, view - 24 * S, Width, 24 * S), Color.FromArgb(0, BackColor), BackColor, LinearGradientMode.Vertical))
                    g.FillRectangle(b, 1, view - 24 * S, Width - 1, 24 * S);
        }

        void Write(Graphics g, string text, Font font, Color color, float x, float y, float width)
        {
            TextRenderer.DrawText(g, text, font, new Rectangle((int)x, (int)y, (int)Math.Max(10, width), (int)(font.GetHeight(g) * 1.6f)), color, TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
        float Caption(Graphics g, string text, float x, float y)
        {
            Write(g, text.ToUpperInvariant(), labelFont, Look.Faint, x, y, Width);
            return y + 18 * S;
        }

        void DrawContent(Graphics g, float offset)
        {
            float s = S, pad = 28 * s, x = pad, w = Width - pad * 2;
            float y = 30 * s + offset;
            if (account == null)
            {
                TextRenderer.DrawText(g, "Elegí una cuenta para ver su detalle.", textFont, new Rectangle(0, 0, Width, (int)ViewHeight), Look.Faint, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                contentHeight = 0; return;
            }
            var st = stats;

            // Encabezado: avatar grande, alias, Riot ID y estado.
            float d = 84 * s;
            var avatar = new RectangleF(x, y, d, d);
            var icon = st == null ? null : IconCache.Get(st.IconId);
            if (icon != null)
            {
                var clip = g.Clip;
                using (var circle = new GraphicsPath()) { circle.AddEllipse(avatar); g.SetClip(circle, CombineMode.Intersect); g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(icon, avatar); }
                g.Clip = clip;
            }
            else
            {
                using (var b = new SolidBrush(Look.Soft)) g.FillEllipse(b, avatar);
                string initials = account.Alias.Length >= 2 ? account.Alias.Substring(0, 2).ToUpperInvariant() : account.Alias.ToUpperInvariant();
                TextRenderer.DrawText(g, initials, initialsFont, Rectangle.Round(avatar), Look.Forest, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            if (active) using (var p = new Pen(Look.Accent, 2.5f * s)) g.DrawEllipse(p, RectangleF.Inflate(avatar, 4 * s, 4 * s));
            if (st != null && st.Level > 0)
            {
                string lvl = st.Level.ToString();
                var size = TextRenderer.MeasureText(lvl, labelFont);
                var badge = new RectangleF(avatar.X + (d - (size.Width + 14 * s)) / 2, avatar.Bottom - 8 * s, size.Width + 14 * s, 20 * s);
                using (var path = Look.Round(badge, badge.Height / 2)) { using (var b = new SolidBrush(Look.Forest)) g.FillPath(b, path); using (var p = new Pen(BackColor, 2 * s)) g.DrawPath(p, path); }
                TextRenderer.DrawText(g, lvl, labelFont, Rectangle.Round(badge), Look.OnDark, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            float tx = avatar.Right + 20 * s, tw = Width - tx - pad;
            float ty = y + 6 * s;
            Write(g, account.Alias, aliasFont, Look.Ink, tx, ty, tw); ty += 36 * s;
            string region = st == null ? "" : LeagueText.RegionName(st.Region);
            Write(g, (st != null && st.RiotId != null ? st.RiotId : account.Username) + (region.Length > 0 ? "   " + region : ""), monoFont, Look.Muted, tx, ty, tw); ty += 26 * s;
            if (active)
            {
                var size = TextRenderer.MeasureText("EN USO", labelFont);
                var pill = new RectangleF(tx, ty, size.Width + 28 * s, 22 * s);
                using (var path = Look.Round(pill, pill.Height / 2)) using (var b = new SolidBrush(Look.Soft)) g.FillPath(b, path);
                using (var b = new SolidBrush(Look.Accent)) g.FillEllipse(b, pill.X + 10 * s, pill.Y + 8 * s, 6 * s, 6 * s);
                TextRenderer.DrawText(g, "EN USO", labelFont, new Rectangle((int)(pill.X + 20 * s), (int)pill.Y, size.Width + 4, (int)pill.Height), Look.AccentDeep, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            y = Math.Max(avatar.Bottom + 22 * s, ty + 30 * s);

            // Sesión.
            float dot = 8 * s;
            if (saved) using (var b = new SolidBrush(Look.Accent)) g.FillEllipse(b, x, y + 5 * s, dot, dot);
            else using (var p = new Pen(Look.Faint, 1.3f * s)) g.DrawEllipse(p, x, y + 5 * s, dot, dot);
            Write(g, saved ? "Sesión guardada: entra directo, sin contraseña." : "Sin sesión guardada: la próxima vez escribe la contraseña.", textFont, Look.Muted, x + dot + 10 * s, y, w - dot - 10 * s);
            y += 34 * s;

            if (st == null)
            {
                string message = account.Game == Games.Valorant
                    ? "Esta cuenta abre VALORANT. Si alguna vez entrás a LoL con ella, acá van a aparecer su nivel y sus rangos."
                    : "Todavía no hay datos de LoL. Entrá con esta cuenta y abrí League of Legends: en unos segundos aparecen acá.";
                var box = new RectangleF(x, y, w, 80 * s);
                using (var path = Look.Round(box, 14 * s)) { using (var b = new SolidBrush(Look.Bg)) g.FillPath(b, path); }
                TextRenderer.DrawText(g, message, textFont, Rectangle.Round(RectangleF.Inflate(box, -16 * s, -12 * s)), Look.Muted, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                contentHeight = y + 100 * s - offset;
                return;
            }

            // Nivel con barra de progreso.
            y = Caption(g, "Nivel", x, y);
            Write(g, st.Level.ToString(), bigFont, Look.Ink, x, y, w);
            string next = st.LevelProgress + "% para el " + (st.Level + 1);
            var nextSize = TextRenderer.MeasureText(next, smallMono);
            Write(g, next, smallMono, Look.Faint, x + w - nextSize.Width, y + 6 * s, nextSize.Width + 4);
            y += 30 * s;
            var track = new RectangleF(x, y, w, 6 * s);
            using (var path = Look.Round(track, 3 * s)) using (var b = new SolidBrush(Look.Soft)) g.FillPath(b, path);
            if (st.LevelProgress > 0)
                using (var path = Look.Round(new RectangleF(x, y, Math.Max(6 * s, w * st.LevelProgress / 100f), 6 * s), 3 * s)) using (var b = new SolidBrush(Look.Accent)) g.FillPath(b, path);
            y += 30 * s;

            // Rangos lado a lado.
            float colW = (w - 12 * s) / 2;
            float h1 = DrawRank(g, "Solo/Dúo", st.Solo, x, y, colW);
            float h2 = DrawRank(g, "Flexible", st.Flex, x + colW + 12 * s, y, colW);
            y += Math.Max(h1, h2) + 18 * s;

            // Forma reciente: una ficha por partida, la más reciente a la izquierda.
            string form = st.RecentForm;
            if (String.IsNullOrEmpty(form) && st.RecentWins + st.RecentLosses > 0) form = new string('V', st.RecentWins) + new string('D', st.RecentLosses);
            if (!String.IsNullOrEmpty(form))
            {
                y = Caption(g, "Últimas " + form.Length + " partidas", x, y);
                float cell = Math.Min(30 * s, (w - (form.Length - 1) * 5 * s) / form.Length);
                for (int i = 0; i < form.Length; i++)
                {
                    bool win = form[i] == 'V';
                    var r = new RectangleF(x + i * (cell + 5 * s), y, cell, cell);
                    using (var path = Look.Round(r, 8 * s))
                    {
                        if (win) using (var b = new SolidBrush(Look.Accent)) g.FillPath(b, path);
                        else using (var p = new Pen(Look.Line, 1.3f * s)) g.DrawPath(p, path);
                    }
                    TextRenderer.DrawText(g, win ? "V" : "D", labelFont, Rectangle.Round(r), win ? Look.OnDark : Look.Faint, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }
                y += cell + 10 * s;
                Write(g, st.RecentWins + " victorias, " + st.RecentLosses + " derrotas" + (form.Length > 0 ? "   la más reciente a la izquierda" : ""), smallMono, Look.Faint, x, y, w);
                y += 26 * s;
            }

            // Campeones con más maestría.
            if (st.TopChampions != null && st.TopChampions.Count > 0)
            {
                y = Caption(g, "Más jugados", x, y);
                int i = 1;
                foreach (var c in st.TopChampions)
                {
                    // Retrato del campeón (si ya se descargó) en un cuadrado redondeado.
                    float pd = 30 * s;
                    var portrait = new RectangleF(x, y - 3 * s, pd, pd);
                    var art = c.Id > 0 ? GameArt.Get(GameArt.Champion(c.Id)) : null;
                    if (art != null)
                    {
                        var clip = g.Clip;
                        using (var path = Look.Round(portrait, 8 * s)) { g.SetClip(path, CombineMode.Intersect); g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.DrawImage(art, portrait); }
                        g.Clip = clip;
                    }
                    else
                    {
                        using (var path = Look.Round(portrait, 8 * s)) using (var b = new SolidBrush(Look.Bg)) g.FillPath(b, path);
                        TextRenderer.DrawText(g, i.ToString(), smallMono, Rectangle.Round(portrait), Look.Faint, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                    }
                    Write(g, c.Name, strongFont, Look.Ink, x + pd + 12 * s, y + 1 * s, w * 0.45f);
                    string pts = N(c.Points) + " pts";
                    var ps = TextRenderer.MeasureText(pts, smallMono);
                    Write(g, pts, smallMono, Look.Muted, x + w - ps.Width, y + 4 * s, ps.Width + 4);
                    Write(g, "nivel " + c.Level, smallMono, Look.Faint, x + w * 0.55f, y + 4 * s, w * 0.22f);
                    y += 36 * s; i++;
                }
                y += 14 * s;
            }

            // Cartera y honor en tres fichas.
            var tiles = new List<KeyValuePair<string, string>>();
            var tileArt = new List<string>();
            if (st.BlueEssence >= 0) { tiles.Add(new KeyValuePair<string, string>(N(st.BlueEssence), "esencia azul")); tileArt.Add(GameArt.BlueEssence); }
            if (st.Rp >= 0) { tiles.Add(new KeyValuePair<string, string>(N(st.Rp), "RP")); tileArt.Add(GameArt.RiotPoints); }
            if (st.HonorLevel >= 0) { tiles.Add(new KeyValuePair<string, string>(st.HonorLevel.ToString(), "honor")); tileArt.Add(GameArt.Honor(st.HonorLevel)); }
            if (tiles.Count > 0)
            {
                y = Caption(g, "Cuenta", x, y);
                float tw2 = (w - (tiles.Count - 1) * 10 * s) / tiles.Count;
                for (int i = 0; i < tiles.Count; i++)
                {
                    var r = new RectangleF(x + i * (tw2 + 10 * s), y, tw2, 62 * s);
                    using (var path = Look.Round(r, 14 * s)) { using (var b = new SolidBrush(Look.Bg)) g.FillPath(b, path); }
                    Write(g, tiles[i].Key, bigFont, Look.Ink, r.X + 14 * s, r.Y + 10 * s, r.Width - 20 * s);
                    Write(g, tiles[i].Value, smallMono, Look.Faint, r.X + 14 * s, r.Y + 38 * s, r.Width - 20 * s);
                    // Ícono oficial de la moneda o del honor en la esquina de la ficha.
                    var icon2 = GameArt.Get(tileArt[i]);
                    if (icon2 != null)
                    {
                        float id2 = 24 * s;
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.DrawImage(icon2, new RectangleF(r.Right - id2 - 10 * s, r.Y + 10 * s, id2, id2));
                    }
                }
                y += 62 * s + 24 * s;
            }
            Write(g, "Actualizado " + LeagueText.Ago(st.Updated), smallMono, Look.Faint, x, y, w);
            y += 30 * s;
            contentHeight = y - offset;
        }

        /// <summary>Bloque de una cola: liga en Newsreader cursiva, LP, barra de victorias y temporada anterior.</summary>
        float DrawRank(Graphics g, string title, RankInfo r, float x, float y, float w)
        {
            float s = S;
            float h = 142 * s;
            var box = new RectangleF(x, y, w, h);
            using (var path = Look.Round(box, 16 * s))
            {
                using (var b = new SolidBrush(Look.Bg)) g.FillPath(b, path);
            }
            float ix = x + 16 * s, iw = w - 32 * s;
            y += 14 * s;
            bool ranked = r != null && r.Ranked;
            // Emblema de la liga junto al título del bloque; el nombre de la liga queda con todo el ancho.
            var emblem = ranked ? EmblemCache.Get(r.Tier) : null;
            float titleX = ix;
            if (emblem != null)
            {
                float d = 30 * s;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(emblem, new RectangleF(ix - 3 * s, y - 6 * s, d, d));
                titleX += d + 2 * s;
            }
            Write(g, title.ToUpperInvariant(), labelFont, Look.Faint, titleX, y + 2 * s, ix + iw - titleX); y += 26 * s;
            Write(g, ranked ? LeagueText.Tier(r.Tier, r.Division) : "Sin clasificar", tierFont, ranked ? LeagueText.Color(r.Tier) : Look.Faint, ix, y, iw); y += 34 * s;
            if (ranked)
            {
                Write(g, r.Lp + " LP", strongFont, Look.Ink, ix, y, iw); y += 26 * s;
                if (r.Games > 0)
                {
                    float pct = (float)r.Wins / r.Games;
                    var track = new RectangleF(ix, y, iw, 4 * s);
                    using (var path = Look.Round(track, 2 * s)) using (var b = new SolidBrush(Look.Line)) g.FillPath(b, path);
                    using (var path = Look.Round(new RectangleF(ix, y, Math.Max(4 * s, iw * pct), 4 * s), 2 * s)) using (var b = new SolidBrush(Look.Accent)) g.FillPath(b, path);
                    y += 10 * s;
                    Write(g, r.Wins + "V " + r.Losses + "D  " + (int)Math.Round(pct * 100) + "%", smallMono, Look.Muted, ix, y, iw);
                }
            }
            else if (r != null && LeagueText.IsRanked(r.PreviousTier))
                Write(g, "Temporada anterior: " + LeagueText.Tier(r.PreviousTier, r.PreviousDivision), smallMono, Look.Faint, ix, y, iw);
            return h;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { aliasFont.Dispose(); monoFont.Dispose(); labelFont.Dispose(); strongFont.Dispose(); bigFont.Dispose(); tierFont.Dispose(); textFont.Dispose(); initialsFont.Dispose(); smallMono.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
