using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace DDayWidget;

public partial class MainWindow : Window
{
    // 오른쪽 영역에 보여 줄 수 있는 화면들. 한 번에 하나만 보인다.
    private enum View { List, Archive, Detail, Edit, Search, Settings }
    private AppSettings appSettings = AppSettings.Load();
    private View view = View.List;
    private int pastCount;   // 지난 일정 개수

    private string positionFile = AppPaths.File("position.txt");
    private List<Schedule> schedules = new List<Schedule>();

    // 자정이 지났는지 알아보기 위해, 마지막으로 화면을 그린 날짜를 기억한다.
    private DateTime lastDay = DateTime.Today;
    private DispatcherTimer timer = new DispatcherTimer();

    // 상세 화면에 열려 있는 일정 (열려 있지 않으면 null)과, 그 준비물 목록
    private Schedule? detail;
    private ObservableCollection<TodoItem> detailTodos = new ObservableCollection<TodoItem>();

    // 추가/수정 화면의 상태
    private Schedule? editTarget;      // 수정 중인 기존 일정 (새로 추가하는 중이면 null)
    private Schedule? editDraft;       // AI가 만들어 준 새 일정 (없으면 null)
    private View editReturn = View.List;   // 취소했을 때 돌아갈 화면
    private string editOriginalTitle = "";
    private ObservableCollection<DateItem> editRows = new ObservableCollection<DateItem>();

    // AI 화면의 상태
    private ObservableCollection<RecItem> recItems = new ObservableCollection<RecItem>();
    private List<CategoryItem> categories = new List<CategoryItem>();   // 관심 분야 단추들
    private bool recLoaded;   // 추천을 한 번이라도 불러왔는지
    private bool aiBusy;      // AI가 일하는 중인지 (중복 요청을 막는다)

    // 지켜보기 화면의 상태
    private ObservableCollection<WatchItem> watchItems = new ObservableCollection<WatchItem>();
    private bool watchBusy;                                 // 확인하는 중인지
    private DateTime lastWatchAttempt = DateTime.MinValue;  // 마지막으로 자동 확인을 시도한 때
    private System.Windows.Forms.NotifyIcon? trayIcon;      // 윈도우 알림을 띄우는 데 쓰는 알림 영역 아이콘

    public MainWindow()
    {
        InitializeComponent();
        Shell.PreviewMouseLeftButtonDown += Shell_PreviewMouseDown;
        Shell.PreviewMouseMove += Shell_PreviewMouseMove;
        Shell.PreviewMouseLeftButtonUp += Shell_PreviewMouseUp;
        // 지난번 위치와 크기를 되살린다. (예전 파일에는 위치만 있을 수 있다)
        if (File.Exists(positionFile))
        {
            string[] parts = File.ReadAllText(positionFile).Split(',');
            Left = double.Parse(parts[0]);
            Top = double.Parse(parts[1]);
            if (parts.Length >= 4)
            {
                Width = Math.Max(MinWidth, double.Parse(parts[2]));
                Height = Math.Max(MinHeight, double.Parse(parts[3]));
            }

            // 저장된 위치가 지금 연결된 모니터들 밖이면(모니터를 뗐거나 해상도가 바뀐 경우) 위젯이 화면에 안 보인다.
            // 그럴 때는 기본 모니터의 오른쪽 위로 옮긴다.
            double screenLeft = SystemParameters.VirtualScreenLeft;
            double screenTop = SystemParameters.VirtualScreenTop;
            double screenRight = screenLeft + SystemParameters.VirtualScreenWidth;
            double screenBottom = screenTop + SystemParameters.VirtualScreenHeight;
            bool onScreen = Left + 120 < screenRight && Left + Width - 120 > screenLeft
                         && Top + 60 < screenBottom && Top > screenTop - 20;
            if (!onScreen)
            {
                Rect work = SystemParameters.WorkArea;
                Left = Math.Max(work.Left, work.Right - Width - 40);
                Top = work.Top + 40;
                SavePlacement();
            }
        }

        List<Schedule> samples = new List<Schedule>
        {
            new Schedule
            {
                Title = "XX 해커톤",
                Dates = new List<DateItem>
                {
                    new DateItem { Name = "참가 신청 마감", Date = new DateTime(2026, 12, 15) },
                    new DateItem { Name = "본선", Date = new DateTime(2027, 1, 2) },
                    new DateItem { Name = "시상식", Date = new DateTime(2027, 1, 17) },
                }
            },
            new Schedule
            {
                Title = "크리스마스",
                Dates = new List<DateItem>
                {
                    new DateItem { Name = "크리스마스", Date = new DateTime(2026, 12, 25) },
                }
            },
            new Schedule
            {
                Title = "자격증 시험",
                Dates = new List<DateItem>
                {
                    new DateItem { Name = "필기", Date = new DateTime(2027, 1, 20) },
                }
            },
        };

        schedules = ScheduleStore.Load();
        // 예시 일정은 저장 파일이 아예 없을 때(처음 실행)만 넣는다.
        if (!ScheduleStore.HasFile())
        {
            schedules = samples;
            ScheduleStore.Save(schedules);
        }
        RefreshList();

        ApplyFishSetting();

        EditDateRows.ItemsSource = editRows;
        RecList.ItemsSource = recItems;

        foreach (WatchItem item in WatchStore.Load()) watchItems.Add(item);
        WatchList.ItemsSource = watchItems;
        UpdateWatchSummary();

        // 처음에는 일정 목록 화면을 보여 준다.
        ListTab.IsChecked = true;
        SetView(View.List);

        // 1분마다 날짜가 바뀌었는지 확인하고, 바뀌었으면 D-day를 다시 계산해 그린다.
        timer.Interval = TimeSpan.FromMinutes(1);
        timer.Tick += Timer_Tick;
        timer.Start();

        // 켜자마자, 오늘 아직 확인하지 않은 지켜보기 항목을 확인한다.
        RunWatchChecks(false);

        // 관심 분야를 이미 골랐다면, 찾기 탭을 누르기 전에 미리 추천 공모전을 불러 둔다.
        if (InterestStore.HasFile()) LoadRecommendations();

        // 물고기 그림이 없는 일정에 AI가 그림을 그려 준다. 켜자마자 AI를 붙잡지 않도록 2분 뒤에 시작한다.
        DispatcherTimer firstFish = new DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
        firstFish.Tick += (s, e) =>
        {
            firstFish.Stop();
            MakeMissingFish();
        };
        firstFish.Start();
    }

