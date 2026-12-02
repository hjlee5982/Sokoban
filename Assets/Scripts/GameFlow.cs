using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 타이틀 씬 ↔ 게임 씬 사이의 이동과, 씬 사이로 넘겨야 하는 값을 한곳에서 관리한다.
///
///   타이틀(스테이지 선택) --StartStage("Map01")--> 게임 씬이 Map01 을 불러서 시작
///   게임(클리어/Back)     --ReturnToTitle()-------> 타이틀 씬이 스테이지 선택 화면으로 바로 열림
/// </summary>
public static class GameFlow
{
    public const string TitleScene = "TitleScene";
    public const string GameScene = "GameScene";

    /// <summary>게임 씬이 불러올 맵 이름. 게임 씬(또는 프로토타입 씬)을 바로 실행했을 때의 기본값은 Map00.</summary>
    public static string SelectedMap = "Map00";

    /// <summary>true 면 타이틀 씬이 타이틀 화면을 건너뛰고 스테이지 선택부터 보여준다 (게임에서 돌아왔을 때).</summary>
    public static bool OpenStageSelectOnTitle;

    public static void StartStage(string mapName)
    {
        SelectedMap = mapName;
        SceneManager.LoadScene(GameScene);
    }

    public static void ReturnToTitle()
    {
        OpenStageSelectOnTitle = true;
        SceneManager.LoadScene(TitleScene);
    }
}
