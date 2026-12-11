using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace DDayWidget;

// 위젯 뒤에서 일정마다 관상어 한 마리가 헤엄치는 어항.
// 물고기는 곡선(벡터)으로 그려서 부드럽고, 등은 어둡고 배는 밝은 그라데이션과 반투명 지느러미를 가진다.
// 크기는 마감이 가까울수록 커지고(D-30 이상 0.6배 → D-Day 1.4배), 완료한 물고기는 금빛, 놓친 물고기는 유령처럼 흐리다.
// 멀리 있는 물고기는 작고 흐리고 느리게 해서 깊이를 준다.
public class FishTank : FrameworkElement
{
    // ===== 손볼 만한 숫자들 =====
    private const double SmallScale = 0.6;   // D-30 이상 남았을 때의 크기
    private const double BigScale = 1.4;     // D-Day 당일의 크기
    private const int GrowDays = 30;         // 이 날수부터 점점 커지기 시작한다
    private const double FarShrink = 0.28;   // 가장 먼 물고기가 작아지는 정도
    private const double FarFade = 0.40;     // 가장 먼 물고기가 흐려지는 정도

    // 물고기 종류별 모양. 몸 길이를 1로 두고 비율로 적는다.
    private class SpeciesShape
    {
        public string Key = "";
        public double Length;       // 화면에서의 몸 길이(DIP)
        public double Height;       // 몸 두께 비율
        public double TailLength;   // 꼬리 길이
        public double TailSpread;   // 꼬리가 벌어진 정도
        public double DorsalH;      // 등지느러미 높이
        public double AnalH;        // 배지느러미 높이
        public Geometry Body = Geometry.Empty;
        public Geometry Tail = Geometry.Empty;
        public Geometry Dorsal = Geometry.Empty;
        public Geometry Anal = Geometry.Empty;
    }

    private static readonly Dictionary<string, SpeciesShape> Shapes = BuildShapes();

    private static Dictionary<string, SpeciesShape> BuildShapes()
    {
        SpeciesShape[] list =
        {
            new SpeciesShape { Key = "tetra",    Length = 22, Height = 0.26, TailLength = 0.22, TailSpread = 0.55, DorsalH = 0.16, AnalH = 0.14 },
            new SpeciesShape { Key = "betta",    Length = 30, Height = 0.32, TailLength = 0.55, TailSpread = 1.10, DorsalH = 0.34, AnalH = 0.34 },
            new SpeciesShape { Key = "goldfish", Length = 32, Height = 0.44, TailLength = 0.46, TailSpread = 0.90, DorsalH = 0.28, AnalH = 0.20 },
            new SpeciesShape { Key = "angel",    Length = 30, Height = 0.78, TailLength = 0.26, TailSpread = 0.70, DorsalH = 0.62, AnalH = 0.60 },
            new SpeciesShape { Key = "guppy",    Length = 24, Height = 0.30, TailLength = 0.50, TailSpread = 0.95, DorsalH = 0.24, AnalH = 0.14 },
            new SpeciesShape { Key = "clown",    Length = 26, Height = 0.42, TailLength = 0.26, TailSpread = 0.50, DorsalH = 0.22, AnalH = 0.12 },
        };

        Dictionary<string, SpeciesShape> result = new Dictionary<string, SpeciesShape>();
        foreach (SpeciesShape s in list)
        {
            double h = s.Height;

            // 몸: 코(0.5, 0)에서 시작해 등을 따라 꼬리 자루로 갔다가, 배를 따라 코로 돌아온다.
            s.Body = Make(c =>
            {
                c.BeginFigure(new Point(0.5, 0), true, true);
                c.BezierTo(new Point(0.42, -h * 0.55), new Point(-0.02, -h * 0.62), new Point(-0.32, -h * 0.12), true, true);
                c.LineTo(new Point(-0.32, h * 0.12), true, true);
                c.BezierTo(new Point(-0.02, h * 0.58), new Point(0.40, h * 0.52), new Point(0.5, 0), true, true);
            });

            // 꼬리: 꼬리 자루(-0.30)에서 부채꼴로 벌어진다. 뒤쪽 가장자리는 안으로 살짝 오목하다.
            double tl = s.TailLength;
            double ts = h * s.TailSpread;
            s.Tail = Make(c =>
            {
                c.BeginFigure(new Point(-0.30, -h * 0.09), true, true);
                c.BezierTo(new Point(-0.30 - tl * 0.5, -h * 0.10), new Point(-0.30 - tl * 0.9, -ts * 0.6), new Point(-0.30 - tl, -ts), true, true);
                c.QuadraticBezierTo(new Point(-0.30 - tl * 0.72, 0), new Point(-0.30 - tl, ts), true, true);
                c.BezierTo(new Point(-0.30 - tl * 0.9, ts * 0.6), new Point(-0.30 - tl * 0.5, h * 0.10), new Point(-0.30, h * 0.09), true, true);
            });

            double dh = s.DorsalH;
            s.Dorsal = Make(c =>
            {
                c.BeginFigure(new Point(0.20, -h * 0.46), true, true);
                c.BezierTo(new Point(0.10, -h * 0.5 - dh * 0.9), new Point(-0.05, -h * 0.5 - dh), new Point(-0.24, -h * 0.28), true, true);
                c.LineTo(new Point(0.0, -h * 0.30), true, true);
            });

            double ah = s.AnalH;
            s.Anal = Make(c =>
            {
                c.BeginFigure(new Point(0.04, h * 0.46), true, true);
                c.BezierTo(new Point(-0.04, h * 0.5 + ah * 0.9), new Point(-0.15, h * 0.5 + ah), new Point(-0.27, h * 0.20), true, true);
                c.LineTo(new Point(-0.06, h * 0.28), true, true);
            });

            result[s.Key] = s;
        }
        return result;
    }

