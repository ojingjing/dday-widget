using System.IO;

namespace DDayWidget;

// 위젯이 만드는 파일(일정, 설정, 위치 ...)을 두는 자리.
// 프로그램 폴더가 아니라 사용자 폴더의 AppData\Roaming\DDayWidget에 두어서,
// 프로그램을 다시 만들거나 옮겨도 일정이 사라지지 않게 한다.
public static class AppPaths
{
    public static readonly string DataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DDayWidget");

    // 데이터 폴더 안의 파일 경로를 돌려준다.
    // 그 파일이 아직 없고 프로그램 폴더에 예전 파일이 있으면, 복사해 와서 이어서 쓴다. (원본은 지우지 않는다)
    public static string File(string name)
    {
        Directory.CreateDirectory(DataDir);

        string path = Path.Combine(DataDir, name);
        string old = Path.Combine(AppContext.BaseDirectory, name);
        if (!System.IO.File.Exists(path) && System.IO.File.Exists(old))
        {
            System.IO.File.Copy(old, path);
        }
        return path;
    }
}
