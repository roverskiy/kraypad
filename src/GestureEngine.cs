using System;
using System.Collections.Generic;

namespace Kraypad
{
    public enum Zone { None, Left, Right, Top, Bottom, TopLeft, TopRight, BottomLeft, BottomRight }

    public interface IGestureHost
    {
        bool IsAssigned(Zone z);
        /// <param name="gesture">При отпускании: был распознанный жест.</param>
        void HoldCursor(bool hold, bool gesture);
        /// <summary>Палец поехал: пора прятать страницу под курсором от прокрутки.</summary>
        void ShieldScroll();
        void SuppressTapClick(bool on);
        void EdgeBegin(Zone edge);
        /// <summary>Сдвиг вдоль края с прошлого кадра, мм. Вверх и вправо: плюс.</summary>
        void EdgeMove(Zone edge, double mm);
        void EdgeEnd(Zone edge);
        void CornerDoubleTap(Zone corner);
    }

    /// <summary>Превращает кадры касаний в жесты. Не зависит от Windows, поэтому проверяется тестами.</summary>
    public sealed class GestureEngine
    {
        public double EdgeMm = 9;
        public double CornerMm = 13;

        const double StartMm = 3;       // столько надо провести вдоль края, чтобы жест начался
        const double AwayMm = 2;        // сдвиг в другую сторону возвращает обычный курсор
        const double TapMoveMm = 1.8;
        const double ShieldMm = 1;      // до этого сдвига палец, скорее всего, просто нажимает кнопку
        const long TapMs = 250, DoubleTapGapMs = 350;
        const long PalmMs = 120;        // столько ждём, что тачпад признает касание пальцем
        const double NearMm = 8;        // промах мимо зоны не дальше этого попадает в подсказку

        enum State { Idle, Pending, Active, Ignored }

        readonly IGestureHost host;
        State state = State.Idle;
        Zone corner, edge;
        double startX, startY, lastX, lastY, maxDist;
        long startT, lastTapT;
        int id;
        Zone lastTapCorner;
        bool paused, shielded;
        long weakT = -1;

        /// <summary>Чем закончилось последнее касание у края. Показывается в настройках.</summary>
        public string Note = "";

        public GestureEngine(IGestureHost host) { this.host = host; }

        public Zone Current
        {
            get { return state == State.Active ? edge : state == State.Pending ? corner : Zone.None; }
        }

        public bool Busy { get { return state == State.Pending || state == State.Active; } }

        public void Frame(PadInfo pad, List<Contact> tips, bool button, long t)
        {
            if (tips.Count == 0) { weakT = -1; Lift(t); return; }
            if (state == State.Ignored) return;

            // Лежащая ладонь не мешает: считаем только пальцы и касание, которое уже ведёт жест.
            int fingers = 0;
            bool found = false;
            Contact c = tips[0];
            foreach (Contact k in tips)
            {
                bool own = Busy && k.Id == id;
                if (!own && !k.Confident) continue;
                fingers++;
                if (own || !found) c = k;
                found |= own;
            }

            if (state == State.Idle)
            {
                if (fingers == 0)
                {
                    // Первые кадры у края бывают неуверенными, поэтому касание отбрасываем не сразу.
                    if (weakT < 0) weakT = t;
                    if (t - weakT > PalmMs) { Note = "Касание похоже на ладонь."; Cancel(); }
                    return;
                }
                // Жест начинает только один палец.
                if (fingers > 1 || button || !Begin(pad, c, t)) Cancel();
                return;
            }
            if (button) { Note = "Отменено: нажата кнопка тачпада."; Cancel(true); return; }
            if (fingers > 1 || !found) { Note = "Отменено: на тачпаде второй палец."; Cancel(); return; }

            if (paused) { paused = false; lastX = c.X; lastY = c.Y; host.HoldCursor(true, false); shielded = false; if (state == State.Active) Shield(); }
            if (state == State.Pending) Decide(pad, c);
            else Move(c);
        }

        /// <summary>Неподвижный палец: тачпад перестал слать кадры. Отпускаем курсор, но жест не забываем.</summary>
        public void Pause()
        {
            if (!Busy || paused) return;
            paused = true;
            host.HoldCursor(false, false);
        }