    private static Geometry Make(Action<StreamGeometryContext> draw)
    {
        StreamGeometry geometry = new StreamGeometry();
        using (StreamGeometryContext context = geometry.Open()) draw(context);
        geometry.Freeze();
        return geometry;
    }

    // 물고기 한 마리의 색 모음. 색이나 상태(완료/지남)가 바뀔 때만 새로 만든다.
    private class Look
    {
        public FishInfo? Info;
        public bool Done, Ghost;
        public Brush Body = Brushes.Gray;
        public Brush Fin = Brushes.Gray;
        public Brush Tail = Brushes.Gray;
        public Brush PatternSoft = Brushes.White;
        public Brush PatternStrong = Brushes.White;
        public double Opacity = 1;
    }

    private class Swimmer
    {
        public Schedule Source = null!;
        public FishInfo Info = null!;
        public SpeciesShape Shape = null!;
        public Look Look = new Look();
        public double Depth;   // 0 가까움 ~ 1 멂
        public double X, Y, Vx, Vy, Phase, Dart, Scale;
        public double Facing = 1;   // 바라보는 방향. 방향을 바꿀 때 -1~1 사이로 부드럽게 변한다.
        public double Tilt;

        // 몸 길이(DIP)
        public double DrawLength
        {
            get { return Shape.Length * Scale * (1 - FarShrink * Depth); }
        }
    }

    private class Bubble
    {
        public double X, Y, V, Wob, R;
    }

    private class Mote
    {
        public double X, Y, V, R, Phase;
    }

    private static readonly Random random = new Random();

    private List<Swimmer> swimmers = new List<Swimmer>();
    private List<Bubble> bubbles = new List<Bubble>();
    private List<Mote> motes = new List<Mote>();
    private double pointerX, pointerY;
    private bool pointerOn;
    private DispatcherTimer timer = new DispatcherTimer();
    private DateTime lastFrame = DateTime.Now;
    private double clock;   // 흐른 시간(초)

    // 바닥의 수초 무리: 위치(너비에 대한 비율), 잎 개수, 색 종류
    private static readonly (double X, int Blades, int Tone)[] Plants =
    {
        (0.06, 5, 0), (0.12, 4, 2), (0.20, 3, 1), (0.84, 4, 1), (0.91, 5, 0), (0.96, 3, 2),
    };

    public FishTank()
    {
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

        for (int i = 0; i < 22; i++)
        {
            motes.Add(new Mote
            {
                X = random.NextDouble(),
                Y = random.NextDouble(),
                V = 0.02 + random.NextDouble() * 0.05,
                R = 0.7 + random.NextDouble() * 1.1,
                Phase = random.NextDouble() * 6.28,
            });
        }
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

        // 먼 물고기부터 그려야 가까운 물고기가 위에 겹친다.
        swimmers = next.OrderByDescending(x => x.Depth).ToList();
        return created;
    }

    // ===== 물고기 만들기 =====

    // 같은 글자는 늘 같은 값이 나오는 간단한 해시. (string.GetHashCode는 실행할 때마다 달라진다)
    private static int StableHash(string text)
    {
        int hash = 17;
        foreach (char ch in text) hash = hash * 31 + ch;
        return Math.Abs(hash == int.MinValue ? 0 : hash);
    }

