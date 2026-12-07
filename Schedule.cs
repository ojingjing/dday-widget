using System.ComponentModel;
using System.Text.Json.Serialization;

namespace DDayWidget;

public class DateItem
{
    public string Name { get; set; } = "";
    public DateTime Date { get; set; }

    // 상세 화면에 보여 줄 날짜 글자. 예: "2026.12.15"
    [JsonIgnore]
    public string DateText
    {
        get { return Date.ToString("yyyy.MM.dd"); }
    }

    // 날짜 하나의 D-day
    [JsonIgnore]
    public string DDayText
    {
        get
        {
            int days = (Date - DateTime.Today).Days;
            if (days == 0) return "D-Day";
            if (days > 0) return "D-" + days;
            return "D+" + (-days);
        }
    }
}

// 준비물 목록의 한 줄: 내용과, 끝냈는지 여부
public class TodoItem
{
    public string Text { get; set; } = "";
    public bool Done { get; set; }
}

// 일정마다 하나씩 어항에서 헤엄치는 물고기의 생김새. AI가 일정 내용을 보고 정하고, 일정과 함께 저장된다.
public class FishInfo
{
    public string Name { get; set; } = "";        // AI가 지은 이름. 예: "네온 푸른 번개"
    public string Note { get; set; } = "";        // 한 줄 설명
    public string Body { get; set; } = "#FF8022"; // 몸 색 (#RRGGBB)
    public string Belly { get; set; } = "#FFAA50"; // 배 색
    public string Fin { get; set; } = "#D65210";  // 지느러미 색
    public bool Stripe { get; set; }              // 줄무늬 유무

    // AI가 제목을 보고 그린 도트 그림. 머리가 오른쪽을 보는 그림이고, 줄마다 글자 하나가 한 칸이다.
    // '.'은 투명, 나머지 글자는 SpritePalette에서 색을 찾는다. 비어 있으면 위의 색으로 그리는 기본 물고기를 쓴다.
    public List<string> SpriteRows { get; set; } = new List<string>();
    public Dictionary<string, string> SpritePalette { get; set; } = new Dictionary<string, string>();

    // 그림을 AI에게 부탁해 본 날. 실패한 일정을 매일 다시 조르지 않으려고 적어 둔다.
    public DateTime SpriteTriedOn { get; set; } = DateTime.MinValue;

    private static readonly Random random = new Random();

    // 칸 하나하나의 색을 담은 완성된 그림. 칸 값은 0xAARRGGBB, 투명한 칸은 0.
    public class SpriteData
    {
        public int Width, Height;
        public int[] Pixels = new int[0];
    }

    // 저장된 글자 그림을 색 칸으로 바꾸고, 물고기답게 쓸 만한지 검사한다. 쓸 수 없으면 null.
    public SpriteData? BuildSprite()
    {
        if (SpriteRows.Count < 8 || SpriteRows.Count > 24) return null;

        int width = SpriteRows.Max(r => r.Length);
        if (width < 10 || width > 32) return null;

        int[] pixels = new int[width * SpriteRows.Count];
        int filled = 0;
        for (int y = 0; y < SpriteRows.Count; y++)
        {
            string row = SpriteRows[y];
            for (int x = 0; x < row.Length; x++)
            {
                string key = row[x].ToString();
                if (key == "." || key == " ") continue;
                if (!SpritePalette.TryGetValue(key, out string? hex) || !IsHex(hex)) continue;

                int r = Convert.ToInt32(hex.Substring(1, 2), 16);
                int g = Convert.ToInt32(hex.Substring(3, 2), 16);
                int b = Convert.ToInt32(hex.Substring(5, 2), 16);
                pixels[y * width + x] = (255 << 24) | (r << 16) | (g << 8) | b;
                filled++;
            }
        }

        // 칸의 20%~85%가 차 있어야 한다. 너무 비었거나 네모 덩어리면 물고기가 아니다.
        double ratio = filled / (double)pixels.Length;
        if (ratio < 0.2 || ratio > 0.85) return null;

        // 가장 큰 한 덩어리가 대부분이어야 한다. (흩어진 점들은 물고기가 아니다)
        if (LargestPiece(pixels, width, SpriteRows.Count) < filled * 0.8) return null;

        return new SpriteData { Width = width, Height = SpriteRows.Count, Pixels = pixels };
    }

    // 상하좌우로 이어진 칸 덩어리 중 가장 큰 것의 칸 수
    private static int LargestPiece(int[] pixels, int width, int height)
    {
        bool[] seen = new bool[pixels.Length];
        int best = 0;
        for (int start = 0; start < pixels.Length; start++)
        {
            if (pixels[start] == 0 || seen[start]) continue;

            int count = 0;
            Stack<int> todo = new Stack<int>();
            todo.Push(start);
            seen[start] = true;
            while (todo.Count > 0)
            {
                int i = todo.Pop();
                count++;
                int x = i % width, y = i / width;
                int[] next = { x > 0 ? i - 1 : -1, x < width - 1 ? i + 1 : -1, y > 0 ? i - width : -1, y < height - 1 ? i + width : -1 };
                foreach (int n in next)
                {
                    if (n < 0 || pixels[n] == 0 || seen[n]) continue;
                    seen[n] = true;
                    todo.Push(n);
                }
            }
            best = Math.Max(best, count);
        }
        return best;
    }

