using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace RiftSwitch
{
    /// <summary>
    /// Lista de cuentas Binary Telemetry: módulos afilados de 0px sobre vacío obsidiana (#000000),
    /// bordes 1px hairline, corchetes de selección, retícula circular en la cuenta activa
    /// y onda espectral a 60 FPS durante el cambio de sesión.
    /// </summary>
    internal sealed class AccountList : Control
    {
        sealed class Slot
        {
            internal Account Account;
            internal float X, VX, Y, VY, TargetX, Target;
            internal float Alpha, AlphaV, Delay;
            internal float Hot, HotV, Sel, SelV, Flash;
            internal bool Leaving;
        }

        const float CardHeight = 112, Gap = 10, TopPad = 6, BottomPad = 16, MinCard = 410;
        readonly List<Slot> order = new List<Slot>();
        readonly List<Slot> leaving = new List<Slot>();
        readonly Dictionary<string, Slot> byId = new Dictionary<string, Slot>();
        readonly Font aliasFont = Look.Strong(11.5f), initialsFont = Look.Display(11f), dataFont = Look.Mono(8.25f), tagFont = Look.MonoBold(7f),
            rankFont = Look.MonoBold(8.25f), noteFont = Look.Mono(8f), busyFont = Look.MonoBold(8.5f), levelFont = Look.MonoBold(7f);
        int selected = -1, hover = -1;
        float scroll, scrollTarget;
        bool scrollHot, dragging; float dragOffset, scrollHotT, scrollHotV;
        readonly Func<float, bool> step;

        internal Func<string, AccountStats> StatsFor;
        internal string ActiveId, BusyId, BusyText;
        internal float BusyPhase;
        internal HashSet<string> Sessions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal event EventHandler SelectedIndexChanged;

        internal AccountList()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Look.Bg; TabStop = true; AccessibleName = "Cuentas guardadas"; AccessibleRole = AccessibleRole.List;
            step = Step;
        }

        float S { get { return dpi / 96f; } }
        float dpi = 96;
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            using (var g = CreateGraphics()) dpi = g.DpiY;
            Relayout(false);
        }
        float Row { get { return (CardHeight + Gap) * S; } }
        int Columns { get { return Math.Max(1, Math.Min(3, (int)((Usable + Gap * S) / ((MinCard + Gap) * S)))); } }
        float Usable { get { return Math.Max(10, Width - 4 * S - 14 * S); } }
        float CardWidth { get { int c = Columns; return (Usable - (c - 1) * Gap * S) / c; } }
        int Rows { get { return (order.Count + Columns - 1) / Columns; } }
        float ContentHeight { get { return (TopPad + BottomPad) * S + Math.Max(0, Rows * Row - Gap * S); } }
        float MaxScroll { get { return Math.Max(0, ContentHeight - Height); } }
        bool Scrollable { get { return MaxScroll > 0.5f; } }

        void Relayout(bool animate)
        {
            int cols = Columns; float w = CardWidth;
            for (int i = 0; i < order.Count; i++)
            {
                var slot = order[i];
                slot.TargetX = 1 * S + (i % cols) * (w + Gap * S);
                slot.Target = TopPad * S + (i / cols) * Row;
                if (!animate) { slot.X = slot.TargetX; slot.Y = slot.Target; }
            }
            if (animate) Kick(); else Invalidate();
        }

        internal int Count { get { return order.Count; } }
        internal Account this[int i] { get { return order[i].Account; } }
        internal Account SelectedItem { get { return selected >= 0 && selected < order.Count ? order[selected].Account : null; } }
        internal int SelectedIndex
        {
            get { return selected; }
            set
            {
                int v = order.Count == 0 ? -1 : Math.Max(-1, Math.Min(order.Count - 1, value));
                if (v == selected) return;
                selected = v; EnsureVisible(v); Kick();
                if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
            }
        }

        internal void SetItems(IList<Account> items, string selectedId, bool animate)
        {
            animate = animate && Motion.Enabled && IsHandleCreated;
            var next = new List<Slot>();
            var keep = new HashSet<string>();
            int appear = 0;
            for (int i = 0; i < items.Count; i++)
            {
                var a = items[i]; keep.Add(a.Id);
                Slot slot;
                int cols = Columns;
                float target = TopPad * S + (i / cols) * Row, targetX = 1 * S + (i % cols) * (CardWidth + Gap * S);
                if (byId.TryGetValue(a.Id, out slot))
                {
                    slot.Account = a; slot.Target = target; slot.TargetX = targetX; slot.Leaving = false;
                    if (!animate) { slot.Y = target; slot.X = targetX; slot.Alpha = 1; }
                }
                else
                {
                    slot = new Slot { Account = a, Target = target, TargetX = targetX, X = targetX, Y = animate ? target + 8 * S : target, Alpha = animate ? 0 : 1, Delay = animate ? Math.Min(appear++, 6) * 20 : 0 };
                    byId[a.Id] = slot;
                }
                next.Add(slot);
            }
            foreach (var old in order)
                if (!keep.Contains(old.Account.Id))
                {
                    byId.Remove(old.Account.Id);
                    if (animate) { old.Leaving = true; leaving.Add(old); }
                }
            order.Clear(); order.AddRange(next);
            int sel = -1;
            for (int i = 0; i < order.Count; i++) if (order[i].Account.Id == selectedId) sel = i;
            if (sel < 0 && order.Count > 0) sel = 0;
            bool changed = sel != selected || (sel >= 0 && SelectedItem != null && SelectedItem.Id != selectedId);
            selected = sel;
            foreach (var s in order) if (!animate) s.Sel = order.IndexOf(s) == selected ? 1 : 0;
            scrollTarget = Math.Min(scrollTarget, MaxScroll);
            if (!animate) scroll = scrollTarget;
            EnsureVisible(selected);
            Kick(); Invalidate();
            if (changed && SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
        }

        internal void Reveal()
        {
            if (!Motion.Enabled) return;
            for (int i = 0; i < order.Count; i++)
            {
                var s = order[i];
                s.Alpha = 0f; s.AlphaV = 0f;
                s.X = s.TargetX; s.VX = 0f;
                s.Y = s.Target + 8 * S; s.VY = 0f;
                s.Delay = Math.Min(i, 6) * 20f;
            }
            Kick();
        }
        internal void Flash(string id) { Slot s; if (byId.TryGetValue(id, out s)) { s.Flash = 1; Kick(); } }
        internal void Settle() { }
        internal void InvalidateBusy() { Invalidate(); }

        void Kick() { if (IsHandleCreated) Motion.Run(step); else Invalidate(); }
        bool Step(float dt)
        {
            if (IsDisposed) return false;
            bool moving = false;
            for (int i = 0; i < order.Count; i++)
            {
                var s = order[i];
                if (s.Delay > 0) { s.Delay -= dt; moving = true; continue; }
                moving |= Motion.SpatialPx(ref s.Y, ref s.VY, s.Target, dt);
                moving |= Motion.SpatialPx(ref s.X, ref s.VX, s.TargetX, dt);
                moving |= Motion.Snap(ref s.Alpha, ref s.AlphaV, 1f, dt);
                moving |= Motion.Snap(ref s.Hot, ref s.HotV, i == hover ? 1f : 0f, dt);
                moving |= Motion.Snap(ref s.Sel, ref s.SelV, i == selected ? 1f : 0f, dt);
                float f = Motion.Toward(s.Flash, 0, dt, 1100);
                if (f != s.Flash) { s.Flash = f; moving = true; }
            }
            foreach (var s in leaving.ToArray())
            {
                s.Alpha = Motion.Toward(s.Alpha, 0, dt, 120);
                if (s.Alpha <= 0) leaving.Remove(s); else moving = true;
            }
            moving |= Motion.Snap(ref scrollHotT, ref scrollHotV, scrollHot || dragging ? 1f : 0f, dt);
            float sc = Motion.Glide(scroll, scrollTarget, dt, 38);
            if (sc != scroll) { scroll = sc; moving = true; }
            Motion.Invalidate(this);
            return moving;
        }

        void EnsureVisible(int i)
        {
            if (i < 0 || i >= order.Count) return;
            float top = order[i].Target, bottom = top + CardHeight * S;
            if (top - 6 * S < scrollTarget) scrollTarget = Math.Max(0, top - 6 * S);
            else if (bottom + 10 * S > scrollTarget + Height) scrollTarget = Math.Min(MaxScroll, bottom + 10 * S - Height);
            Kick();
        }
        int IndexAt(Point p)
        {
            float w = CardWidth;
            for (int i = 0; i < order.Count; i++)
            {
                float y = order[i].Y - scroll, x = order[i].X;
                if (p.Y >= y && p.Y <= y + CardHeight * S && p.X >= x && p.X <= x + w) return i;
            }
            return -1;
        }
        RectangleF Thumb()
        {
            float track = Height - 8 * S;
            float h = Math.Max(36 * S, track * Height / Math.Max(1, ContentHeight));
            float y = 4 * S + (track - h) * (MaxScroll <= 0 ? 0 : scroll / MaxScroll);
            float w = Motion.Lerp(3f, 6f, Math.Max(0f, Math.Min(1f, scrollHotT))) * S;
            return new RectangleF(Width - w - 2 * S, y, w, h);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            switch (keyData & Keys.KeyCode)
            {
                case Keys.Up: case Keys.Down: case Keys.Left: case Keys.Right: case Keys.Home: case Keys.End: case Keys.PageUp: case Keys.PageDown: return true;
            }
            return base.IsInputKey(keyData);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled || e.Alt || order.Count == 0) return;
            int cols = Columns, page = Math.Max(1, (int)(Height / Row)) * cols;
            switch (e.KeyCode)
            {
                case Keys.Up: SelectedIndex = Math.Max(0, selected - cols); e.Handled = true; break;
                case Keys.Down: SelectedIndex = Math.Min(order.Count - 1, selected + cols); e.Handled = true; break;
                case Keys.Left: SelectedIndex = Math.Max(0, selected - 1); e.Handled = true; break;
                case Keys.Right: SelectedIndex = Math.Min(order.Count - 1, selected + 1); e.Handled = true; break;
                case Keys.Home: SelectedIndex = 0; e.Handled = true; break;
                case Keys.End: SelectedIndex = order.Count - 1; e.Handled = true; break;
                case Keys.PageUp: SelectedIndex = Math.Max(0, selected - page); e.Handled = true; break;
                case Keys.PageDown: SelectedIndex = Math.Min(order.Count - 1, selected + page); e.Handled = true; break;
            }
        }
        internal void ScrollWheel(int delta)
        {
            if (!Scrollable) return;
            scrollTarget = Math.Max(0, Math.Min(MaxScroll, scrollTarget - delta / 120f * Row * 0.9f));
            Kick();
        }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); ScrollWheel(e.Delta); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (Scrollable && e.Button == MouseButtons.Left && e.X >= Width - 12 * S)
            {
                var t = Thumb();
                if (t.Contains(e.X, e.Y)) dragOffset = e.Y - t.Y;
                else { dragOffset = t.Height / 2; DragTo(e.Y); }
                dragging = true; Capture = true; return;
            }
            int i = IndexAt(e.Location);
            if (i >= 0) SelectedIndex = i;
        }
        void DragTo(int y)
        {
            float track = Height - 8 * S, h = Thumb().Height;
            float ratio = (y - dragOffset - 4 * S) / Math.Max(1, track - h);
            scrollTarget = scroll = Math.Max(0, Math.Min(MaxScroll, ratio * MaxScroll));
            Invalidate();
        }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (dragging) { dragging = false; Capture = false; Kick(); } }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging) { DragTo(e.Y); return; }
            bool sh = Scrollable && e.X >= Width - 12 * S;
            if (sh != scrollHot) { scrollHot = sh; Kick(); }
            int i = sh ? -1 : IndexAt(e.Location);
            Cursor = i >= 0 ? Cursors.Hand : Cursors.Default;
            if (i != hover) { hover = i; Kick(); }
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; scrollHot = false; Kick(); }
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Relayout(IsHandleCreated && Motion.Enabled);
            scrollTarget = scroll = Math.Min(scroll, MaxScroll);
            Invalidate();
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Look.Bg);
            foreach (var s in leaving) DrawSlot(g, s, -1);
            for (int i = 0; i < order.Count; i++) DrawSlot(g, order[i], i);
            if (Scrollable)
            {
                using (var b = new SolidBrush(Look.Band)) g.FillRectangle(b, Width - 8 * S, 0, 8 * S, Height);
                using (var b = new SolidBrush(Motion.Mix(Look.Tick, Look.Cyan, Math.Max(0f, Math.Min(1f, scrollHotT)))))
                    g.FillRectangle(b, Thumb());
            }
        }

        void DrawSlot(Graphics g, Slot slot, int index)
        {
            float s = S;
            float y = slot.Y - scroll;
            if (y > Height || y + CardHeight * s < 0 || slot.Alpha <= 0.02f) return;
            DrawCard(g, slot, index, slot.X, y, Math.Max(0f, Math.Min(1f, slot.Alpha)));
        }

        static string Initials(string alias)
        {
            var parts = alias.Split(new[] { ' ', '_', '-', '.' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2) return (parts[0].Substring(0, 1) + parts[1].Substring(0, 1)).ToUpperInvariant();
            string a = alias.Trim();
            return (a.Length >= 2 ? a.Substring(0, 2) : a).ToUpperInvariant();
        }

        static Color Fade(Color c, float alpha) { return alpha >= 0.99f ? c : Motion.Mix(Look.Bg, c, alpha); }

        void DrawCard(Graphics g, Slot slot, int index, float leftEdge, float top, float alpha)
        {
            float s = S;
            var a = slot.Account;
            AccountStats st = StatsFor == null ? null : StatsFor(a.Id);
            bool active = a.Id == ActiveId, busy = a.Id == BusyId;
            float hv = Math.Max(0f, Math.Min(1f, slot.Hot)), sv = Math.Max(0f, Math.Min(1f, slot.Sel)), fv = slot.Flash;
            if (!Motion.Enabled) { hv = index == hover ? 1 : 0; sv = index == selected ? 1 : 0; }

            var box = new RectangleF(leftEdge, top, CardWidth, CardHeight * s);
            Color fill = Fade(Motion.Mix(Motion.Mix(Look.Surface, Look.SurfaceSelected, sv), Look.SurfaceControl, hv * 0.55f), alpha);
            Color border = Fade(Motion.Mix(Motion.Mix(Look.Line, Look.BorderStrong, hv), Look.BorderActive, sv), alpha);

            using (var b = new SolidBrush(fill)) g.FillRectangle(b, box);
            using (var p = new Pen(border, 1f)) g.DrawRectangle(p, box.X, box.Y, box.Width, box.Height);
            if (sv > 0.1f)
                Look.DrawCornerBrackets(g, box, 8f * s, Fade(active ? Look.Green : Look.Cyan, sv * alpha), s);
            if (fv > 0.01f)
                using (var p = new Pen(Motion.Alpha(Look.Green, fv * alpha), 2f * s)) g.DrawRectangle(p, box.X, box.Y, box.Width, box.Height);

            // Avatar: retícula circular verde si está en uso; marco cuadrado 0px en reposo.
            float d = 52 * s, left = box.X + 16 * s;
            var avatar = new RectangleF(left, box.Y + 16 * s, d, d);
            var icon = st == null ? null : IconCache.Get(st.IconId);
            if (icon != null && alpha > 0.25f)
            {
                int id = Math.Max(1, (int)Math.Round(d));
                var sprite = SpriteCache.Get(icon, id, id, active);
                if (sprite != null) g.DrawImageUnscaled(sprite, (int)Math.Round(avatar.X), (int)Math.Round(avatar.Y));
            }
            else
            {
                using (var b = new SolidBrush(Fade(Look.SurfaceControl, alpha)))
                {
                    if (active) g.FillEllipse(b, avatar); else g.FillRectangle(b, avatar);
                }
                TextRenderer.DrawText(g, Initials(a.Alias), initialsFont, Rectangle.Round(avatar), Fade(active ? Look.Green : Look.Ink, alpha), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            if (active) Look.DrawReticle(g, RectangleF.Inflate(avatar, 3f * s, 3f * s), Fade(Look.Green, alpha), s);
            else using (var p = new Pen(Fade(Look.Line, alpha), 1f)) g.DrawRectangle(p, avatar.X, avatar.Y, avatar.Width, avatar.Height);

            if (st != null && st.Level > 0)
            {
                string lvl = "LV." + st.Level;
                var size = TextRenderer.MeasureText(g, lvl, levelFont);
                float bw = Math.Max(d, size.Width + 6 * s);
                float by = active ? avatar.Bottom + 7 * s : avatar.Bottom + 5 * s;
                var badge = new RectangleF(avatar.X + (d - bw) / 2f, by, bw, 16 * s);
                using (var b = new SolidBrush(Fade(Look.Bg, alpha))) g.FillRectangle(b, badge);
                using (var p = new Pen(Fade(Look.Line, alpha), 1f)) g.DrawRectangle(p, badge.X, badge.Y, badge.Width, badge.Height);
                TextRenderer.DrawText(g, lvl, levelFont, Rectangle.Round(badge), Fade(Look.Muted, alpha), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }

            int right = (int)(box.Right - 16 * s);
            int x = (int)(avatar.Right + 16 * s);
            int y1 = (int)(box.Y + 14 * s), y2 = (int)(box.Y + 44 * s), y3 = (int)(box.Y + 72 * s);

            // Línea 1: alias + etiqueta EN USO (LED verde + borde 1px verde sobre obsidiana).
            int tagWidth = 0;
            if (active && !busy)
            {
                string tag = "EN USO";
                var size = TextRenderer.MeasureText(g, tag, tagFont);
                var pill = new RectangleF(right - size.Width - 22 * s, y1 + 2 * s, size.Width + 22 * s, 20 * s);
                using (var b = new SolidBrush(Fade(Look.Bg, alpha))) g.FillRectangle(b, pill);
                using (var p = new Pen(Fade(Look.Green, alpha), 1f)) g.DrawRectangle(p, pill.X, pill.Y, pill.Width, pill.Height);
                float dot = 5f * s;
                using (var b = new SolidBrush(Fade(Look.Green, alpha))) g.FillRectangle(b, pill.X + 7 * s, pill.Y + (pill.Height - dot) / 2f, dot, dot);
                TextRenderer.DrawText(g, tag, tagFont, new Rectangle((int)(pill.X + 16 * s), (int)pill.Y, size.Width + 2, (int)pill.Height), Fade(Look.Green, alpha), TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                tagWidth = (int)pill.Width + (int)(8 * s);
            }
            TextRenderer.DrawText(g, a.Alias, aliasFont, new Rectangle(x, y1, Math.Max(10, right - x - tagWidth), (int)(26 * s)), Fade(Look.Ink, alpha), TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter);

            // Línea 2: LED de sesión + Riot ID + chip de juego 0px.
            int chipsLeft = right;
            if (!String.IsNullOrEmpty(a.Game))
            {
                string game = a.Game == Games.League ? "LOL" : "VAL";
                var size = TextRenderer.MeasureText(g, game, tagFont);
                var chip = new RectangleF(right - size.Width - 14 * s, y2, size.Width + 14 * s, 19 * s);
                using (var b = new SolidBrush(Fade(Look.SurfaceControl, alpha))) g.FillRectangle(b, chip);
                using (var p = new Pen(Fade(Look.Line, alpha), 1f)) g.DrawRectangle(p, chip.X, chip.Y, chip.Width, chip.Height);
                TextRenderer.DrawText(g, game, tagFont, Rectangle.Round(chip), Fade(Look.Muted, alpha), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                chipsLeft = (int)(chip.X - 8 * s);
            }
            var line2 = new Rectangle(x, y2, Math.Max(10, chipsLeft - x), (int)(19 * s));
            if (busy)
                TextRenderer.DrawText(g, (BusyText ?? "CAMBIANDO…").ToUpperInvariant(), busyFont, line2, Fade(Look.Cyan, alpha), TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter);
            else
            {
                bool saved = Sessions.Contains(a.Id);
                float dot = 6f * s; var dr = new RectangleF(line2.X, line2.Y + (line2.Height - dot) / 2, dot, dot);
                if (saved) using (var b = new SolidBrush(Fade(Look.Green, alpha))) g.FillRectangle(b, dr);
                else using (var p = new Pen(Fade(Look.Tick, alpha), 1f)) g.DrawRectangle(p, dr.X, dr.Y, dr.Width, dr.Height);
                int tx = (int)(dr.Right + 8 * s);
                string who = st != null && st.RiotId != null ? st.RiotId : a.Username;
                var whoSize = TextRenderer.MeasureText(g, who, dataFont);
                TextRenderer.DrawText(g, who, dataFont, new Rectangle(tx, line2.Y, Math.Max(10, line2.Right - tx), line2.Height), Fade(Look.Muted, alpha), TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter);
                if (!saved && tx + whoSize.Width + 10 * s < line2.Right)
                    TextRenderer.DrawText(g, "// SIN SESIÓN", noteFont, new Rectangle((int)(tx + whoSize.Width + 8 * s), line2.Y, (int)(line2.Right - tx - whoSize.Width - 8 * s), line2.Height), Fade(Look.Faint, alpha), TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter);
            }

            // Línea 3: onda espectral a 60 FPS durante el cambio, o rangos tabulares.
            if (busy)
            {
                var track = new RectangleF(x, box.Bottom - 26 * s, right - x, 16 * s);
                Look.DrawSpectralWave(g, track, BusyPhase, s);
            }
            else if (st != null)
            {
                string ago = LeagueText.Ago(st.Updated).ToUpperInvariant();
                int agoWidth = CardWidth >= 560 * s ? TextRenderer.MeasureText(g, ago, tagFont).Width : 0;
                if (agoWidth > 0) TextRenderer.DrawText(g, ago, tagFont, new Rectangle(right - agoWidth, y3, agoWidth + 2, (int)(22 * s)), Fade(Look.Faint, alpha), TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter);
                int limit = right - agoWidth - (agoWidth > 0 ? (int)(8 * s) : 0);
                bool tight = CardWidth < 460 * s;
                int nx = DrawRank(g, tight ? "SQ" : "SOLO", st.Solo, x, y3, limit, s, alpha);
                DrawRank(g, tight ? "FX" : "FLEX", st.Flex, nx + (int)(8 * s), y3, limit, s, alpha);
            }
            else if (a.Game != Games.Valorant)
                TextRenderer.DrawText(g, "ABRÍ LOL CON ESTA CUENTA PARA LEER TELEMETRÍA", noteFont, new Rectangle(x, y3, Math.Max(10, right - x), (int)(22 * s)), Fade(Look.Faint, alpha), TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter);
        }

        int DrawRank(Graphics g, string label, RankInfo rank, int x, int y, int limit, float s, float alpha)
        {
            if (x >= limit) return x;
            var labelSize = TextRenderer.MeasureText(g, label, tagFont, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, label, tagFont, new Rectangle(x, y, labelSize.Width + 2, (int)(22 * s)), Fade(Look.Faint, alpha), TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter);
            x += labelSize.Width + (int)(4 * s);
            bool ranked = rank != null && rank.Ranked;
            var emblem = ranked && alpha > 0.25f ? EmblemCache.Get(rank.Tier) : null;
            if (emblem != null && x + 20 * s < limit)
            {
                int d = Math.Max(1, (int)Math.Round(18 * s));
                var sprite = SpriteCache.Get(emblem, d, d, false);
                if (sprite != null) g.DrawImageUnscaled(sprite, x, (int)Math.Round(y + (22 * s - d) / 2f));
                x += d + (int)(3 * s);
            }
            string text = ranked ? (LeagueText.Tier(rank.Tier, rank.Division) + " " + rank.Lp + "LP") : "Sin clasif.";
            var size = TextRenderer.MeasureText(g, text, rankFont, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            int width = Math.Min(size.Width + 2, Math.Max(0, limit - x));
            if (width <= 0) return x;
            TextRenderer.DrawText(g, text, rankFont, new Rectangle(x, y, width, (int)(22 * s)), Fade(ranked ? Look.TierColor(rank.Tier) : Look.Faint, alpha), TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
            return x + width;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { aliasFont.Dispose(); initialsFont.Dispose(); dataFont.Dispose(); tagFont.Dispose(); rankFont.Dispose(); noteFont.Dispose(); busyFont.Dispose(); levelFont.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
