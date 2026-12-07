using System.Windows;

namespace DDayWidget;

public partial class App : Application
{
    // 프로그램이 켜져 있는 동안 쥐고 있는 "이미 실행 중" 표시. 같은 이름의 표시는 하나만 만들 수 있다.
    private static Mutex? singleInstance;

    protected override void OnStartup(StartupEventArgs e)
    {
        // 자동 시작으로 이미 떠 있는데 바로 가기를 또 누르면 위젯이 두 개 뜨므로, 두 번째는 조용히 끝낸다.
        singleInstance = new Mutex(true, "DDayWidget-single-instance", out bool isFirst);
        if (!isFirst)
        {
            Shutdown();
            return;
        }

        base.OnStartup(e);
    }
}