    // 색 글자가 "#RRGGBB" 모양인지 확인한다. AI가 이상한 값을 주어도 걸러 내기 위함.
    public static bool IsHex(string text)
    {
        if (text.Length != 7 || text[0] != '#') return false;
        for (int i = 1; i < 7; i++)
        {
            if (!Uri.IsHexDigit(text[i])) return false;
        }
        return true;
    }

    // AI를 쓸 수 없을 때 대신 쓰는 무작위 물고기
    public static FishInfo CreateRandom()
    {
        string[][] palettes =
        {
            new[] { "#FF8022", "#FFAA50", "#D65210" },
            new[] { "#245CDC", "#468CF0", "#FFD628" },
            new[] { "#FFD620", "#FFEC6E", "#F0B400" },
            new[] { "#AACEE4", "#DEF0FA", "#78A0BE" },
            new[] { "#E8548C", "#F6A0C0", "#B02E62" },
            new[] { "#38B58A", "#8BE0BE", "#1E7C5C" },
        };
        string[] palette = palettes[random.Next(palettes.Length)];
        return new FishInfo
        {
            Body = palette[0],
            Belly = palette[1],
            Fin = palette[2],
            Stripe = random.Next(3) == 0,
        };
    }
}

public class Schedule : INotifyPropertyChanged
{
    // 값이 바뀌었다고 화면에 알려 주는 통로
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Title { get; set; } = "";
    public List<DateItem> Dates { get; set; } = new List<DateItem>();

    // 상세 정보. 상세 화면에서 적고, dday.json에 같이 저장된다.
    public string Prize { get; set; } = "";
    public string Place { get; set; } = "";
    public string Url { get; set; } = "";
    public string Memo { get; set; } = "";
    public List<TodoItem> Todos { get; set; } = new List<TodoItem>();

    // 완료 표시. 체크하면 목록에서 제목에 취소선이 그어지고, 파일에 저장된다.
    private bool isDone;
    public bool IsDone
    {
        get { return isDone; }
        set
        {
            isDone = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsDone)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DoneMenuText)));
        }
    }

    // 우클릭 메뉴에 보일 글자
    [JsonIgnore]
    public string DoneMenuText
    {
        get { return isDone ? "완료 취소" : "완료 표시"; }
    }

    // 어항의 물고기. 예전에 저장한 일정에는 없으므로(null) 처음 어항을 그릴 때 채워 넣는다.
    public FishInfo? Fish { get; set; }

    public FishInfo EnsureFish()
    {
        if (Fish == null) Fish = FishInfo.CreateRandom();
        return Fish;
    }

    // AI가 뽑은 분야·주제 낱말. 나중에 "내가 좋아할 만한 일정" 추천에 쓴다.
    public List<string> Keywords { get; set; } = new List<string>();

    // 카드가 펼쳐졌는지 여부. 바뀌면 화면에 알린다.
    private bool isExpanded;

    [JsonIgnore]
    public bool IsExpanded
    {
        get { return isExpanded; }
        set
        {
            isExpanded = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded)));
        }
    }

    // 뒤에 겹쳐 보일 카드가 있는지 (날짜 2개 이상 / 3개 이상)
    [JsonIgnore]
    public bool HasStack
    {
        get { return Dates.Count >= 2; }
    }

    [JsonIgnore]
    public bool HasDeepStack
    {
        get { return Dates.Count >= 3; }
    }

    [JsonIgnore]
    public DateItem? Current
    {
        get
        {
            DateItem? result = null;
            foreach (DateItem d in Dates)
            {
                if (d.Date >= DateTime.Today && (result == null || d.Date < result.Date))
                {
                    result = d;
                }
            }
            if (result == null)
            {
                foreach (DateItem d in Dates)
                {
                    if (result == null || d.Date > result.Date)
                    {
                        result = d;
                    }
                }
            }
            return result;
        }
    }

    [JsonIgnore]
    public string CurrentName
    {
        get
        {
            if (Dates.Count < 2) return "";
            return Current == null ? "" : Current.Name;
        }
    }

    [JsonIgnore]
    public string DDayText
    {
        get
        {
            if (Current == null) return "";
            int days = (Current.Date - DateTime.Today).Days;
            if (days == 0) return "D-Day";
            if (days > 0) return "D-" + days;
            return "D+" + (-days);
        }
    }

    // 날짜가 모두 지났는지 여부. 지난 일정은 목록에서 빠지고 보관함에 보인다.
    [JsonIgnore]
    public bool IsPast
    {
        get { return Current != null && Current.Date < DateTime.Today; }
    }

    // 보관함에 보여 줄 마지막 날짜 글자. 예: "시상식 · 2026.11.28"
    [JsonIgnore]
    public string CurrentDateText
    {
        get
        {
            if (Current == null) return "";
            string date = Current.Date.ToString("yyyy.MM.dd");
            if (Current.Name == "" || Current.Name == Title) return date;
            return Current.Name + " · " + date;
        }
    }

    // 정렬 기준 날짜. 날짜가 없거나 모두 지난 일정은 맨 뒤로 보낸다.
    [JsonIgnore]
    public DateTime SortDate
    {
        get
        {
            if (Current == null || Current.Date < DateTime.Today) return DateTime.MaxValue;
            return Current.Date;
        }
    }
}