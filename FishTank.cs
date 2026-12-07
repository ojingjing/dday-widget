using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace DDayWidget;

// 위젯 뒤에서 일정마다 물고기 한 마리가 헤엄치는 어항.
// 어항 전체를 작은 그림(픽셀 버퍼)으로 그린 뒤 3배로 키워 보여 주기 때문에 도트 그림처럼 보인다.
// 크기는 마감이 가까울수록 커지고(D-30 이상 0.6배 → D-Day 1.4배), 완료한 물고기는 금빛, 놓친 물고기는 유령처럼 흐리다.
public class FishTank : FrameworkElement
{
    private const int Px = 3;             // 어항 그림의 한 칸이 화면에서 차지하는 크기
    private const double SmallScale = 0.6; // D-30 이상 남았을 때의 크기
    private const double BigScale = 1.4;   // D-Day 당일의 크기
    private const int GrowDays = 30;       // 이 날수부터 점점 커지기 시작한다

    // 물고기 한 마리의 현재 상태
    private class Swimmer
    {
        public Schedule Source = null!;
        public FishInfo Info = null!;
        public int[] Body = new int[3];
        public int[] Belly = new int[3];
        public int[] Fin = new int[3];
        public FishInfo.SpriteData? Sprite;   // AI가 그린 도트 그림 (없으면 색으로 그리는 기본 물고기)
        public double X, Y, Vx, Vy, Phase, Dart, Scale;

        // 화면에서 물고기의 대략적인 가로 길이(어항 그림 칸 기준)
        public double Length
        {
            get { return Sprite != null ? Sprite.Width * 0.9 * Scale : 13 * Scale; }
        }
    }

    private class Bubble
    {
        public double X, Y, V, Wob;
        public int R;
    }

    private static readonly int[] GoldBody = { 255, 210, 60 };
    private static readonly int[] GoldBelly = { 255, 240, 160 };
    private static readonly int[] GoldFin = { 224, 160, 0 };
    private static readonly int[] GhostBody = { 184, 196, 208 };
    private static readonly int[] GhostBelly = { 226, 232, 238 };
    private static readonly int[] GhostFin = { 150, 164, 180 };

    private static readonly Random random = new Random();

    private List<Swimmer> swimmers = new List<Swimmer>();
    private List<Bubble> bubbles = new List<Bubble>();
    private WriteableBitmap? bitmap;
    private byte[] buffer = new byte[0];
    private int bw, bh;                  // 그림의 가로·세로 칸 수
    private double pointerX, pointerY;
    private bool pointerOn;
    private DispatcherTimer timer = new DispatcherTimer();
    private DateTime lastFrame = DateTime.Now;
    private double clock;                // 흐른 시간(초). 물고기의 느린 유영 경로에 쓴다.

    public FishTank()
    {
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
        ToolTipService.SetInitialShowDelay(this, 250);
        ToolTipService.SetPlacement(this, System.Windows.Controls.Primitives.PlacementMode.Mouse);

        timer.Interval = TimeSpan.FromMilliseconds(40);   // 초당 25번 그린다
        timer.Tick += Frame;
        Loaded += (s, e) => timer.Start();
        Unloaded += (s, e) => timer.Stop();
        IsVisibleChanged += (s, e) =>
        {
            if (IsVisible) timer.Start(); else timer.Stop();
        };
        SizeChanged += (s, e) => Rebuild();
    }

    // 두 변의 길이로 빗변의 길이를 구한다. (.NET에는 Math.Hypot이 없다)
    private static double Hypot(double a, double b)
    {
        return Math.Sqrt(a * a + b * b);
    }

    // ===== 밖에서 부르는 곳 =====

    // 어항에 넣을 일정들을 알려 준다. 이미 있는 물고기는 그대로 두고, 새 일정은 물고기를 만들고, 빠진 일정의 물고기는 뺀다.
    // 물고기가 새로 생겼으면 true. (그러면 호출한 쪽이 일정 파일을 다시 저장해야 한다.)
    public bool SetSchedules(List<Schedule> list)
    {
        bool created = false;
        List<Swimmer> next = new List<Swimmer>();
        foreach (Schedule s in list)
        {
            if (s.Fish == null) created = true;
            FishInfo info = s.EnsureFish();

            Swimmer? swimmer = swimmers.FirstOrDefault(x => x.Source == s);
            if (swimmer == null) swimmer = Spawn(s);
            if (swimmer.Info != info) ApplyInfo(swimmer, info);
            next.Add(swimmer);
        }
        swimmers = next;
        return created;
    }

