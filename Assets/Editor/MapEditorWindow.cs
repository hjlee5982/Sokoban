using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// 맵 에디터 (레이아웃 단계)
///
///   [왼쪽]  "00. Tiles" 하위 폴더 목록
///   [중간]  선택한 폴더 안의 타일 이미지 목록
///   [오른쪽] 타일을 찍고 지우는 맵 칸 (아직 빈 그리드만 표시)
///
/// 메뉴: Tools ▸ Sokoban ▸ Map Editor
/// </summary>
public class MapEditorWindow : EditorWindow
{
    const string TilesRoot = TileAddressablesSync.TilesRoot;

    // 구역 크기는 사이의 경계선을 끌어서 조절한다 (더블클릭하면 기본값으로 되돌림)
    const float DefaultFolderWidth = 180f;
    const float FolderMinWidth = 100f;
    const float PaletteMinWidth = 160f;
    const float MapMinWidth = 240f;
    const float Gap = 1f;
    const float SplitterHit = 6f; // 경계선 주변으로 마우스에 반응하는 폭

    [SerializeField] float _folderWidth = DefaultFolderWidth;
    [SerializeField] float _paletteWidth;   // 0 이면 처음 그릴 때 기본 비율로 정한다
    int _draggingSplitter;                  // 0 = 없음, 1 = 폴더|타일 경계, 2 = 타일|맵 경계

    // 창을 닫거나 Unity 를 다시 켜도 폭을 기억한다 (이 컴퓨터의 에디터 설정에 저장)
    const string PrefFolderWidth = "Sokoban.MapEditor.FolderWidth";
    const string PrefPaletteWidth = "Sokoban.MapEditor.PaletteWidth";

    void LoadLayoutPrefs()
    {
        if (EditorPrefs.HasKey(PrefFolderWidth)) _folderWidth = EditorPrefs.GetFloat(PrefFolderWidth);
        if (EditorPrefs.HasKey(PrefPaletteWidth)) _paletteWidth = EditorPrefs.GetFloat(PrefPaletteWidth);
    }

    void SaveLayoutPrefs()
    {
        EditorPrefs.SetFloat(PrefFolderWidth, _folderWidth);
        EditorPrefs.SetFloat(PrefPaletteWidth, _paletteWidth);
    }

    // ── 왼쪽: 폴더 ──
    readonly List<string> _folderPaths = new List<string>();
    readonly List<string> _folderNames = new List<string>();
    int _selectedFolder = -1;
    Vector2 _folderScroll;

    // ── 중간: 타일 목록 ──
    readonly List<string> _tilePaths = new List<string>();
    Vector2 _paletteScroll;
    float _thumbSize = 64f;

    // ── 오른쪽: 맵 칸 ──
    enum Tool { Paint, Erase }

    [SerializeField] int _mapWidth = 16;
    [SerializeField] int _mapHeight = 12;
    const float MinCellSize = 8f;
    const float MaxCellSize = 160f;
    float _cellSize = 48f;
    Vector2 _mapScroll;

    // 맵 영역 조작용 (Ctrl+휠 = 확대/축소, 휠 버튼 드래그 = 이동)
    Rect _mapViewRect;         // 스크롤 뷰가 차지하는 영역 (맵 구역 기준 좌표)
    Vector2 _mapOuterOrigin;   // 스크롤 내용 안에서 그리드 둘레 여백 영역의 시작점
    bool _panning;
    [SerializeField] Tool _tool = Tool.Paint;

    // 레이어: Tile 이 맨 뒤, 그 위에 Object, 맨 앞에 Box 가 그려진다.
    //   Tile   : 바닥 그림 (길을 막지 않음)
    //   Object : 길을 막는 것 (벽, 나무 등)
    //   Box    : 밀 수 있는 상자 (게임에서 플레이어가 밀 수 있음)
    //   Start  : 플레이어 시작 위치 (초록색, 한 칸만)
    //   Point  : 상자 도착 지점 (파란색, 여러 칸)
    // Start/Point 는 타일이 아니라 "표식" 레이어라서 타일을 고르지 않고 칸만 칠한다.
    enum Layer { Tile, Object, Box, Start, Point }

    [SerializeField] Layer _layer = Layer.Tile;   // 지금 찍고 지우는 대상 레이어
    [SerializeField] bool _showTile = true;
    [SerializeField] bool _showObject = true;
    [SerializeField] bool _showBox = true;
    [SerializeField] bool _showStart = true;
    [SerializeField] bool _showPoint = true;
    [SerializeField] bool _showBlocking = true;  // Object 가 막는 칸을 빨갛게 표시

    // 찍힌 타일 (칸마다 PNG 에셋 경로, 비어 있으면 null). 창 재컴파일에도 유지되도록 직렬화한다.
    [FormerlySerializedAs("_cells")]
    [SerializeField] string[] _tileCells = new string[16 * 12];
    [SerializeField] string[] _objectCells = new string[16 * 12];
    [SerializeField] string[] _boxCells = new string[16 * 12];

    // 표식 레이어(Start/Point): 칸 값은 이미지 경로가 아니라 "칠해짐"을 뜻하는 고정 문자열(MarkValue)이다.
    // 이렇게 하면 크기 변경/지우기/되돌리기 같은 기존 처리를 그대로 쓸 수 있다.
    const string MarkValue = "mark";
    static readonly Color StartColor = new Color(0.20f, 0.80f, 0.30f, 1f); // 초록
    static readonly Color PointColor = new Color(0.25f, 0.50f, 1.00f, 1f); // 파랑
    [SerializeField] string[] _startCells = new string[16 * 12];
    [SerializeField] string[] _pointCells = new string[16 * 12];
    [SerializeField] int _cellsW = 16;
    [SerializeField] int _cellsH = 12;

