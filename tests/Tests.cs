using System;
using System.Collections.Generic;
using Kraypad;

// Проверяет логику жестов на искусственных касаниях и читает параметры настоящего тачпада.
class Host : IGestureHost
{
    public string Log = "";
    public double Sum;
    public bool Hold, Suppress, Shield;
    public Zone Off = Zone.None;
    public bool IsAssigned(Zone z) { return z != Off; }
    public void HoldCursor(bool h, bool gesture) { Hold = h; if (!h && !gesture) Shield = false; }
    public void ShieldScroll() { Shield = true; }
    public void SuppressTapClick(bool on) { Suppress = on; }
    public void EdgeBegin(Zone e) { Log += "begin:" + e + " "; }
    public void EdgeMove(Zone e, double mm) { Sum += mm; }
    public void EdgeEnd(Zone e) { Log += "end:" + e + " "; }
    public void CornerDoubleTap(Zone c) { Log += "tap2:" + c + " "; }
}

static class Tests
{
    static int failed;
    static PadInfo pad = new PadInfo { WidthMm = 100, HeightMm = 60 };
    static Host h; static GestureEngine g; static long t;

    static void New() { h = new Host(); g = new GestureEngine(h); t = 1000; }
    static Contact C(int id, double x, double y) { return new Contact { Id = id, X = x, Y = y, Confident = true }; }
    static void F(bool btn, params Contact[] c) { t += 8; g.Frame(pad, new List<Contact>(c), btn, t); }
    static void Up() { F(false); }
    static void Swipe(double x0, double y0, double x1, double y1)
    {
        for (int i = 0; i <= 40; i++) F(false, C(1, x0 + (x1 - x0) * i / 40, y0 + (y1 - y0) * i / 40));
    }
    static void Tap(double x, double y) { for (int i = 0; i < 8; i++) F(false, C(1, x, y)); Up(); }
    static void Check(string name, bool ok)
    {
        Console.WriteLine((ok ? "ok    " : "FAIL  ") + name + (ok ? "" : "   [" + h.Log + "] sum=" + h.Sum + " hold=" + h.Hold));
        if (!ok) failed++;
    }