    // ===== 물고기 만들기 =====

    private Swimmer Spawn(Schedule s)
    {
        double w = ActualWidth > 50 ? ActualWidth : 300;
        double h = ActualHeight > 50 ? ActualHeight : 300;
        Swimmer swimmer = new Swimmer
        {
            Source = s,
            X = 30 + random.NextDouble() * (w - 60),
            Y = 30 + random.NextDouble() * (h - 90),
            Vx = random.Next(2) == 0 ? -0.8 : 0.8,
            Vy = (random.NextDouble() - 0.5) * 0.3,
            Phase = random.NextDouble() * 6.28,
        };
        ApplyInfo(swimmer, s.EnsureFish());
        swimmer.Scale = TargetScale(s);
        return swimmer;
    }

    private static void ApplyInfo(Swimmer swimmer, FishInfo info)
    {
        swimmer.Info = info;
        swimmer.Body = ParseHex(info.Body);
        swimmer.Belly = ParseHex(info.Belly);
        swimmer.Fin = ParseHex(info.Fin);
        swimmer.Sprite = info.BuildSprite();
    }

    private static int[] ParseHex(string hex)
    {
        if (!FishInfo.IsHex(hex)) return new[] { 255, 128, 34 };
        return new[]
        {
            Convert.ToInt32(hex.Substring(1, 2), 16),
            Convert.ToInt32(hex.Substring(3, 2), 16),
            Convert.ToInt32(hex.Substring(5, 2), 16),
        };
    }

    // 마감이 가까울수록 큰 크기. 지난 일정은 완료했으면 가장 크게, 놓쳤으면 조금 작게.
    private static double TargetScale(Schedule s)
    {
        if (s.IsPast) return s.IsDone ? BigScale : 0.9;
        if (s.Current == null) return SmallScale;

        int days = (s.Current.Date - DateTime.Today).Days;
        double closeness = 1 - Math.Clamp(days, 0, GrowDays) / (double)GrowDays;
        return SmallScale + (BigScale - SmallScale) * closeness;
    }

    // ===== 마우스 =====

    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Point p = e.GetPosition(this);
        pointerX = p.X;
        pointerY = p.Y;
        pointerOn = true;

        // 마우스 아래에 물고기가 있으면 이름을 알려 준다.
        Swimmer? hit = null;
        double best = double.MaxValue;
        foreach (Swimmer f in swimmers)
        {
            double d = Hypot(f.X - p.X, f.Y - p.Y);
            if (d < f.Length * Px * 0.6 && d < best)
            {
                best = d;
                hit = f;
            }
        }

        if (hit == null)
        {
            ToolTip = null;
            return;
        }