    string[] ActiveCells
    {
        get
        {
            switch (_layer)
            {
                case Layer.Tile: return _tileCells;
                case Layer.Object: return _objectCells;
                case Layer.Box: return _boxCells;
                case Layer.Start: return _startCells;
                default: return _pointCells;
            }
        }
    }

    bool IsMarkerLayer => _layer == Layer.Start || _layer == Layer.Point;

    /// <summary>지금 레이어에 찍을 값: 표식 레이어는 고정값, 타일 레이어는 고른 타일 경로.</summary>
    string BrushValue => IsMarkerLayer ? MarkValue : _brushPath;

    Color MarkerColor => _layer == Layer.Start ? StartColor : PointColor;

    // ── 저장/불러오기 ──
    public const string MapDir = "Assets/02. Data/00. Map";
    [SerializeField] string _mapName = "Map00";

    // 맵 파일 형식은 게임과 공유하는 MapData(Assets/Scripts/MapData.cs)를 쓴다.

    // 지금 선택된(찍을) 타일 — 폴더를 바꿔도 유지된다
    [SerializeField] string _brushPath;

    [MenuItem("Tools/Sokoban/Map Editor")]
    public static void Open()
    {
        var w = GetWindow<MapEditorWindow>("Map Editor");
        w.minSize = new Vector2(FolderMinWidth + PaletteMinWidth + MapMinWidth + Gap * 2f, 400f);
        w.Show();
    }

    void OnEnable()
    {
        wantsMouseMove = true; // 마우스가 올라간 칸 미리보기용
        TileRegistrySync.BlockChanged += OnBlockChanged;
        LoadLayoutPrefs();
        RefreshFolders();
    }

    void OnDisable()
    {
        TileRegistrySync.BlockChanged -= OnBlockChanged;
        SaveLayoutPrefs();
    }

    // 프로젝트 창에서 폴더/파일이 바뀌면 목록을 다시 읽는다
    void OnProjectChange()
    {
        _frameCache.Clear(); // 재임포트로 이미지/JSON 이 바뀔 수 있다
        _blockCache.Clear();
        _registryForBlocking = null;
        RefreshFolders();
        Repaint();
    }

    // ───────────────────────── 데이터 ─────────────────────────

    void RefreshFolders()
    {
        string previous = _selectedFolder >= 0 && _selectedFolder < _folderPaths.Count
            ? _folderPaths[_selectedFolder]
            : null;

        _folderPaths.Clear();
        _folderNames.Clear();

        if (AssetDatabase.IsValidFolder(TilesRoot))
        {
            foreach (var sub in AssetDatabase.GetSubFolders(TilesRoot))
            {
                _folderPaths.Add(sub);
                _folderNames.Add(Path.GetFileName(sub));
            }
        }

        _selectedFolder = previous != null ? _folderPaths.IndexOf(previous) : -1;
        if (_selectedFolder < 0 && _folderPaths.Count > 0) _selectedFolder = 0;

        RefreshTiles();
    }

    void RefreshTiles()
    {
        _tilePaths.Clear();

        if (_selectedFolder < 0 || _selectedFolder >= _folderPaths.Count) return;

        var guids = AssetDatabase.FindAssets("t:Texture2D", new[] { _folderPaths[_selectedFolder] });
        foreach (var g in guids) _tilePaths.Add(AssetDatabase.GUIDToAssetPath(g));
        _tilePaths.Sort(string.CompareOrdinal);
    }

    // ───────────────────────── GUI ─────────────────────────

    void OnGUI()
    {
        float total = position.width;
        float h = position.height;

        if (_paletteWidth <= 0f) _paletteWidth = DefaultPaletteWidth(total, _folderWidth);
        ClampWidths(total);

        // 경계선 드래그는 패널을 그리기 전에 먼저 처리한다 (패널이 마우스 이벤트를 가져가지 않게)
        HandleSplitters(total);

        float folderW = _folderWidth;
        float paletteW = _paletteWidth;
        float mapW = total - folderW - paletteW - Gap * 2f;

        DrawFolderPane(new Rect(0f, 0f, folderW, h));
        DrawPalettePane(new Rect(folderW + Gap, 0f, paletteW, h));
        DrawMapPane(new Rect(folderW + paletteW + Gap * 2f, 0f, Mathf.Max(0f, mapW), h));

        // 패널 사이 구분선 (끌고 있는 경계선은 밝게)
        var normal = new Color(0f, 0f, 0f, 0.4f);
        var active = new Color(0.24f, 0.49f, 0.9f, 0.9f);
        EditorGUI.DrawRect(new Rect(folderW, 0f, Gap, h), _draggingSplitter == 1 ? active : normal);
        EditorGUI.DrawRect(new Rect(folderW + paletteW + Gap, 0f, Gap, h), _draggingSplitter == 2 ? active : normal);
    }

    static float DefaultPaletteWidth(float total, float folderWidth) =>
        Mathf.Max(PaletteMinWidth, (total - folderWidth) * 0.4f);

    // 창 크기가 바뀌거나 값이 어긋나도 세 구역이 항상 최소 폭 이상으로 들어가게 맞춘다
    void ClampWidths(float total)
    {
        float gaps = Gap * 2f;
        _folderWidth = Mathf.Clamp(_folderWidth, FolderMinWidth,
            Mathf.Max(FolderMinWidth, total - PaletteMinWidth - MapMinWidth - gaps));
        _paletteWidth = Mathf.Clamp(_paletteWidth, PaletteMinWidth,
            Mathf.Max(PaletteMinWidth, total - _folderWidth - MapMinWidth - gaps));
    }

