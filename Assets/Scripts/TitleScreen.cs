using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// 타이틀 씬의 흐름.
///   1) 타이틀 화면: 타이틀 이미지 / 텍스트 / 오른쪽 방향키. 아무 키(키보드 아무 키, 또는 화면의 방향 버튼)를 누르면 다음으로.
///   2) 스테이지 선택: 가로로 스크롤되는 스테이지 버튼들. 앞 스테이지를 클리어하지 않았다면 비활성화.
///      스테이지를 누르면 게임 씬으로 넘어가 해당 맵(MapXX)을 불러온다.
/// 게임에서 돌아오면 타이틀 화면을 건너뛰고 바로 2) 로 열린다.
/// </summary>
public class TitleScreen : MonoBehaviour
{
    public GameObject titleRoot;         // 타이틀 화면 (이미지, 텍스트, 방향키)
    public GameObject stageRoot;         // 스테이지 선택 화면
    public Button[] directionButtons;    // 화면 오른쪽 상하좌우 키
    public Transform stageContent;       // 스테이지 버튼들의 부모 (스크롤 Content)

    bool inStageSelect;

    void Awake()
    {
        foreach (var b in directionButtons)
            if (b != null) b.onClick.AddListener(ShowStageSelect);

        if (GameFlow.OpenStageSelectOnTitle)
        {
            GameFlow.OpenStageSelectOnTitle = false; // 한 번만
            ShowStageSelect();
        }
        else
        {
            titleRoot.SetActive(true);
            stageRoot.SetActive(false);
        }
    }

    void Update()
    {
        if (inStageSelect) return;

        // 어떤 키를 누르든 다음으로
        var kb = Keyboard.current;
        if (kb != null && kb.anyKey.wasPressedThisFrame) ShowStageSelect();
    }

    void ShowStageSelect()
    {
        if (inStageSelect) return;
        inStageSelect = true;

        titleRoot.SetActive(false);
        stageRoot.SetActive(true);
        RefreshStages();
    }

    /// <summary>클리어 기록에 맞춰 각 스테이지 버튼을 열고 닫고, 눌렀을 때의 동작을 연결한다.</summary>
    void RefreshStages()
    {
        var stages = stageContent.GetComponentsInChildren<StageButton>(true); // 하이어라키 순서 = 스테이지 순서
        var maps = new string[stages.Length];
        for (int i = 0; i < stages.Length; i++) maps[i] = stages[i].mapName;

        for (int i = 0; i < stages.Length; i++)
        {
            var stage = stages[i];
            string map = stage.mapName;

            stage.button.interactable = StageProgress.IsUnlocked(i, maps);
            stage.button.onClick.RemoveAllListeners();
            stage.button.onClick.AddListener(() => GameFlow.StartStage(map));
        }
    }
}
