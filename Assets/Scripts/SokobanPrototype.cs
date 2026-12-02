using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 소코반 프로토타입.
/// 씬에 아무것도 배치하지 않아도 플레이 시 자동으로 생성된다.
///  - 화면 중앙: 정사각형 그리드 필드 + 셀 크기와 같은 캐릭터
///  - 화면 좌/우: 상하좌우 버튼 (각각 한 세트)
///  - 버튼 클릭(또는 방향키/WASD) 시 한 칸씩 이동
/// </summary>
public class SokobanPrototype : MonoBehaviour
{
    // 불러올 맵: Assets/02. Data/00. Map/Map00.json (주소 "Map/Map00"). 못 불러오면 아래 7x7 임시 격자를 쓴다.
    static string MapName => GameFlow.SelectedMap; // 타이틀에서 고른 스테이지. 게임 씬을 바로 실행하면 Map00
    const int FallbackColumns = 7;
    const int FallbackRows = 7;
    const float CellSize = 1f;          // 셀 한 변 (월드 단위). 캐릭터도 동일.

    int Columns = FallbackColumns;
    int Rows = FallbackRows;
    MapData map; // 데이터에서 불러온 맵. null 이면 임시 격자

    // 맵의 Box 레이어에 놓인 상자들 (셀 좌표, y는 위로 증가) 과 그 타일 ID
    struct BoxStart { public Vector2Int cell; public int id; }
    readonly System.Collections.Generic.List<BoxStart> mapBoxes = new System.Collections.Generic.List<BoxStart>();

    // 맵의 Start 레이어: 플레이어 시작 칸 (없으면 null), Point 레이어: 상자 도착 지점들
    Vector2Int? mapStart;
    readonly System.Collections.Generic.List<Vector2Int> mapPoints = new System.Collections.Generic.List<Vector2Int>();
    static readonly Color PointColor = new Color(0.25f, 0.50f, 1.00f, 0.45f);

    // Object 레이어에 타일이 놓인 칸: 플레이어도 상자도 들어갈 수 없다 (셀 좌표, y는 위로 증가)
    readonly System.Collections.Generic.HashSet<Vector2Int> blocked =
        new System.Collections.Generic.HashSet<Vector2Int>();

    static readonly Color CellA = new Color(0.82f, 0.74f, 0.58f);
    static readonly Color CellB = new Color(0.74f, 0.66f, 0.50f);
    static readonly Color PlayerColor = new Color(0.20f, 0.45f, 0.85f);
    static readonly Color BackgroundColor = new Color(0.13f, 0.14f, 0.17f);

    static readonly Color BoxColor = new Color(0.85f, 0.45f, 0.15f);
    // 상자 초기 위치 (셀 좌표)
    static readonly Vector2Int[] BoxStarts =
    {
        new Vector2Int(2, 3),
        new Vector2Int(4, 4),
        new Vector2Int(3, 1),
    };

    // 바닥 타일(Grass00/01)과 상자(BoxOrange) 스프라이트. 로드 실패 시 null → 색 사각형으로 대체
    Sprite[] floorSprites;
    Sprite boxSprite;