    private Swimmer Spawn(Schedule s)
    {
        double w = ActualWidth > 50 ? ActualWidth : 300;
        double h = ActualHeight > 50 ? ActualHeight : 300;
        Swimmer swimmer = new Swimmer
        {
            Source = s,
            X = 30 + random.NextDouble() * (w - 60),
            Y = 30 + random.NextDouble() * (h - 90),
            Vx = random.Next(2) == 0 ? -0.6 : 0.6,
            Vy = (random.NextDouble() - 0.5) * 0.2,
            Phase = random.NextDouble() * 6.28,
            // 깊이는 제목으로 정한다. 같은 일정은 늘 같은 깊이에서 헤엄친다.
            Depth = (StableHash(s.Title) % 100) / 100.0,
        };
        swimmer.Facing = swimmer.Vx >= 0 ? 1 : -1;
        ApplyInfo(swimmer, s.EnsureFish());
        swimmer.Scale = TargetScale(s);
        return swimmer;
    }

    private static void ApplyInfo(Swimmer swimmer, FishInfo info)
    {
        swimmer.Info = info;

        // 종류가 비어 있으면(AI가 아직 안 골랐으면) 제목으로 임시 종류를 정한다.
        string key = info.Species;
        if (!Shapes.ContainsKey(key)) key = FishInfo.SpeciesKeys[StableHash(swimmer.Source.Title) % FishInfo.SpeciesKeys.Length];
        swimmer.Shape = Shapes[key];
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

    // ===== 색 =====

    private static Color ParseColor(string hex, Color fallback)
    {
        if (!FishInfo.IsHex(hex)) return fallback;
        return Color.FromRgb(
            Convert.ToByte(hex.Substring(1, 2), 16),
            Convert.ToByte(hex.Substring(3, 2), 16),
            Convert.ToByte(hex.Substring(5, 2), 16));
    }

    private static Color Mix(Color a, Color b, double t)
    {
        return Color.FromRgb(
            (byte)(a.R + (b.R - a.R) * t),
            (byte)(a.G + (b.G - a.G) * t),
            (byte)(a.B + (b.B - a.B) * t));
    }

    private static Color WithAlpha(Color c, double alpha)
    {
        return Color.FromArgb((byte)Math.Clamp(alpha * 255, 0, 255), c.R, c.G, c.B);
    }

    // 원색이 튀지 않게 채도를 살짝 낮추고, 완료/지남 상태의 색을 입힌다.
    private static Color Tone(string hex, bool done, bool ghost)
    {
        Color c = ParseColor(hex, Color.FromRgb(126, 147, 173));
        byte gray = (byte)(c.R * 0.3 + c.G * 0.59 + c.B * 0.11);
        c = Mix(c, Color.FromRgb(gray, gray, gray), 0.10);
        c = Mix(c, Color.FromRgb(20, 40, 70), 0.12);   // 밝은 배경에서 옅은 색이 묻히지 않게 살짝 어둡게
        if (done) c = Mix(c, Color.FromRgb(255, 205, 100), 0.45);
        if (ghost) c = Mix(c, Color.FromRgb(170, 185, 200), 0.75);
        return c;
    }

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    // 상태가 바뀌었을 때만 물고기의 붓(색)을 새로 만든다.
    private static Look GetLook(Swimmer f)
    {
        bool done = f.Source.IsDone;
        bool ghost = f.Source.IsPast && !done;
        Look look = f.Look;
        if (look.Info == f.Info && look.Done == done && look.Ghost == ghost) return look;

        Color body = Tone(f.Info.Body, done, ghost);
        Color belly = Tone(f.Info.Belly, done, ghost);
        Color fin = Tone(f.Info.Fin, done, ghost);
        double h = f.Shape.Height;

        // 몸: 등은 어둡게, 배는 밝게
        LinearGradientBrush bodyBrush = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            StartPoint = new Point(0, -h * 0.5),
            EndPoint = new Point(0, h * 0.5),
        };
        bodyBrush.GradientStops.Add(new GradientStop(Mix(body, Colors.Black, 0.22), 0.0));
        bodyBrush.GradientStops.Add(new GradientStop(body, 0.42));
        bodyBrush.GradientStops.Add(new GradientStop(Mix(body, belly, 0.6), 0.68));
        bodyBrush.GradientStops.Add(new GradientStop(belly, 1.0));

        // 꼬리: 뿌리는 진하고 끝은 투명하게 번진다.
        LinearGradientBrush tailBrush = new LinearGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            StartPoint = new Point(-0.30, 0),
            EndPoint = new Point(-0.30 - f.Shape.TailLength, 0),
        };
        tailBrush.GradientStops.Add(new GradientStop(WithAlpha(fin, 0.85), 0.0));
        tailBrush.GradientStops.Add(new GradientStop(WithAlpha(Mix(fin, Colors.White, 0.25), 0.35), 1.0));

