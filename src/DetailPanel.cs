using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace RiftSwitch
{
    /// <summary>
    /// Panel lateral de telemetría Binary Telemetry: superficie obsidiana (#0A0A0C), borde 1px hairline,
    /// marcas de regla, medidores LED segmentados, guías punteadas y acciones HUD de 0px.
    /// </summary>
    internal sealed class DetailPanel : Control
    {
        static readonly System.Globalization.CultureInfo Number = new System.Globalization.CultureInfo("es-AR");
        static string N(int n) { return n.ToString("N0", Number); }

        readonly Font aliasFont = Look.Display(14f), monoFont = Look.Mono(8.5f), labelFont = Look.MonoBold(7.25f), strongFont = Look.MonoBold(9.5f),
            bigFont = Look.Display(13f), tierFont = Look.Pixel(12f), textFont = Look.Mono(8.5f), initialsFont = Look.Display(18f), smallMono = Look.Mono(7.75f);
        readonly FlowLayoutPanel actions;
        readonly FlatButton opgg, edit, shortcut;
        readonly Func<float, bool> step;
        Account account; AccountStats stats; bool active, saved;
        float reveal = 1f, revealV, scroll, scrollTarget, contentHeight;
        float dpi = 96;

        internal event EventHandler OpggClicked, EditClicked, ShortcutClicked;

        internal DetailPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Look.Band;
            actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, BackColor = Look.Band, Padding = new Padding(20, 12, 16, 14), WrapContents = false };
            opgg = new FlatButton(FlatButton.Kind.Tonal) { Text = "OP.GG", IconName = "external" };
            opgg.Click += delegate { if (OpggClicked != null) OpggClicked(this, EventArgs.Empty); };
            edit = new FlatButton(FlatButton.Kind.Quiet) { Text = "EDITAR", IconName = "edit" };
            edit.Click += delegate { if (EditClicked != null) EditClicked(this, EventArgs.Empty); };
            shortcut = new FlatButton(FlatButton.Kind.Quiet) { Text = "ATAJO", IconName = "shortcut" };
            shortcut.Click += delegate { if (ShortcutClicked != null) ShortcutClicked(this, EventArgs.Empty); };
            actions.Controls.Add(opgg); actions.Controls.Add(edit); actions.Controls.Add(shortcut);
            actions.Paint += delegate(object sender, PaintEventArgs e)
            {
                using (var p = new Pen(Look.Line, 1f))
                {
                    e.Graphics.DrawLine(p, 0, 0, actions.Width, 0);
                    e.Graphics.DrawLine(p, 0, 0, 0, actions.Height);
                }
            };
            Controls.Add(actions);
            step = Step;
        }

        float S { get { return dpi / 96f; } }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); using (var g = CreateGraphics()) dpi = g.DpiY; }

        internal void Display(Account a, AccountStats st, bool isActive, bool hasSession)
        {
            bool changed = account == null || a == null || account.Id != a.Id;
            account = a; stats = st; active = isActive; saved = hasSession;
            opgg.Enabled = LeagueText.OpggUrl(st) != null;
            actions.Visible = a != null;
            if (changed) { scroll = scrollTarget = 0; if (Motion.Enabled && IsHandleCreated) { reveal = 0; revealV = 0; Motion.Run(step); } else { reveal = 1; revealV = 0; } }
            Invalidate();
        }
        bool Step(float dt)
        {
            if (IsDisposed) return false;
            bool m1 = Motion.Snap(ref reveal, ref revealV, 1f, dt);
            float sc = Motion.Glide(scroll, scrollTarget, dt, 38);
            bool m2 = sc != scroll;
            scroll = sc;
            Motion.Invalidate(this);
            return m1 || m2;
        }
        float ViewHeight { get { return Math.Max(40, Height - (actions.Visible ? actions.Height : 0)); } }
        internal void ScrollWheel(int delta)
        {
            float max = Math.Max(0, contentHeight - ViewHeight);
            if (max <= 0.5f) return;
            scrollTarget = Math.Max(0, Math.Min(max, scrollTarget - delta / 120f * 84 * S));
            Motion.Run(step);
        }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); ScrollWheel(e.Delta); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Look.Band);
            float s = S;
            using (var p = new Pen(Look.Line, 1f))
                g.DrawLine(p, 0, 0, 0, Height);

            float viewH = ViewHeight;
            var viewRect = new RectangleF(1, 0, Math.Max(1, Width - 1), Math.Max(1, viewH));
            var oldClip = g.Clip;
            g.SetClip(viewRect);
            float slideY = (1f - reveal) * 10f * s;
            DrawContent(g, -scroll + slideY);
            g.Clip = oldClip;

            // Indicador de scroll discreto cuando el contenido excede la altura visible.
            float max = Math.Max(0, contentHeight - viewH);
            if (max > 1f)
            {
                float track = viewH - 12 * s;
                float hh = Math.Max(32 * s, track * viewH / Math.Max(1f, contentHeight));
                float ty = 6 * s + (track - hh) * Math.Max(0f, Math.Min(1f, scroll / max));
                using (var b = new SolidBrush(Look.Tick))
                    g.FillRectangle(b, Width - 5 * s, ty, 3 * s, hh);
            }
        }

        void Write(Graphics g, string text, Font font, Color color, float x, float y, float width)
        {
            TextRenderer.DrawText(g, text, font, new Rectangle((int)x, (int)y, (int)Math.Max(10, width), (int)(font.GetHeight(g) * 1.6f)), color, TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
        float Caption(Graphics g, string text, float x, float y, float w)
        {
            string cap = "// " + text.ToUpperInvariant();
            Write(g, cap, labelFont, Look.Faint, x, y, w);
            Look.DrawDashedLine(g, x, y + 16 * S, x + w, y + 16 * S, Look.Line, 1f);
            return y + 22 * S;
        }

        void DrawContent(Graphics g, float offset)
        {
            float s = S, pad = 20 * s, x = pad, w = Width - pad * 2;
            float y = 20 * s + offset;
            if (account == null)
            {
                TextRenderer.DrawText(g, "SELECCIONÁ UNA CUENTA PARA INSPECCIONAR.", textFont, new Rectangle(0, 0, Width, (int)ViewHeight), Look.Faint, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                contentHeight = 0; return;
            }
            var st = stats;

            // Encabezado: avatar (retícula si activo, cuadrado 0px si no), alias HUD y Riot ID.
            float d = 72 * s;
            var avatar = new RectangleF(x, y, d, d);
            var icon = st == null ? null : IconCache.Get(st.IconId);
            if (icon != null)
            {
                int id = Math.Max(1, (int)Math.Round(d));
                var sprite = SpriteCache.Get(icon, id, id, active);
                if (sprite != null) g.DrawImageUnscaled(sprite, (int)Math.Round(avatar.X), (int)Math.Round(avatar.Y));
            }
            else
            {
                using (var b = new SolidBrush(Look.SurfaceControl))
                {
                    if (active) g.FillEllipse(b, avatar); else g.FillRectangle(b, avatar);
                }
                string initials = account.Alias.Length >= 2 ? account.Alias.Substring(0, 2).ToUpperInvariant() : account.Alias.ToUpperInvariant();
                TextRenderer.DrawText(g, initials, initialsFont, Rectangle.Round(avatar), active ? Look.Green : Look.Ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            if (active) Look.DrawReticle(g, RectangleF.Inflate(avatar, 4f * s, 4f * s), Look.Green, s);
            else using (var p = new Pen(Look.Line, 1f)) g.DrawRectangle(p, avatar.X, avatar.Y, avatar.Width, avatar.Height);

            float tx = avatar.Right + 16 * s, tw = Width - pad - tx;
            float ty = y + 2 * s;
            Write(g, account.Alias.ToUpperInvariant(), aliasFont, Look.Ink, tx, ty, tw); ty += 28 * s;
            string region = st == null ? "" : LeagueText.RegionName(st.Region).ToUpperInvariant();
            Write(g, (st != null && st.RiotId != null ? st.RiotId : account.Username) + (region.Length > 0 ? " · " + region : ""), monoFont, Look.Muted, tx, ty, tw); ty += 22 * s;
            if (active)
            {
                var size = TextRenderer.MeasureText(g, "EN USO", labelFont);
                var pill = new RectangleF(tx, ty, size.Width + 22 * s, 20 * s);
                using (var b = new SolidBrush(Look.Bg)) g.FillRectangle(b, pill);
                using (var p = new Pen(Look.Green, 1f)) g.DrawRectangle(p, pill.X, pill.Y, pill.Width, pill.Height);
                using (var b = new SolidBrush(Look.Green)) g.FillRectangle(b, pill.X + 7 * s, pill.Y + 7 * s, 5 * s, 5 * s);
                TextRenderer.DrawText(g, "EN USO", labelFont, new Rectangle((int)(pill.X + 16 * s), (int)pill.Y, size.Width + 4, (int)pill.Height), Look.Green, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            y = Math.Max(avatar.Bottom + 18 * s, ty + 26 * s);

            // Módulo de estado de sesión.
            var sessionBox = new RectangleF(x, y, w, 34 * s);
            using (var b = new SolidBrush(Look.Surface)) g.FillRectangle(b, sessionBox);
            using (var p = new Pen(Look.Line, 1f)) g.DrawRectangle(p, sessionBox.X, sessionBox.Y, sessionBox.Width, sessionBox.Height);
            using (var b = new SolidBrush(saved ? Look.Green : Look.Yellow)) g.FillRectangle(b, sessionBox.X, sessionBox.Y, 3 * s, sessionBox.Height);
            Write(g, saved ? "SESIÓN GUARDADA :: INGRESO DIRECTO" : "SIN SESIÓN :: USARÁ CREDENCIAL", smallMono, saved ? Look.Green : Look.Yellow, sessionBox.X + 12 * s, sessionBox.Y + 10 * s, sessionBox.Width - 20 * s);
            y += sessionBox.Height + 16 * s;

            if (st == null)
            {
                string message = account.Game == Games.Valorant
                    ? "CUENTA DE VALORANT. ABRÍ LOL CON ELLA SI QUERÉS REGISTRAR NIVEL Y RANGOS."
                    : "SIN TELEMETRÍA DE LOL. ENTRÁ CON ESTA CUENTA Y ABRÍ LEAGUE OF LEGENDS.";
                var box = new RectangleF(x, y, w, 78 * s);
                using (var b = new SolidBrush(Look.Surface)) g.FillRectangle(b, box);
                using (var p = new Pen(Look.Line, 1f)) g.DrawRectangle(p, box.X, box.Y, box.Width, box.Height);
                TextRenderer.DrawText(g, message, textFont, Rectangle.Round(RectangleF.Inflate(box, -14 * s, -12 * s)), Look.Muted, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                contentHeight = (y + 96 * s) - offset;
                return;
            }

            // Módulo de nivel con medidor LED cian.
            var lvlCard = new RectangleF(x, y, w, 66 * s);
            using (var b = new SolidBrush(Look.Surface)) g.FillRectangle(b, lvlCard);
            using (var p = new Pen(Look.Line, 1f)) g.DrawRectangle(p, lvlCard.X, lvlCard.Y, lvlCard.Width, lvlCard.Height);
            Write(g, "NIVEL", labelFont, Look.Faint, lvlCard.X + 14 * s, lvlCard.Y + 10 * s, 80 * s);
            Write(g, st.Level.ToString("D3"), bigFont, Look.Ink, lvlCard.X + 14 * s, lvlCard.Y + 24 * s, 100 * s);
            string next = st.LevelProgress + "% -> LV." + (st.Level + 1);
            var nextSize = TextRenderer.MeasureText(g, next, smallMono);
            Write(g, next, smallMono, Look.Cyan, lvlCard.Right - nextSize.Width - 14 * s, lvlCard.Y + 28 * s, nextSize.Width + 4);
            Look.DrawLedMeter(g, new RectangleF(lvlCard.X + 14 * s, lvlCard.Bottom - 15 * s, lvlCard.Width - 28 * s, 7 * s), st.LevelProgress / 100f, false, Look.Cyan, s);
            y += lvlCard.Height + 12 * s;

            // Rangos lado a lado.
            float colW = (w - 10 * s) / 2;
            float h1 = DrawRank(g, "SOLO/DÚO", st.Solo, x, y, colW);
            float h2 = DrawRank(g, "FLEXIBLE", st.Flex, x + colW + 10 * s, y, colW);
            y += Math.Max(h1, h2) + 18 * s;

            // Forma reciente cuantizada.
            string form = st.RecentForm;
            if (String.IsNullOrEmpty(form) && st.RecentWins + st.RecentLosses > 0) form = new string('V', st.RecentWins) + new string('D', st.RecentLosses);
            if (!String.IsNullOrEmpty(form))
            {
                y = Caption(g, "ÚLTIMAS " + form.Length + " PARTIDAS", x, y, w);
                float cell = Math.Min(28 * s, (w - (form.Length - 1) * 4 * s) / form.Length);
                for (int i = 0; i < form.Length; i++)
                {
                    bool win = form[i] == 'V';
                    var r = new RectangleF(x + i * (cell + 4 * s), y, cell, cell);
                    using (var b = new SolidBrush(Look.Surface)) g.FillRectangle(b, r);
                    using (var p = new Pen(win ? Look.Green : Look.Line, 1f)) g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
                    if (win) using (var b = new SolidBrush(Look.Green)) g.FillRectangle(b, r.X, r.Bottom - 2 * s, r.Width, 2 * s);
                    TextRenderer.DrawText(g, win ? "V" : "D", labelFont, Rectangle.Round(r), win ? Look.Green : Look.Faint, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }
                y += cell + 8 * s;
                Write(g, st.RecentWins + "V / " + st.RecentLosses + "D  ::  RECIENTE A LA IZQ.", smallMono, Look.Faint, x, y, w);
                y += 24 * s;
            }

            // Campeones con más maestría.
            if (st.TopChampions != null && st.TopChampions.Count > 0)
            {
                y = Caption(g, "MÁS JUGADOS", x, y, w);
                float cardH = st.TopChampions.Count * 40 * s + 12 * s;
                var champCard = new RectangleF(x, y, w, cardH);
                using (var b = new SolidBrush(Look.Surface)) g.FillRectangle(b, champCard);
                using (var p = new Pen(Look.Line, 1f)) g.DrawRectangle(p, champCard.X, champCard.Y, champCard.Width, champCard.Height);
                float cy = y + 6 * s;
                int i = 1;
                foreach (var c in st.TopChampions)
                {
                    if (i > 1) Look.DrawDashedLine(g, x + 12 * s, cy - 1, champCard.Right - 12 * s, cy - 1, Look.Line, 1f);
                    float pd = 28 * s;
                    var portrait = new RectangleF(x + 12 * s, cy + 5 * s, pd, pd);
                    var art = c.Id > 0 ? GameArt.Get(GameArt.Champion(c.Id)) : null;
                    if (art != null)
                    {
                        int pdi = Math.Max(1, (int)Math.Round(pd));
                        var sprite = SpriteCache.Get(art, pdi, pdi, false);
                        if (sprite != null) g.DrawImageUnscaled(sprite, (int)Math.Round(portrait.X), (int)Math.Round(portrait.Y));
                    }
                    else
                    {
                        using (var b = new SolidBrush(Look.SurfaceControl)) g.FillRectangle(b, portrait);
                        TextRenderer.DrawText(g, i.ToString("D2"), smallMono, Rectangle.Round(portrait), Look.Faint, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                    }
                    using (var p = new Pen(Look.Line, 1f)) g.DrawRectangle(p, portrait.X, portrait.Y, portrait.Width, portrait.Height);
                    Write(g, c.Name.ToUpperInvariant(), strongFont, Look.Ink, portrait.Right + 10 * s, cy + 5 * s, w * 0.42f);
                    Write(g, "M" + c.Level, smallMono, Look.Cyan, portrait.Right + 10 * s, cy + 21 * s, w * 0.25f);
                    string pts = N(c.Points) + " PTS";
                    var ps = TextRenderer.MeasureText(g, pts, smallMono);
                    Write(g, pts, smallMono, Look.Muted, champCard.Right - ps.Width - 12 * s, cy + 12 * s, ps.Width + 4);
                    cy += 40 * s; i++;
                }
                y += cardH + 18 * s;
            }

            // Cartera y honor.
            var tiles = new List<KeyValuePair<string, string>>();
            var tileArt = new List<string>();
            if (st.BlueEssence >= 0) { tiles.Add(new KeyValuePair<string, string>(N(st.BlueEssence), "ESENCIA AZUL")); tileArt.Add(GameArt.BlueEssence); }
            if (st.Rp >= 0) { tiles.Add(new KeyValuePair<string, string>(N(st.Rp), "RP")); tileArt.Add(GameArt.RiotPoints); }
            if (st.HonorLevel >= 0) { tiles.Add(new KeyValuePair<string, string>("H." + st.HonorLevel, "HONOR")); tileArt.Add(GameArt.Honor(st.HonorLevel)); }
            if (tiles.Count > 0)
            {
                y = Caption(g, "CUENTA", x, y, w);
                float tw2 = (w - (tiles.Count - 1) * 8 * s) / tiles.Count;
                for (int i = 0; i < tiles.Count; i++)
                {
                    var r = new RectangleF(x + i * (tw2 + 8 * s), y, tw2, 60 * s);
                    using (var b = new SolidBrush(Look.Surface)) g.FillRectangle(b, r);
                    using (var p = new Pen(Look.Line, 1f)) g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
                    Write(g, tiles[i].Key, strongFont, Look.Ink, r.X + 10 * s, r.Y + 12 * s, r.Width - 20 * s);
                    Write(g, tiles[i].Value, labelFont, Look.Faint, r.X + 10 * s, r.Y + 36 * s, r.Width - 16 * s);
                    var icon2 = GameArt.Get(tileArt[i]);
                    if (icon2 != null)
                    {
                        int id2 = Math.Max(1, (int)Math.Round(18 * s));
                        var sprite = SpriteCache.Get(icon2, id2, id2, false);
                        if (sprite != null) g.DrawImageUnscaled(sprite, (int)Math.Round(r.Right - id2 - 8 * s), (int)Math.Round(r.Y + 8 * s));
                    }
                }
                y += 60 * s + 18 * s;
            }
            Write(g, "SYNC // " + LeagueText.Ago(st.Updated).ToUpperInvariant(), smallMono, Look.Faint, x, y, w);
            y += 28 * s;
            contentHeight = y - offset;
        }

        float DrawRank(Graphics g, string title, RankInfo r, float x, float y, float w)
        {
            float s = S;
            float h = 136 * s;
            var box = new RectangleF(x, y, w, h);
            using (var b = new SolidBrush(Look.Surface)) g.FillRectangle(b, box);
            using (var p = new Pen(Look.Line, 1f)) g.DrawRectangle(p, box.X, box.Y, box.Width, box.Height);

            float ix = x + 12 * s, iw = w - 24 * s;
            y += 12 * s;
            bool ranked = r != null && r.Ranked;
            var emblem = ranked ? EmblemCache.Get(r.Tier) : null;
            float titleX = ix;
            if (emblem != null)
            {
                int d = Math.Max(1, (int)Math.Round(26 * s));
                var sprite = SpriteCache.Get(emblem, d, d, false);
                if (sprite != null) g.DrawImageUnscaled(sprite, (int)Math.Round(ix - 2 * s), (int)Math.Round(y - 4 * s));
                titleX += d + 4 * s;
            }
            Write(g, title, labelFont, Look.Faint, titleX, y + 2 * s, ix + iw - titleX); y += 26 * s;
            Write(g, (ranked ? LeagueText.Tier(r.Tier, r.Division) : "SIN CLASIF.").ToUpperInvariant(), tierFont, ranked ? Look.TierColor(r.Tier) : Look.Faint, ix, y, iw); y += 28 * s;
            if (ranked)
            {
                Write(g, r.Lp + " LP", strongFont, Look.Ink, ix, y, iw); y += 24 * s;
                if (r.Games > 0)
                {
                    float pct = (float)r.Wins / r.Games;
                    Look.DrawLedMeter(g, new RectangleF(ix, y, iw, 6 * s), pct, true, Look.Green, s);
                    y += 12 * s;
                    Write(g, r.Wins + "V " + r.Losses + "D · " + (int)Math.Round(pct * 100) + "%", smallMono, Look.Muted, ix, y, iw);
                }
            }
            else if (r != null && LeagueText.IsRanked(r.PreviousTier))
                Write(g, "ANT: " + LeagueText.Tier(r.PreviousTier, r.PreviousDivision).ToUpperInvariant(), smallMono, Look.Faint, ix, y, iw);
            return h;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { aliasFont.Dispose(); monoFont.Dispose(); labelFont.Dispose(); strongFont.Dispose(); bigFont.Dispose(); tierFont.Dispose(); textFont.Dispose(); initialsFont.Dispose(); smallMono.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
