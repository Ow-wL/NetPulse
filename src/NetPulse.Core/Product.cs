namespace NetPulse.Core;

/// <summary>
/// 제품 이름 (M13 설계 A). 화면·리포트·경로·실행 중 식별자는 모두 여기서 이름을 가져온다 (이름을 바꿀 때 한 곳만 고치게).
/// 코드 네임스페이스·프로젝트 이름(NetPulse.*)과 기록 형식 ID(<c>netpulse.measurement</c> 등)는 제품 이름이 아니라서 바꾸지 않는다.
/// </summary>
public static class Product
{
    /// <summary>화면·리포트·문서에 쓰는 이름</summary>
    public const string Name = "ClutchLink";

    /// <summary>사용자 데이터·임시 폴더 이름 (<c>%LOCALAPPDATA%\ClutchLink</c>)</summary>
    public const string FolderName = "ClutchLink";

    /// <summary>숨김 표시·임시 파일 접두사 (예: <c>.clutchlink-write-</c>)</summary>
    public const string FilePrefix = ".clutchlink-";

    /// <summary>이름을 바꾸기 전 제품 이름 (1.0.0까지). 데이터 이관(설계 A1)에서만 쓴다</summary>
    public const string LegacyName = "NetPulse";

    /// <summary>이전 제품의 사용자 데이터 폴더 이름 (<c>%LOCALAPPDATA%\NetPulse</c>)</summary>
    public const string LegacyFolderName = "NetPulse";

    /// <summary><c>%LOCALAPPDATA%\ClutchLink</c></summary>
    public static string DefaultUserData =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), FolderName);

    /// <summary><c>%LOCALAPPDATA%\NetPulse</c> (옛 제품의 기본 사용자 폴더)</summary>
    public static string LegacyUserData =>
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), LegacyFolderName);
}