        string text = hit.Source.Title;
        if (hit.Info.Name != "") text += "\n" + hit.Info.Name;
        if (hit.Info.Note != "") text += " · " + hit.Info.Note;
        ToolTip = text;
    }

    protected override void OnMouseLeave(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        pointerOn = false;
        ToolTip = null;
    }

    // ===== 그리기 =====

    // 크기가 바뀌었을 때 그림판(버퍼)을 새로 만든다.
    private void Rebuild()
    {
        bw = (int)(ActualWidth / Px);
        bh = (int)(ActualHeight / Px);
        if (bw < 8 || bh < 8)
        {
            bitmap = null;
            return;
        }
        bitmap = new WriteableBitmap(bw, bh, 96, 96, PixelFormats.Pbgra32, null);
        buffer = new byte[bw * bh * 4];
    }

    private void Frame(object? sender, EventArgs e)
    {
        DateTime now = DateTime.Now;
        double dt = Math.Min(0.1, (now - lastFrame).TotalSeconds);
        lastFrame = now;
        clock += dt;

        if (bitmap == null)
        {
            Rebuild();
            if (bitmap == null) return;
        }

        Step(dt * 60);
        Draw();
        InvalidateVisual();
    }

    // 물고기와 거품을 한 걸음 움직인다. k는 60프레임 기준 몇 걸음인지.
    private void Step(double k)
    {
        double w = ActualWidth;
        double h = ActualHeight;

        for (int i = 0; i < swimmers.Count; i++)
        {
            Swimmer f = swimmers[i];
            double ax = 0, ay = 0;

            // 물고기마다 어항 안을 천천히 도는 자기만의 길이 있다.
            double hx = w * (0.5 + 0.38 * Math.Sin(clock * 0.07 + i * 1.9));
            double hy = h * (0.46 + 0.28 * Math.Cos(clock * 0.09 + i * 2.7));
            ax += (hx - f.X) * 0.00035;
            ay += (hy - f.Y) * 0.00035;

            // 이리저리 기웃거린다.
            f.Phase += (0.18 + Hypot(f.Vx, f.Vy) * 0.12) * k;
            ax += Math.Sin(clock * 0.7 + i * 1.7) * 0.012;
            ay += Math.Cos(clock * 0.9 + i * 2.3) * 0.008;

            // 벽, 수면, 바닥에서는 밀려 난다.
            double m = 34;
            if (f.X < m) ax += (m - f.X) * 0.006;
            if (f.X > w - m) ax -= (f.X - (w - m)) * 0.006;
            if (f.Y < m) ay += (m - f.Y) * 0.006;
            if (f.Y > h - m - 24) ay -= (f.Y - (h - m - 24)) * 0.008;

            // 마우스가 다가오면 놀라서 달아난다.
            if (pointerOn)
            {
                double dx = f.X - pointerX;
                double dy = f.Y - pointerY;
                double d = Hypot(dx, dy);
                if (d < 90 && d > 0.1)
                {
                    double p = (90 - d) / 90;
                    ax += dx / d * p * 0.5;
                    ay += dy / d * p * 0.5;
                    f.Dart = Math.Max(f.Dart, p);
                }
            }
            f.Dart = Math.Max(0, f.Dart - 0.02 * k);

            double maxV = 1.1 * (1 + f.Dart * 2);
            f.Vx += ax * k;
            f.Vy += ay * k;
            double v = Hypot(f.Vx, f.Vy);
            if (v > maxV)
            {
                f.Vx *= maxV / v;
                f.Vy *= maxV / v;
            }
            else if (v < 0.35)
            {
                f.Vx *= 0.35 / Math.Max(v, 0.01);
                f.Vy *= 0.35 / Math.Max(v, 0.01);
            }
            f.Vy *= 0.985;
            f.X += f.Vx * k;
            f.Y += f.Vy * k;

            // 크기는 목표 크기를 향해 천천히 변한다.
            double target = TargetScale(f.Source);
            f.Scale += (target - f.Scale) * Math.Min(1, 0.03 * k);
        }

        // 거품은 위로 올라가며 흔들린다.
        if (random.NextDouble() < 0.04 * k)
        {
            bubbles.Add(new Bubble
            {
                X = w * (0.08 + random.NextDouble() * 0.84),
                Y = h - 12,
                R = random.Next(1, 3),
                V = 0.35 + random.NextDouble() * 0.4,
                Wob = random.NextDouble() * 6,
            });
        }
        foreach (Bubble b in bubbles)
        {
            b.Y -= b.V * k;
            b.Wob += 0.08 * k;
        }
        bubbles.RemoveAll(b => b.Y < -10);
    }

    // 버퍼에 물풀, 거품, 물고기를 그리고 그림으로 올린다. 물은 위젯의 배경 그라데이션이 그대로 비친다.
    private void Draw()
    {
        if (bitmap == null) return;
        Array.Clear(buffer, 0, buffer.Length);

        // 바닥의 물풀
        for (int s = 2; s < bw; s += 11)
        {
            int baseX = s + (s * 7 % 5);
            int tall = 14 + (s * 13 % 12);   // 해초 길이 (칸 수). 숫자를 키우면 더 길어진다.
            for (int k = 0; k < tall; k++)
            {
                int x = (int)Math.Round(baseX + Math.Sin(clock * 1.3 + s + k * 0.35) * (k * 0.12));
                int y = bh - 1 - k;
                bool dark = k % 3 == 0;
                Put(x, y, dark ? 34 : 52, dark ? 130 : 160, dark ? 96 : 110, 0.75);
            }
        }

        // 거품
        foreach (Bubble b in bubbles)
        {
            int bx = (int)Math.Round((b.X + Math.Sin(b.Wob) * 3) / Px);
            int by = (int)Math.Round(b.Y / Px);
            for (int yy = -b.R; yy <= b.R; yy++)
            {
                for (int xx = -b.R; xx <= b.R; xx++)
                {
                    if (xx * xx + yy * yy > b.R * b.R + 0.5) continue;
                    bool rim = xx * xx + yy * yy >= b.R * b.R - 0.5 || b.R == 1;
                    Put(bx + xx, by + yy, 255, 255, 255, rim ? 0.6 : 0.2);
                }
            }
        }

        foreach (Swimmer f in swimmers) PaintFish(f);

        bitmap.WritePixels(new Int32Rect(0, 0, bw, bh), buffer, bw * 4, 0);
    }

    // 물고기 한 마리를 칸마다 색을 정해 그린다. 몸 타원, 눈, 줄무늬, 꼬리와 등지느러미.
    private void PaintFish(Swimmer f)
    {
        if (f.Sprite != null)
        {
            PaintSprite(f);
            return;
        }

        bool done = f.Source.IsDone;
        bool ghost = f.Source.IsPast && !done;

        int[] body = ghost ? GhostBody : done ? GoldBody : f.Body;
        int[] belly = ghost ? GhostBelly : done ? GoldBelly : f.Belly;
        int[] fin = ghost ? GhostFin : done ? GoldFin : f.Fin;
        double alpha = ghost ? 0.4 : 1;

        double length = 13 * f.Scale;
        double thick = length * 0.52;
        double cx = f.X / Px;
        double cy = f.Y / Px;
        int facing = f.Vx >= 0 ? 1 : -1;
        double tilt = Math.Clamp(Math.Atan2(f.Vy, Math.Abs(f.Vx) + 0.001), -0.6, 0.6) * facing;
        double ca = Math.Cos(-tilt);
        double sa = Math.Sin(-tilt);
        double wag = Math.Sin(f.Phase) * 0.35;
        int reach = (int)Math.Ceiling(length * 0.75);

        for (int py = (int)Math.Floor(cy - reach); py <= cy + reach; py++)
        {
            for (int px = (int)Math.Floor(cx - reach); px <= cx + reach; px++)
            {
                // 물고기 자신의 좌표로 옮긴다. u는 몸을 따라(머리가 +), v는 몸을 가로질러.
                double dx = (px + 0.5 - cx) * facing;
                double dy = py + 0.5 - cy;
                double u = dx * ca - dy * sa * facing;
                double v = dx * sa * facing + dy * ca;

                int[]? color = null;
                double bu = u / (length * 0.5);
                double bv = v / (thick * 0.5);
                if (bu * bu + bv * bv <= 1)
                {
                    color = v > thick * 0.12 ? belly : v < -thick * 0.22 ? fin : body;
                    if (f.Info.Stripe && (Math.Abs(u - length * 0.12) < 0.9 || Math.Abs(u + length * 0.18) < 0.8))
                    {
                        color = ghost ? GhostBelly : new[] { 255, 255, 255 };
                    }
                    if (Math.Abs(u - length * 0.3) < 0.75 && Math.Abs(v + thick * 0.08) < 0.75)
                    {
                        color = new[] { 18, 22, 30 };
                    }
                }
                else
                {
                    // 꼬리: 몸 뒤에서 흔들리는 부채꼴
                    double tu = -u - length * 0.42;
                    double tv = v - wag * tu;
                    if (tu > 0 && tu < length * 0.32 && Math.Abs(tv) < tu * 0.95 + 0.4) color = fin;
                    // 등지느러미
                    else if (u > -length * 0.15 && u < length * 0.15 && v < -thick * 0.45
                             && v > -thick * 0.45 - (length * 0.15 - Math.Abs(u)) * 0.9) color = fin;
                }

                if (color != null) Put(px, py, color[0], color[1], color[2], alpha);
            }
        }
    }

    // AI가 그린 도트 그림 물고기를 그린다. 어항의 칸마다 "그림의 어느 칸인지"를 거꾸로 찾아 색을 가져온다.
    private void PaintSprite(Swimmer f)
    {
        FishInfo.SpriteData sprite = f.Sprite!;
        bool done = f.Source.IsDone;
        bool ghost = f.Source.IsPast && !done;
        double alpha = ghost ? 0.4 : 1;

        double cell = 0.9 * f.Scale;   // 그림 한 칸이 어항 그림에서 차지하는 칸 수
        double cx = f.X / Px;
        double cy = f.Y / Px;
        int facing = f.Vx >= 0 ? 1 : -1;
        double tilt = Math.Clamp(Math.Atan2(f.Vy, Math.Abs(f.Vx) + 0.001), -0.6, 0.6) * facing;
        double ca = Math.Cos(-tilt);
        double sa = Math.Sin(-tilt);
        double wag = Math.Sin(f.Phase) * 0.35;
        int reach = (int)Math.Ceiling(Math.Max(sprite.Width, sprite.Height) * cell * 0.6) + 2;

        for (int py = (int)Math.Floor(cy - reach); py <= cy + reach; py++)
        {
            for (int px = (int)Math.Floor(cx - reach); px <= cx + reach; px++)
            {
                double dx = (px + 0.5 - cx) * facing;
                double dy = py + 0.5 - cy;
                double u = dx * ca - dy * sa * facing;
                double v = dx * sa * facing + dy * ca;

                double sx = u / cell + sprite.Width / 2.0;
                double sy = v / cell + sprite.Height / 2.0;

                // 꼬리 쪽 칸들은 위아래로 흔들린다.
                double tailEdge = sprite.Width * 0.35;
                if (sx < tailEdge) sy -= wag * (tailEdge - sx) * 0.3;

                int ix = (int)Math.Floor(sx);
                int iy = (int)Math.Floor(sy);
                if (ix < 0 || iy < 0 || ix >= sprite.Width || iy >= sprite.Height) continue;

                int c = sprite.Pixels[iy * sprite.Width + ix];
                if (c == 0) continue;

                int r = (c >> 16) & 255, g = (c >> 8) & 255, b = c & 255;
                if (done)
                {
                    // 완료: 금빛이 감돌게 한다.
                    r = (int)(r * 0.6 + 255 * 0.4);
                    g = (int)(g * 0.6 + 215 * 0.4);
                    b = (int)(b * 0.6 + 80 * 0.4);
                }
                else if (ghost)
                {
                    // 놓침: 색이 바랜 유령
                    r = (int)(r * 0.3 + 184 * 0.7);
                    g = (int)(g * 0.3 + 196 * 0.7);
                    b = (int)(b * 0.3 + 208 * 0.7);
                }
                Put(px, py, r, g, b, alpha);
            }
        }
    }

    // 버퍼의 한 칸에 색을 겹쳐 올린다. (Pbgra32는 색에 투명도를 미리 곱해 두는 방식)
    private void Put(int x, int y, int r, int g, int b, double a)
    {
        if (x < 0 || y < 0 || x >= bw || y >= bh) return;
        int i = (y * bw + x) * 4;
        double keep = 1 - a;
        buffer[i] = (byte)(b * a + buffer[i] * keep);
        buffer[i + 1] = (byte)(g * a + buffer[i + 1] * keep);
        buffer[i + 2] = (byte)(r * a + buffer[i + 2] * keep);
        buffer[i + 3] = (byte)(255 * a + buffer[i + 3] * keep);
    }

    protected override void OnRender(DrawingContext dc)
    {
        // 투명한 바탕을 깔아 둬야 마우스 움직임을 받을 수 있다.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (bitmap == null) return;

        dc.PushClip(new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight), 12, 12));
        dc.DrawImage(bitmap, new Rect(0, 0, bw * Px, bh * Px));
        dc.Pop();
    }
}
