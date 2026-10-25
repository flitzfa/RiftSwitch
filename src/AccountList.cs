using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace RiftSwitch
{
    /// <summary>
    /// Lista de cuentas dibujada a mano: scroll suave, tarjetas que se deslizan a su nuevo lugar al
    /// ordenar o filtrar, entrada escalonada, hover que levanta la tarjeta y barra de scroll fina.
    /// </summary>
    internal sealed class AccountList : Control
    {
        sealed class Slot
        {
            internal Account Account;
            internal float X, Y, TargetX, Target, Alpha, Delay, Hot, Sel, Flash;
            internal bool Leaving;
        }

        const float CardHeight = 108, Gap = 12, TopPad = 4, BottomPad = 14, Radius = 18, MinCard = 420;
        readonly List<Slot> order = new List<Slot>();
        readonly List<Slot> leaving = new List<Slot>();
        readonly Dictionary<string, Slot> byId = new Dictionary<string, Slot>();
        readonly Font aliasFont = Look.Strong(13f), initialsFont = Look.Display(13f), dataFont = Look.Mono(8.5f), tagFont = Look.MonoBold(7.5f),
            rankFont = Look.Strong(10f), noteFont = Look.Text(9f), busyFont = Look.Medium(9.5f), levelFont = Look.MonoBold(7.5f);
        int selected = -1, hover = -1;
        float scroll, scrollTarget;
        bool scrollHot, dragging; float dragOffset;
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

        float S { get { return CurrentDpi() / 96f; } }
        float dpi = 96;
        float CurrentDpi() { return dpi; }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            using (var g = CreateGraphics()) dpi = g.DpiY;
            Relayout(false);
        }
        float Row { get { return (CardHeight + Gap) * S; } }
        /// <summary>Columnas según el ancho: 1 en ventana angosta, hasta 3 en pantalla completa.</summary>
        int Columns { get { return Math.Max(1, Math.Min(3, (int)((Usable + Gap * S) / ((MinCard + Gap) * S)))); } }
        float Usable { get { return Math.Max(10, Width - 2 * S - 14 * S); } }
        float CardWidth { get { int c = Columns; return (Usable - (c - 1) * Gap * S) / c; } }
        int Rows { get { return (order.Count + Columns - 1) / Columns; } }
        float ContentHeight { get { return (TopPad + BottomPad) * S + Math.Max(0, Rows * Row - Gap * S); } }
        float MaxScroll { get { return Math.Max(0, ContentHeight - Height); } }
        bool Scrollable { get { return MaxScroll > 0.5f; } }
        /// <summary>Posición de cada tarjeta en la grilla. Con animate, se deslizan hasta allí.</summary>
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

        /// <summary>
        /// Carga la lista. Con animate, las tarjetas que ya estaban se deslizan a su nueva posición,
        /// las nuevas entran escalonadas y las que salen se desvanecen.
        /// </summary>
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
                    slot = new Slot { Account = a, Target = target, TargetX = targetX, X = targetX, Y = animate ? target + 16 * S : target, Alpha = animate ? 0 : 1, Delay = animate ? appear++ * 45 : 0 };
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
        /// <summary>Entrada escalonada de todas las tarjetas (al abrir la ventana).</summary>
        internal void Reveal()
        {
            if (!Motion.Enabled) return;
            for (int i = 0; i < order.Count; i++) { var s = order[i]; s.Alpha = 0; s.X = s.TargetX; s.Y = s.Target + 16 * S; s.Delay = i * 45; }
            Kick();
        }
        /// <summary>Destello que confirma que se entró con la cuenta.</summary>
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
                float y = Motion.Glide(s.Y, s.Target, dt, 60), x = Motion.Glide(s.X, s.TargetX, dt, 60);
                float a = Motion.Toward(s.Alpha, 1, dt, Motion.Duration);
                float h = Motion.Toward(s.Hot, i == hover ? 1 : 0, dt, Motion.Duration);
                float se = Motion.Toward(s.Sel, i == selected ? 1 : 0, dt, Motion.Duration);
                float f = Motion.Toward(s.Flash, 0, dt, 1600);
                if (y != s.Y || x != s.X || a != s.Alpha || h != s.Hot || se != s.Sel || f != s.Flash) moving = true;
                s.Y = y; s.X = x; s.Alpha = a; s.Hot = h; s.Sel = se; s.Flash = f;
            }
            foreach (var s in leaving.ToArray())
            {
                s.Alpha = Motion.Toward(s.Alpha, 0, dt, 180);
                if (s.Alpha <= 0) leaving.Remove(s); else moving = true;
            }
            float sc = Motion.Glide(scroll, scrollTarget, dt, 55);
            if (sc != scroll) { scroll = sc; moving = true; }
            Invalidate();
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
            float w = (scrollHot || dragging ? 8 : 5) * S;
            return new RectangleF(Width - w - 3 * S, y, w, h);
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
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (!Scrollable) return;
            scrollTarget = Math.Max(0, Math.Min(MaxScroll, scrollTarget - e.Delta / 120f * Row * 0.8f));
            Kick();
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            if (Scrollable && e.Button == MouseButtons.Left && e.X >= Width - 14 * S)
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
            bool sh = Scrollable && e.X >= Width - 14 * S;
            if (sh != scrollHot) { scrollHot = sh; Invalidate(); }
            int i = sh ? -1 : IndexAt(e.Location);
            Cursor = i >= 0 ? Cursors.Hand : Cursors.Default;
            if (i != hover) { hover = i; Kick(); }
        }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = -1; scrollHot = false; Kick(); }
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            // Al cambiar el ancho, las tarjetas se reacomodan deslizándose.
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
            g.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (var s in leaving) DrawSlot(g, s, -1);
            for (int i = 0; i < order.Count; i++) DrawSlot(g, order[i], i);
            // Desvanecido arriba y abajo cuando hay más tarjetas fuera de la vista.
            float fade = 14 * S;
            if (scroll > 1)
                using (var b = new LinearGradientBrush(new RectangleF(0, 0, Width, fade), Look.Bg, Color.FromArgb(0, Look.Bg), LinearGradientMode.Vertical)) g.FillRectangle(b, 0, 0, Width, fade);
            if (scroll < MaxScroll - 1)
                using (var b = new LinearGradientBrush(new RectangleF(0, Height - fade, Width, fade + 1), Color.FromArgb(0, Look.Bg), Look.Bg, LinearGradientMode.Vertical)) g.FillRectangle(b, 0, Height - fade, Width, fade);
            if (Scrollable)
                using (var path = Look.Round(Thumb(), 4 * S))
                using (var b = new SolidBrush(scrollHot || dragging ? Look.Accent : Motion.Alpha(Look.Secondary, 0.8f))) g.FillPath(b, path);
        }

        void DrawSlot(Graphics g, Slot slot, int index)
        {
            float s = S;
            float y = slot.Y - scroll;
            if (y > Height || y + CardHeight * s < 0 || slot.Alpha <= 0.01f) return;
            if (slot.Alpha >= 0.99f) { DrawCard(g, slot, index, slot.X, y); return; }
            // Entrada o salida: la tarjeta se dibuja aparte y se compone con transparencia.
            int w = Math.Max(1, (int)(CardWidth + 12 * s)), h = (int)Math.Ceiling((CardHeight + 20) * s);
            using (var bmp = new Bitmap(w, h))
            {
                bmp.SetResolution(g.DpiX, g.DpiY);
                using (var bg = Graphics.FromImage(bmp))
                {
                    bg.Clear(Look.Bg); bg.SmoothingMode = SmoothingMode.AntiAlias;
                    DrawCard(bg, slot, index, 6 * s, 6 * s);
                }
                var matrix = new System.Drawing.Imaging.ColorMatrix { Matrix33 = Motion.Ease(slot.Alpha) };
                using (var attributes = new System.Drawing.Imaging.ImageAttributes())
                {
                    attributes.SetColorMatrix(matrix);
                    g.DrawImage(bmp, new Rectangle((int)(slot.X - 6 * s), (int)(y - 6 * s), w, h), 0, 0, w, h, GraphicsUnit.Pixel, attributes);
                }
            }
        }

        static string Initials(string alias)
        {
            var parts = alias.Split(new[] { ' ', '_', '-', '.' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2) return (parts[0].Substring(0, 1) + parts[1].Substring(0, 1)).ToUpperInvariant();
            string a = alias.Trim();
            return (a.Length >= 2 ? a.Substring(0, 2) : a).ToUpperInvariant();
        }

        void DrawCard(Graphics g, Slot slot, int index, float leftEdge, float top)
        {
            float s = S;
            var a = slot.Account;
            AccountStats st = StatsFor == null ? null : StatsFor(a.Id);
            bool active = a.Id == ActiveId, busy = a.Id == BusyId;
            float hv = Motion.Ease(slot.Hot), sv = Motion.Ease(slot.Sel), fv = slot.Flash;
            if (!Motion.Enabled) { hv = index == hover ? 1 : 0; sv = index == selected ? 1 : 0; }

            // La tarjeta sube un poco con el hover; la sombra crece con ella.
            var box = new RectangleF(leftEdge, top - 2.5f * s * hv, CardWidth, CardHeight * s);
            float radius = Radius * s;
            Look.Shadow(g, box, radius, 0.35f + hv * 1.4f + sv * 0.6f, s);
            Color fill = Motion.Mix(Motion.Mix(Look.Surface, Look.SurfaceHover, hv), Look.SurfaceSelected, sv * 0.85f);
            Color border = Motion.Mix(Motion.Mix(Look.Line, Look.Secondary, hv), Look.Forest, sv);
            using (var path = Look.Round(box, radius))
            {
                using (var b = new SolidBrush(fill)) g.FillPath(b, path);
                using (var p = new Pen(border, 1f + sv * 0.6f * s)) g.DrawPath(p, path);
            }
            if (fv > 0.01f)
                using (var path = Look.Round(RectangleF.Inflate(box, 2f * s, 2f * s), radius + 2 * s))
                using (var p = new Pen(Motion.Alpha(Look.Accent, 0.7f * fv), 3f * s)) g.DrawPath(p, path);
            if (index == selected && Focused && ShowFocusCues)
                using (var path = Look.Round(RectangleF.Inflate(box, -4 * s, -4 * s), radius - 4 * s))
                using (var p = new Pen(Motion.Alpha(Look.Accent, 0.8f), 1.5f * s) { DashStyle = DashStyle.Dash }) g.DrawPath(p, path);

            // Avatar: ícono de invocador o iniciales; anillo salvia si está en uso; nivel debajo.
            float d = 52 * s, left = box.X + 18 * s;
            var avatar = new RectangleF(left, box.Y + 16 * s, d, d);
            var icon = st == null ? null : IconCache.Get(st.IconId);
            if (icon != null)
            {
                var clip = g.Clip;
                using (var circle = new GraphicsPath())
                {
                    circle.AddEllipse(avatar); g.SetClip(circle, CombineMode.Intersect);
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(icon, avatar);
                }
                g.Clip = clip;
                using (var p = new Pen(fill, 1.5f * s)) g.DrawEllipse(p, avatar);
            }
            else
            {
                using (var b = new SolidBrush(Look.Soft)) g.FillEllipse(b, avatar);
                TextRenderer.DrawText(g, Initials(a.Alias), initialsFont, Rectangle.Round(avatar), Look.Forest, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            if (active) using (var p = new Pen(Look.Accent, 2.2f * s)) g.DrawEllipse(p, RectangleF.Inflate(avatar, 3.5f * s, 3.5f * s));
            if (st != null && st.Level > 0)
            {
                string lvl = st.Level.ToString();
                var size = TextRenderer.MeasureText(lvl, levelFont);
                var badge = new RectangleF(avatar.X + (d - (size.Width + 10 * s)) / 2, avatar.Bottom - 6 * s, size.Width + 10 * s, 17 * s);
                using (var path = Look.Round(badge, badge.Height / 2))
                {
                    using (var b = new SolidBrush(Look.Forest)) g.FillPath(b, path);
                    using (var p = new Pen(fill, 1.5f * s)) g.DrawPath(p, path);
                }
                TextRenderer.DrawText(g, lvl, levelFont, Rectangle.Round(badge), Look.OnDark, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }

            int right = (int)(box.Right - 18 * s);
            int x = (int)(avatar.Right + 18 * s);
            int y1 = (int)(box.Y + 15 * s), y2 = (int)(box.Y + 45 * s), y3 = (int)(box.Y + 72 * s);

            // Línea 1: alias y, a la derecha, "en uso".
            int tagWidth = 0;
            if (active && !busy)
            {
                string tag = "EN USO";
                var size = TextRenderer.MeasureText(tag, tagFont);
                var pill = new RectangleF(right - size.Width - 26 * s, y1 + 2 * s, size.Width + 26 * s, 22 * s);
                using (var path = Look.Round(pill, pill.Height / 2)) using (var b = new SolidBrush(Look.Soft)) g.FillPath(b, path);
                float dot = 6 * s;
                using (var b = new SolidBrush(Look.Accent)) g.FillEllipse(b, pill.X + 10 * s, pill.Y + (pill.Height - dot) / 2, dot, dot);
                TextRenderer.DrawText(g, tag, tagFont, new Rectangle((int)(pill.X + 20 * s), (int)pill.Y, size.Width + 2, (int)pill.Height), Look.AccentDeep, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                tagWidth = (int)pill.Width + (int)(10 * s);
            }
            TextRenderer.DrawText(g, a.Alias, aliasFont, new Rectangle(x, y1, Math.Max(10, right - x - tagWidth), (int)(28 * s)), Look.Ink, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter);

            // Línea 2: Riot ID (o usuario) con el punto de sesión; a la derecha, el juego.
            int chipsLeft = right;
            if (!String.IsNullOrEmpty(a.Game))
            {
                string game = a.Game == Games.League ? "LOL" : "VALORANT";
                var size = TextRenderer.MeasureText(game, tagFont);
                var chip = new RectangleF(right - size.Width - 16 * s, y2, size.Width + 16 * s, 20 * s);
                using (var path = Look.Round(chip, chip.Height / 2)) using (var p = new Pen(Look.Line)) g.DrawPath(p, path);
                TextRenderer.DrawText(g, game, tagFont, Rectangle.Round(chip), Look.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                chipsLeft = (int)(chip.X - 10 * s);
            }
            var line2 = new Rectangle(x, y2, Math.Max(10, chipsLeft - x), (int)(20 * s));
            if (busy)
                TextRenderer.DrawText(g, BusyText ?? "Cambiando…", busyFont, line2, Look.AccentDeep, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter);
            else
            {
                bool saved = Sessions.Contains(a.Id);
                float dot = 7 * s; var dr = new RectangleF(line2.X, line2.Y + (line2.Height - dot) / 2, dot, dot);
                if (saved) using (var b = new SolidBrush(Look.Accent)) g.FillEllipse(b, dr);
                else using (var p = new Pen(Look.Faint, 1.2f * s)) g.DrawEllipse(p, dr);
                int tx = (int)(dr.Right + 8 * s);
                string who = st != null && st.RiotId != null ? st.RiotId : a.Username;
                var whoSize = TextRenderer.MeasureText(who, dataFont);
                TextRenderer.DrawText(g, who, dataFont, new Rectangle(tx, line2.Y, Math.Max(10, line2.Right - tx), line2.Height), Look.Muted, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter);
                if (!saved && tx + whoSize.Width + 10 * s < line2.Right)
                    TextRenderer.DrawText(g, "sin sesión guardada", noteFont, new Rectangle((int)(tx + whoSize.Width + 8 * s), line2.Y, (int)(line2.Right - tx - whoSize.Width - 8 * s), line2.Height), Look.Faint, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter);
            }

            // Línea 3: rangos con el color de cada liga y, a la derecha, cuándo se actualizó.
            if (st != null)
            {
                // La fecha de actualización solo entra si sobra lugar (en el panel de detalle siempre está).
                string ago = LeagueText.Ago(st.Updated);
                int agoWidth = CardWidth >= 580 * s ? TextRenderer.MeasureText(ago, tagFont).Width : 0;
                if (agoWidth > 0) TextRenderer.DrawText(g, ago, tagFont, new Rectangle(right - agoWidth, y3, agoWidth + 2, (int)(22 * s)), Look.Faint, TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter);
                int limit = right - agoWidth - (agoWidth > 0 ? (int)(12 * s) : 0);
                int nx = DrawRank(g, "SOLO", st.Solo, x, y3, limit, s);
                DrawRank(g, "FLEX", st.Flex, nx + (int)(18 * s), y3, limit, s);
            }
            else if (a.Game != Games.Valorant)
                TextRenderer.DrawText(g, "Abrí LoL con esta cuenta para ver nivel y rango", noteFont, new Rectangle(x, y3, Math.Max(10, right - x), (int)(22 * s)), Look.Faint, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter);

            // Cambio en curso: una franja salvia recorre una pista suave al pie de la tarjeta.
            if (busy)
            {
                var track = new RectangleF(x, box.Bottom - 14 * s, right - x, 3 * s);
                using (var path = Look.Round(track, 1.5f * s)) using (var b = new SolidBrush(Look.Soft)) g.FillPath(b, path);
                float seg = track.Width * 0.3f;
                float sx = track.X + (track.Width + seg) * BusyPhase - seg;
                var bar = RectangleF.Intersect(new RectangleF(sx, track.Y, seg, track.Height), track);
                if (bar.Width > 0) using (var path = Look.Round(bar, 1.5f * s)) using (var b = new SolidBrush(Look.Accent)) g.FillPath(b, path);
            }
        }
        /// <summary>Etiqueta en mono y el rango en el color de su liga. Devuelve dónde termina.</summary>
        int DrawRank(Graphics g, string label, RankInfo rank, int x, int y, int limit, float s)
        {
            if (x >= limit) return x;
            var labelSize = TextRenderer.MeasureText(label, tagFont);
            TextRenderer.DrawText(g, label, tagFont, new Rectangle(x, y, labelSize.Width + 2, (int)(22 * s)), Look.Faint, TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter);
            x += labelSize.Width + (int)(4 * s);
            bool ranked = rank != null && rank.Ranked;
            // Emblema de la liga al lado del rango.
            var emblem = ranked ? EmblemCache.Get(rank.Tier) : null;
            if (emblem != null && x + 24 * s < limit)
            {
                float d = 22 * s;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(emblem, new RectangleF(x - 2 * s, y + (22 * s - d) / 2, d, d));
                x += (int)(d + 2 * s);
            }
            string text = LeagueText.Rank(rank);
            var size = TextRenderer.MeasureText(text, rankFont);
            int width = Math.Min(size.Width, Math.Max(0, limit - x));
            if (width <= 0) return x;
            TextRenderer.DrawText(g, text, rankFont, new Rectangle(x, y, width, (int)(22 * s)), ranked ? LeagueText.Color(rank.Tier) : Look.Faint, TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
            return x + width;
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing) { aliasFont.Dispose(); initialsFont.Dispose(); dataFont.Dispose(); tagFont.Dispose(); rankFont.Dispose(); noteFont.Dispose(); busyFont.Dispose(); levelFont.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