    void HandleSplitters(float total)
    {
        var e = Event.current;
        float h = position.height;

        var hit1 = new Rect(_folderWidth - SplitterHit * 0.5f + Gap * 0.5f, 0f, SplitterHit, h);
        var hit2 = new Rect(_folderWidth + _paletteWidth + Gap - SplitterHit * 0.5f + Gap * 0.5f, 0f, SplitterHit, h);
        EditorGUIUtility.AddCursorRect(hit1, MouseCursor.ResizeHorizontal);
        EditorGUIUtility.AddCursorRect(hit2, MouseCursor.ResizeHorizontal);

        // 창 밖에서 버튼을 놓아도 드래그가 끝나도록 rawType 으로 본다
        if (e.rawType == EventType.MouseUp && _draggingSplitter != 0)
        {
            _draggingSplitter = 0;
            SaveLayoutPrefs();
            Repaint();
            return;
        }

        if (e.type == EventType.MouseDown && e.button == 0)
        {
            int hit = hit1.Contains(e.mousePosition) ? 1 : hit2.Contains(e.mousePosition) ? 2 : 0;
            if (hit == 0) return;

            if (e.clickCount == 2) // 더블클릭: 기본 크기로
            {
                if (hit == 1) _folderWidth = DefaultFolderWidth;
                _paletteWidth = DefaultPaletteWidth(total, _folderWidth);
                ClampWidths(total);
                SaveLayoutPrefs();
            }
            else
            {
                _draggingSplitter = hit;
            }
            e.Use();
            Repaint();
            return;
        }

        if (e.type == EventType.MouseDrag && _draggingSplitter != 0)
        {
            // 마우스 위치가 곧 경계선 위치
            if (_draggingSplitter == 1) _folderWidth = e.mousePosition.x;
            else _paletteWidth = e.mousePosition.x - _folderWidth - Gap;
            ClampWidths(total);
            e.Use();
            Repaint();
        }
    }

    // ── 왼쪽: 폴더 목록 ──
    void DrawFolderPane(Rect rect)
    {
        GUILayout.BeginArea(rect);
        DrawHeader("Folders");

        if (_folderPaths.Count == 0)
        {
            EditorGUILayout.HelpBox($"폴더가 없습니다.\n{TilesRoot}", MessageType.Info);
            GUILayout.EndArea();
            return;
        }

        _folderScroll = EditorGUILayout.BeginScrollView(_folderScroll);
        for (int i = 0; i < _folderNames.Count; i++)
        {
            Rect row = GUILayoutUtility.GetRect(0f, 24f, GUILayout.ExpandWidth(true));
            bool selected = i == _selectedFolder;

            if (selected) EditorGUI.DrawRect(row, new Color(0.24f, 0.49f, 0.9f, 0.45f));
            else if (row.Contains(Event.current.mousePosition)) EditorGUI.DrawRect(row, new Color(1f, 1f, 1f, 0.08f));

            var labelRect = new Rect(row.x + 8f, row.y, row.width - 8f, row.height);
            GUI.Label(labelRect, _folderNames[i], selected ? EditorStyles.boldLabel : EditorStyles.label);

            if (Event.current.type == EventType.MouseDown && row.Contains(Event.current.mousePosition))
            {
                if (_selectedFolder != i)
                {
                    _selectedFolder = i;
                    _paletteScroll = Vector2.zero;
                    RefreshTiles();
                }
                Event.current.Use();
                Repaint();
            }
        }
        EditorGUILayout.EndScrollView();
        GUILayout.EndArea();
    }

    // ── 중간: 타일 이미지 목록 ──
    void DrawPalettePane(Rect rect)
    {
        GUILayout.BeginArea(rect);
        DrawHeader(_selectedFolder >= 0 ? $"Tiles  -  {_folderNames[_selectedFolder]}  ({_tilePaths.Count})" : "Tiles");

        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Label("Size", GUILayout.Width(32f));
            _thumbSize = GUILayout.HorizontalSlider(_thumbSize, 32f, 128f);
        }

        if (IsMarkerLayer)
        {
            EditorGUILayout.HelpBox(
                _layer == Layer.Start
                    ? "Start 레이어: 타일을 고르지 않고 맵에서 칸을 칠하면 플레이어 시작 위치(초록)가 됩니다. 한 칸만 지정됩니다."
                    : "Point 레이어: 타일을 고르지 않고 맵에서 칸을 칠하면 상자 도착 지점(파랑)이 됩니다. 여러 칸 가능합니다.",
                MessageType.Info);
        }

        if (_tilePaths.Count == 0)
        {
            GUILayout.Label("폴더를 선택하세요.", EditorStyles.centeredGreyMiniLabel);
            GUILayout.EndArea();
            return;
        }

        const float pad = 4f;
        float cell = _thumbSize + pad * 2f;
        float viewW = rect.width - 14f; // 스크롤바 여유
        int cols = Mathf.Max(1, Mathf.FloorToInt(viewW / cell));
        int rows = Mathf.CeilToInt(_tilePaths.Count / (float)cols);

        _paletteScroll = EditorGUILayout.BeginScrollView(_paletteScroll);
        Rect content = GUILayoutUtility.GetRect(cols * cell, rows * cell);

        for (int i = 0; i < _tilePaths.Count; i++)
        {
            int cx = i % cols;
            int cy = i / cols;
            var cellRect = new Rect(content.x + cx * cell, content.y + cy * cell, cell, cell);
            var imgRect = new Rect(cellRect.x + pad, cellRect.y + pad, _thumbSize, _thumbSize);

            if (_tilePaths[i] == _brushPath)
                EditorGUI.DrawRect(cellRect, new Color(0.24f, 0.49f, 0.9f, 0.5f));

            DrawFit(imgRect, _tilePaths[i]);

            string fileName = Path.GetFileNameWithoutExtension(_tilePaths[i]);
            GUI.Label(cellRect, new GUIContent(string.Empty, fileName)); // 툴팁

            if (Event.current.type == EventType.MouseDown && Event.current.button == 1 &&
                cellRect.Contains(Event.current.mousePosition))
            {
                TileEditorWindow.Open(_tilePaths[i]); // 우클릭: 이 타일을 편집하는 창
                Event.current.Use();
            }

            if (Event.current.type == EventType.MouseDown && Event.current.button == 0 &&
                cellRect.Contains(Event.current.mousePosition))
            {
                _brushPath = _tilePaths[i];
                _tool = Tool.Paint; // 타일을 고르면 자동으로 찍기 모드
                Event.current.Use();
                Repaint();
            }
        }
        EditorGUILayout.EndScrollView();