    static int Main()
    {
        New(); Swipe(97, 50, 97, 20); Check("правый край держит курсор", h.Hold); Up();
        Check("правый край вверх", h.Log == "begin:Right end:Right " && h.Sum > 25 && !h.Hold);
        New(); Swipe(3, 20, 3, 50); Up(); Check("левый край вниз", h.Log == "begin:Left end:Left " && h.Sum < -25);
        New(); Swipe(30, 57, 60, 57); Up(); Check("нижний край вправо", h.Log == "begin:Bottom end:Bottom " && h.Sum > 25);
        New(); Swipe(60, 3, 30, 3); Up(); Check("верхний край влево", h.Log == "begin:Top end:Top " && h.Sum < -25);
        New(); Swipe(97, 2, 97, 40); Up(); Check("из угла вниз: правый край", h.Log == "begin:Right end:Right ");
        New(); Swipe(97, 30, 60, 30); Check("от края внутрь: обычный курсор", h.Log == "" && !h.Hold);
        New(); Swipe(50, 30, 97, 30); Swipe(97, 30, 97, 5); Up(); Check("из центра на край: не жест", h.Log == "" && !h.Hold);
        New(); F(false, C(1, 97, 30)); F(false, C(1, 97, 30), C(2, 80, 30)); Check("два пальца: прокрутка", !h.Hold);
        Swipe(97, 30, 97, 5); Check("после двух пальцев ждём отрыва", h.Log == ""); Up();
        Swipe(97, 40, 97, 10); Up(); Check("следующий жест работает", h.Log == "begin:Right end:Right ");
        New(); F(false, C(1, 5, 57)); F(true, C(1, 5, 57)); Check("нажатие кнопки в углу не перехвачено", !h.Hold && !h.Suppress);
        New(); Tap(5, 5); Check("одиночный тап: щелчок подавлен, действия нет", h.Log == "" && h.Suppress);
        Tap(5, 5); Check("двойной тап в углу", h.Log == "tap2:TopLeft " && !h.Hold);
        Tap(5, 5); Check("третий тап не срабатывает ещё раз", h.Log == "tap2:TopLeft ");
        New(); Tap(5, 5); t += 600; Tap(5, 5); Check("медленные тапы: не двойной", h.Log == "");
        New(); Tap(5, 5); Tap(95, 5); Check("тапы в разных углах", h.Log == "");
        New(); Tap(50, 30); Tap(50, 30); Check("тапы в центре не тронуты", h.Log == "" && !h.Suppress);
        New(); h.Off = Zone.Right; Swipe(97, 50, 97, 20); Check("отключённый край", h.Log == "" && !h.Hold);
        New(); var palm = C(1, 97, 30); palm.Confident = false; for (int i = 0; i < 30; i++) F(false, palm); Swipe(97, 30, 97, 5); Check("ладонь", h.Log == "" && !h.Hold);
        New(); Swipe(97, 50, 97, 20); g.Pause(); Check("тачпад замолчал: курсор отпущен", !h.Hold);

        // Случаи, когда свайп у края терялся и курсор уезжал
        New(); F(false, C(1, 97, 50)); F(false, C(1, 95.4, 48.5)); for (int i = 1; i <= 30; i++) F(false, C(1, 95.4, 48.5 - i)); Up();
        Check("косое начало свайпа", h.Log == "begin:Right end:Right ");
        New(); F(false, C(1, 96, 50)); for (int i = 1; i <= 30; i++) F(false, C(1, Math.Min(99.5, 96 + i), 50 - i)); Up();
        Check("палец прижимается к краю", h.Log == "begin:Right end:Right ");
        New(); F(false, C(1, 97, 50)); t += 1500; g.Pause(); Check("пауза: курсор отпущен", !h.Hold); Swipe(97, 50, 97, 20); Check("после паузы курсор снова держится", h.Hold); Up();
        Check("пауза перед свайпом", h.Log == "begin:Right end:Right ");
        New(); var weak = C(1, 97, 50); weak.Confident = false; F(false, weak); F(false, weak); Swipe(97, 50, 97, 20); Up();
        Check("первые кадры неуверенные", h.Log == "begin:Right end:Right ");
        New(); var rest = C(2, 40, 55); rest.Confident = false; for (int i = 0; i <= 30; i++) F(false, C(1, 97, 50 - i), rest); Up();
        Check("ладонь лежит на тачпаде", h.Log == "begin:Right end:Right ");

        // Правый щелчок в углу: окошко под курсором не должно появляться, пока палец не поехал
        New(); for (int i = 0; i < 20; i++) F(false, C(1, 90, 56)); Check("палец лежит в углу: окошка нет", h.Hold && !h.Shield);
        F(true, C(1, 90, 56)); Check("нажатие в углу: окошка нет", !h.Hold && !h.Shield && !h.Suppress);
        New(); F(false, C(1, 60, 56)); F(false, C(1, 60.5, 56.5)); F(false, C(1, 59.6, 55.7)); Check("палец дрожит у нижнего края: окошка нет", !h.Shield);
        New(); F(false, C(1, 97, 50)); F(false, C(1, 97, 48.8)); Check("палец поехал: окошко есть", h.Shield);
        New(); Swipe(97, 50, 97, 20); F(true, C(1, 97, 20)); Check("нажатие посреди свайпа убирает окошко", !h.Hold && !h.Shield);
        New(); Swipe(97, 50, 97, 20); Up(); Check("после свайпа окошко гасит инерцию", !h.Hold && h.Shield);
        New(); Swipe(97, 50, 97, 30); g.Pause(); Check("пауза убирает окошко", !h.Shield); F(false, C(1, 97, 29)); Check("после паузы окошко возвращается", h.Shield);
        New(); Tap(95, 55); F(false, C(1, 95, 55)); F(true, C(1, 95, 55)); Check("нажатие сразу после тапа не глотается", !h.Suppress && !h.Shield);

        PadInfo real = new TouchpadReader().Detect();
        Console.WriteLine(real == null ? "Тачпад: не найден"
            : string.Format("Тачпад: {0:0.0} x {1:0.0} мм, размер {2}, касаний в отчёте: {3}",
                real.WidthMm, real.HeightMm, real.RealSize ? "от устройства" : "типовой", real.Fingers));
        Console.WriteLine(failed == 0 ? "ВСЕ ПРОЙДЕНЫ" : "ПРОВАЛЕНО: " + failed);
        return failed;
    }
}