        look.Info = f.Info;
        look.Done = done;
        look.Ghost = ghost;
        look.Body = Frozen(bodyBrush);
        look.Tail = Frozen(tailBrush);
        look.Fin = Frozen(new SolidColorBrush(WithAlpha(fin, 0.72)));
        look.PatternSoft = Frozen(new SolidColorBrush(WithAlpha(Mix(fin, Colors.White, 0.35), 0.55)));
        look.PatternStrong = Frozen(new SolidColorBrush(WithAlpha(Mix(fin, Colors.White, 0.45), 0.92)));
        look.Opacity = ghost ? 0.38 : 1;
        return look;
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
            if (d < Math.Max(14, f.DrawLength * 0.6) && d < best)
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

    // ===== 움직임 =====

    private void Frame(object? sender, EventArgs e)
    {
        DateTime now = DateTime.Now;
        double dt = Math.Min(0.1, (now - lastFrame).TotalSeconds);
        lastFrame = now;
        clock += dt;

        Step(dt * 60);
        InvalidateVisual();
    }

    // 물고기와 거품을 한 걸음 움직인다. k는 60프레임 기준 몇 걸음인지.
    private void Step(double k)
    {
        double w = ActualWidth;
        double h = ActualHeight;
        if (w < 20 || h < 20) return;

        for (int i = 0; i < swimmers.Count; i++)
        {
            Swimmer f = swimmers[i];
            double speedFactor = 1 - 0.35 * f.Depth;   // 먼 물고기는 느리게
            double ax = 0, ay = 0;

            // 물고기마다 어항 안을 천천히 도는 자기만의 길이 있다.
            double hx = w * (0.5 + 0.38 * Math.Sin(clock * 0.06 + i * 1.9));
            double hy = h * (0.44 + 0.26 * Math.Cos(clock * 0.08 + i * 2.7));
            ax += (hx - f.X) * 0.00030;
            ay += (hy - f.Y) * 0.00030;

            // 이리저리 기웃거린다.
            f.Phase += (0.14 + Hypot(f.Vx, f.Vy) * 0.20) * k;
            ax += Math.Sin(clock * 0.6 + i * 1.7) * 0.008;
            ay += Math.Cos(clock * 0.8 + i * 2.3) * 0.005;

            // 벽, 수면, 바닥에서는 부드럽게 밀려 난다.
            double m = 34;
            if (f.X < m) ax += (m - f.X) * 0.005;
            if (f.X > w - m) ax -= (f.X - (w - m)) * 0.005;
            if (f.Y < m) ay += (m - f.Y) * 0.005;
            if (f.Y > h - m - 24) ay -= (f.Y - (h - m - 24)) * 0.007;

            // 마우스가 다가오면 놀라서 비켜 간다.
            if (pointerOn)
            {
                double dx = f.X - pointerX;
                double dy = f.Y - pointerY;
                double d = Hypot(dx, dy);
                if (d < 90 && d > 0.1)
                {
                    double p = (90 - d) / 90;
                    ax += dx / d * p * 0.35;
                    ay += dy / d * p * 0.35;
                    f.Dart = Math.Max(f.Dart, p);
                }
            }
            f.Dart = Math.Max(0, f.Dart - 0.02 * k);

            double maxV = 0.85 * speedFactor * (1 + f.Dart * 1.8);
            f.Vx += ax * k;
            f.Vy += ay * k;
            double v = Hypot(f.Vx, f.Vy);
            if (v > maxV)
            {
                f.Vx *= maxV / v;
                f.Vy *= maxV / v;
            }
            else if (v < 0.22 * speedFactor)
            {
                f.Vx *= 0.22 * speedFactor / Math.Max(v, 0.01);
                f.Vy *= 0.22 * speedFactor / Math.Max(v, 0.01);
            }
            f.Vy *= 0.985;
            f.X += f.Vx * k;
            f.Y += f.Vy * k;

            // 방향을 바꿀 때 뚝 뒤집히지 않고, 몸을 돌리듯 천천히 바뀐다.
            double wantFacing = Math.Abs(f.Vx) > 0.10 ? Math.Sign(f.Vx) : Math.Sign(f.Facing);
            f.Facing += (wantFacing - f.Facing) * Math.Min(1, 0.10 * k);

            double wantTilt = Math.Clamp(Math.Atan2(f.Vy, Math.Abs(f.Vx) + 0.001), -0.45, 0.45);
            f.Tilt += (wantTilt - f.Tilt) * Math.Min(1, 0.08 * k);

            // 크기는 목표 크기를 향해 천천히 변한다.
            double target = TargetScale(f.Source);
            f.Scale += (target - f.Scale) * Math.Min(1, 0.03 * k);
        }

        // 거품은 위로 올라가며 살랑거린다.
        if (random.NextDouble() < 0.010 * k)
        {
            bubbles.Add(new Bubble
            {
                X = w * (0.08 + random.NextDouble() * 0.84),
                Y = h - 24,
                R = 1.4 + random.NextDouble() * 2.2,
                V = 0.30 + random.NextDouble() * 0.35,
                Wob = random.NextDouble() * 6,
            });
        }
        foreach (Bubble b in bubbles)
        {
            b.Y -= b.V * k;
            b.Wob += 0.06 * k;
        }
        bubbles.RemoveAll(b => b.Y < -10);

        // 떠다니는 작은 입자
        foreach (Mote mote in motes)
        {
            mote.Y -= mote.V * k * 0.003;
            mote.Phase += 0.01 * k;
            if (mote.Y < -0.02) mote.Y = 1.02;
        }
    }