        if (!string.IsNullOrEmpty(_brushPath))
            GUILayout.Label("Brush: " + Path.GetFileName(_brushPath), EditorStyles.miniLabel);

        GUILayout.EndArea();
    }

    // ── 오른쪽: 타일을 찍고 지우는 칸 ──
    //   좌클릭(드래그) = 찍기 / 우클릭(드래그) = 지우기 / Erase 모드에서는 좌클릭도 지우기
    void DrawMapPane(Rect rect)
    {
        GUILayout.BeginArea(rect);
        DrawHeader("Map");

        // 저장 / 불러오기
        using (new EditorGUILayout.HorizontalScope())
        {
            _mapName = EditorGUILayout.TextField(_mapName);
            if (GUILayout.Button("Save", GUILayout.Width(50f))) SaveMap();
            if (GUILayout.Button("Load", GUILayout.Width(50f))) ShowLoadMenu();
            if (GUILayout.Button("New", GUILayout.Width(44f))) NewMap();
        }

        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Label("W", GUILayout.Width(14f));
            _mapWidth = Mathf.Clamp(EditorGUILayout.IntField(_mapWidth, GUILayout.Width(40f)), 1, 128);
            GUILayout.Label("H", GUILayout.Width(14f));
            _mapHeight = Mathf.Clamp(EditorGUILayout.IntField(_mapHeight, GUILayout.Width(40f)), 1, 128);
            GUILayout.Space(8f);
            GUILayout.Label("Cell", GUILayout.Width(28f));
            _cellSize = GUILayout.HorizontalSlider(_cellSize, MinCellSize, MaxCellSize);
        }

        EnsureCells();

        // 레이어 선택 (+ 레이어별 보이기/숨기기)
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Label("Layer", GUILayout.Width(38f));
            _layer = (Layer)GUILayout.Toolbar((int)_layer, new[] { "Tile", "Object", "Box", "Start", "Point" });
        }

        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Label("Show", GUILayout.Width(34f));
            _showTile = GUILayout.Toggle(_showTile, "Tile", GUILayout.Width(46f));
            _showObject = GUILayout.Toggle(_showObject, "Object", GUILayout.Width(58f));
            _showBox = GUILayout.Toggle(_showBox, "Box", GUILayout.Width(46f));
            _showStart = GUILayout.Toggle(_showStart, "Start", GUILayout.Width(50f));
            _showPoint = GUILayout.Toggle(_showPoint, "Point", GUILayout.Width(50f));
        }

        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Space(38f);
            _showBlocking = GUILayout.Toggle(_showBlocking, "Blocking (Object가 막는 칸)", GUILayout.Width(190f));
        }

        using (new EditorGUILayout.HorizontalScope())
        {
            _tool = (Tool)GUILayout.Toolbar((int)_tool, new[] { "Paint", "Erase" }, GUILayout.Width(120f));
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Clear Layer", GUILayout.Width(80f)) &&
                EditorUtility.DisplayDialog("Clear Layer", $"{_layer} 레이어의 모든 타일을 지울까요?", "지우기", "취소"))
            {
                Undo.RecordObject(this, "Clear Layer");
                System.Array.Clear(ActiveCells, 0, ActiveCells.Length);
            }
        }

        // 큰 오브젝트가 맨 윗줄/가장자리에서도 잘리지 않도록 그리드 둘레에 여백(칸 단위)을 둔다.
        // 여백은 쓰인 가장 큰 이미지(브러시 포함)에 따라 달라지므로, 바뀌면 그리드가 화면에서 밀리지 않게 스크롤을 보정한다.
        ComputeMargins(out float upCells, out float sideCells);
        float padTopCells = Mathf.Ceil(upCells);
        float padSideCells = Mathf.Ceil(sideCells);
        KeepViewOnMarginChange(padTopCells, padSideCells);

        // 스크롤 뷰가 이벤트를 가져가기 전에 확대/축소와 이동을 먼저 처리한다
        HandleMapNavigation();

        var viewRect = EditorGUILayout.BeginVertical(GUILayout.ExpandHeight(true));
        if (Event.current.type == EventType.Repaint) _mapViewRect = viewRect;
        _mapScroll = EditorGUILayout.BeginScrollView(_mapScroll);

        float padTop = padTopCells * _cellSize;
        float padSide = padSideCells * _cellSize;
        Rect outer = GUILayoutUtility.GetRect(_mapWidth * _cellSize + padSide * 2f, _mapHeight * _cellSize + padTop);
        var grid = new Rect(outer.x + padSide, outer.y + padTop, _mapWidth * _cellSize, _mapHeight * _cellSize);
        if (Event.current.type == EventType.Repaint) _mapOuterOrigin = outer.position;

        EditorGUI.DrawRect(outer, new Color(0.10f, 0.10f, 0.10f, 1f));
        EditorGUI.DrawRect(grid, new Color(0.13f, 0.13f, 0.13f, 1f));

        // 찍힌 타일: Tile 레이어를 먼저(뒤), Object 레이어를 나중에(앞) 그린다
        if (_showTile) DrawLayer(grid, _tileCells);
        if (_showObject) DrawLayer(grid, _objectCells);
        if (_showBox) DrawLayer(grid, _boxCells);
        if (_showPoint) DrawMarkers(grid, _pointCells, PointColor, "P");
        if (_showStart) DrawMarkers(grid, _startCells, StartColor, "S");
        if (_showBlocking) DrawBlocking(grid);

        // 격자선
        var line = new Color(1f, 1f, 1f, 0.12f);
        for (int x = 0; x <= _mapWidth; x++)
            EditorGUI.DrawRect(new Rect(grid.x + x * _cellSize, grid.y, 1f, grid.height), line);
        for (int y = 0; y <= _mapHeight; y++)
            EditorGUI.DrawRect(new Rect(grid.x, grid.y + y * _cellSize, grid.width, 1f), line);

        HandleMapInput(grid);

        EditorGUILayout.EndScrollView();
        EditorGUILayout.EndVertical();
        GUILayout.EndArea();
    }

    float _prevPadTop = -1f;   // 직전 여백(칸 단위). 음수 = 아직 모름
    float _prevPadSide = -1f;

    /// <summary>
    /// 여백이 늘거나 줄면 그리드가 스크롤 내용 안에서 그만큼 밀린다.
    /// 그대로 두면 큰/작은 오브젝트를 고를 때마다 화면이 튀므로, 밀린 만큼 스크롤을 같이 옮겨 그리드를 제자리에 둔다.
    /// </summary>
    void KeepViewOnMarginChange(float padTopCells, float padSideCells)
    {
        if (_prevPadTop >= 0f)
        {
            var delta = new Vector2((padSideCells - _prevPadSide) * _cellSize, (padTopCells - _prevPadTop) * _cellSize);
            if (delta != Vector2.zero)
                _mapScroll = Vector2.Max(_mapScroll + delta, Vector2.zero);
        }
        _prevPadTop = padTopCells;
        _prevPadSide = padSideCells;
    }

    // ── 확대/축소와 이동 ──
    //   Ctrl+휠   : 마우스가 가리키는 칸을 고정한 채 확대/축소
    //   휠 버튼   : 누른 채 끌면 화면(스크롤)이 이동
    //   그냥 휠   : 기존처럼 위아래 스크롤

    void HandleMapNavigation()
    {
        var e = Event.current;

        // 이동 중에는 맵 영역 위에서 손 모양 커서를 보인다
        if (_panning) EditorGUIUtility.AddCursorRect(_mapViewRect, MouseCursor.Pan);

        // 창 밖에서 버튼을 놓아도 이동이 끝나도록 rawType 으로 본다
        if (e.rawType == EventType.MouseUp && e.button == 2)
        {
            _panning = false;
            return;
        }

        if (e.type == EventType.MouseDown && e.button == 2 && _mapViewRect.Contains(e.mousePosition))
        {
            _panning = true;
            e.Use();
            return;
        }

        if (e.type == EventType.MouseDrag && _panning)
        {
            // 손으로 종이를 끄는 느낌: 마우스가 움직인 반대 방향으로 스크롤 위치를 옮긴다
            _mapScroll = new Vector2(Mathf.Max(0f, _mapScroll.x - e.delta.x), Mathf.Max(0f, _mapScroll.y - e.delta.y));
            e.Use();
            Repaint();
            return;
        }

        if (e.type == EventType.ScrollWheel && (e.control || e.command) && _mapViewRect.Contains(e.mousePosition))
        {
            // 휠 한 칸(delta.y = ±3)에 약 10%씩
            float factor = Mathf.Pow(1.1f, -e.delta.y / 3f);
            ZoomAt(e.mousePosition, Mathf.Clamp(_cellSize * factor, MinCellSize, MaxCellSize));
            e.Use();
            Repaint();
        }
    }

    /// <summary>칸 크기를 바꾸되, 마우스 아래에 있던 칸이 화면에서 같은 자리에 남도록 스크롤을 보정한다.</summary>
    void ZoomAt(Vector2 mouse, float newCell)
    {
        float oldCell = _cellSize;
        if (Mathf.Approximately(oldCell, newCell)) return;

        ComputeMargins(out float up, out float side);
        float padTop = Mathf.Ceil(up);
        float padSide = Mathf.Ceil(side);

        // 그리드 시작점(스크롤 내용 좌표)은 둘레 여백(칸 크기에 비례)에 따라 달라진다
        Vector2 OriginAt(float cell) => _mapOuterOrigin + new Vector2(padSide * cell, padTop * cell);

        Vector2 viewMouse = mouse - _mapViewRect.position;            // 스크롤 뷰 안에서의 마우스 위치
        Vector2 cellPos = (viewMouse + _mapScroll - OriginAt(oldCell)) / oldCell; // 마우스가 가리키는 지점(칸 단위)

        _cellSize = newCell;

        Vector2 scroll = OriginAt(newCell) + cellPos * newCell - viewMouse;
        _mapScroll = new Vector2(Mathf.Max(0f, scroll.x), Mathf.Max(0f, scroll.y));
    }

    // ── 막는 칸 표시 ──
    // Object 레이어의 각 이미지가 막는 칸(타일 에디터에서 정한 값)을 빨갛게 칠한다.
    // 타일이 가진 값은 "놓은 칸 기준, y 위쪽이 +" 이고, 맵 에디터의 행은 아래쪽으로 커지므로 y 를 뒤집어 적용한다.

    readonly Dictionary<string, Vector2Int[]> _blockCache = new Dictionary<string, Vector2Int[]>();
    TileRegistry _registryForBlocking;

    void OnBlockChanged()
    {
        _blockCache.Clear();
        Repaint();
    }

    Vector2Int[] BlockOffsets(string path)
    {
        if (_blockCache.TryGetValue(path, out var cached)) return cached;

        if (_registryForBlocking == null)
            _registryForBlocking = AssetDatabase.LoadAssetAtPath<TileRegistry>(TileRegistry.AssetPath);

        var entry = _registryForBlocking != null
            ? _registryForBlocking.FindByGuid(AssetDatabase.AssetPathToGUID(path))
            : null;
        var offsets = TileRegistry.BlockCellsOf(entry); // 등록 전이면 놓은 칸 하나
        _blockCache[path] = offsets;
        return offsets;
    }

    void DrawBlocking(Rect grid)
    {
        var color = new Color(1f, 0.15f, 0.15f, 0.40f);
        for (int y = 0; y < _mapHeight; y++)
            for (int x = 0; x < _mapWidth; x++)
            {
                string path = _objectCells[y * _mapWidth + x];
                if (string.IsNullOrEmpty(path)) continue;

                foreach (var o in BlockOffsets(path))
                {
                    int bx = x + o.x;
                    int by = y - o.y; // 위쪽(+y)은 행 번호가 작은 쪽
                    if (bx < 0 || bx >= _mapWidth || by < 0 || by >= _mapHeight) continue;
                    EditorGUI.DrawRect(new Rect(grid.x + bx * _cellSize, grid.y + by * _cellSize, _cellSize, _cellSize), color);
                }
            }
    }

    static GUIStyle _markStyle;

    /// <summary>표식 레이어: 칠해진 칸을 색으로 칠하고 글자(S/P)를 얹는다.</summary>
    void DrawMarkers(Rect grid, string[] cells, Color color, string letter)
    {
        if (_markStyle == null)
        {
            _markStyle = new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter };
            _markStyle.normal.textColor = Color.white;
        }
        _markStyle.fontSize = Mathf.Max(8, Mathf.RoundToInt(_cellSize * 0.5f));

        var fill = new Color(color.r, color.g, color.b, 0.60f);
        for (int y = 0; y < _mapHeight; y++)
            for (int x = 0; x < _mapWidth; x++)
            {
                if (string.IsNullOrEmpty(cells[y * _mapWidth + x])) continue;
                var r = new Rect(grid.x + x * _cellSize, grid.y + y * _cellSize, _cellSize, _cellSize);
                EditorGUI.DrawRect(r, fill);
                GUI.Label(r, letter, _markStyle);
            }
    }

    void DrawLayer(Rect grid, string[] cells)
    {
        for (int y = 0; y < _mapHeight; y++)
        {
            for (int x = 0; x < _mapWidth; x++)
            {
                string path = cells[y * _mapWidth + x];
                if (string.IsNullOrEmpty(path)) continue;
                var r = new Rect(grid.x + x * _cellSize, grid.y + y * _cellSize, _cellSize, _cellSize);
                DrawInCell(r, path);
            }
        }
    }

    void HandleMapInput(Rect grid)
    {
        var e = Event.current;
        if (!grid.Contains(e.mousePosition)) return;

        int cx = Mathf.Clamp((int)((e.mousePosition.x - grid.x) / _cellSize), 0, _mapWidth - 1);
        int cy = Mathf.Clamp((int)((e.mousePosition.y - grid.y) / _cellSize), 0, _mapHeight - 1);

        // 마우스가 올라간 칸 표시 (찍을 타일의 미리보기)
        var hover = new Rect(grid.x + cx * _cellSize, grid.y + cy * _cellSize, _cellSize, _cellSize);
        if (e.type == EventType.Repaint)
        {
            bool erasing = _tool == Tool.Erase;
            if (!erasing && IsMarkerLayer)
            {
                var c = MarkerColor;
                EditorGUI.DrawRect(hover, new Color(c.r, c.g, c.b, 0.45f)); // 칠할 색 미리보기
            }
            else if (!erasing && !string.IsNullOrEmpty(_brushPath))
            {
                var old = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, 0.55f);
                DrawInCell(hover, _brushPath);
                GUI.color = old;
            }
            EditorGUI.DrawRect(hover, erasing ? new Color(1f, 0.3f, 0.3f, 0.25f) : new Color(1f, 1f, 1f, 0.12f));
        }

        if (e.type == EventType.MouseMove)
        {
            Repaint();
            return;
        }

        if (e.type != EventType.MouseDown && e.type != EventType.MouseDrag) return;
        if (e.button != 0 && e.button != 1) return;

        bool erase = e.button == 1 || _tool == Tool.Erase;
        string brush = BrushValue;
        if (!erase && string.IsNullOrEmpty(brush)) return; // 고른 타일이 없으면 찍지 않는다

        int index = cy * _mapWidth + cx;
        string value = erase ? null : brush;
        var cells = ActiveCells;
        if (cells[index] != value)
        {
            Undo.RecordObject(this, "Map Edit");
            // 시작 위치는 한 칸뿐: 새로 칠하면 이전 칸은 지워서 시작점이 옮겨가게 한다
            if (_layer == Layer.Start && !erase) System.Array.Clear(cells, 0, cells.Length);
            cells[index] = value;
        }

        e.Use();
        Repaint();
    }

    // 맵 크기(W/H)가 바뀌면 기존 타일을 최대한 보존하며 배열을 다시 만든다
    void EnsureCells()
    {
        int oldLen = _cellsW * _cellsH;
        bool upToDate = _cellsW == _mapWidth && _cellsH == _mapHeight &&
                        _tileCells != null && _tileCells.Length == oldLen &&
                        _objectCells != null && _objectCells.Length == oldLen &&
                        _boxCells != null && _boxCells.Length == oldLen &&
                        _startCells != null && _startCells.Length == oldLen &&
                        _pointCells != null && _pointCells.Length == oldLen;
        if (upToDate) return;

        _tileCells = Resize(_tileCells);
        _objectCells = Resize(_objectCells);
        _boxCells = Resize(_boxCells);
        _startCells = Resize(_startCells);
        _pointCells = Resize(_pointCells);
        _cellsW = _mapWidth;
        _cellsH = _mapHeight;
    }

    string[] Resize(string[] src)
    {
        var next = new string[_mapWidth * _mapHeight];
        if (src != null && src.Length == _cellsW * _cellsH)
        {
            int w = Mathf.Min(_cellsW, _mapWidth);
            int h = Mathf.Min(_cellsH, _mapHeight);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                    next[y * _mapWidth + x] = src[y * _cellsW + x];
        }
        return next;
    }

    // ───────────────────────── 저장 / 불러오기 ─────────────────────────

    static string MapPath(string name) => $"{MapDir}/{name}.json";

    void SaveMap()
    {
        string name = (_mapName ?? string.Empty).Trim();
        if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            EditorUtility.DisplayDialog("Save", "맵 이름이 비었거나 파일 이름으로 쓸 수 없는 문자가 있습니다.", "확인");
            return;
        }

        string path = MapPath(name);
        if (File.Exists(path) &&
            !EditorUtility.DisplayDialog("Save", $"'{name}' 맵이 이미 있습니다. 덮어쓸까요?", "덮어쓰기", "취소"))
            return;

        EnsureCells();

        // 레지스트리를 최신으로 맞춘 뒤, 칸의 타일을 레지스트리 ID 로 바꿔 적는다
        var registry = TileRegistrySync.Sync(false);
        if (registry == null)
        {
            EditorUtility.DisplayDialog("Save", "TileRegistry 를 만들지 못했습니다. 콘솔을 확인하세요.", "확인");
            return;
        }

        var data = new MapData
        {
            width = _mapWidth,
            height = _mapHeight,
            tile = Encode(registry, _tileCells),
            obj = Encode(registry, _objectCells),
            box = Encode(registry, _boxCells),
            start = EncodeMarks(_startCells),
            point = EncodeMarks(_pointCells),
        };

        Directory.CreateDirectory(MapDir);
        File.WriteAllText(path, JsonUtility.ToJson(data, true));
        AssetDatabase.ImportAsset(path);
        TileRegistrySync.RegisterData(); // 게임에서 불러올 수 있게 Addressables 에 등록
        _mapName = name;
        Debug.Log($"[MapEditor] 저장: {path}");
    }

    void ShowLoadMenu()
    {
        var menu = new GenericMenu();
        var files = Directory.Exists(MapDir) ? Directory.GetFiles(MapDir, "*.json") : new string[0];
        System.Array.Sort(files, string.CompareOrdinal);

        if (files.Length == 0)
        {
            menu.AddDisabledItem(new GUIContent("저장된 맵이 없습니다"));
        }
        else
        {
            foreach (var f in files)
            {
                string name = Path.GetFileNameWithoutExtension(f);
                menu.AddItem(new GUIContent(name), name == _mapName, () => LoadMap(name));
            }
        }
        menu.ShowAsContext();
    }

    void LoadMap(string name)
    {
        string path = MapPath(name);
        if (!File.Exists(path))
        {
            EditorUtility.DisplayDialog("Load", $"파일이 없습니다.\n{path}", "확인");
            return;
        }

        MapData data;
        try { data = JsonUtility.FromJson<MapData>(File.ReadAllText(path)); }
        catch (System.Exception ex)
        {
            Debug.LogError($"[MapEditor] 맵을 읽지 못했습니다: {path}\n{ex.Message}");
            return;
        }

        if (data == null || !data.IsValid)
        {
            Debug.LogError($"[MapEditor] 맵 형식이 올바르지 않습니다: {path}");
            return;
        }

        var registry = TileRegistrySync.Sync(false);
        if (registry == null)
        {
            EditorUtility.DisplayDialog("Load", "TileRegistry 를 만들지 못했습니다. 콘솔을 확인하세요.", "확인");
            return;
        }

        Undo.RecordObject(this, "Load Map");
        _mapWidth = Mathf.Clamp(data.width, 1, 128);
        _mapHeight = Mathf.Clamp(data.height, 1, 128);
        _cellsW = _mapWidth;
        _cellsH = _mapHeight;

        var missing = new HashSet<int>();
        _tileCells = Decode(registry, data.tile, _mapWidth, _mapHeight, missing);
        _objectCells = Decode(registry, data.obj, _mapWidth, _mapHeight, missing);
        _boxCells = Decode(registry, data.box, _mapWidth, _mapHeight, missing); // 옛 맵(box 없음)은 빈 레이어
        _startCells = DecodeMarks(data.start, _mapWidth, _mapHeight);
        _pointCells = DecodeMarks(data.point, _mapWidth, _mapHeight);
        _mapName = name;
        _mapScroll = Vector2.zero;

        if (missing.Count > 0)
            Debug.LogWarning($"[MapEditor] 레지스트리에서 찾을 수 없는 타일 ID [{string.Join(", ", missing)}]는 빈 칸으로 불러왔습니다: {path}");
        Repaint();
    }

    void NewMap()
    {
        if (!EditorUtility.DisplayDialog("New", "현재 맵을 비우고 새로 시작할까요? (저장하지 않은 내용은 사라집니다)", "새 맵", "취소"))
            return;

        Undo.RecordObject(this, "New Map");
        _tileCells = new string[_mapWidth * _mapHeight];
        _objectCells = new string[_mapWidth * _mapHeight];
        _boxCells = new string[_mapWidth * _mapHeight];
        _startCells = new string[_mapWidth * _mapHeight];
        _pointCells = new string[_mapWidth * _mapHeight];
        _cellsW = _mapWidth;
        _cellsH = _mapHeight;
    }

    // 칸(에셋 경로) → 레지스트리 ID. 빈 칸/등록 안 된 타일은 0.
    static int[] Encode(TileRegistry registry, string[] cells)
    {
        var ids = new int[cells.Length];
        for (int i = 0; i < cells.Length; i++)
            ids[i] = TileRegistrySync.IdOf(registry, cells[i]);
        return ids;
    }

    // 표식 레이어 <-> 0/1 배열
    static int[] EncodeMarks(string[] cells)
    {
        var marks = new int[cells.Length];
        for (int i = 0; i < cells.Length; i++) marks[i] = string.IsNullOrEmpty(cells[i]) ? 0 : 1;
        return marks;
    }

    static string[] DecodeMarks(int[] marks, int width, int height)
    {
        var cells = new string[width * height];
        if (marks == null) return cells;
        for (int i = 0; i < cells.Length && i < marks.Length; i++)
            if (marks[i] != 0) cells[i] = MarkValue;
        return cells;
    }

    // 레지스트리 ID → 칸(에셋 경로). 0 은 빈 칸, 찾을 수 없는 ID 는 빈 칸으로 두고 missing 에 모은다.
    static string[] Decode(TileRegistry registry, int[] ids, int width, int height, HashSet<int> missing)
    {
        var cells = new string[width * height];
        if (ids == null) return cells;

        for (int i = 0; i < cells.Length && i < ids.Length; i++)
        {
            int id = ids[i];
            if (id == 0) continue;

            string p = TileRegistrySync.PathOf(registry, id);
            if (p != null) cells[i] = p;
            else missing.Add(id);
        }
        return cells;
    }

    // ── 스프라이트 ──
    //
    // 게임(SpriteAtlas)과 같은 규칙으로 그린다:
    //   · JSON 의 첫 애니메이션 첫 프레임을 쓴다 (여러 장이면 첫 장만)
    //   · 타일 한 칸 = 40px (SpriteAtlas.PixelsPerUnit)
    //   · 기준점은 프레임 하단 중앙 → 칸의 바닥 중앙에 놓이고, 큰 이미지는 위/옆으로 칸 밖까지 뻗는다
    // JSON 이 없으면 Unity 가 임포트한 스프라이트(맨 윗줄 왼쪽 칸)를 쓴다.

    readonly Dictionary<string, TileFrame> _frameCache = new Dictionary<string, TileFrame>();

    TileFrame GetFrame(string path)
    {
        if (_frameCache.TryGetValue(path, out var cached) && (cached == null || cached.tex != null))
            return cached;

        var info = TileFrame.Load(path);
        _frameCache[path] = info;
        return info;
    }

    /// <summary>팔레트 썸네일: 비율을 유지한 채 주어진 칸 안에 맞춘다 (큰 오브젝트도 전체가 보이게).</summary>
    void DrawFit(Rect target, string path)
    {
        var f = GetFrame(path);
        if (f == null) return;

        float scale = Mathf.Min(target.width / f.pw, target.height / f.ph);
        float w = f.pw * scale;
        float h = f.ph * scale;
        var fitted = new Rect(target.x + (target.width - w) * 0.5f, target.y + (target.height - h) * 0.5f, w, h);
        GUI.DrawTextureWithTexCoords(fitted, f.tex, f.uv, true);
    }

    /// <summary>
    /// 맵 칸에 게임과 같은 크기/위치로 그린다: 타일 한 칸 = 40px 비율로 확대하고
    /// 칸의 바닥 중앙에 하단 중앙을 맞춘다. 칸보다 큰 이미지는 위/옆으로 칸 밖까지 나온다.
    /// </summary>
    void DrawInCell(Rect cell, string path)
    {
        var f = GetFrame(path);
        if (f == null) return;
        GUI.DrawTextureWithTexCoords(f.RectIn(cell), f.tex, f.uv, true);
    }

    // 그리드 둘레 여백의 최소값(칸 단위). 풍차(3 x 4.2칸) 정도의 오브젝트는 맵 가장자리에서도 잘리지 않는다.
    const float MinMarginUpCells = 4f;
    const float MinMarginSideCells = 2f;

    /// <summary>
    /// 칸 밖으로 뻗는 이미지가 잘리지 않도록 그리드 둘레에 둘 여백(칸 단위).
    /// 최소값에, 맵에 실제로 찍힌 가장 큰 이미지가 더 크면 그 크기를 쓴다.
    /// 지금 고른 브러시는 일부러 넣지 않는다: 브러시를 바꿀 때마다 여백이 변해 화면이 밀리는 것을 막기 위해서다.
    /// </summary>
    void ComputeMargins(out float up, out float side)
    {
        up = MinMarginUpCells;
        side = MinMarginSideCells;
        Measure(_tileCells, ref up, ref side);
        Measure(_objectCells, ref up, ref side);
        Measure(_boxCells, ref up, ref side);
    }

    void Measure(string[] cells, ref float up, ref float side)
    {
        if (cells == null) return;
        string last = null; // 같은 타일이 연달아 나오면 다시 계산하지 않는다
        foreach (var p in cells)
        {
            if (string.IsNullOrEmpty(p) || p == last) continue;
            last = p;
            MeasurePath(p, ref up, ref side);
        }
    }

    void MeasurePath(string path, ref float up, ref float side)
    {
        var f = GetFrame(path);
        if (f == null) return;
        up = Mathf.Max(up, f.ph / SpriteAtlas.PixelsPerUnit - 1f);
        side = Mathf.Max(side, (f.pw / SpriteAtlas.PixelsPerUnit - 1f) * 0.5f);
    }

    static void DrawHeader(string title)
    {
        Rect r = GUILayoutUtility.GetRect(0f, 22f, GUILayout.ExpandWidth(true));
        EditorGUI.DrawRect(r, new Color(0f, 0f, 0f, 0.25f));
        GUI.Label(new Rect(r.x + 6f, r.y, r.width - 6f, r.height), title, EditorStyles.boldLabel);
    }
}