        public void Abort()
        {
            if (Busy) Cancel();
        }
        bool Begin(PadInfo pad, Contact c, long t)
        {
            corner = CornerAt(pad, c.X, c.Y);
            if (corner == Zone.None && SideAt(pad, c.X, true) == Zone.None && SideAt(pad, c.Y, false) == Zone.None)
            {
                double near = Math.Min(Math.Min(c.X, pad.WidthMm - c.X), Math.Min(c.Y, pad.HeightMm - c.Y));
                if (near > EdgeMm && near < EdgeMm + NearMm)
                    Note = string.Format("Мимо зоны: палец в {0:0.0} мм от края, а ширина края {1:0} мм.", near, EdgeMm);
                return false;
            }
            paused = shielded = false;
            state = State.Pending;
            id = c.Id;
            startX = c.X; startY = c.Y; startT = t; maxDist = 0;
            host.HoldCursor(true, false);
            return true;
        }

        void Decide(PadInfo pad, Contact c)
        {
            double dx = c.X - startX, dy = c.Y - startY;
            double ax = Math.Abs(dx), ay = Math.Abs(dy), dist = Math.Sqrt(dx * dx + dy * dy);
            maxDist = Math.Max(maxDist, dist);
            if (dist >= ShieldMm) Shield();
            if (dist < AwayMm) return;

            Zone side = SideAt(pad, startX, true), flat = SideAt(pad, startY, false), z = Zone.None;
            if (side == Zone.None && flat == Zone.None) { Cancel(); return; }
            if (dist < StartMm) return;

            if (side != Zone.None && (ay >= ax || flat == Zone.None)) z = side;
            else if (flat != Zone.None && (ax >= ay || side == Zone.None)) z = flat;
            bool along = z == side ? ay >= ax : ax >= ay;
            if (!along)
            {
                // Палец прижимается к самому краю: ждём, пока пойдёт вдоль. Уходит внутрь: это обычный курсор.
                bool outward = z == Zone.Left ? dx < 0 : z == Zone.Right ? dx > 0 : z == Zone.Top ? dy < 0 : dy > 0;
                if (!outward) { Note = "Обычное движение: палец ушёл от края внутрь."; Cancel(); }
                return;
            }

            Note = "Жест распознан.";            state = State.Active;
            edge = z;
            lastX = c.X; lastY = c.Y;
            lastTapCorner = Zone.None;
            host.EdgeBegin(edge);
        }

        void Shield()
        {
            if (shielded) return;
            shielded = true;
            host.ShieldScroll();
        }

        void Move(Contact c)
        {
            double mm = edge == Zone.Left || edge == Zone.Right ? lastY - c.Y : c.X - lastX;
            lastX = c.X; lastY = c.Y;
            if (mm != 0) host.EdgeMove(edge, mm);
        }

        void Lift(long t)
        {
            State was = state;
            state = State.Idle;
            if (was == State.Active)
            {
                host.EdgeEnd(edge);
                host.HoldCursor(false, true);
            }
            else if (was == State.Pending)
            {
                bool tap = corner != Zone.None && maxDist <= TapMoveMm && t - startT <= TapMs;
                if (!tap) lastTapCorner = Zone.None;
                else
                {
                    host.SuppressTapClick(true); // иначе Windows щёлкнет под курсором
                    if (lastTapCorner == corner && startT - lastTapT <= DoubleTapGapMs)
                    {
                        lastTapCorner = Zone.None;
                        host.CornerDoubleTap(corner);
                    }
                    else { lastTapCorner = corner; lastTapT = t; }
                }
                host.HoldCursor(false, false);
            }
        }

        /// <param name="pressed">Нажата кнопка: щелчок должен дойти, инерцию прокрутки не гасим.</param>
        void Cancel(bool pressed = false)
        {
            State was = state;
            state = State.Ignored; // до отрыва всех пальцев
            lastTapCorner = Zone.None;
            if (was == State.Active) host.EdgeEnd(edge);
            host.SuppressTapClick(false);
            if (was == State.Pending || was == State.Active) host.HoldCursor(false, was == State.Active && !pressed);
        }

        Zone SideAt(PadInfo pad, double v, bool horizontal)
        {
            double size = horizontal ? pad.WidthMm : pad.HeightMm;
            Zone z = Zone.None;
            if (v <= EdgeMm) z = horizontal ? Zone.Left : Zone.Top;
            else if (v >= size - EdgeMm) z = horizontal ? Zone.Right : Zone.Bottom;
            return z != Zone.None && host.IsAssigned(z) ? z : Zone.None;
        }

        Zone CornerAt(PadInfo pad, double x, double y)
        {
            bool l = x <= CornerMm, r = x >= pad.WidthMm - CornerMm;
            bool top = y <= CornerMm, bot = y >= pad.HeightMm - CornerMm;
            Zone z = l && top ? Zone.TopLeft : r && top ? Zone.TopRight
                   : l && bot ? Zone.BottomLeft : r && bot ? Zone.BottomRight : Zone.None;
            return z != Zone.None && host.IsAssigned(z) ? z : Zone.None;
        }
    }
}