    // ===== 그리기 =====

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        double h = ActualHeight;

        // 투명한 바탕을 깔아 둬야 마우스 움직임을 받을 수 있다.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));
        if (w < 20 || h < 20) return;

        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), 12, 12));
        DrawMotes(dc, w, h);
        DrawPlants(dc, w, h);
        foreach (Swimmer f in swimmers) DrawFish(dc, f);
        DrawBubbles(dc);

        dc.Pop();
    }

    private static readonly Brush RayBrush = Frozen(new LinearGradientBrush(
        Color.FromArgb(120, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90));

    // 위에서 비스듬히 내려오는 부드러운 빛줄기. 천천히 일렁인다.
    private void DrawLightRays(DrawingContext dc, double w, double h)
    {
        double[] spread = { 38, 22, 12 };
        double[] lean = { 70, 90, 60 };
        for (int i = 0; i < 3; i++)
        {
            double x = w * (0.22 + 0.28 * i) + Math.Sin(clock * 0.10 + i * 2) * 16;
            double bottom = h * 0.82;
            StreamGeometry ray = new StreamGeometry();
            using (StreamGeometryContext c = ray.Open())
            {
                c.BeginFigure(new Point(x - spread[i], 0), true, true);
                c.LineTo(new Point(x + spread[i], 0), true, false);
                c.LineTo(new Point(x + spread[i] + lean[i] + spread[i], bottom), true, false);
                c.LineTo(new Point(x - spread[i] + lean[i] - spread[i], bottom), true, false);
            }
            dc.PushOpacity(0.50 + 0.30 * Math.Sin(clock * 0.25 + i * 1.4));
            dc.DrawGeometry(RayBrush, null, ray);
            dc.Pop();
        }
    }

    private void DrawMotes(DrawingContext dc, double w, double h)
    {
        SolidColorBrush brush = new SolidColorBrush(Color.FromArgb(45, 120, 175, 225));
        foreach (Mote m in motes)
        {
            double x = (m.X + Math.Sin(m.Phase) * 0.01) * w;
            dc.DrawEllipse(brush, null, new Point(x, m.Y * h), m.R, m.R);
        }
    }

    // ===== 바닥: 흰 모래 언덕과 각진 돌. 크기가 바뀔 때만 다시 그려 저장해 둔다. =====

    private Drawing? floorCache;
    private double floorCacheW, floorCacheH;

    private static readonly Brush SandBrush = Frozen(new LinearGradientBrush(
        Color.FromArgb(235, 251, 249, 243), Color.FromArgb(240, 232, 227, 214), 90));
    private static readonly Pen SandEdge = FrozenPen(Color.FromArgb(220, 255, 255, 255), 1.6);

    private static Pen FrozenPen(Color color, double thickness)
    {
        Pen pen = new Pen(new SolidColorBrush(color), thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        return pen;
    }

    private static Brush Solid(byte a, byte r, byte g, byte b)
    {
        return Frozen(new SolidColorBrush(Color.FromArgb(a, r, g, b)));
    }

    // 모래 윗선의 높이. 가운데가 살짝 솟은 완만한 언덕이다.
    private static double SandY(double x, double w, double h)
    {
        double baseY = h - 48;
        return baseY - Math.Sin(Math.Clamp(x / w, 0, 1) * Math.PI) * 10 + Math.Sin(x * 0.045) * 2.2;
    }

    private Drawing BuildFloor(double w, double h)
    {
        DrawingGroup group = new DrawingGroup();
        using (DrawingContext g = group.Open())
        {
            // 모래
            StreamGeometry sand = new StreamGeometry();
            using (StreamGeometryContext c = sand.Open())
            {
                c.BeginFigure(new Point(0, h), true, true);
                c.LineTo(new Point(0, SandY(0, w, h)), true, false);
                for (double x = 8; x <= w + 8; x += 8) c.LineTo(new Point(Math.Min(x, w), SandY(Math.Min(x, w), w, h)), true, false);
                c.LineTo(new Point(w, h), true, false);
            }
            sand.Freeze();
            g.DrawGeometry(SandBrush, null, sand);

            StreamGeometry edge = new StreamGeometry();
            using (StreamGeometryContext c = edge.Open())
            {
                c.BeginFigure(new Point(0, SandY(0, w, h)), false, false);
                for (double x = 8; x <= w + 8; x += 8) c.LineTo(new Point(Math.Min(x, w), SandY(Math.Min(x, w), w, h)), true, false);
            }
            edge.Freeze();
            g.DrawGeometry(null, SandEdge, edge);

            // 돌 무리: 큰 돌 하나를 중심으로 양옆에 작은 돌, 사이사이에 조약돌
            Rock(g, w * 0.34, SandY(w * 0.34, w, h) + 5, Math.Max(60, w * 0.19), 54, 0);
            Rock(g, w * 0.17, SandY(w * 0.17, w, h) + 5, Math.Max(40, w * 0.11), 28, 1);
            Rock(g, w * 0.78, SandY(w * 0.78, w, h) + 5, Math.Max(46, w * 0.13), 30, 2);
            Brush pebble = Solid(235, 104, 111, 122);
            Brush pebbleLight = Solid(235, 150, 158, 168);
            g.DrawEllipse(pebble, null, new Point(w * 0.50, SandY(w * 0.50, w, h) + 7), 12, 5);
            g.DrawEllipse(pebbleLight, null, new Point(w * 0.50 - 2, SandY(w * 0.50, w, h) + 5), 6, 2);
            g.DrawEllipse(pebble, null, new Point(w * 0.61, SandY(w * 0.61, w, h) + 8), 8, 3.5);
            g.DrawEllipse(pebble, null, new Point(w * 0.07, SandY(w * 0.07, w, h) + 8), 7, 3.2);
            g.DrawEllipse(pebble, null, new Point(w * 0.92, SandY(w * 0.92, w, h) + 7), 9, 4);
        }
        group.Freeze();
        return group;
    }

    // 각진 돌 하나. 왼쪽 면은 빛을 받아 밝고, 오른쪽 면은 어둡고, 윗면에는 흰 하이라이트가 있다.
    private static void Rock(DrawingContext g, double cx, double baseY, double width, double height, int seed)
    {
        double jx = (seed % 3 - 1) * 0.04 * width;
        Point baseL = new Point(cx - width * 0.5, baseY);
        Point shoulderL = new Point(cx - width * 0.40 + jx, baseY - height * 0.55);
        Point peak = new Point(cx - width * 0.04 + jx, baseY - height);
        Point shoulderR = new Point(cx + width * 0.36, baseY - height * 0.62);
        Point baseR = new Point(cx + width * 0.5, baseY);
        Point baseMid = new Point(cx - width * 0.02, baseY);
        Point ridge = new Point(cx + width * 0.06 + jx, baseY - height * 0.36);

        g.DrawGeometry(Solid(240, 69, 75, 84), null, Poly(baseL, shoulderL, peak, shoulderR, baseR));          // 몸통
        g.DrawGeometry(Solid(245, 42, 47, 54), null, Poly(peak, shoulderR, baseR, baseMid, ridge));            // 그늘진 오른쪽 면
        g.DrawGeometry(Solid(235, 142, 151, 163), null, Poly(shoulderL, peak, ridge, new Point(cx - width * 0.22, baseY - height * 0.40))); // 윗면 빛
        g.DrawGeometry(Solid(235, 238, 242, 247), null, Poly(
            new Point(shoulderL.X + width * 0.07, shoulderL.Y - height * 0.04),
            new Point(peak.X, peak.Y + 1),
            new Point(peak.X + width * 0.09, peak.Y + height * 0.22),
            new Point(shoulderL.X + width * 0.14, shoulderL.Y + height * 0.10)));                              // 눈 쌓인 듯한 흰 부분
    }

    private static Geometry Poly(params Point[] points)
    {
        StreamGeometry geometry = new StreamGeometry();
        using (StreamGeometryContext c = geometry.Open())
        {
            c.BeginFigure(points[0], true, true);
            for (int i = 1; i < points.Length; i++) c.LineTo(points[i], true, false);
        }
        geometry.Freeze();
        return geometry;
    }

    private void DrawFloor(DrawingContext dc, double w, double h)
    {
        if (floorCache == null || Math.Abs(floorCacheW - w) > 0.5 || Math.Abs(floorCacheH - h) > 0.5)
        {
            floorCache = BuildFloor(w, h);
            floorCacheW = w;
            floorCacheH = h;
        }
        dc.DrawDrawing(floorCache);
    }

    // ===== 수초: 가늘고 키가 큰 줄기 몇 가닥이 천천히 흔들린다. =====

    private static readonly Pen[] StemPens =
    {
        FrozenPen(Color.FromArgb(200, 118, 160, 134), 1.5),
        FrozenPen(Color.FromArgb(190, 138, 176, 152), 1.4),
        FrozenPen(Color.FromArgb(190, 150, 134, 190), 1.4),
    };

    private void DrawPlants(DrawingContext dc, double w, double h)
    {
        foreach (var plant in Plants)
        {
            double baseX = w * plant.X;
            double floorY = h - 4;   // 모래와 돌이 없으니 수초는 아래 가장자리에서 자란다
            Pen pen = StemPens[plant.Tone];
            int stems = Math.Min(plant.Blades, 3);
            for (int b = 0; b < stems; b++)
            {
                double seed = plant.X * 17 + b * 1.7;
                double length = 80 + (b * 23 + (int)(plant.X * 100)) % 50;   // 줄기 길이 (80~130)
                double sway = Math.Sin(clock * 0.55 + seed) * 8 + (b - 1) * 7;
                double bx = baseX + (b - 1) * 6;

                Point tip = new Point(bx + sway, floorY - length);
                StreamGeometry stem = new StreamGeometry();
                using (StreamGeometryContext c = stem.Open())
                {
                    c.BeginFigure(new Point(bx, floorY), false, false);
                    c.BezierTo(new Point(bx - 4 + sway * 0.2, floorY - length * 0.35),
                               new Point(bx + 3 + sway * 0.7, floorY - length * 0.7), tip, true, false);
                    // 가지 두 개
                    double y1 = floorY - length * 0.45;
                    double x1 = bx + sway * 0.35;
                    c.BeginFigure(new Point(x1, y1), false, false);
                    c.QuadraticBezierTo(new Point(x1 + 6 + sway * 0.2, y1 - 8), new Point(x1 + 11 + sway * 0.4, y1 - 20), true, false);
                    double y2 = floorY - length * 0.68;
                    double x2 = bx + sway * 0.6;
                    c.BeginFigure(new Point(x2, y2), false, false);
                    c.QuadraticBezierTo(new Point(x2 - 5 + sway * 0.1, y2 - 7), new Point(x2 - 9 + sway * 0.3, y2 - 17), true, false);
                }
                stem.Freeze();
                dc.DrawGeometry(null, pen, stem);
            }
        }
    }

    // ===== 유리: 양옆의 얇은 모서리 빛과 위쪽 수면 하이라이트 =====

    private static readonly Pen GlassEdgePen = FrozenPen(Color.FromArgb(170, 255, 255, 255), 2);
    private static readonly Brush SurfaceBrush = Frozen(new LinearGradientBrush(
        Color.FromArgb(200, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90));

    private static void DrawGlass(DrawingContext dc, double w, double h)
    {
        dc.DrawRectangle(SurfaceBrush, null, new Rect(0, 0, w, 9));
    }
    private static readonly Pen BubblePen = new Pen(new SolidColorBrush(Color.FromArgb(70, 80, 140, 200)), 0.8);
    private static readonly Brush BubbleFill = Frozen(new SolidColorBrush(Color.FromArgb(34, 255, 255, 255)));

    // 거품: 속이 비치는 얇은 고리
    private void DrawBubbles(DrawingContext dc)
    {
        foreach (Bubble b in bubbles)
        {
            dc.DrawEllipse(BubbleFill, BubblePen, new Point(b.X + Math.Sin(b.Wob) * 3, b.Y), b.R, b.R);
        }
    }

    // 물고기 한 마리를 그린다. 모든 도형은 "몸 길이 1" 기준의 좌표로 만들어 두고, 변환으로 크기·방향·기울기를 준다.
    private void DrawFish(DrawingContext dc, Swimmer f)
    {
        Look look = GetLook(f);
        SpeciesShape sp = f.Shape;

        double facing = Math.Abs(f.Facing) < 0.06 ? 0.06 * (f.Facing < 0 ? -1 : 1) : f.Facing;
        double unit = f.DrawLength / 0.82;   // 몸통은 x -0.32 ~ 0.5, 그 폭이 0.82

        Matrix m = Matrix.Identity;
        m.Scale(unit * facing, unit);
        m.Rotate(f.Tilt * Math.Sign(facing) * 180 / Math.PI);
        m.Translate(f.X, f.Y);

        double farOpacity = 1 - FarFade * f.Depth;
        dc.PushTransform(new MatrixTransform(m));
        dc.PushOpacity(look.Opacity * farOpacity);

        // 꼬리: 꼬리 자루를 축으로 좌우로 흔든다.
        double wag = Math.Sin(f.Phase) * (10 + 6 * Hypot(f.Vx, f.Vy));
        dc.PushTransform(new RotateTransform(wag, -0.30, 0));
        dc.DrawGeometry(look.Tail, null, sp.Tail);
        dc.Pop();

        dc.DrawGeometry(look.Fin, null, sp.Dorsal);
        dc.DrawGeometry(look.Fin, null, sp.Anal);
        dc.DrawGeometry(look.Body, OutlinePen, sp.Body);

        // 몸 안쪽: 무늬와 윗면의 은은한 빛
        dc.PushClip(sp.Body);
        DrawPattern(dc, f, look);
        dc.DrawEllipse(SheenBrush, null, new Point(0.06, -sp.Height * 0.24), 0.30, sp.Height * 0.10);
        dc.Pop();

        // 눈
        double eyeR = 0.034 + sp.Height * 0.02;
        dc.DrawEllipse(EyeBrush, null, new Point(0.34, -sp.Height * 0.08), eyeR, eyeR);
        dc.DrawEllipse(EyeShineBrush, null, new Point(0.34 + eyeR * 0.3, -sp.Height * 0.08 - eyeR * 0.35), eyeR * 0.32, eyeR * 0.32);

        dc.Pop();
        dc.Pop();
    }

    private static readonly Pen OutlinePen = MakePen();

    private static Pen MakePen()
    {
        Pen pen = new Pen(new SolidColorBrush(Color.FromArgb(70, 30, 58, 95)), 0.014);
        pen.Freeze();
        return pen;
    }

    private static readonly Brush SheenBrush = Frozen(new SolidColorBrush(Color.FromArgb(48, 255, 255, 255)));
    private static readonly Brush EyeBrush = Frozen(new SolidColorBrush(Color.FromRgb(24, 28, 36)));
    private static readonly Brush EyeShineBrush = Frozen(new SolidColorBrush(Color.FromArgb(220, 255, 255, 255)));

    // 몸의 무늬. 몸 모양 안쪽으로 잘려서 그려진다.
    private static void DrawPattern(DrawingContext dc, Swimmer f, Look look)
    {
        double h = f.Shape.Height;
        switch (f.Info.Pattern)
        {
            case "stripe":
                dc.DrawRectangle(look.PatternSoft, null, new Rect(0.16, -h, 0.05, h * 2));
                dc.DrawRectangle(look.PatternSoft, null, new Rect(-0.06, -h, 0.05, h * 2));
                break;
            case "band":
                dc.DrawRectangle(look.PatternSoft, null, new Rect(-0.02, -h, 0.17, h * 2));
                break;
            case "line":
                dc.DrawRectangle(look.PatternStrong, null, new Rect(-0.28, -h * 0.02, 0.62, h * 0.10));
                break;
            case "spots":
                dc.DrawEllipse(look.PatternSoft, null, new Point(0.18, -h * 0.12), 0.030, 0.030);
                dc.DrawEllipse(look.PatternSoft, null, new Point(0.02, h * 0.06), 0.034, 0.034);
                dc.DrawEllipse(look.PatternSoft, null, new Point(-0.12, -h * 0.10), 0.028, 0.028);
                dc.DrawEllipse(look.PatternSoft, null, new Point(0.12, h * 0.16), 0.024, 0.024);
                dc.DrawEllipse(look.PatternSoft, null, new Point(-0.20, h * 0.05), 0.024, 0.024);
                break;
        }
    }
}
