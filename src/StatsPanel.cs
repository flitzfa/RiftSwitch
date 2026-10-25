using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace RiftSwitch
{
    /// <summary>
    /// Vista de estadísticas de todas las cuentas juntas: fichas de resumen y gráficos de barras en un solo
    /// tono (las ligas se identifican por nombre y emblema, no por color). Las barras crecen al abrir la vista.
    /// </summary>
    internal sealed class StatsPanel : Control
    {
        static readonly System.Globalization.CultureInfo Number = new System.Globalization.CultureInfo("es-AR");
        static string N(int n) { return n.ToString("N0", Number); }

        readonly Font titleFont = Look.Display(20f), sectionFont = Look.Strong(11.5f), valueFont = Look.Display(17f), textFont = Look.Text(9.5f),
            strongFont = Look.Strong(10f), monoFont = Look.Mono(8.5f), labelFont = Look.MonoBold(7.5f), tierFont = Look.Serif(15f);
        readonly Func<float, bool> step;
        List<Account> accounts = new List<Account>();
        Func<string, AccountStats> statsFor = delegate { return null; };
        string activeId;
        float grow = 1f, scroll, scrollTarget, contentHeight, dpi = 96;
        readonly List<KeyValuePair<RectangleF, string>> rows = new List<KeyValuePair<RectangleF, string>>();
        string hoverRow;

        internal StatsPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Look.Bg;
            step = Step;
        }
        float S { get { return dpi / 96f; } }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); using (var g = CreateGraphics()) dpi = g.DpiY; }

        internal void SetData(IEnumerable<Account> list, Func<string, AccountStats> stats, string active)
        {
            accounts = list.ToList(); statsFor = stats; activeId = active;
            Invalidate();
        }
        /// <summary>Las barras crecen desde cero (al abrir la vista).</summary>
        internal void Animate()
        {
            scroll = scrollTarget = 0;
            if (Motion.Enabled && IsHandleCreated) { grow = 0; Motion.Run(step); } else grow = 1;
            Invalidate();
        }
        bool Step(float dt)
        {
            if (IsDisposed) return false;
            grow = Motion.Toward(grow, 1, dt, 700);
            scroll = Motion.Glide(scroll, scrollTarget, dt, 55);
            Invalidate();
            return grow < 1 || scroll != scrollTarget;
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            float max = Math.Max(0, contentHeight - Height);
            scrollTarget = Math.Max(0, Math.Min(max, scrollTarget - e.Delta / 120f * 80 * S));
            Motion.Run(step);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            string key = null;
            foreach (var r in rows) if (r.Key.Contains(e.Location)) { key = r.Value; break; }
            if (key != hoverRow) { hoverRow = key; Invalidate(); }
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hoverRow = null; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); }

        // ---------- dibujo ----------
        void Write(Graphics g, string text, Font font, Color color, float x, float y, float width, TextFormatFlags extra = 0)
        {
            TextRenderer.DrawText(g, text, font, new Rectangle((int)x, (int)y, (int)Math.Max(4, width), (int)(font.GetHeight(g) * 1.6f)), color, TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | extra);
        }
        float Measure(string text, Font font) { return TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(BackColor); g.SmoothingMode = SmoothingMode.AntiAlias;
            rows.Clear();
            float s = S, pad = 26 * s, w = Width - pad * 2 - 6 * s;
            float y = 18 * s - scroll;
            var withStats = accounts.Where(a => statsFor(a.Id) != null).ToList();

            Write(g, "Estadísticas", titleFont, Look.Ink, pad, y, w); y += 40 * s;
            Write(g, withStats.Count + " de " + accounts.Count + " cuentas con datos de LoL", monoFont, Look.Faint, pad, y, w); y += 34 * s;
            if (withStats.Count == 0)
            {
                Write(g, "Todavía no hay datos. Entrá con tus cuentas y abrí LoL: cada una suma sus datos acá.", textFont, Look.Muted, pad, y, w);
                contentHeight = y + 60 * s + scroll; return;
            }

            // Fichas de resumen.
            var tiles = Tiles(withStats);
            // Columnas que reparten parejo: 6, 3 o 2 por fila (nunca una ficha sola colgando).
            int fit = Math.Max(1, (int)((w + 12 * s) / (170 * s + 12 * s)));
            int tcols = fit >= tiles.Count ? tiles.Count : fit >= 3 && tiles.Count % 3 == 0 ? 3 : fit >= 2 ? 2 : 1;
            float tw = (w - (tcols - 1) * 12 * s) / tcols, th = 96 * s;
            for (int i = 0; i < tiles.Count; i++)
            {
                var r = new RectangleF(pad + (i % tcols) * (tw + 12 * s), y + (i / tcols) * (th + 12 * s), tw, th);
                DrawTile(g, r, tiles[i]);
            }
            y += ((tiles.Count + tcols - 1) / tcols) * (th + 12 * s) + 14 * s;

            // Gráficos: dos columnas si hay espacio.
            int cols = w >= 860 * s ? 2 : 1;
            float cw = (w - (cols - 1) * 16 * s) / cols;
            var sections = new List<Func<Graphics, float, float, float, bool, float>>
            {
                (gr, x, yy, ww, draw) => TierChart(gr, x, yy, ww, draw, "Ligas en SoloQ", withStats, false),
                (gr, x, yy, ww, draw) => TierChart(gr, x, yy, ww, draw, "Ligas en Flex", withStats, true),
                (gr, x, yy, ww, draw) => LevelChart(gr, x, yy, ww, draw, withStats),
                (gr, x, yy, ww, draw) => WinrateChart(gr, x, yy, ww, draw, withStats),
                (gr, x, yy, ww, draw) => ChampionChart(gr, x, yy, ww, draw, withStats),
                (gr, x, yy, ww, draw) => FormChart(gr, x, yy, ww, draw, withStats),
            };
            for (int i = 0; i < sections.Count; i += cols)
            {
                float rowH = 0;
                for (int c = 0; c < cols && i + c < sections.Count; c++) rowH = Math.Max(rowH, sections[i + c](g, 0, 0, cw, false));
                for (int c = 0; c < cols && i + c < sections.Count; c++)
                {
                    float x = pad + c * (cw + 16 * s);
                    var box = new RectangleF(x, y, cw, rowH);
                    if (box.Bottom > 0 && box.Top < Height)
                    {
                        using (var path = Look.Round(box, 20 * s))
                        {
                            using (var b = new SolidBrush(Look.Surface)) g.FillPath(b, path);
                            using (var p = new Pen(Look.Line)) g.DrawPath(p, path);
                        }
                        sections[i + c](g, x, y, cw, true);
                    }
                }
                y += rowH + 16 * s;
            }
            contentHeight = y + 10 * s + scroll;
            float max = Math.Max(0, contentHeight - Height);
            if (scrollTarget > max) { scrollTarget = max; Motion.Run(step); }
            if (max > 0)
            {
                float track = Height - 8 * s, hh = Math.Max(36 * s, track * Height / contentHeight);
                var thumb = new RectangleF(Width - 8 * s, 4 * s + (track - hh) * (scroll / max), 5 * s, hh);
                using (var path = Look.Round(thumb, 2.5f * s)) using (var b = new SolidBrush(Motion.Alpha(Look.Secondary, 0.8f))) g.FillPath(b, path);
            }
        }

        sealed class Tile { internal string Label, Value, Note; internal Image Art; internal Color ValueColor; internal bool Serif; }
        List<Tile> Tiles(List<Account> list)
        {
            var tiles = new List<Tile>();
            Func<bool, Tile> best = delegate(bool flex)
            {
                Account bestAccount = null; RankInfo bestRank = null; int bestScore = -1;
                foreach (var a in list)
                {
                    var st = statsFor(a.Id); var r = flex ? st.Flex : st.Solo;
                    int score = LeagueText.Score(r);
                    if (score > bestScore) { bestScore = score; bestRank = r; bestAccount = a; }
                }
                if (bestScore < 0) return new Tile { Label = flex ? "Mejor Flex" : "Mejor SoloQ", Value = "Sin clasificar", ValueColor = Look.Faint, Serif = true };
                return new Tile { Label = flex ? "Mejor Flex" : "Mejor SoloQ", Value = LeagueText.Tier(bestRank.Tier, bestRank.Division), Note = bestAccount.Alias + ", " + bestRank.Lp + " LP", Art = EmblemCache.Get(bestRank.Tier), ValueColor = LeagueText.Color(bestRank.Tier), Serif = true };
            };
            tiles.Add(best(false)); tiles.Add(best(true));
            int soloGames = list.Sum(a => statsFor(a.Id).Solo == null ? 0 : statsFor(a.Id).Solo.Games);
            int flexGames = list.Sum(a => statsFor(a.Id).Flex == null ? 0 : statsFor(a.Id).Flex.Games);
            tiles.Add(new Tile { Label = "Partidas rankeadas", Value = N(soloGames + flexGames), Note = N(soloGames) + " en SoloQ, " + N(flexGames) + " en Flex", ValueColor = Look.Ink });
            int wins = list.Sum(a => statsFor(a.Id).Solo == null ? 0 : statsFor(a.Id).Solo.Wins);
            if (soloGames > 0) tiles.Add(new Tile { Label = "Victorias en SoloQ", Value = (int)Math.Round(100.0 * wins / soloGames) + "%", Note = N(wins) + "V " + N(soloGames - wins) + "D entre todas", ValueColor = Look.Ink });
            var be = list.Select(a => statsFor(a.Id).BlueEssence).Where(v => v >= 0).ToList();
            if (be.Count > 0) tiles.Add(new Tile { Label = "Esencia azul", Value = N(be.Sum()), Note = "sumando " + be.Count + " cuentas", Art = GameArt.Get(GameArt.BlueEssence), ValueColor = Look.Ink });
            var rp = list.Select(a => statsFor(a.Id).Rp).Where(v => v >= 0).ToList();
            if (rp.Count > 0) tiles.Add(new Tile { Label = "RP", Value = N(rp.Sum()), Note = "sumando " + rp.Count + " cuentas", Art = GameArt.Get(GameArt.RiotPoints), ValueColor = Look.Ink });
            return tiles;
        }
        void DrawTile(Graphics g, RectangleF r, Tile t)
        {
            float s = S;
            using (var path = Look.Round(r, 18 * s))
            {
                using (var b = new SolidBrush(Look.Surface)) g.FillPath(b, path);
                using (var p = new Pen(Look.Line)) g.DrawPath(p, path);
            }
            float x = r.X + 18 * s, iw = r.Width - 36 * s;
            if (t.Art != null)
            {
                float d = 34 * s;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(t.Art, new RectangleF(r.Right - d - 14 * s, r.Y + 14 * s, d, d));
                iw -= d;
            }
            Write(g, t.Label.ToUpperInvariant(), labelFont, Look.Faint, x, r.Y + 16 * s, iw);
            Write(g, t.Value, t.Serif ? tierFont : valueFont, t.ValueColor, x, r.Y + 34 * s, iw);
            if (t.Note != null) Write(g, t.Note, monoFont, Look.Muted, x, r.Y + 66 * s, r.Width - 36 * s);
        }

        /// <summary>Encabezado de sección; devuelve dónde empieza el contenido.</summary>
        float Header(Graphics g, string title, string note, float x, float y, float w, bool draw)
        {
            float s = S;
            if (draw)
            {
                Write(g, title, sectionFont, Look.Ink, x + 20 * s, y + 18 * s, w - 40 * s);
                if (note != null) Write(g, note, monoFont, Look.Faint, x + 20 * s, y + 42 * s, w - 40 * s);
            }
            return y + (note != null ? 72 : 52) * s;
        }
        /// <summary>Fila de barra horizontal: etiqueta (con imagen opcional), barra en un solo tono y valor al final.</summary>
        void BarRow(Graphics g, string key, Image art, bool roundArt, string label, Color labelColor, float fraction, string value, float x, float y, float w, float labelWidth, float? reference)
        {
            float s = S, h = 30 * s;
            var row = new RectangleF(x + 10 * s, y - 3 * s, w - 20 * s, h);
            rows.Add(new KeyValuePair<RectangleF, string>(row, key));
            if (hoverRow == key) using (var path = Look.Round(row, 10 * s)) using (var b = new SolidBrush(Look.Bg)) g.FillPath(b, path);
            float lx = x + 20 * s;
            if (art != null)
            {
                float d = 22 * s;
                var ar = new RectangleF(lx, y + (h - 6 * s - d) / 2, d, d);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                if (roundArt)
                {
                    var clip = g.Clip;
                    using (var circle = new GraphicsPath()) { circle.AddEllipse(ar); g.SetClip(circle, CombineMode.Intersect); g.DrawImage(art, ar); }
                    g.Clip = clip;
                }
                else g.DrawImage(art, ar);
                lx += d + 8 * s;
            }
            Write(g, label, strongFont, labelColor, lx, y + 3 * s, x + 20 * s + labelWidth - lx - 6 * s);
            float vw = Measure(value, monoFont) + 4;
            float bx = x + 20 * s + labelWidth, bw = Math.Max(10, w - 40 * s - labelWidth - vw - 10 * s);
            var track = new RectangleF(bx, y + 9 * s, bw, 8 * s);
            using (var path = Look.Round(track, 4 * s)) using (var b = new SolidBrush(Look.Soft)) g.FillPath(b, path);
            float fw = bw * Math.Max(0, Math.Min(1, fraction)) * Motion.Ease(grow);
            if (fw > 1) using (var path = Look.Round(new RectangleF(bx, track.Y, Math.Max(8 * s, fw), track.Height), 4 * s)) using (var b = new SolidBrush(hoverRow == key ? Look.AccentDeep : Look.Accent)) g.FillPath(b, path);
            if (reference.HasValue)
            {
                // Marca de referencia: dos trazos cortos arriba y abajo de la barra.
                float rx = bx + bw * reference.Value;
                using (var p = new Pen(Look.Muted, 1.5f * s))
                {
                    g.DrawLine(p, rx, track.Y - 5 * s, rx, track.Y - 1.5f * s);
                    g.DrawLine(p, rx, track.Bottom + 1.5f * s, rx, track.Bottom + 5 * s);
                }
            }
            Write(g, value, monoFont, Look.Muted, bx + bw + 10 * s, y + 5 * s, vw + 4);
        }

        float TierChart(Graphics g, float x, float y, float w, bool draw, string title, List<Account> list, bool flex)
        {
            float s = S;
            var counts = new int[10]; int unranked = 0;
            foreach (var a in list)
            {
                var r = flex ? statsFor(a.Id).Flex : statsFor(a.Id).Solo;
                int i = r != null && r.Ranked ? LeagueText.Index(r.Tier) : -1;
                if (i >= 0) counts[i]++; else unranked++;
            }
            int lo = Array.FindIndex(counts, c => c > 0), hi = Array.FindLastIndex(counts, c => c > 0);
            float yy = Header(g, title, "cuentas por liga", x, y, w, draw);
            int max = Math.Max(1, Math.Max(unranked, counts.Max()));
            var keys = LeagueText.TierKeys;
            // De la liga más alta a la más baja que tengas, sin saltear las del medio.
            if (lo >= 0)
                for (int i = hi; i >= lo; i--)
                {
                    if (draw) BarRow(g, title + keys[i], EmblemCache.Get(keys[i]), false, LeagueText.TierName(keys[i]), Look.Ink, (float)counts[i] / max, counts[i].ToString(), x, yy, w, 150 * s, null);
                    yy += 34 * s;
                }
            if (unranked > 0)
            {
                if (draw) BarRow(g, title + "none", null, false, "Sin clasificar", Look.Muted, (float)unranked / max, unranked.ToString(), x, yy, w, 150 * s, null);
                yy += 34 * s;
            }
            return yy - y + 14 * s;
        }

        float LevelChart(Graphics g, float x, float y, float w, bool draw, List<Account> list)
        {
            float s = S;
            float yy = Header(g, "Nivel por cuenta", null, x, y, w, draw);
            int max = Math.Max(1, list.Max(a => statsFor(a.Id).Level));
            foreach (var a in list.OrderByDescending(a => statsFor(a.Id).Level))
            {
                var st = statsFor(a.Id);
                if (draw) BarRow(g, "lvl" + a.Id, IconCache.Get(st.IconId), true, a.Alias, a.Id == activeId ? Look.Forest : Look.Ink, (float)st.Level / max, st.Level.ToString(), x, yy, w, 170 * s, null);
                yy += 34 * s;
            }
            return yy - y + 14 * s;
        }

        float WinrateChart(Graphics g, float x, float y, float w, bool draw, List<Account> list)
        {
            float s = S;
            var played = list.Where(a => statsFor(a.Id).Solo != null && statsFor(a.Id).Solo.Games > 0)
                .OrderByDescending(a => (double)statsFor(a.Id).Solo.Wins / statsFor(a.Id).Solo.Games).ToList();
            float yy = Header(g, "Victorias en SoloQ", "la línea marca el 50%", x, y, w, draw);
            if (played.Count == 0)
            {
                if (draw) Write(g, "Ninguna cuenta jugó SoloQ esta temporada.", textFont, Look.Faint, x + 20 * s, yy, w - 40 * s);
                return yy - y + 40 * s;
            }
            foreach (var a in played)
            {
                var r = statsFor(a.Id).Solo;
                float pct = (float)r.Wins / r.Games;
                if (draw) BarRow(g, "wr" + a.Id, IconCache.Get(statsFor(a.Id).IconId), true, a.Alias, Look.Ink, pct, (int)Math.Round(pct * 100) + "%  " + r.Wins + "V " + r.Losses + "D", x, yy, w, 170 * s, 0.5f);
                yy += 34 * s;
            }
            return yy - y + 14 * s;
        }

        float ChampionChart(Graphics g, float x, float y, float w, bool draw, List<Account> list)
        {
            float s = S;
            // Suma de puntos de maestría de los campeones más jugados de cada cuenta.
            var totals = new Dictionary<string, int>(); var ids = new Dictionary<string, int>(); var where = new Dictionary<string, int>();
            foreach (var a in list)
            {
                var top = statsFor(a.Id).TopChampions;
                if (top == null) continue;
                foreach (var c in top)
                {
                    if (String.IsNullOrEmpty(c.Name)) continue;
                    int v; totals.TryGetValue(c.Name, out v); totals[c.Name] = v + c.Points;
                    if (c.Id > 0) ids[c.Name] = c.Id;
                    int n; where.TryGetValue(c.Name, out n); where[c.Name] = n + 1;
                }
            }
            float yy = Header(g, "Campeones más jugados", "maestría sumando todas las cuentas", x, y, w, draw);
            if (totals.Count == 0)
            {
                if (draw) Write(g, "Sin datos de maestría todavía.", textFont, Look.Faint, x + 20 * s, yy, w - 40 * s);
                return yy - y + 40 * s;
            }
            var ordered = totals.OrderByDescending(kv => kv.Value).Take(6).ToList();
            int max = Math.Max(1, ordered[0].Value);
            foreach (var kv in ordered)
            {
                int id; ids.TryGetValue(kv.Key, out id);
                string value = N(kv.Value) + (where[kv.Key] > 1 ? "  en " + where[kv.Key] + " cuentas" : "");
                if (draw) BarRow(g, "ch" + kv.Key, id > 0 ? GameArt.Get(GameArt.Champion(id)) : null, true, kv.Key, Look.Ink, (float)kv.Value / max, value, x, yy, w, 150 * s, null);
                yy += 34 * s;
            }
            return yy - y + 14 * s;
        }

        float FormChart(Graphics g, float x, float y, float w, bool draw, List<Account> list)
        {
            float s = S;
            var withForm = list.Where(a => !String.IsNullOrEmpty(statsFor(a.Id).RecentForm) || statsFor(a.Id).RecentWins + statsFor(a.Id).RecentLosses > 0).ToList();
            float yy = Header(g, "Forma reciente", "últimas partidas, la más reciente a la izquierda", x, y, w, draw);
            if (withForm.Count == 0)
            {
                if (draw) Write(g, "Sin partidas recientes guardadas.", textFont, Look.Faint, x + 20 * s, yy, w - 40 * s);
                return yy - y + 40 * s;
            }
            foreach (var a in withForm)
            {
                var st = statsFor(a.Id);
                string form = !String.IsNullOrEmpty(st.RecentForm) ? st.RecentForm : new string('V', st.RecentWins) + new string('D', st.RecentLosses);
                if (draw)
                {
                    var row = new RectangleF(x + 10 * s, yy - 3 * s, w - 20 * s, 30 * s);
                    rows.Add(new KeyValuePair<RectangleF, string>(row, "form" + a.Id));
                    if (hoverRow == "form" + a.Id) using (var path = Look.Round(row, 10 * s)) using (var b = new SolidBrush(Look.Bg)) g.FillPath(b, path);
                    Write(g, a.Alias, strongFont, Look.Ink, x + 20 * s, yy + 3 * s, 140 * s);
                    float cell = Math.Min(20 * s, (w - 200 * s) / 10 - 4 * s), cx = x + 170 * s;
                    int shown = (int)Math.Ceiling(form.Length * Motion.Ease(grow));
                    for (int i = 0; i < shown; i++)
                    {
                        bool win = form[i] == 'V';
                        var r = new RectangleF(cx + i * (cell + 4 * s), yy + 2 * s, cell, cell);
                        using (var path = Look.Round(r, 6 * s))
                        {
                            if (win) using (var b = new SolidBrush(Look.Accent)) g.FillPath(b, path);
                            else using (var p = new Pen(Look.Line, 1.3f * s)) g.DrawPath(p, path);
                        }
                        TextRenderer.DrawText(g, win ? "V" : "D", labelFont, Rectangle.Round(r), win ? Look.OnDark : Look.Faint, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                    }
                }
                yy += 34 * s;
            }
            return yy - y + 14 * s;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { titleFont.Dispose(); sectionFont.Dispose(); valueFont.Dispose(); textFont.Dispose(); strongFont.Dispose(); monoFont.Dispose(); labelFont.Dispose(); tierFont.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
