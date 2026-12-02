using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

/// <summary>
/// 타이틀 씬 / 게임 씬을 만들어 준다. 메뉴: Tools ▸ Sokoban ▸ Build Title & Game Scenes
///
///   TitleScene : 타이틀 이미지 · 텍스트 · 오른쪽 방향키 / 스테이지 선택(가로 스크롤, 5개)
///   GameScene  : 게임(SokobanPrototype)이 들어 있는 씬. 타이틀에서 스테이지를 고르면 여기로 온다.
///
/// 씬 안의 UI 는 전부 일반 오브젝트라서 만든 뒤에 에디터에서 이미지/글자/위치/스테이지 버튼을 마음대로 고치면 된다.
/// 이미 있는 씬은 덮어쓰지 않는다. (다시 만들려면 해당 씬 파일을 지우고 메뉴를 다시 실행)
/// 두 씬은 Build Settings 에도 등록된다 (TitleScene 이 맨 앞).
/// </summary>
public static class SceneBuilder
{
    const string ScenesDir = "Assets/00. Scenes";
    static string TitlePath => $"{ScenesDir}/{GameFlow.TitleScene}.unity";
    static string GamePath => $"{ScenesDir}/{GameFlow.GameScene}.unity";

    const int StageCount = 5;

    [MenuItem("Tools/Sokoban/Build Title & Game Scenes")]
    static void MenuBuild()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        string log = Build();
        Debug.Log("[SceneBuilder] " + log);
    }

    [MenuItem("Tools/Sokoban/Reset Stage Progress")]
    static void ResetProgress()
    {
        StageProgress.Reset();
        Debug.Log("[SceneBuilder] 스테이지 클리어 기록을 지웠습니다.");
    }

    /// <summary>씬을 만들고 Build Settings 에 등록한다. 결과 요약을 돌려준다.</summary>
    public static string Build()
    {
        if (!AssetDatabase.IsValidFolder(ScenesDir))
            return $"폴더가 없습니다: {ScenesDir}";

        var report = new List<string>();

        if (File.Exists(TitlePath)) report.Add("TitleScene: 이미 있어 건너뜀");
        else { BuildTitleScene(); report.Add("TitleScene: 만듦"); }

        if (File.Exists(GamePath)) report.Add("GameScene: 이미 있어 건너뜀");
        else { BuildGameScene(); report.Add("GameScene: 만듦"); }

        RegisterBuildSettings();
        report.Add("Build Settings 등록 완료");
        return string.Join(" / ", report);
    }

    // ───────────────────────── 타이틀 씬 ─────────────────────────

    static void BuildTitleScene()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        // 카메라 배경 (UI 뒤)
        var cam = Camera.main;
        if (cam != null)
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.13f, 0.14f, 0.17f);
        }

        // EventSystem (프로젝트가 새 Input System 전용)
        var es = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));

        // Canvas
        var canvasGo = new GameObject("Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        // ── 타이틀 화면 ──
        var titleRoot = NewUI("Title Root", canvasGo.transform);
        Stretch(titleRoot);

        // 1. 타이틀 이미지 (가운데 위쪽). 지금은 자리 표시용 흰 사각형 — Source Image 에 타이틀 이미지를 넣으면 된다.
        var titleImage = NewUI("Title Image", titleRoot.transform, typeof(Image));
        Place(titleImage, new Vector2(0.5f, 0.5f), new Vector2(0f, 120f), new Vector2(800f, 400f));
        var img = titleImage.GetComponent<Image>();
        img.color = new Color(0.85f, 0.87f, 0.95f);
        img.preserveAspect = true;
        img.raycastTarget = false;

        // 2. 타이틀 이미지 아래 텍스트
        var titleText = NewText("Title Text", titleRoot.transform, "New Text", 64, Color.white);
        Place(titleText.gameObject, new Vector2(0.5f, 0.5f), new Vector2(0f, -150f), new Vector2(900f, 120f));

        // 3. 오른쪽 상하좌우 키
        var dpad = NewUI("DPad", titleRoot.transform);
        Place(dpad, new Vector2(1f, 0.5f), new Vector2(-260f, 0f), Vector2.zero);
        const float b = 140f, step = 150f;
        var directionButtons = new List<Button>
        {
            NewDirectionButton(dpad.transform, "Up", "↑", new Vector2(0f, step), b),
            NewDirectionButton(dpad.transform, "Down", "↓", new Vector2(0f, -step), b),
            NewDirectionButton(dpad.transform, "Left", "←", new Vector2(-step, 0f), b),
            NewDirectionButton(dpad.transform, "Right", "→", new Vector2(step, 0f), b),
        };

        // ── 스테이지 선택 (처음엔 숨김, TitleScreen 이 보여준다) ──
        var stageRoot = NewUI("Stage Root", canvasGo.transform);
        Stretch(stageRoot);

        var heading = NewText("Stage Heading", stageRoot.transform, "Select Stage", 64, Color.white);
        Place(heading.gameObject, new Vector2(0.5f, 0.5f), new Vector2(0f, 300f), new Vector2(900f, 120f));

        // 5~7. 가로 스크롤 스테이지 목록
        var scrollGo = NewUI("Stage Scroll", stageRoot.transform, typeof(Image), typeof(ScrollRect));
        Place(scrollGo, new Vector2(0.5f, 0.5f), new Vector2(0f, 0f), new Vector2(1300f, 420f));
        scrollGo.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.35f); // 배경(드래그 받는 면)

        var viewport = NewUI("Viewport", scrollGo.transform, typeof(RectMask2D));
        Stretch(viewport);

        var content = NewUI("Content", viewport.transform, typeof(HorizontalLayoutGroup), typeof(ContentSizeFitter));
        var crt = (RectTransform)content.transform;
        crt.anchorMin = new Vector2(0f, 0.5f);
        crt.anchorMax = new Vector2(0f, 0.5f);
        crt.pivot = new Vector2(0f, 0.5f);
        crt.anchoredPosition = Vector2.zero;
        crt.sizeDelta = new Vector2(0f, 420f);

        var layout = content.GetComponent<HorizontalLayoutGroup>();
        layout.padding = new RectOffset(60, 60, 0, 0);
        layout.spacing = 40f;
        layout.childAlignment = TextAnchor.MiddleLeft;
        layout.childControlWidth = false;
        layout.childControlHeight = false;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;

        var fitter = content.GetComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        fitter.verticalFit = ContentSizeFitter.FitMode.Unconstrained;

        var scroll = scrollGo.GetComponent<ScrollRect>();
        scroll.viewport = (RectTransform)viewport.transform;
        scroll.content = crt;
        scroll.horizontal = true;
        scroll.vertical = false;
        scroll.movementType = ScrollRect.MovementType.Elastic;
        scroll.scrollSensitivity = 30f; // 마우스 휠로도 좌우 이동

        // 6. 스테이지 버튼: 왼쪽 → 오른쪽이 스테이지 순서. 뒤 스테이지는 앞을 클리어해야 열린다.
        for (int i = 0; i < StageCount; i++)
            NewStageButton(content.transform, i);

        // ── 흐름 컴포넌트 ──
        var flow = new GameObject("Title Screen");
        var screen = flow.AddComponent<TitleScreen>();
        screen.titleRoot = titleRoot;
        screen.stageRoot = stageRoot;
        screen.directionButtons = directionButtons.ToArray();
        screen.stageContent = content.transform;

        stageRoot.SetActive(false);

        EditorSceneManager.SaveScene(scene, TitlePath);
    }

    static void NewStageButton(Transform parent, int index)
    {
        var go = NewUI($"Stage {index + 1:00}", parent, typeof(Image), typeof(Button), typeof(StageButton));
        var rt = (RectTransform)go.transform;
        rt.sizeDelta = new Vector2(280f, 280f);

        var image = go.GetComponent<Image>();
        image.color = Color.white;

        var button = go.GetComponent<Button>();
        button.targetGraphic = image;
        var colors = button.colors;
        colors.disabledColor = new Color(0.30f, 0.30f, 0.34f, 1f); // 잠긴 스테이지
        button.colors = colors;

        var label = NewText("Label", go.transform, (index + 1).ToString(), 120, new Color(0.15f, 0.15f, 0.2f));
        Stretch(label.gameObject);

        var stage = go.GetComponent<StageButton>();
        stage.mapName = $"Map{index:00}"; // 1번째 스테이지 = Map00, 2번째 = Map01 ...
        stage.button = button;
        stage.label = label;
    }

    // ───────────────────────── 게임 씬 ─────────────────────────

    static void BuildGameScene()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        // 맵/플레이어/상자/UI 는 게임이 실행될 때 선택된 맵(GameFlow.SelectedMap)으로 만든다.
        new GameObject("Game").AddComponent<SokobanPrototype>();

        EditorSceneManager.SaveScene(scene, GamePath);
    }

    // ───────────────────────── Build Settings ─────────────────────────

    static void RegisterBuildSettings()
    {
        var wanted = new List<string> { TitlePath, GamePath };
        var scenes = new List<EditorBuildSettingsScene>();
        foreach (var path in wanted) scenes.Add(new EditorBuildSettingsScene(path, true));

        // 이미 등록돼 있던 다른 씬(프로토타입 등)은 뒤에 그대로 둔다
        foreach (var existing in EditorBuildSettings.scenes)
            if (!wanted.Contains(existing.path)) scenes.Add(existing);

        EditorBuildSettings.scenes = scenes.ToArray();
    }

    // ───────────────────────── UI 만들기 도우미 ─────────────────────────

    static GameObject NewUI(string name, Transform parent, params System.Type[] components)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        foreach (var c in components) go.AddComponent(c);
        return go;
    }

    static Text NewText(string name, Transform parent, string content, int size, Color color)
    {
        var go = NewUI(name, parent, typeof(Text));
        var t = go.GetComponent<Text>();
        t.text = content;
        t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        t.fontSize = size;
        t.alignment = TextAnchor.MiddleCenter;
        t.color = color;
        t.raycastTarget = false;
        return t;
    }

    static Button NewDirectionButton(Transform parent, string name, string arrow, Vector2 pos, float size)
    {
        var go = NewUI(name, parent, typeof(Image), typeof(Button));
        var rt = (RectTransform)go.transform;
        rt.sizeDelta = new Vector2(size, size);
        rt.anchoredPosition = pos;

        var image = go.GetComponent<Image>();
        image.color = new Color(1f, 1f, 1f, 0.9f);
        var button = go.GetComponent<Button>();
        button.targetGraphic = image;

        var label = NewText("Label", go.transform, arrow, 80, new Color(0.15f, 0.15f, 0.2f));
        Stretch(label.gameObject);
        return button;
    }

    static void Place(GameObject go, Vector2 anchor, Vector2 position, Vector2 size)
    {
        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = anchor;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = position;
        rt.sizeDelta = size;
    }

    static void Stretch(GameObject go)
    {
        var rt = (RectTransform)go.transform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }
}
