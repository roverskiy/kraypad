using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Kraypad
{
    /// <summary>
    /// Невидимое окошко под курсором на время жеста. Windows сама прокручивает одним пальцем у края,
    /// а браузеры получают эту прокрутку в обход перехвата мыши. С окошком она уходит в никуда.
    /// </summary>
    sealed class ScrollShield : NativeWindow
    {
        const int Side = 80;
        public bool Visible;

        public ScrollShield()
        {
            // Слой с прозрачностью 1 из 255: глазом не видно, но ввод окно принимает.
            CreateHandle(new CreateParams
            {
                Caption = "Kraypad.Shield", Style = unchecked((int)0x80000000), // WS_POPUP
                ExStyle = 0x08000000 | 0x80 | 0x8 | 0x80000, Width = Side, Height = Side
            });
            SetLayeredWindowAttributes(Handle, 0, 1, 2);
        }

        public void Show(int x, int y)
        {
            SetWindowPos(Handle, (IntPtr)(-1), x - Side / 2, y - Side / 2, Side, Side, 0x10 | 0x40); // без захвата фокуса
            Visible = true;
        }

        public void Hide()
        {
            if (Visible) SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x1 | 0x2 | 0x4 | 0x10 | 0x80);
            Visible = false;
        }

        [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hh, uint flags);
    }

    /// <summary>
    /// Держит курсор на месте во время жеста и глотает щелчок от тапа в углу.
    /// Перехват мыши ставится только на время касания зоны, в остальное время его нет.
    /// </summary>
    public sealed class CursorGuard
    {
        const int SuppressMs = 400;
        const int InertiaMs = 700; // после отрыва пальца прокрутка ещё катится по инерции

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        delegate IntPtr HookProc(int code, IntPtr wp, IntPtr lp);

        readonly HookProc proc; // ссылка, чтобы сборщик мусора не удалил обработчик
        readonly Action drain;
        IntPtr hook;
        bool hold, clipped, leftDown;
        readonly ScrollShield shield = new ScrollShield();
        int suppressFrom, releasedAt;
        bool suppress;
        RECT oldClip;

        /// <param name="drain">Обрабатывает уже пришедшие касания, чтобы решать о щелчке по свежим данным.</param>
        public CursorGuard(Action drain)
        {
            this.drain = drain;
            proc = OnMouse;
        }

        /// <param name="gesture">При отпускании: жест состоялся, инерцию прокрутки тоже надо погасить.</param>
        public void Hold(bool on, bool gesture)
        {
            if (!on && !gesture) shield.Hide();
            if (on == hold) return;
            hold = on;
            releasedAt = Environment.TickCount;
            if (on)
            {
                shield.Hide(); // осталось от прошлого жеста
                Install();
                POINT p;
                if (GetCursorPos(out p) && GetClipCursor(out oldClip))
                {
                    var r = new RECT { L = p.X, T = p.Y, R = p.X + 1, B = p.Y + 1 };
                    clipped = ClipCursor(ref r);
                }
            }
            else if (clipped)
            {
                clipped = false;
                ClipCursor(ref oldClip);
            }
        }

        /// <summary>
        /// Ставит окошко под курсор. Только когда палец уже поехал: если сделать это при касании,
        /// значки у часов не замечают правый щелчок, потому что курсор на миг был не на них.
        /// </summary>
        public void Shield()
        {
            POINT p;
            if (hold && !shield.Visible && GetCursorPos(out p)) shield.Show(p.X, p.Y);
        }

        public void SuppressClick(bool on)
        {
            suppress = on;
            suppressFrom = Environment.TickCount;
            if (on) Install();
        }

        bool Suppressing { get { return suppress && unchecked(Environment.TickCount - suppressFrom) < SuppressMs; } }

        /// <summary>Вызывать по таймеру: снимает перехват, когда он больше не нужен.</summary>
        public void Tick()
        {
            if (hook == IntPtr.Zero || hold || Suppressing) return;
            if (shield.Visible && unchecked(Environment.TickCount - releasedAt) < InertiaMs) return;
            shield.Hide();
            // Щелчок уже проглочен, но отпускание не пришло: ждём его не дольше двух секунд.
            if (leftDown && unchecked(Environment.TickCount - suppressFrom) < 2000) return;
            Release();
        }

        public void Release()
        {
            Hold(false, false);
            suppress = leftDown = false;
            if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
            hook = IntPtr.Zero;
        }

        void Install()
        {
            if (hook == IntPtr.Zero) hook = SetWindowsHookEx(14, proc, GetModuleHandle(null), 0);
        }

        IntPtr OnMouse(int code, IntPtr wp, IntPtr lp)
        {
            if (code == 0)
            {
                drain();
                bool eat = false;
                // Мышь снова в деле: убираем окошко до того, как Windows решит, кому отдать событие.
                if (!hold && shield.Visible && (int)wp != 0x20A && (int)wp != 0x20E) shield.Hide();
                switch ((int)wp)
                {
                    case 0x200: eat = hold; break;
                    case 0x20A:
                    case 0x20E: eat = hold || shield.Visible; break; // прокрутка
                    case 0x201: eat = leftDown = Suppressing; break;
                    // Правый щелчок не трогаем: тап одним пальцем его не даёт, значит, нажали нарочно.
                    case 0x202: eat = leftDown; leftDown = false; break;
                }
                if (eat) return (IntPtr)1;
            }
            return CallNextHookEx(hook, code, wp, lp);
        }

        [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc p, IntPtr mod, uint thread);
        [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr wp, IntPtr lp);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")] static extern bool ClipCursor(ref RECT r);
        [DllImport("user32.dll")] static extern bool GetClipCursor(out RECT r);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
    }
}
