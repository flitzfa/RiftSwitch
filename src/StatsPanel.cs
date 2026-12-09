using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace RiftSwitch
{
    /// <summary>
    /// Tablero de telemetría Binary Telemetry: datos precalculados (cero LINQ/asignaciones por cuadro),
    /// módulos 0px sobre negro puro, marcas de regla y medidores LED espectrales segmentados.
    /// </summary>
    internal sealed class StatsPanel : Control
    {
        static readonly System.Globalization.CultureInfo Number = new System.Globalization.CultureInfo("es-AR");
        static string N(int n) { return n.ToString("N0", Number); }

        sealed class Tile { internal string Label, Value, Note, TierKey, ArtKey; internal Color ValueColor; internal bool Pixel, Featured, UseEmblem; }
        sealed class BarItem { internal string Key, Label, Value, ArtKey, TierKey; internal int IconId; internal bool AccentLabel, Spectral; internal float Fraction; internal float? Reference; }
        sealed class FormItem { internal string Key, Alias, Form; }
        sealed class SectionData
        {
            internal string Title, Note, EmptyText;
            internal float LabelWidth;
            internal List<BarItem> Bars;
            internal List<FormItem> Forms;
        }

        readonly Font titleFont = Look.Display(16f), sectionFont = Look.Pixel(10f), valueFont = Look.Display(14f), textFont = Look.Mono(8.5f),
            strongFont = Look.MonoBold(9f), monoFont = Look.Mono(8f), labelFont = Look.MonoBold(7.25f), tierFont = Look.Pixel(11.5f);
        readonly Func<float, bool> step;
        List<Account> accounts = new List<Account>();
        Func<string, AccountStats> statsFor = delegate { return null; };
        string activeId;
        int withStatsCount;
        List<Tile> cachedTiles = new List<Tile>();
        List<SectionData> cachedSections = new List<SectionData>();

        float grow = 1f, growV, scroll, scrollTarget, contentHeight, dpi = 96;
        readonly List<KeyValuePair<RectangleF, string>> rows = new List<KeyValuePair<RectangleF, string>>();
        readonly Dictionary<string, float> rowHot = new Dictionary<string, float>();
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
            RebuildCache();
            Invalidate();
        }

        void RebuildCache()
        {
            var withStats = accounts.Where(a => statsFor(a.Id) != null).ToList();
            withStatsCount = withStats.Count;
            if (withStatsCount == 0) { cachedTiles = new List<Tile>(); cachedSections = new List<SectionData>(); return; }
            cachedTiles = BuildTiles(withStats);
            cachedSections = new List<SectionData>
            {
                BuildTierSection("LIGAS EN SOLOQ", withStats, false),
                BuildTierSection("LIGAS EN FLEX", withStats, true),
                BuildLevelSection(withStats),
                BuildWinrateSection(withStats),
                BuildChampionSection(withStats),
                BuildFormSection(withStats),
            };
        }

        internal void Animate()
        {
            scroll = scrollTarget = 0;
            if (Motion.Enabled && IsHandleCreated) { grow = 0; growV = 0; Motion.Run(step); } else { grow = 1; growV = 0; }
            Invalidate();
        }

        bool Step(float dt)
        {
            if (IsDisposed) return false;
            bool m1 = Motion.Gentle(ref grow, ref growV, 1f, dt);
            float sc = Motion.Glide(scroll, scrollTarget, dt, 38);
            bool m2 = sc != scroll;
            scroll = sc;
            bool m3 = false;
            var keys = rowHot.Keys.ToArray();
            foreach (string k in keys)
            {
                float target = k == hoverRow ? 1f : 0f;
                float next = Motion.Glide(rowHot[k], target, dt, 30);
                if (Math.Abs(next - target) < 0.01f) next = target;
                if (next != rowHot[k]) { rowHot[k] = next; m3 = true; }
                if (next <= 0f && k != hoverRow) rowHot.Remove(k);
            }
            Motion.Invalidate(this);
            return m1 || m2 || m3;
        }

        internal void ScrollWheel(int delta)
        {
            float max = Math.Max(0, contentHeight - Height);
            if (max <= 0.5f) return;
            scrollTarget = Math.Max(0, Math.Min(max, scrollTarget - delta / 120f * 105 * S));
            Motion.Run(step);
        }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); ScrollWheel(e.Delta); }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            string key = null;
            for (int i = 0; i < rows.Count; i++)
                if (rows[i].Key.Contains(e.Location)) { key = rows[i].Value; break; }
            if (key != hoverRow)
            {
                hoverRow = key;
                if (key != null && !rowHot.ContainsKey(key)) rowHot[key] = 0f;
                Motion.Run(step);
            }
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (hoverRow != null) { hoverRow = null; Motion.Run(step); } }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); }

        void Write(Graphics g, string text, Font font, Color color, float x, float y, float width, TextFormatFlags extra = 0)
        {
            TextRenderer.DrawText(g, text, font, new Rectangle((int)x, (int)y, (int)Math.Max(4, width), (int)(font.GetHeight(g) * 1.6f)), color, TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | extra);
        }
        float Measure(Graphics g, string text, Font font) { return TextRenderer.MeasureText(g, text, font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.Clear(Look.Bg);
            rows.Clear();
            float s = S, pad = 24 * s, w = Width - pad * 2 - 8 * s;
            Look.DrawRulerTicks(g, pad, pad + w, 0, false, s);
            float y = 18 * s - scroll;

            if (y + 46 * s > 0 && y < Height)
            {
                Write(g, "ESTADÍSTICAS", titleFont, Look.Ink, pad, y, w);
                string badgeText = "N=" + withStatsCount.ToString("D2") + "/" + accounts.Count.ToString("D2") + " CUENTAS";
                var badgeSize = TextRenderer.MeasureText(g, badgeText, labelFont);
                var titleSize = TextRenderer.MeasureText(g, "ESTADÍSTICAS", titleFont);
                var badgeRect = new RectangleF(pad + titleSize.Width + 14 * s, y + 4 * s, badgeSize.Width + 16 * s, 20 * s);
                if (badgeRect.Right <= pad + w)
                {
                    using (var b = new SolidBrush(Look.Surface)) g.FillRectangle(b, badgeRect);
                    using (var p = new Pen(Look.Line, 1f)) g.DrawRectangle(p, badgeRect.X, badgeRect.Y, badgeRect.Width, badgeRect.Height);
                    TextRenderer.DrawText(g, badgeText, labelFont, Rectangle.Round(badgeRect), Look.Cyan, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                }
            }
            y += 46 * s;

            if (withStatsCount == 0)
            {
                var emptyBox = new RectangleF(pad, y, w, 84 * s);
                using (var b = new SolidBrush(Look.Surface)) g.FillRectangle(b, emptyBox);
                using (var p = new Pen(Look.Line, 1f)) g.DrawRectangle(p, emptyBox.X, emptyBox.Y, emptyBox.Width, emptyBox.Height);
                TextRenderer.DrawText(g, "SIN TELEMETRÍA. ENTRÁ CON TUS CUENTAS Y ABRÍ LOL PARA REGISTRAR DATOS.", textFont, Rectangle.Round(RectangleF.Inflate(emptyBox, -20 * s, -16 * s)), Look.Muted, TextFormatFlags.WordBreak | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                contentHeight = y + 100 * s + scroll; return;
            }

            // Fichas bento de resumen (0px, culling fuera de pantalla).
            int fit = Math.Max(1, (int)((w + 10 * s) / (175 * s + 10 * s)));
            int tcols = fit >= cachedTiles.Count ? cachedTiles.Count : fit >= 3 && cachedTiles.Count % 3 == 0 ? 3 : fit >= 2 ? 2 : 1;
            float tw = (w - (tcols - 1) * 10 * s) / tcols, th = 96 * s;
            for (int i = 0; i < cachedTiles.Count; i++)
            {
                var r = new RectangleF(pad + (i % tcols) * (tw + 10 * s), y + (i / tcols) * (th + 10 * s), tw, th);
                if (r.Bottom > 0 && r.Top < Height) DrawTile(g, r, cachedTiles[i]);
            }
            y += ((cachedTiles.Count + tcols - 1) / tcols) * (th + 10 * s) + 16 * s;

            // Gráficos en 2 columnas.
            int cols = w >= 860 * s ? 2 : 1;
            float cw = (w - (cols - 1) * 12 * s) / cols;
            for (int i = 0; i < cachedSections.Count; i += cols)
            {
                float rowH = 0;
                for (int c = 0; c < cols && i + c < cachedSections.Count; c++)
                    rowH = Math.Max(rowH, SectionHeight(cachedSections[i + c], s));
                if (y + rowH > 0 && y < Height)
                {
                    for (int c = 0; c < cols && i + c < cachedSections.Count; c++)
                    {
                        float x = pad + c * (cw + 12 * s);
                        var box = new RectangleF(x, y, cw, rowH);
                        using (var b = new SolidBrush(Look.Surface)) g.FillRectangle(b, box);
                        using (var p = new Pen(Look.Line, 1f)) g.DrawRectangle(p, box.X, box.Y, box.Width, box.Height);
                        DrawSection(g, cachedSections[i + c], x, y, cw, s);
                    }
                }
                y += rowH + 12 * s;
            }

            contentHeight = y + 16 * s + scroll;
            float max = Math.Max(0, contentHeight - Height);
            if (scrollTarget > max) { scrollTarget = max; Motion.Run(step); }
            if (max > 0)
            {
                float track = Height - 8 * s, hh = Math.Max(36 * s, track * Height / contentHeight);
                using (var b = new SolidBrush(Look.Tick))
                    g.FillRectangle(b, Width - 6 * s, 4 * s + (track - hh) * (scroll / max), 4 * s, hh);
            }
        }

        float SectionHeight(SectionData sec, float s)
        {
            float head = (sec.Note != null ? 68f : 50f) * s;
            int count = sec.Bars != null ? sec.Bars.Count : (sec.Forms != null ? sec.Forms.Count : 0);
            if (count == 0) return head + 36f * s;
            return head + count * 34f * s + 14f * s;
        }

        void DrawSection(Graphics g, SectionData sec, float x, float y, float w, float s)
        {
            float yy = y + (sec.Note != null ? 68f : 50f) * s;
            if (y + 68 * s > 0 && y < Height)
            {
                Write(g, sec.Title, sectionFont, Look.Ink, x + 18 * s, y + 16 * s, w - 36 * s);
                if (sec.Note != null) Write(g, "// " + sec.Note.ToUpperInvariant(), monoFont, Look.Faint, x + 18 * s, y + 38 * s, w - 36 * s);
                Look.DrawDashedLine(g, x + 18 * s, yy - 8 * s, x + w - 18 * s, yy - 8 * s, Look.Line, 1f);
            }
            if (sec.Bars != null)
            {
                if (sec.Bars.Count == 0)
                {
                    if (yy + 24 * s > 0 && yy < Height) Write(g, sec.EmptyText, textFont, Look.Faint, x + 18 * s, yy, w - 36 * s);
                    return;
                }
                float lw = sec.LabelWidth * s;
                for (int i = 0; i < sec.Bars.Count; i++)
                {
                    if (yy + 34 * s > 0 && yy < Height) DrawBarRow(g, sec.Bars[i], x, yy, w, lw, s);
                    yy += 34 * s;
                }
            }
            else if (sec.Forms != null)
            {
                if (sec.Forms.Count == 0)
                {
                    if (yy + 24 * s > 0 && yy < Height) Write(g, sec.EmptyText, textFont, Look.Faint, x + 18 * s, yy, w - 36 * s);
                    return;
                }
                float gVal = Math.Max(0f, Math.Min(1f, grow));
                for (int i = 0; i < sec.Forms.Count; i++)
                {
                    if (yy + 34 * s > 0 && yy < Height)
                    {
                        var item = sec.Forms[i];
                        var row = new RectangleF(x + 10 * s, yy - 3 * s, w - 20 * s, 30 * s);
                        rows.Add(new KeyValuePair<RectangleF, string>(row, item.Key));
                        float hotT; rowHot.TryGetValue(item.Key, out hotT);
                        if (hotT > 0.01f) using (var b = new SolidBrush(Motion.Alpha(Look.SurfaceControl, hotT))) g.FillRectangle(b, row);
                        Write(g, item.Alias, strongFont, Look.Ink, x + 18 * s, yy + 4 * s, 140 * s);
                        float cell = Math.Min(20 * s, (w - 200 * s) / 10 - 3 * s), cx = x + 168 * s;
                        int shown = (int)Math.Ceiling(item.Form.Length * gVal);
                        for (int k = 0; k < shown; k++)
                        {
                            bool win = item.Form[k] == 'V';
                            var r = new RectangleF(cx + k * (cell + 3 * s), yy + 2 * s, cell, cell);
                            using (var b = new SolidBrush(Look.Band)) g.FillRectangle(b, r);
                            using (var p = new Pen(win ? Look.Green : Look.Line, 1f)) g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
                            TextRenderer.DrawText(g, win ? "V" : "D", labelFont, Rectangle.Round(r), win ? Look.Green : Look.Faint, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                        }
                    }
                    yy += 34 * s;
                }
            }
        }

        void DrawBarRow(Graphics g, BarItem item, float x, float y, float w, float labelWidth, float s)
        {
            float h = 30 * s;
            var row = new RectangleF(x + 10 * s, y - 3 * s, w - 20 * s, h);
            rows.Add(new KeyValuePair<RectangleF, string>(row, item.Key));
            float hotT; rowHot.TryGetValue(item.Key, out hotT);
            if (hotT > 0.01f)
            {
                using (var b = new SolidBrush(Motion.Alpha(Look.SurfaceControl, hotT))) g.FillRectangle(b, row);
                using (var b = new SolidBrush(Motion.Alpha(Look.Cyan, hotT))) g.FillRectangle(b, row.X, row.Y, 2, row.Height);
            }
            float lx = x + 18 * s;
            Image art = item.TierKey != null ? EmblemCache.Get(item.TierKey) :
                item.IconId > 0 ? IconCache.Get(item.IconId) :
                item.ArtKey != null ? GameArt.Get(item.ArtKey) : null;
            if (art != null)
            {
                int d = Math.Max(1, (int)Math.Round(20 * s));
                var sprite = SpriteCache.Get(art, d, d, false);
                if (sprite != null) g.DrawImageUnscaled(sprite, (int)Math.Round(lx), (int)Math.Round(y + (h - 6 * s - d) / 2f));
                lx += d + 8 * s;
            }
            Color labelColor = item.AccentLabel ? Look.Green : (item.TierKey == "" ? Look.Muted : Look.Ink);
            Write(g, item.Label, strongFont, labelColor, lx, y + 3 * s, x + 18 * s + labelWidth - lx - 6 * s);
            float vw = Measure(g, item.Value, monoFont) + 4;
            float bx = x + 18 * s + labelWidth, bw = Math.Max(10, w - 36 * s - labelWidth - vw - 10 * s);
            var track = new RectangleF(bx, y + 8 * s, bw, 8 * s);
            float animatedFrac = Math.Max(0, Math.Min(1, item.Fraction)) * Math.Max(0f, Math.Min(1f, grow));
            Look.DrawLedMeter(g, track, animatedFrac, item.Spectral, Look.Cyan, s);
            if (item.Reference.HasValue)
            {
                float rx = bx + bw * item.Reference.Value;
                Look.DrawDashedLine(g, rx, track.Y - 4 * s, rx, track.Bottom + 4 * s, Look.Yellow, 1f);
            }
            Write(g, item.Value, monoFont, Look.Muted, bx + bw + 10 * s, y + 4 * s, vw + 4);
        }

        void DrawTile(Graphics g, RectangleF r, Tile t)
        {
            float s = S;
            using (var b = new SolidBrush(Look.Surface)) g.FillRectangle(b, r);
            using (var p = new Pen(t.Featured ? Look.Cyan : Look.Line, 1f)) g.DrawRectangle(p, r.X, r.Y, r.Width, r.Height);
            if (t.Featured) using (var b = new SolidBrush(Look.Cyan)) g.FillRectangle(b, r.X, r.Y, r.Width, 2 * s);
            float x = r.X + 14 * s, iw = r.Width - 28 * s;
            Image art = t.UseEmblem ? EmblemCache.Get(t.TierKey) : (t.ArtKey != null ? GameArt.Get(t.ArtKey) : null);
            if (art != null)
            {
                int d = Math.Max(1, (int)Math.Round(30 * s));
                var sprite = SpriteCache.Get(art, d, d, false);
                if (sprite != null) g.DrawImageUnscaled(sprite, (int)Math.Round(r.Right - d - 12 * s), (int)Math.Round(r.Y + 12 * s));
                iw -= d + 4 * s;
            }
            Write(g, t.Label.ToUpperInvariant(), labelFont, t.Featured ? Look.Cyan : Look.Faint, x, r.Y + 12 * s, iw);
            Write(g, t.Value.ToUpperInvariant(), t.Pixel ? tierFont : valueFont, t.ValueColor, x, r.Y + 32 * s, iw);
            if (t.Note != null) Write(g, t.Note.ToUpperInvariant(), monoFont, Look.Muted, x, r.Y + 66 * s, r.Width - 28 * s);
        }

        List<Tile> BuildTiles(List<Account> list)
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
                if (bestScore < 0) return new Tile { Label = flex ? "MEJOR FLEX" : "MEJOR SOLOQ", Value = "SIN CLASIF.", ValueColor = Look.Faint, Pixel = true, Featured = !flex };
                return new Tile { Label = flex ? "MEJOR FLEX" : "MEJOR SOLOQ", Value = LeagueText.Tier(bestRank.Tier, bestRank.Division), Note = bestAccount.Alias + " · " + bestRank.Lp + " LP", TierKey = bestRank.Tier, UseEmblem = true, ValueColor = Look.TierColor(bestRank.Tier), Pixel = true, Featured = !flex };
            };
            tiles.Add(best(false)); tiles.Add(best(true));
            int soloGames = list.Sum(a => statsFor(a.Id).Solo == null ? 0 : statsFor(a.Id).Solo.Games);
            int flexGames = list.Sum(a => statsFor(a.Id).Flex == null ? 0 : statsFor(a.Id).Flex.Games);
            tiles.Add(new Tile { Label = "PARTIDAS RANKEADAS", Value = N(soloGames + flexGames), Note = N(soloGames) + " SOLOQ · " + N(flexGames) + " FLEX", ValueColor = Look.Ink });
            int wins = list.Sum(a => statsFor(a.Id).Solo == null ? 0 : statsFor(a.Id).Solo.Wins);
            if (soloGames > 0) tiles.Add(new Tile { Label = "WINRATE SOLOQ", Value = (int)Math.Round(100.0 * wins / soloGames) + "%", Note = N(wins) + "V / " + N(soloGames - wins) + "D", ValueColor = Look.Green });
            var be = list.Select(a => statsFor(a.Id).BlueEssence).Where(v => v >= 0).ToList();
            if (be.Count > 0) tiles.Add(new Tile { Label = "ESENCIA AZUL", Value = N(be.Sum()), Note = be.Count + " CUENTAS", ArtKey = GameArt.BlueEssence, ValueColor = Look.Cyan });
            var rp = list.Select(a => statsFor(a.Id).Rp).Where(v => v >= 0).ToList();
            if (rp.Count > 0) tiles.Add(new Tile { Label = "RP TOTAL", Value = N(rp.Sum()), Note = rp.Count + " CUENTAS", ArtKey = GameArt.RiotPoints, ValueColor = Look.Yellow });
            return tiles;
        }

        SectionData BuildTierSection(string title, List<Account> list, bool flex)
        {
            var counts = new int[10]; int unranked = 0;
            foreach (var a in list)
            {
                var r = flex ? statsFor(a.Id).Flex : statsFor(a.Id).Solo;
                int i = r != null && r.Ranked ? LeagueText.Index(r.Tier) : -1;
                if (i >= 0) counts[i]++; else unranked++;
            }
            int lo = Array.FindIndex(counts, c => c > 0), hi = Array.FindLastIndex(counts, c => c > 0);
            int max = Math.Max(1, Math.Max(unranked, counts.Max()));
            var keys = LeagueText.TierKeys;
            var bars = new List<BarItem>();
            if (lo >= 0)
                for (int i = hi; i >= lo; i--)
                    bars.Add(new BarItem { Key = title + keys[i], TierKey = keys[i], Label = LeagueText.TierName(keys[i]).ToUpperInvariant(), Fraction = (float)counts[i] / max, Value = counts[i].ToString("D2") });
            if (unranked > 0)
                bars.Add(new BarItem { Key = title + "none", TierKey = "", Label = "SIN CLASIF.", Fraction = (float)unranked / max, Value = unranked.ToString("D2") });
            return new SectionData { Title = title, Note = "cuentas por liga", LabelWidth = 148f, Bars = bars };
        }

        SectionData BuildLevelSection(List<Account> list)
        {
            int max = Math.Max(1, list.Max(a => statsFor(a.Id).Level));
            var bars = new List<BarItem>();
            foreach (var a in list.OrderByDescending(a => statsFor(a.Id).Level))
            {
                var st = statsFor(a.Id);
                bars.Add(new BarItem { Key = "lvl" + a.Id, IconId = st.IconId, Label = a.Alias, AccentLabel = a.Id == activeId, Fraction = (float)st.Level / max, Value = "LV." + st.Level });
            }
            return new SectionData { Title = "NIVEL POR CUENTA", LabelWidth = 166f, Bars = bars };
        }

        SectionData BuildWinrateSection(List<Account> list)
        {
            var played = list.Where(a => statsFor(a.Id).Solo != null && statsFor(a.Id).Solo.Games > 0)
                .OrderByDescending(a => (double)statsFor(a.Id).Solo.Wins / statsFor(a.Id).Solo.Games).ToList();
            var bars = new List<BarItem>();
            foreach (var a in played)
            {
                var st = statsFor(a.Id); var r = st.Solo;
                float pct = (float)r.Wins / r.Games;
                bars.Add(new BarItem { Key = "wr" + a.Id, IconId = st.IconId, Label = a.Alias, Spectral = true, Fraction = pct, Value = (int)Math.Round(pct * 100) + "% " + r.Wins + "V/" + r.Losses + "D", Reference = 0.5f });
            }
            return new SectionData { Title = "VICTORIAS EN SOLOQ", Note = "marca amarilla = 50%", EmptyText = "Ninguna cuenta jugó SoloQ esta temporada.", LabelWidth = 166f, Bars = bars };
        }

        SectionData BuildChampionSection(List<Account> list)
        {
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
            var bars = new List<BarItem>();
            if (totals.Count > 0)
            {
                var ordered = totals.OrderByDescending(kv => kv.Value).Take(6).ToList();
                int max = Math.Max(1, ordered[0].Value);
                foreach (var kv in ordered)
                {
                    int id; ids.TryGetValue(kv.Key, out id);
                    string value = N(kv.Value) + (where[kv.Key] > 1 ? " (" + where[kv.Key] + ")" : "");
                    bars.Add(new BarItem { Key = "ch" + kv.Key, ArtKey = id > 0 ? GameArt.Champion(id) : null, Label = kv.Key.ToUpperInvariant(), Fraction = (float)kv.Value / max, Value = value });
                }
            }
            return new SectionData { Title = "CAMPEONES MÁS JUGADOS", Note = "maestría acumulada", EmptyText = "Sin datos de maestría todavía.", LabelWidth = 148f, Bars = bars };
        }

        SectionData BuildFormSection(List<Account> list)
        {
            var forms = new List<FormItem>();
            foreach (var a in list)
            {
                var st = statsFor(a.Id);
                if (String.IsNullOrEmpty(st.RecentForm) && st.RecentWins + st.RecentLosses <= 0) continue;
                string form = !String.IsNullOrEmpty(st.RecentForm) ? st.RecentForm : new string('V', st.RecentWins) + new string('D', st.RecentLosses);
                forms.Add(new FormItem { Key = "form" + a.Id, Alias = a.Alias, Form = form });
            }
            return new SectionData { Title = "FORMA RECIENTE", Note = "reciente a la izquierda", EmptyText = "Sin partidas recientes guardadas.", Forms = forms };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { titleFont.Dispose(); sectionFont.Dispose(); valueFont.Dispose(); textFont.Dispose(); strongFont.Dispose(); monoFont.Dispose(); labelFont.Dispose(); tierFont.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