    Camera cam;
    Transform player;
    SpriteRenderer playerRenderer;
    Vector2Int playerCell;
    Sprite square;
    readonly System.Collections.Generic.Dictionary<Vector2Int, Transform> boxes =
        new System.Collections.Generic.Dictionary<Vector2Int, Transform>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        // 타이틀 씬에서는 게임을 만들지 않는다. 게임 씬에는 이 컴포넌트가 씬에 들어 있다
        // (이 메서드는 앱이 시작할 때 한 번만 불리므로, 타이틀에서 넘어온 뒤에는 씬에 있는 쪽이 쓰인다).
        if (SceneManager.GetActiveScene().name == GameFlow.TitleScene) return;
        if (FindFirstObjectByType<SokobanPrototype>() != null) return;
        new GameObject("SokobanPrototype").AddComponent<SokobanPrototype>();
    }

    bool ready; // 에셋 로딩이 끝나 월드/UI가 만들어졌는지

    async void Start()
    {
        square = CreateSquareSprite();
        SetupCamera();
        await LoadMap();     // 맵 데이터 + 맵에 쓰인 타일 이미지 (Addressables 비동기)
        await LoadSprites(); // Addressables 비동기 로드 완료까지 대기
        BuildField();
        BuildPlayer();
        BuildBoxes();
        BuildUI();
        FitCamera();
        ready = true;
    }

    void OnDestroy()
    {
        TileResourceManager.ReleaseAll();
        SpriteAtlas.ReleaseAll();
    }

    /// <summary>맵 JSON 을 읽고 거기에 쓰인 타일만 로드한다. 실패하면 map = null (임시 격자 사용).</summary>
    async System.Threading.Tasks.Task LoadMap()
    {
        var data = await TileResourceManager.LoadMapAsync(MapName);
        if (data == null)
        {
            Debug.LogWarning($"[SokobanPrototype] 맵 '{MapName}'을 불러오지 못해 임시 격자로 시작합니다. " +
                             "맵 에디터에서 저장했는지, 에디터 메뉴 Tools ▸ Sokoban ▸ Sync Tile Registry 를 실행했는지 확인하세요.");
            return;
        }

        await TileResourceManager.PreloadAsync(data);

        map = data;
        Columns = data.width;
        Rows = data.height;
    }

    void Update()
    {
        if (!ready) return; // 로딩 중에는 입력/카메라 갱신을 하지 않는다
        FitCamera(); // 시뮬레이터 기기/해상도 변경 대응

        var kb = Keyboard.current;
        if (kb == null) return;
        if (kb.escapeKey.wasPressedThisFrame) { ReturnToTitle(); return; }
        if (kb.upArrowKey.wasPressedThisFrame || kb.wKey.wasPressedThisFrame) Move(Vector2Int.up);
        if (kb.downArrowKey.wasPressedThisFrame || kb.sKey.wasPressedThisFrame) Move(Vector2Int.down);
        if (kb.leftArrowKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame) Move(Vector2Int.left);
        if (kb.rightArrowKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame) Move(Vector2Int.right);
    }

    // ───────────── 월드 ─────────────

    static Sprite CreateSquareSprite()
    {
        var tex = new Texture2D(1, 1) { filterMode = FilterMode.Point };
        tex.SetPixel(0, 0, Color.white);
        tex.Apply();
        // pixelsPerUnit = 1 → 스프라이트 크기가 정확히 1x1 월드 단위
        return Sprite.Create(tex, new Rect(0, 0, 1, 1), new Vector2(0.5f, 0.5f), 1f);
    }

    /// <summary>Village 폴더(Addressables 라벨)를 통째로 로드한 뒤 필요한 스프라이트를 꺼낸다. 프레임 0 = 정지 모습.</summary>
    async System.Threading.Tasks.Task LoadSprites()
    {
        try
        {
            await SpriteAtlas.LoadFolderAsync("Village");
        }
        catch (System.Exception e)
        {
            Debug.LogError($"[SokobanPrototype] 스프라이트 로드 실패, 색 사각형으로 대체합니다: {e.Message}");
            return;
        }

        var g0 = SpriteAtlas.Get("Tile00__Grass00")?.Idle;
        var g1 = SpriteAtlas.Get("Tile00__Grass01")?.Idle;
        if (g0 != null && g1 != null) floorSprites = new[] { g0, g1 };
        boxSprite = SpriteAtlas.Get("Tile00__BoxOrange")?.Idle;
    }

    void SetupCamera()
    {
        cam = Camera.main;
        if (cam == null)
        {
            var go = new GameObject("Main Camera") { tag = "MainCamera" };
            cam = go.AddComponent<Camera>();
        }
        cam.orthographic = true;
        cam.transform.position = new Vector3(0, 0, -10);
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = BackgroundColor;
    }

    /// <summary>그리드가 화면 중앙 영역(좌우 버튼 사이)에 들어오도록 카메라 크기 조정.</summary>
    void FitCamera()
    {
        float aspect = (float)Screen.width / Screen.height;
        float fieldW = Columns * CellSize;
        float fieldH = Rows * CellSize;
        const float pad = 0.5f;
        // 화면 가로의 약 60%를 필드에 할당 (나머지는 좌우 버튼 영역)
        float sizeByWidth = (fieldW + pad * 2f) / 0.6f / aspect / 2f;
        float sizeByHeight = fieldH / 2f + pad;
        cam.orthographicSize = Mathf.Max(sizeByWidth, sizeByHeight);
    }

    /// <summary>
    /// 맵 데이터로 필드를 만든다. 두 레이어를 칸마다 스프라이트로 놓는다.
    ///   tile 레이어: 맨 뒤(sortingOrder 0)   obj 레이어: 그 앞 (상자와 같은 높이 규칙)
    /// 데이터는 "맨 윗줄이 0번 행"이고 게임 월드는 y가 위로 커지므로 행을 뒤집어서 놓는다.
    /// </summary>
    void BuildMapField()
    {
        var root = new GameObject("Field").transform;
        for (int row = 0; row < Rows; row++)
            for (int col = 0; col < Columns; col++)
            {
                var c = new Vector2Int(col, Rows - 1 - row);
                int i = row * Columns + col;
                AddMapSprite(root, "Tile", map.tile, i, c, 0);
                AddMapSprite(root, "Object", map.obj, i, c, SortOrder(c, 0));

                // 이미지가 없어도 Object 에 타일이 지정됐으면 막는다 (그림이 빠졌다고 길이 열리면 안 된다).
                // 어떤 칸들을 막는지는 타일 에디터에서 타일마다 정한 값(없으면 놓은 칸 하나)을 따른다.
                if (map.obj != null && i < map.obj.Length && map.obj[i] > 0)
                    foreach (var offset in TileResourceManager.GetBlockCells(map.obj[i]))
                        blocked.Add(c + offset);

                // Box 레이어에 놓인 타일은 밀 수 있는 상자의 시작 위치 (실제 생성은 BuildBoxes)
                if (map.box != null && i < map.box.Length && map.box[i] > 0)
                    mapBoxes.Add(new BoxStart { cell = c, id = map.box[i] });

                // Start: 플레이어 시작 칸 (여러 칸이 칠해져 있으면 첫 칸만 쓴다)
                if (map.start != null && i < map.start.Length && map.start[i] > 0 && mapStart == null)
                    mapStart = c;

                // Point: 상자 도착 지점
                if (map.point != null && i < map.point.Length && map.point[i] > 0)
                    mapPoints.Add(c);
            }

        BuildPointMarkers(root);
    }

    /// <summary>도착 지점을 바닥 위에 반투명 파란 사각형으로 보여준다 (바닥 위, 상자/오브젝트 아래).</summary>
    void BuildPointMarkers(Transform root)
    {
        foreach (var c in mapPoints)
        {
            var go = new GameObject($"Point {c.x},{c.y}");
            go.transform.SetParent(root, false);
            go.transform.localPosition = CellToWorld(c);
            go.transform.localScale = new Vector3(CellSize, CellSize, 1f);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = square;
            sr.color = PointColor;
            sr.sortingOrder = 1; // 바닥(0) 위, 오브젝트/상자(10~) 아래
        }
    }

    void AddMapSprite(Transform root, string layerName, int[] ids, int index, Vector2Int cell, int sortingOrder)
    {
        if (ids == null || index >= ids.Length || ids[index] <= 0) return;

        var sprite = TileResourceManager.Get(ids[index]);
        if (sprite == null) return; // 이미지를 못 찾은 타일은 빈 칸 (원인은 로드 단계에서 경고)

        var go = new GameObject($"{layerName} {cell.x},{cell.y}");
        go.transform.SetParent(root, false);
        go.transform.localPosition = SpriteBase(cell); // 피벗이 하단 중앙이라 셀 바닥 중앙에 놓는다
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sprite;
        sr.sortingOrder = sortingOrder;
    }

    void BuildField()
    {
        if (map != null)
        {
            BuildMapField();
            return;
        }

        var root = new GameObject("Field").transform;
        // 필드의 중심이 월드 원점(= 화면 중앙)에 오도록 배치
        for (int y = 0; y < Rows; y++)
            for (int x = 0; x < Columns; x++)
            {
                var cell = new GameObject($"Cell {x},{y}");
                cell.transform.SetParent(root, false);
                var sr = cell.AddComponent<SpriteRenderer>();
                sr.sortingOrder = 0;
                if (floorSprites != null)
                {
                    // 40px 스프라이트(피벗 하단 중앙), PPU 40 → 정확히 1 유닛. 두 종류를 체크무늬로 배치
                    sr.sprite = floorSprites[(x + y) % 2];
                    cell.transform.localPosition = SpriteBase(new Vector2Int(x, y));
                }
                else
                {
                    sr.sprite = square;
                    sr.color = (x + y) % 2 == 0 ? CellA : CellB;
                    cell.transform.localPosition = CellToWorld(new Vector2Int(x, y));
                    cell.transform.localScale = new Vector3(CellSize, CellSize, 1f);
                }
            }
    }

    void BuildPlayer()
    {
        var go = new GameObject("Player");
        player = go.transform;
        playerRenderer = go.AddComponent<SpriteRenderer>();
        playerRenderer.sprite = square;
        playerRenderer.color = PlayerColor;
        player.localScale = new Vector3(CellSize, CellSize, 1f); // 셀 크기와 동일

        playerCell = FindStartCell();
        player.position = CellToWorld(playerCell);
        playerRenderer.sortingOrder = SortOrder(playerCell, 1);
    }

    /// <summary>
    /// 플레이어 시작 칸. 맵의 Start 레이어에 지정된 칸을 쓰고, 지정이 없거나 쓸 수 없는 칸이면
    /// 맵 중앙에서 가장 가까운 막히지 않은 칸을 쓴다.
    /// </summary>
    Vector2Int FindStartCell()
    {
        if (mapStart.HasValue)
        {
            var s = mapStart.Value;
            if (InBounds(s) && !blocked.Contains(s) && !HasMapBox(s)) return s;
            Debug.LogWarning($"[SokobanPrototype] Start {s} 는 막힌 칸이거나 상자와 겹쳐서 쓸 수 없어 중앙 근처에서 시작합니다.");
        }
        else if (map != null)
        {
            Debug.LogWarning("[SokobanPrototype] 맵에 Start 가 지정되지 않아 중앙 근처에서 시작합니다.");
        }

        var center = new Vector2Int(Columns / 2, Rows / 2);
        if (!blocked.Contains(center) && !HasMapBox(center)) return center;

        var best = center;
        int bestDist = int.MaxValue;
        for (int y = 0; y < Rows; y++)
            for (int x = 0; x < Columns; x++)
            {
                var c = new Vector2Int(x, y);
                if (blocked.Contains(c) || HasMapBox(c)) continue;
                int d = Mathf.Abs(x - center.x) + Mathf.Abs(y - center.y);
                if (d < bestDist) { bestDist = d; best = c; }
            }

        if (bestDist == int.MaxValue)
            Debug.LogWarning("[SokobanPrototype] 맵의 모든 칸이 막혀 있어 시작할 수 있는 칸이 없습니다.");
        return best;
    }

    bool HasMapBox(Vector2Int c)
    {
        foreach (var b in mapBoxes) if (b.cell == c) return true;
        return false;
    }

    /// <summary>스프라이트(피벗 하단 중앙)를 셀 바닥 중앙에 놓기 위한 위치.</summary>
    Vector3 SpriteBase(Vector2Int c) => CellToWorld(c) - new Vector3(0f, CellSize * 0.5f, 0f);

    /// <summary>위쪽 행일수록 뒤로: 키 큰 상자가 위 칸을 살짝 가리는 것이 자연스럽다.</summary>
    int SortOrder(Vector2Int c, int layer) => 10 + (Rows - c.y) * 2 + layer;

    void BuildBoxes()
    {
        if (map != null)
        {
            // 맵 데이터: Box 레이어에 놓인 타일이 곧 밀 수 있는 상자
            foreach (var b in mapBoxes)
            {
                if (!InBounds(b.cell) || blocked.Contains(b.cell) || b.cell == playerCell || boxes.ContainsKey(b.cell))
                {
                    Debug.LogWarning($"[SokobanPrototype] 상자 {b.cell} 는 막힌 칸/맵 밖/시작 칸과 겹쳐서 놓지 않았습니다.");
                    continue;
                }
                CreateBox(b.cell, TileResourceManager.Get(b.id)); // 이미지를 못 찾으면 색 사각형
            }
            return;
        }

        // 맵을 못 불러온 경우의 임시 상자
        foreach (var c in BoxStarts)
        {
            if (!InBounds(c) || blocked.Contains(c) || c == playerCell) continue; // 맵 밖/막힌 칸/시작 칸과 겹치면 놓지 않는다
            CreateBox(c, boxSprite);
        }
    }

    void CreateBox(Vector2Int c, Sprite sprite)
    {
        var go = new GameObject($"Box {c.x},{c.y}");
        var sr = go.AddComponent<SpriteRenderer>();
        if (sprite != null)
        {
            sr.sprite = sprite; // 피벗이 하단 중앙: 바닥이 셀과 일치하고 키 큰 이미지는 위로 자란다
        }
        else
        {
            sr.sprite = square;
            sr.color = BoxColor;
            go.transform.localScale = new Vector3(CellSize, CellSize, 1f); // 셀 크기와 동일
        }
        sr.sortingOrder = SortOrder(c, 0);
        go.transform.position = BoxWorld(c, sprite != null);
        boxes[c] = go.transform;
    }

    // 스프라이트 상자는 바닥 기준, 대체 사각형은 중심 기준
    Vector3 BoxWorld(Vector2Int c, bool spriteBased) => spriteBased ? SpriteBase(c) : CellToWorld(c);

    bool InBounds(Vector2Int c) => c.x >= 0 && c.x < Columns && c.y >= 0 && c.y < Rows;

    Vector3 CellToWorld(Vector2Int c)
    {
        float ox = -(Columns - 1) * 0.5f * CellSize;
        float oy = -(Rows - 1) * 0.5f * CellSize;
        return new Vector3(ox + c.x * CellSize, oy + c.y * CellSize, 0f);
    }

    bool stageCleared; // 클리어 후 타이틀로 돌아가기 전까지 입력을 막는다

    void ReturnToTitle() => GameFlow.ReturnToTitle();

    /// <summary>모든 도착 지점(Point)에 상자가 올라가 있으면 클리어. 도착 지점이 없는 맵은 클리어할 수 없다.</summary>
    bool AllPointsCovered()
    {
        if (map == null || mapPoints.Count == 0) return false;
        foreach (var p in mapPoints)
            if (!boxes.ContainsKey(p)) return false;
        return true;
    }

    void Move(Vector2Int dir)
    {
        if (stageCleared) return;
        var next = playerCell + dir;
        if (!InBounds(next) || blocked.Contains(next)) return; // 필드 밖/Object 가 있는 칸으로는 이동 불가

        // 이동할 칸에 상자가 있으면 밀기 시도: 뒤 칸이 필드 안이고 비어 있어야 함
        bool pushed = false;
        if (boxes.TryGetValue(next, out var box))
        {
            var beyond = next + dir;
            if (!InBounds(beyond) || blocked.Contains(beyond) || boxes.ContainsKey(beyond)) return; // 벽/Object/다른 상자에 막힘
            boxes.Remove(next);
            boxes[beyond] = box;
            var boxRenderer = box.GetComponent<SpriteRenderer>();
            box.position = BoxWorld(beyond, boxRenderer.sprite != square); // 사각형 대체품만 중심 기준
            boxRenderer.sortingOrder = SortOrder(beyond, 0);
            pushed = true;
        }

        playerCell = next;
        player.position = CellToWorld(playerCell);
        playerRenderer.sortingOrder = SortOrder(playerCell, 1);

        if (pushed && AllPointsCovered())
        {
            // 클리어: 기록을 남기고 잠깐 뒤 타이틀(스테이지 선택)로 돌아간다 → 다음 스테이지가 열린다
            stageCleared = true;
            StageProgress.MarkCleared(MapName);
            Invoke(nameof(ReturnToTitle), 0.8f);
        }
    }

    // ───────────── UI ─────────────

    void BuildUI()
    {
        if (FindFirstObjectByType<EventSystem>() == null)
        {
            // 프로젝트가 새 Input System 전용이므로 InputSystemUIInputModule 사용
            var es = new GameObject("EventSystem");
            es.AddComponent<EventSystem>();
            es.AddComponent<InputSystemUIInputModule>();
        }

        var canvasGo = new GameObject("UI Canvas");
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        canvasGo.AddComponent<GraphicRaycaster>();

        // 좌측 / 우측 각각 방향 버튼 세트
        BuildDPad(canvasGo.transform, "DPad Left", new Vector2(0f, 0.5f), new Vector2(240f, 0f));
        BuildDPad(canvasGo.transform, "DPad Right", new Vector2(1f, 0.5f), new Vector2(-240f, 0f));

        BuildBackButton(canvasGo.transform);
    }

    /// <summary>왼쪽 위 "Back" 버튼: 타이틀(스테이지 선택)로 돌아간다. (키보드 Esc 도 같다)</summary>
    void BuildBackButton(Transform parent)
    {
        var go = new GameObject("Back Button", typeof(RectTransform), typeof(Image), typeof(Button));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = new Vector2(30f, -30f);
        rt.sizeDelta = new Vector2(220f, 90f);

        var img = go.GetComponent<Image>();
        img.color = new Color(1f, 1f, 1f, 0.9f);
        var btn = go.GetComponent<Button>();
        btn.targetGraphic = img;
        btn.onClick.AddListener(ReturnToTitle);

        var textGo = new GameObject("Label", typeof(RectTransform), typeof(Text));
        var trt = (RectTransform)textGo.transform;
        trt.SetParent(rt, false);
        trt.anchorMin = Vector2.zero;
        trt.anchorMax = Vector2.one;
        trt.offsetMin = trt.offsetMax = Vector2.zero;
        var t = textGo.GetComponent<Text>();
        t.text = "Back";
        t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        t.fontSize = 48;
        t.alignment = TextAnchor.MiddleCenter;
        t.color = new Color(0.15f, 0.15f, 0.2f);
        t.raycastTarget = false;
    }

    void BuildDPad(Transform parent, string name, Vector2 anchor, Vector2 offset)
    {
        var pad = new GameObject(name, typeof(RectTransform));
        var rt = (RectTransform)pad.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = rt.anchorMax = anchor;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = offset;
        rt.sizeDelta = Vector2.zero;

        const float b = 140f; // 버튼 크기
        const float g = 10f;  // 간격
        float step = b + g;
        MakeButton(rt, "Up", "↑", new Vector2(0, step), b, Vector2Int.up);
        MakeButton(rt, "Down", "↓", new Vector2(0, -step), b, Vector2Int.down);
        MakeButton(rt, "Left", "←", new Vector2(-step, 0), b, Vector2Int.left);
        MakeButton(rt, "Right", "→", new Vector2(step, 0), b, Vector2Int.right);
    }

    void MakeButton(RectTransform parent, string name, string label, Vector2 pos, float size, Vector2Int dir)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.sizeDelta = new Vector2(size, size);
        rt.anchoredPosition = pos;

        var img = go.GetComponent<Image>();
        img.color = new Color(1f, 1f, 1f, 0.9f);

        var btn = go.GetComponent<Button>();
        btn.targetGraphic = img;
        btn.onClick.AddListener(() => Move(dir));

        var textGo = new GameObject("Label", typeof(RectTransform), typeof(Text));
        var trt = (RectTransform)textGo.transform;
        trt.SetParent(rt, false);
        trt.anchorMin = Vector2.zero;
        trt.anchorMax = Vector2.one;
        trt.offsetMin = trt.offsetMax = Vector2.zero;
        var t = textGo.GetComponent<Text>();
        t.text = label;
        t.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        t.fontSize = 80;
        t.alignment = TextAnchor.MiddleCenter;
        t.color = new Color(0.15f, 0.15f, 0.2f);
        t.raycastTarget = false;
    }
}