    private void Timer_Tick(object? sender, EventArgs e)
    {
        if (DateTime.Now.Minute == 0) MakeMissingFish();

        if (DateTime.Today != lastDay)
        {
            lastDay = DateTime.Today;
            RefreshList();
        }

        // 지켜보기는 항목마다 하루에 한 번만 확인한다.
        // 실패했을 때(인터넷 끊김 등) 매분 다시 시도하지 않도록, 시도는 한 시간에 한 번까지만 한다.
        if (DateTime.Now - lastWatchAttempt > TimeSpan.FromHours(1))
        {
            RunWatchChecks(false);
        }
    }

    // ===== 위젯 위치와 크기 =====

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            DragMove();
            SavePlacement();
        }
    }

    // ===== 빈 곳을 잡고 끌면 위젯이 움직인다 =====
    // 버튼·입력칸처럼 직접 눌러 쓰는 곳에서는 시작하지 않고, 조금 끌었을 때부터 움직인다. 그래서 클릭은 그대로 된다.
    private Point dragStart;
    private bool dragArmed;

    private static bool IsInteractive(DependencyObject? node)
    {
        while (node != null)
        {
            if (node is System.Windows.Controls.Primitives.ButtonBase || node is System.Windows.Controls.Primitives.TextBoxBase
                || node is System.Windows.Controls.Primitives.Thumb || node is System.Windows.Controls.Primitives.ScrollBar
                || node is DatePicker || node is ComboBox || node is MenuItem || node is ContextMenu) return true;
            DependencyObject? next = node is System.Windows.Media.Visual || node is System.Windows.Media.Media3D.Visual3D ? System.Windows.Media.VisualTreeHelper.GetParent(node) : null;
            node = next ?? LogicalTreeHelper.GetParent(node);
        }
        return false;
    }

    private void Shell_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        dragArmed = e.ChangedButton == MouseButton.Left && !IsInteractive(e.OriginalSource as DependencyObject);
        dragStart = e.GetPosition(this);
    }

    private void Shell_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!dragArmed || e.LeftButton != MouseButtonState.Pressed) return;
        Point p = e.GetPosition(this);
        if (Math.Abs(p.X - dragStart.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(p.Y - dragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        dragArmed = false;
        DragMove();
        SavePlacement();
    }

    private void Shell_PreviewMouseUp(object sender, MouseButtonEventArgs e)
    {
        dragArmed = false;
    }
    // 위젯의 위치와 크기를 파일에 적어 둔다.
    private void SavePlacement()
    {
        File.WriteAllText(positionFile, Left + "," + Top + "," + Width + "," + Height);
    }

    // 오른쪽 아래 손잡이를 끄는 동안: 끈 만큼 너비와 높이를 바꾼다. (최소 크기 아래로는 안 줄어든다)
    private void Resize_DragDelta(object sender, DragDeltaEventArgs e)
    {
        Width = Math.Max(MinWidth, Width + e.HorizontalChange);
        Height = Math.Max(MinHeight, Height + e.VerticalChange);
    }

    // 손잡이를 놓으면 그 크기를 기억한다.
    private void Resize_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        SavePlacement();
    }

    // ===== 화면 전환 =====

    // 지난 일정은 빼고, 가까운 일정이 위로 오게 정렬해서 화면을 다시 그린다.
    private void RefreshList()
    {
        List<Schedule> active = schedules
            .Where(s => !s.IsPast)
            .OrderBy(s => s.SortDate)
            .ToList();

        ScheduleList.ItemsSource = active;
        EmptyText.Visibility = active.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        // 보관함 화면: 지난 일정만, 최근에 지난 것부터
        List<Schedule> past = schedules
            .Where(s => s.IsPast)
            .OrderByDescending(s => s.Current!.Date)
            .ToList();

        ArchiveList.ItemsSource = past;
        ArchiveEmptyText.Visibility = past.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        // 왼쪽 보관함 탭에 마우스를 올리면 지난 일정 개수가 보인다.
        pastCount = past.Count;
        ArchiveTab.ToolTip = "보관함 (" + pastCount + ")";
        UpdateTank();
    }

    // 어항에 넣을 일정을 화면에 맞춘다. 보관함 화면에서는 지난 일정의 물고기(졸업 어항), 그 밖에는 앞으로의 일정의 물고기.
    private void UpdateTank()
    {
        List<Schedule> inTank = schedules
            .Where(s => view == View.Archive ? s.IsPast : !s.IsPast)
            .ToList();

        // 물고기가 새로 생겼으면 일정 파일에 같이 저장해, 다음에 켜도 같은 물고기가 나오게 한다.
        if (Tank.SetSchedules(inTank)) ScheduleStore.Save(schedules);
    }

    private Visibility Show(bool visible)
    {
        return visible ? Visibility.Visible : Visibility.Collapsed;
    }

    // 화면 하나만 보이게 하고, 머리글을 그 화면에 맞춘다.
    private void SetView(View next)
    {
        view = next;

        ListPanel.Visibility = Show(view == View.List);
        ArchivePanel.Visibility = Show(view == View.Archive);
        DetailPanel.Visibility = Show(view == View.Detail);
        EditPanel.Visibility = Show(view == View.Edit);
        SearchPanel.Visibility = Show(view == View.Search);
        SettingsPanel.Visibility = Show(view == View.Settings);
        BackButton.Visibility = Show(view == View.Detail);
        AddFab.Visibility = Show(view == View.List);   // 동그란 추가 버튼은 일정 목록에서만 보인다
        UpdateTank();
        Tank.Opacity = (view == View.List || view == View.Archive) ? 0.6 : 0.22;   // 글을 읽는 화면에서는 어항을 흐리게

        // 주소로 채우는 칸은 새 일정을 처음 적을 때만 보인다. (수정 중이거나 AI가 이미 채운 뒤에는 숨긴다)
        UrlSection.Visibility = Show(editTarget == null && editDraft == null);

        if (view == View.List) HeaderText.Text = "D-Day";
        else if (view == View.Archive) HeaderText.Text = "보관함";
        else if (view == View.Detail) HeaderText.Text = detail == null ? "" : detail.Title;
        else if (view == View.Edit) HeaderText.Text = editTarget != null ? "일정 수정" : "일정 추가";
        else if (view == View.Settings) HeaderText.Text = "설정";
        else HeaderText.Text = "찾기";
    }

    // 왼쪽 패널의 아이콘을 눌렀을 때: 오른쪽 화면을 바꾼다. 새 창은 뜨지 않는다.
private void Tab_Click(object sender, RoutedEventArgs e)
    {
        // 상세 화면에서 적던 내용이 있으면 저장하고 닫는다.
        SaveDetail();
        detail = null;
        DetailPanel.DataContext = null;

        if (sender == ListTab)
        {
            SetView(View.List);
        }
        else if (sender == ArchiveTab)
        {
            SetView(View.Archive);
        }
        else if (sender == SettingsTab)
        {
            SetView(View.Settings);
        }
        else
        {
            SetView(View.Search);
            if (!InterestStore.HasFile())
            {
                // 처음 쓸 때: 관심 분야부터 고르게 한다. "완료"를 누르면 추천을 불러온다.
                ShowCategories(true);
            }
            else if (!recLoaded)
            {
                // 추천은 찾기 화면을 처음 열 때 한 번만 불러온다. 다시 받으려면 새로 고침 버튼을 누른다.
                LoadRecommendations();
            }
        }
    }

    private void GoToList()
    {
        ListTab.IsChecked = true;
        SetView(View.List);
    }

    // 위젯 빈 곳 우클릭 메뉴의 "일정 추가"
    private void Add_Click(object sender, RoutedEventArgs e)
    {
        // 상세 화면에서 적던 내용이 있으면 저장하고 닫은 뒤, 새 일정 추가 화면을 연다.
        SaveDetail();
        detail = null;
        DetailPanel.DataContext = null;
        ListTab.IsChecked = true;
        StartEdit(null, false, View.List);
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    // 위젯을 닫을 때, 상세 화면에서 적던 내용이 있으면 저장한다.
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        SaveDetail();
        if (trayIcon != null) trayIcon.Dispose();
        base.OnClosing(e);
    }

    // ===== 일정 목록과 보관함 =====

    // 카드를 한 번 누르면: 날짜가 여러 개인 일정을 펼치거나 접는다.
    private void Card_Click(object sender, MouseButtonEventArgs e)
    {
        // 상세 화면이 열리는 중(더블클릭의 두 번째 클릭)에는 펼치기를 하지 않는다.
        if (view != View.List) return;

        Border card = (Border)sender;
        Schedule schedule = (Schedule)card.DataContext;
        if (schedule.Dates.Count < 2) return;

        schedule.IsExpanded = !schedule.IsExpanded;
    }

    // 카드를 더블클릭하면 그 일정의 상세 화면을 연다.
    private void Card_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2) return;

        Border card = (Border)sender;
        Schedule schedule = (Schedule)card.DataContext;

        // 더블클릭의 첫 번째 클릭이 이미 카드를 펼치거나 접었으므로, 원래대로 되돌린다.
        if (schedule.Dates.Count >= 2) schedule.IsExpanded = !schedule.IsExpanded;

        OpenDetail(schedule);
        e.Handled = true;
    }

    // 우클릭 메뉴가 어느 카드(일정)에서 열렸는지 알아낸다.
    private Schedule GetMenuSchedule(object sender)
    {
        MenuItem item = (MenuItem)sender;
        ContextMenu menu = (ContextMenu)item.Parent;
        FrameworkElement card = (FrameworkElement)menu.PlacementTarget;
        return (Schedule)card.DataContext;
    }

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        StartEdit(GetMenuSchedule(sender), false, View.List);
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        Schedule schedule = GetMenuSchedule(sender);
        MessageBoxResult answer = MessageBox.Show(
            "'" + schedule.Title + "' 일정을 삭제할까요?", "D-Day",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Yes)
        {
            schedules.Remove(schedule);
            ScheduleStore.Save(schedules);
            RefreshList();
        }
    }

    // 카드 우클릭 메뉴의 "완료 표시 / 완료 취소": 완료 여부를 뒤집고 바로 저장한다.
    private void MenuDone_Click(object sender, RoutedEventArgs e)
    {
        Schedule schedule = GetMenuSchedule(sender);
        schedule.IsDone = !schedule.IsDone;
        ScheduleStore.Save(schedules);
    }

    // 보관함 카드 우클릭 메뉴의 "삭제"
    private void ArchiveMenuDelete_Click(object sender, RoutedEventArgs e)
    {
        ConfirmDeleteArchived(GetMenuSchedule(sender));
    }

    // 보관함 화면의 휴지통 버튼
    private void ArchiveDelete_Click(object sender, RoutedEventArgs e)
    {
        Button button = (Button)sender;
        ConfirmDeleteArchived((Schedule)button.DataContext);
    }

    private void ConfirmDeleteArchived(Schedule schedule)
    {
        MessageBoxResult answer = MessageBox.Show(
            "'" + schedule.Title + "' 일정을 완전히 삭제할까요?", "보관함",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer == MessageBoxResult.Yes)
        {
            schedules.Remove(schedule);
            ScheduleStore.Save(schedules);
            RefreshList();
        }
    }

    // ===== 상세 화면 =====

    private void OpenDetail(Schedule schedule)
    {
        detail = schedule;

        // 준비물은 복사본 목록으로 편집하고, 저장할 때 일정에 다시 넣는다.
        detailTodos = new ObservableCollection<TodoItem>(schedule.Todos);
        TodoList.ItemsSource = detailTodos;
        NewTodoBox.Text = "";

        // 상세 화면의 칸들이 이 일정의 값을 보여 주고, 고치면 바로 이 일정에 써 넣는다.
        DetailPanel.DataContext = schedule;
        SetView(View.Detail);
    }

    // 상세 화면에서 고친 내용을 파일에 저장한다. (내용이 빈 준비물 줄은 버린다)
    private void SaveDetail()
    {
        if (detail == null) return;
        detail.Todos = detailTodos.Where(t => t.Text.Trim() != "").ToList();
        ScheduleStore.Save(schedules);
    }

    // ===== 물고기 그림 만들기 =====

    private bool fishBusy;   // AI가 물고기를 그리는 중인지 (중복 요청을 막는다)
    private bool recBusy;    // 추천 공모전을 불러오는 중인지. 그동안은 물고기 그리기를 쉬어 AI 응답을 양보한다.

    // 상세 화면의 "물고기 다시 만들기": 이 일정의 제목을 보고 AI가 물고기를 새로 그린다.
    private async void Fish_Click(object sender, RoutedEventArgs e)
    {
        if (detail == null || fishBusy) return;

        Schedule target = detail;
        fishBusy = true;
        FishButton.IsEnabled = false;
        FishButton.Content = "그리는 중…";
        try
        {
            target.Fish = await GeminiService.MakeFish(target);
            ScheduleStore.Save(schedules);
            UpdateTank();
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message);
        }
        finally
        {
            fishBusy = false;
            FishButton.IsEnabled = true;
            FishButton.Content = "물고기 다시 만들기";
        }
    }

    // AI가 아직 고른 적 없는 물고기인지. (무작위로 만든 물고기는 이름이 비어 있다. 실패한 일정은 하루 뒤에 다시 시도한다.)
    private static bool NeedsAiFish(FishInfo fish)
    {
        return fish.AiTriedOn == DateTime.MinValue || (fish.Name == "" && fish.AiTriedOn < DateTime.Today);
    }

    // 아직 AI가 그린 물고기가 없는 일정에 물고기를 그려 준다. 켤 때와 한 시간마다 부르고, 한 번에 최대 3마리만 그린다.
    // (무료 사용 한도를 아끼려고 천천히 채운다. 실패한 일정은 그날은 다시 시도하지 않는다.)
    // 설정 탭의 어항 켜기/끄기. 끄면 어항을 숨기고(그리기도 멈춘다), AI에게 물고기도 부탁하지 않는다.
    private void FishToggle_Click(object sender, RoutedEventArgs e)
    {
        appSettings.ShowFish = FishToggle.IsChecked == true;
        appSettings.Save();
        ApplyFishSetting();
    }

    private void ApplyFishSetting()
    {
        Tank.Visibility = Show(appSettings.ShowFish);
        FishToggle.IsChecked = appSettings.ShowFish;
        FishToggle.Content = appSettings.ShowFish ? "켜짐" : "꺼짐";
    }

    private async void MakeMissingFish()
    {
        if (fishBusy || recBusy || !appSettings.ShowFish) return;

        try
        {
            if (GeminiService.LoadSettings().ApiKey.Trim() == "") return;
        }
        catch (Exception)
        {
            return;
        }

        List<Schedule> todo = schedules
            .Where(s => NeedsAiFish(s.EnsureFish()))
            .Take(3)
            .ToList();
        if (todo.Count == 0) return;

        fishBusy = true;
        try
        {
            foreach (Schedule s in todo)
            {
                if (recBusy) break;   // 추천을 불러오기 시작했으면 남은 물고기는 다음에 그린다.
                try
                {
                    s.Fish = await GeminiService.MakeFish(s);
                }
                catch (Exception)
                {
                    // 실패하면 오늘은 여기서 멈춘다. (한도 초과일 가능성이 높다)
                    s.EnsureFish().AiTriedOn = DateTime.Today;
                    break;
                }
            }
        }
        finally
        {
            fishBusy = false;
            ScheduleStore.Save(schedules);
            UpdateTank();
        }
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        SaveDetail();
        detail = null;
        DetailPanel.DataContext = null;
        GoToList();
    }

    // 웹 주소(http, https)만 기본 브라우저로 연다.
    private void OpenInBrowser(string text)
    {
        string? url = GeminiService.NormalizeUrl(text);
        if (url == null)
        {
            MessageBox.Show("웹 주소가 아닙니다. (예: https://example.com)");
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception)
        {
            MessageBox.Show("주소를 열지 못했습니다.");
        }
    }

    private void OpenUrl_Click(object sender, RoutedEventArgs e)
    {
        if (detail == null || detail.Url.Trim() == "") return;
        OpenInBrowser(detail.Url);
    }

    private void AddTodo()
    {
        string text = NewTodoBox.Text.Trim();
        if (text == "") return;
        detailTodos.Add(new TodoItem { Text = text });
        NewTodoBox.Text = "";
        SaveDetail();
    }

    private void TodoAdd_Click(object sender, RoutedEventArgs e)
    {
        AddTodo();
        NewTodoBox.Focus();
    }

    private void NewTodoBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            AddTodo();
            e.Handled = true;
        }
    }

    private void TodoRemove_Click(object sender, RoutedEventArgs e)
    {
        Button button = (Button)sender;
        detailTodos.Remove((TodoItem)button.DataContext);
        SaveDetail();
    }

    // 체크 표시를 누를 때마다 바로 저장한다.
    private void Todo_Changed(object sender, RoutedEventArgs e)
    {
        SaveDetail();
    }

    // ===== 일정 추가 / 수정 화면 =====

    // source가 없으면 빈 칸으로 "추가", 있으면 그 내용을 채워서 연다.
    // isNew가 true이면 source는 AI가 만들어 준 새 일정이고, 확인한 뒤 "추가"하게 된다.
    private void StartEdit(Schedule? source, bool isNew, View returnTo)
    {
        editTarget = isNew ? null : source;
        editDraft = isNew ? source : null;
        editReturn = returnTo;

        editRows.Clear();
        if (source == null || source.Dates.Count == 0)
        {
            editRows.Add(new DateItem { Date = DateTime.Today });
        }
        else
        {
            foreach (DateItem d in source.Dates)
            {
                // 원본을 직접 고치지 않도록 복사본을 만들어 편집한다.
                editRows.Add(new DateItem { Name = d.Name, Date = d.Date });
            }
        }

        EditTitleBox.Text = source == null ? "" : source.Title;
        editOriginalTitle = EditTitleBox.Text;
        EditOkButton.Content = editTarget != null ? "저장" : "추가";
        EditError.Visibility = Visibility.Collapsed;
        if (!aiBusy) AiStatus.Visibility = Visibility.Collapsed;

        UpdateEditMode();
        SetView(View.Edit);
        EditTitleBox.Focus();
    }

    // 날짜가 하나면 날짜 칸만, 둘 이상이면 이름 칸이 있는 줄 목록을 보여 준다.
    private void UpdateEditMode()
    {
        if (editRows.Count >= 2)
        {
            EditSingleDate.Visibility = Visibility.Collapsed;
            EditMultiPanel.Visibility = Visibility.Visible;
        }
        else
        {
            EditSingleDate.SelectedDate = editRows[0].Date;
            EditSingleDate.Visibility = Visibility.Visible;
            EditMultiPanel.Visibility = Visibility.Collapsed;
        }
    }

    private void EditAddDate_Click(object sender, RoutedEventArgs e)
    {
        if (editRows.Count == 1)
        {
            // 하나짜리 화면에서 고른 날짜를 첫 줄로 옮긴다.
            // 이름이 제목과 같으면(자동으로 붙은 이름이면) 비워서 새로 적게 한다.
            DateTime first = EditSingleDate.SelectedDate ?? DateTime.Today;
            string name = editRows[0].Name;
            if (name == editOriginalTitle) name = "";
            editRows[0] = new DateItem { Name = name, Date = first };
        }
        editRows.Add(new DateItem { Date = DateTime.Today });
        UpdateEditMode();
    }

    private void EditRemoveDate_Click(object sender, RoutedEventArgs e)
    {
        Button button = (Button)sender;
        editRows.Remove((DateItem)button.DataContext);
        UpdateEditMode();
    }

    private void ShowEditError(string text)
    {
        EditError.Text = text;
        EditError.Visibility = Visibility.Visible;
    }

    private void EditOk_Click(object sender, RoutedEventArgs e)
    {
        string title = EditTitleBox.Text.Trim();
        if (title == "")
        {
            ShowEditError("제목을 입력해 주세요.");
            return;
        }

        List<DateItem> dates = new List<DateItem>();

        if (editRows.Count == 1)
        {
            // 날짜가 하나일 때: 이름을 묻지 않는다.
            if (EditSingleDate.SelectedDate == null)
            {
                ShowEditError("날짜를 선택해 주세요.");
                return;
            }
            string name = editRows[0].Name.Trim();
            if (name == "" || name == editOriginalTitle) name = title;
            dates.Add(new DateItem { Name = name, Date = EditSingleDate.SelectedDate.Value.Date });
        }
        else
        {
            // 날짜가 여러 개일 때: 이름이 빠진 줄이 있으면 저장하지 않는다.
            foreach (DateItem row in editRows)
            {
                if (row.Name.Trim() == "")
                {
                    ShowEditError("날짜 이름을 모두 입력해 주세요. (예: 접수 마감, 본선)");
                    return;
                }
                dates.Add(new DateItem { Name = row.Name.Trim(), Date = row.Date.Date });
            }
        }
        dates = dates.OrderBy(d => d.Date).ToList();

        if (editTarget != null)
        {
            // 기존 일정 수정
            editTarget.Title = title;
            editTarget.Dates = dates;
            ScheduleStore.Save(schedules);
            RefreshList();
            GoToList();
            return;
        }

        // 새 일정 추가. AI가 만든 것이면 상금, 위치, 준비물이 이미 들어 있다.
        Schedule added = editDraft ?? new Schedule();
        added.Title = title;
        added.Dates = dates;
        schedules.Add(added);
        ScheduleStore.Save(schedules);
        RefreshList();

        if (editDraft != null)
        {
            // 추천 목록에 있던 것이면 목록에서 뺀다.
            RecItem? shown = recItems.FirstOrDefault(r => r.Url == added.Url);
            if (shown != null) recItems.Remove(shown);

            // 나머지 정보를 바로 볼 수 있게 상세 화면을 연다.
            ListTab.IsChecked = true;
            OpenDetail(added);
        }
        else
        {
            GoToList();
        }
    }

    private void EditCancel_Click(object sender, RoutedEventArgs e)
    {
        if (editReturn == View.Search)
        {
            SearchTab.IsChecked = true;
            SetView(View.Search);
        }
        else
        {
            GoToList();
        }
    }

    // ===== AI 화면: 주소로 추가 =====

    // 진행 상황을 AI 화면과 지켜보기 화면 양쪽에 적는다. (어느 화면에서 시작했든 보이게)
    private void ShowAiStatus(string text)
    {
        AiStatus.Text = text;
        AiStatus.Visibility = text == "" ? Visibility.Collapsed : Visibility.Visible;
        ShowWatchStatus(text);
    }

    // 주소 하나를 읽어 AI에게 정리시키고, 결과를 추가 화면에 채워서 확인받는다.
    // returnTo는 확인 화면에서 취소했을 때 돌아갈 화면이다.
    // async: 인터넷 응답을 기다리는 동안에도 위젯이 멈추지 않게 하는 방식
    private async Task AddFromUrl(string urlText, View returnTo = View.List)
    {
        if (aiBusy) return;

        string? url = GeminiService.NormalizeUrl(urlText);
        if (url == null)
        {
            ShowAiStatus("웹 주소를 입력해 주세요. (예: https://example.com/contest)");
            return;
        }

        aiBusy = true;
        AiGoButton.IsEnabled = false;
        try
        {
            ShowAiStatus("페이지를 읽는 중…");
            string pageText = await GeminiService.ReadPageText(url);

            ShowAiStatus("AI가 정리하는 중… (수십 초 걸릴 수 있습니다)");
            Schedule found = await GeminiService.Extract(url, pageText);

            ShowAiStatus("");
            UrlBox.Text = "";

            // 기다리는 동안 다른 화면으로 옮겨 갔더라도, 결과가 오면 확인 화면을 보여 준다.
            SaveDetail();
            detail = null;
            DetailPanel.DataContext = null;
            // 찾기 화면에서 시작했으면 확인 화면에서 취소해도 찾기로 돌아가고, 아니면 일정 탭에 머문다.
            if (returnTo == View.Search) SearchTab.IsChecked = true;
            else ListTab.IsChecked = true;
            StartEdit(found, true, returnTo);
        }
        catch (InvalidOperationException ex)
        {
            ShowAiStatus(ex.Message);
        }
        catch (HttpRequestException)
        {
            ShowAiStatus("인터넷 연결이나 주소에 문제가 있어 요청하지 못했습니다.");
        }
        catch (TaskCanceledException)
        {
            ShowAiStatus("응답이 너무 오래 걸려 중단했습니다. 다시 시도해 주세요.");
        }
        finally
        {
            aiBusy = false;
            AiGoButton.IsEnabled = true;
        }
    }

    private async void AiGo_Click(object sender, RoutedEventArgs e)
    {
        await AddFromUrl(UrlBox.Text);
    }

    private async void UrlBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await AddFromUrl(UrlBox.Text);
        }
    }

    // gemini.json을 메모장으로 연다. 파일이 없으면 빈 틀을 먼저 만든다.
    private void KeyFile_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            GeminiService.LoadSettings();
        }
        catch (InvalidOperationException)
        {
            // 형식이 깨진 파일이어도 메모장으로 열어서 고칠 수 있게 한다.
        }
        Process.Start("notepad.exe", "\"" + GeminiService.SettingsPath + "\"");
    }

    // ===== 지켜보기 화면 =====

    private void ShowWatchStatus(string text)
    {
        WatchStatus.Text = text;
        WatchStatus.Visibility = text == "" ? Visibility.Collapsed : Visibility.Visible;
    }

    // 왼쪽 패널의 빨간 점과 "지켜보는 중" 머리글을 지금 상태에 맞춘다.
    private void UpdateWatchSummary()
    {
        WatchBadge.Visibility = Show(watchItems.Any(item => item.HasNews));
        WatchHeader.Visibility = Show(watchItems.Count > 0);
    }

    // 입력한 글자를 지켜보기 항목으로 등록한다. 점(.)이 있고 띄어쓰기가 없으면 주소, 아니면 키워드로 본다.
    private void RegisterWatch()
    {
        string text = WatchBox.Text.Trim();
        if (text == "") return;

        WatchItem item = new WatchItem();
        string? url = text.Contains('.') && !text.Contains(' ') ? GeminiService.NormalizeUrl(text) : null;
        if (url != null)
        {
            item.Kind = "url";
            item.Target = url;
            item.Label = new Uri(url).Host;
        }
        else
        {
            item.Kind = "keyword";
            item.Target = text;
            item.Label = text;
        }

        if (watchItems.Any(other => other.Kind == item.Kind && other.Target == item.Target))
        {
            ShowWatchStatus("이미 지켜보고 있습니다.");
            return;
        }

        watchItems.Add(item);
        WatchStore.Save(watchItems);
        WatchBox.Text = "";
        UpdateWatchSummary();

        // 등록하자마자 한 번 확인한다. (주소는 지금 모습을 기준으로 기억하고, 키워드는 지금 접수 중인 것을 찾는다)
        RunWatchChecks(false);
    }

    private void WatchAdd_Click(object sender, RoutedEventArgs e)
    {
        RegisterWatch();
    }

    private void WatchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            RegisterWatch();
        }
    }

    // 지켜보기 항목들을 확인한다. force가 false이면 오늘 아직 확인하지 않은 것만 확인한다.
    private async void RunWatchChecks(bool force)
    {
        if (watchBusy) return;

        List<WatchItem> due = watchItems
            .Where(item => force || item.LastChecked == null || item.LastChecked.Value.Date != DateTime.Today)
            .ToList();
        if (due.Count == 0) return;

        watchBusy = true;
        lastWatchAttempt = DateTime.Now;
        WatchCheckButton.IsEnabled = false;
        ShowWatchStatus("확인하는 중…");

        List<WatchItem> news = new List<WatchItem>();
        foreach (WatchItem item in due)
        {
            try
            {
                if (await WatchService.Check(item)) news.Add(item);
            }
            catch (InvalidOperationException ex)
            {
                item.ErrorText = ex.Message;
            }
            catch (HttpRequestException)
            {
                item.ErrorText = "인터넷 연결이나 주소 문제";
            }
            catch (TaskCanceledException)
            {
                item.ErrorText = "응답이 너무 오래 걸림";
            }
        }

        WatchStore.Save(watchItems);
        UpdateWatchSummary();
        ShowWatchStatus(news.Count > 0 ? "새 소식이 " + news.Count + "건 있습니다." : "");
        WatchCheckButton.IsEnabled = true;
        watchBusy = false;

        if (news.Count > 0)
        {
            string text = news[0].Label + ": " + news[0].NewsText;
            if (news.Count > 1) text += " 외 " + (news.Count - 1) + "건";
            ShowToast("D-Day 지켜보기", text);
        }
    }

    private void WatchCheckNow_Click(object sender, RoutedEventArgs e)
    {
        if (watchItems.Count == 0)
        {
            ShowWatchStatus("먼저 지켜볼 주소나 키워드를 등록해 주세요.");
            return;
        }
        RunWatchChecks(true);
    }

    // 윈도우 알림을 띄운다. 알림 영역(시계 옆)에 아이콘이 생기고 그 위로 알림이 뜬다.
    private void ShowToast(string title, string text)
    {
        try
        {
            if (trayIcon == null)
            {
                trayIcon = new System.Windows.Forms.NotifyIcon();
                trayIcon.Icon = System.Drawing.SystemIcons.Information;
                trayIcon.Text = "D-Day 위젯";
            }
            trayIcon.Visible = true;
            trayIcon.ShowBalloonTip(10000, title, text, System.Windows.Forms.ToolTipIcon.Info);
        }
        catch (Exception)
        {
            // 알림을 못 띄워도 위젯 안의 빨간 점으로 알 수 있다.
        }
    }

    private WatchItem GetWatchItem(object sender)
    {
        FrameworkElement element = (FrameworkElement)sender;
        return (WatchItem)element.DataContext;
    }

    private void WatchOpen_Click(object sender, RoutedEventArgs e)
    {
        OpenInBrowser(GetWatchItem(sender).NewsUrl);
    }

    // 새 소식의 페이지를 AI로 정리해 D-day로 만든다.
    private async void WatchAddDday_Click(object sender, RoutedEventArgs e)
    {
        await AddFromUrl(GetWatchItem(sender).NewsUrl, View.Search);
    }

    // "확인함": 새 소식 표시를 끈다.
    private void WatchAck_Click(object sender, RoutedEventArgs e)
    {
        GetWatchItem(sender).HasNews = false;
        WatchStore.Save(watchItems);
        UpdateWatchSummary();
    }

    private void WatchRemove_Click(object sender, RoutedEventArgs e)
    {
        watchItems.Remove(GetWatchItem(sender));
        WatchStore.Save(watchItems);
        UpdateWatchSummary();
    }

    // ===== AI 화면: 추천 공모전 =====

    private void ShowRecStatus(string text)
    {
        RecStatus.Text = text;
        RecStatus.Visibility = text == "" ? Visibility.Collapsed : Visibility.Visible;
    }

    // 관심 분야 고르기 칸을 열거나 닫는다. 열 때는 저장된 선택을 단추에 표시한다.
    private void ShowCategories(bool open)
    {
        if (open)
        {
            List<string> selected = InterestStore.Load();
            categories = ContestSource.Categories
                .Select(name => new CategoryItem { Name = name, IsSelected = selected.Contains(name) })
                .ToList();
            CategoryList.ItemsSource = categories;
        }
        CategoryPanel.Visibility = Show(open);
    }

    private void CategoryToggle_Click(object sender, RoutedEventArgs e)
    {
        ShowCategories(CategoryPanel.Visibility != Visibility.Visible);
    }

    // "완료": 고른 분야를 저장하고, 그 분야로 추천을 다시 불러온다.
    private void CategoryDone_Click(object sender, RoutedEventArgs e)
    {
        InterestStore.Save(categories.Where(c => c.IsSelected).Select(c => c.Name).ToList());
        ShowCategories(false);
        LoadRecommendations();
    }

    // 공모전 목록을 가져와, 내 관심사에 맞는 것을 골라 카드로 보여 준다.
    private async void LoadRecommendations()
    {
        const int count = 9;
        recLoaded = true;
        recItems.Clear();
        recBusy = true;

        try
        {
            ShowRecStatus("공모전 목록을 가져오는 중…");
            List<RecItem> all = await ContestSource.LoadList();

            // 이미 내 일정에 있는 것은 뺀다.
            all = all.Where(item => !schedules.Any(s => s.Url == item.Url)).ToList();

            // 고른 관심 분야가 있으면, 그 분야의 공모전만 남긴다. (하나도 없으면 전체에서 고른다)
            List<string> chosen = InterestStore.Load();
            if (chosen.Count > 0)
            {
                List<RecItem> matched = all.Where(item => chosen.Any(c => item.Field.Contains(c))).ToList();
                if (matched.Count > 0) all = matched;
            }

            // 관심사: 주소로 추가한 일정들에서 AI가 뽑아 둔 분야 낱말과 그 제목
            List<string> interests = new List<string>();
            foreach (Schedule s in schedules.Where(s => s.Keywords.Count > 0))
            {
                interests.Add(s.Title);
                interests.AddRange(s.Keywords);
            }
            interests = interests.Distinct().ToList();

            List<RecItem> picks;
            string note = "";

            if (interests.Count == 0)
            {
                // 주소로 추가한 일정이 아직 없으면 AI를 부르지 않고, 고른 분야의 최근 공모전을 보여 준다.
                picks = all.Take(count).ToList();
                if (chosen.Count == 0)
                {
                    note = "관심 분야를 고르거나 주소로 일정을 추가하면 취향에 맞춰 골라 드립니다.";
                }
            }
            else
            {
                try
                {
                    ShowRecStatus("AI가 관심사에 맞는 공모전을 고르는 중…");
                    picks = await GeminiService.Pick(all, interests, count);
                    if (picks.Count == 0)
                    {
                        picks = all.Take(count).ToList();
                        note = "관심사에 딱 맞는 것을 찾지 못해 최근 공모전을 보여 줍니다.";
                    }
                }
                catch (InvalidOperationException ex)
                {
                    // AI를 못 쓰는 경우(키 없음, 한도 초과 등)에도 목록은 보여 준다.
                    picks = all.Take(count).ToList();
                    note = "AI로 고르지 못해 최근 공모전을 보여 줍니다. (" + ex.Message + ")";
                }
                catch (Exception ex) when (ex is TaskCanceledException || ex is HttpRequestException)
                {
                    // AI 응답이 늦거나 연결이 불안정해도 목록은 보여 준다.
                    picks = all.Take(count).ToList();
                    note = "AI 응답이 늦어 최근 공모전을 보여 줍니다. 새로 고침을 누르면 다시 골라 봅니다.";
                }
            }

            foreach (RecItem pick in picks) recItems.Add(pick);
            ShowRecStatus(note);

            // 카드를 먼저 보여 주고, 배너 그림은 동시에 받아 와서 오는 대로 채운다.
            await Task.WhenAll(picks.Select(async pick =>
            {
                try { pick.ImageUrl = await ContestSource.FindImage(pick.Url); }
                catch (Exception) { }
            }));
        }
        catch (InvalidOperationException ex)
        {
            ShowRecStatus(ex.Message);
        }
        catch (HttpRequestException)
        {
            ShowRecStatus("인터넷 연결에 문제가 있어 공모전 목록을 가져오지 못했습니다.");
        }
        catch (TaskCanceledException)
        {
            ShowRecStatus("응답이 너무 오래 걸려 중단했습니다. 새로 고침을 눌러 다시 시도해 주세요.");
        }
        finally
        {
            recBusy = false;
        }
    }

    private void RecRefresh_Click(object sender, RoutedEventArgs e)
    {
        LoadRecommendations();
    }

    // 추천 카드의 배너나 제목을 누르면 그 공모전 사이트를 연다.
    private void Rec_Open(object sender, MouseButtonEventArgs e)
    {
        FrameworkElement element = (FrameworkElement)sender;
        RecItem item = (RecItem)element.DataContext;
        OpenInBrowser(item.Url);
    }

    // 추천 카드의 "추가" 버튼: 그 공모전 페이지를 AI로 정리해 D-day로 만든다.
    private async void RecAdd_Click(object sender, RoutedEventArgs e)
    {
        Button button = (Button)sender;
        RecItem item = (RecItem)button.DataContext;
        await AddFromUrl(item.Url, View.Search);
    }
}
