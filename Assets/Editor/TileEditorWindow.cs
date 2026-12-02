using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 타일 하나를 편집하는 창. 맵 에디터의 타일 목록에서 이미지를 우클릭하면 열린다.
///
/// 지금은 "이 이미지가 막는 칸"을 정한다 (Object 레이어에 놓였을 때 플레이어/상자가 못 지나가는 칸).
///   · 노란 테두리 칸 = 이미지를 놓는 기준 칸 (이미지 하단 중앙이 닿는 칸)
///   · 빨간 칸 = 막는 칸. 칸을 클릭하면 켜고 끄고, 누른 채 끌면 같은 값으로 칠한다.
///   · 위쪽이 맵의 위쪽(게임 화면과 같은 방향)이다.
///   · 설정하지 않은 타일은 기준 칸 하나만 막는다.
/// 값은 TileRegistry 의 타일 항목에 저장되어 모든 맵과 게임에 똑같이 적용된다.
/// </summary>
public class TileEditorWindow : EditorWindow
{
    [SerializeField] string _assetPath;
    [SerializeField] float _cellPx = 56f;

    TileRegistry _registry;
    TileRegistry.Entry _entry;
    TileFrame _frame;
    readonly HashSet<Vector2Int> _blocked = new HashSet<Vector2Int>();
    Vector2 _scroll;
    int _drag; // 0 = 안 누름, 1 = 막기로 칠하는 중, 2 = 풀기로 칠하는 중

    public static void Open(string assetPath)
    {
        var w = GetWindow<TileEditorWindow>("Tile Editor");
        w.minSize = new Vector2(360f, 440f);
        w.Load(assetPath);
        w.Show();
        w.Focus();
    }

    void OnEnable()
    {
        Undo.undoRedoPerformed += OnUndoRedo;
        if (!string.IsNullOrEmpty(_assetPath)) Load(_assetPath);
    }

    void OnDisable()
    {
        Undo.undoRedoPerformed -= OnUndoRedo;
        AssetDatabase.SaveAssets();
    }

    void OnUndoRedo()
    {
        if (!string.IsNullOrEmpty(_assetPath)) Load(_assetPath);
        TileRegistrySync.NotifyBlockChanged();
    }

    // ───────────────────────── 데이터 ─────────────────────────

    void Load(string assetPath)
    {
        _assetPath = assetPath;
        _frame = TileFrame.Load(assetPath);
        _entry = null;
        _blocked.Clear();

        string guid = AssetDatabase.AssetPathToGUID(assetPath);
        _registry = AssetDatabase.LoadAssetAtPath<TileRegistry>(TileRegistry.AssetPath);
        _entry = _registry != null ? _registry.FindByGuid(guid) : null;
        if (_entry == null)
        {
            // 새 타일이라 아직 등록 전일 수 있다 → 동기화 후 다시 찾는다
            _registry = TileRegistrySync.Sync(false);
            _entry = _registry != null ? _registry.FindByGuid(guid) : null;
        }

        if (_entry != null)
            foreach (var c in TileRegistry.BlockCellsOf(_entry)) _blocked.Add(c);

        titleContent = new GUIContent("Tile: " + Path.GetFileNameWithoutExtension(assetPath));
        Repaint();
    }

    void Commit()
    {
        Undo.RecordObject(_registry, "Edit Tile Blocking");
        _registry.SetBlockCells(_entry, _blocked);
        EditorUtility.SetDirty(_registry);
        TileRegistrySync.NotifyBlockChanged();
        Repaint();
    }

    // ───────────────────────── GUI ─────────────────────────

    void OnGUI()
    {
        if (string.IsNullOrEmpty(_assetPath))
        {
            EditorGUILayout.HelpBox("맵 에디터의 타일 목록에서 이미지를 우클릭하세요.", MessageType.Info);
            return;
        }
        if (_frame == null || _entry == null || _registry == null)
        {
            EditorGUILayout.HelpBox(
                $"이 타일을 편집할 수 없습니다.\n{_assetPath}\n(이미지를 못 읽었거나 TileRegistry 에 없습니다. Tools ▸ Sokoban ▸ Sync Tile Registry 를 실행해 보세요.)",
                MessageType.Warning);
            return;
        }

        DrawInfo();
        DrawToolbar();
        DrawGrid();
    }

    void DrawInfo()
    {
        GUILayout.Space(4f);
        GUILayout.Label(Path.GetFileNameWithoutExtension(_assetPath), EditorStyles.boldLabel);
        EditorGUILayout.LabelField("ID / Address", $"{_entry.id}   {_entry.address}", EditorStyles.miniLabel);
        EditorGUILayout.LabelField("Image", $"{_frame.pw}x{_frame.ph}px  ({_frame.CellsWide} x {_frame.CellsHigh} 칸)", EditorStyles.miniLabel);

        string state = _entry.blockEdited
            ? $"막는 칸 {_blocked.Count}개 (직접 지정)"
            : "설정 전 — 놓은 칸 1개만 막음 (기본값)";
        EditorGUILayout.LabelField("Blocking", state, EditorStyles.miniLabel);
    }

    void DrawToolbar()
    {
        using (new EditorGUILayout.HorizontalScope())
        {
            GUILayout.Label("Zoom", GUILayout.Width(36f));
            _cellPx = GUILayout.HorizontalSlider(_cellPx, 24f, 120f);
        }

        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button(new GUIContent("이미지 영역 전체", "이미지가 덮는 모든 칸을 막는다"))) FillImageArea();
            if (GUILayout.Button(new GUIContent("놓은 칸만", "기준 칸 하나만 막는다 (설정 전 기본값으로 되돌림)"))) ResetToDefault();
            if (GUILayout.Button(new GUIContent("막지 않음", "아무 칸도 막지 않는다 (장식)"))) ClearAll();
        }
    }

    void FillImageArea()
    {
        _blocked.Clear();
        int half = Mathf.Max(0, Mathf.CeilToInt(_frame.pw / (SpriteAtlas.PixelsPerUnit * 2f) - 0.5f - 1e-4f));
        for (int y = 0; y < _frame.CellsHigh; y++)
            for (int x = -half; x <= half; x++)
                _blocked.Add(new Vector2Int(x, y));
        Commit();
        AssetDatabase.SaveAssets();
    }

    void ResetToDefault()
    {
        _blocked.Clear();
        _blocked.Add(Vector2Int.zero);
        Undo.RecordObject(_registry, "Edit Tile Blocking");
        _registry.ResetBlockCells(_entry);
        EditorUtility.SetDirty(_registry);
        TileRegistrySync.NotifyBlockChanged();
        AssetDatabase.SaveAssets();
        Repaint();
    }

    void ClearAll()
    {
        _blocked.Clear();
        Commit();
        AssetDatabase.SaveAssets();
    }

    void DrawGrid()
    {
        // 보여줄 칸 범위: 이미지가 덮는 칸 + 한 칸 여유 (이미 설정된 칸이 더 멀면 거기까지)
        int half = Mathf.Max(0, Mathf.CeilToInt(_frame.pw / (SpriteAtlas.PixelsPerUnit * 2f) - 0.5f - 1e-4f)) + 1;
        int xMax = half, yMin = -1, yMax = _frame.CellsHigh;
        foreach (var c in _blocked)
        {
            xMax = Mathf.Max(xMax, Mathf.Abs(c.x));
            yMin = Mathf.Min(yMin, c.y);
            yMax = Mathf.Max(yMax, c.y);
        }
        int xMin = -xMax;
        int cols = xMax - xMin + 1;
        int rows = yMax - yMin + 1;

        GUILayout.Space(4f);
        _scroll = EditorGUILayout.BeginScrollView(_scroll);
        Rect area = GUILayoutUtility.GetRect(cols * _cellPx, rows * _cellPx);
        EditorGUI.DrawRect(area, new Color(0.11f, 0.11f, 0.11f, 1f));

        // 칸 위치: 위쪽이 y 가 큰 쪽
        Rect CellRect(int x, int y) =>
            new Rect(area.x + (x - xMin) * _cellPx, area.y + (yMax - y) * _cellPx, _cellPx, _cellPx);

        // 바탕 체크무늬
        for (int y = yMin; y <= yMax; y++)
            for (int x = xMin; x <= xMax; x++)
                if (((x + y) & 1) == 0)
                    EditorGUI.DrawRect(CellRect(x, y), new Color(1f, 1f, 1f, 0.04f));

        // 이미지: 기준 칸(0,0)의 바닥 중앙에 하단 중앙을 맞춘다 (게임과 같은 위치)
        var anchor = CellRect(0, 0);
        GUI.DrawTextureWithTexCoords(_frame.RectIn(anchor), _frame.tex, _frame.uv, true);

        // 막는 칸
        foreach (var c in _blocked)
        {
            if (c.x < xMin || c.x > xMax || c.y < yMin || c.y > yMax) continue;
            EditorGUI.DrawRect(CellRect(c.x, c.y), new Color(1f, 0.15f, 0.15f, 0.42f));
        }

        // 격자선
        var line = new Color(1f, 1f, 1f, 0.15f);
        for (int x = 0; x <= cols; x++)
            EditorGUI.DrawRect(new Rect(area.x + x * _cellPx, area.y, 1f, area.height), line);
        for (int y = 0; y <= rows; y++)
            EditorGUI.DrawRect(new Rect(area.x, area.y + y * _cellPx, area.width, 1f), line);

        // 기준 칸 표시 (노란 테두리)
        DrawOutline(anchor, new Color(1f, 0.85f, 0.2f, 1f), 2f);

        HandleInput(area, xMin, yMax, cols, rows);

        EditorGUILayout.EndScrollView();
        GUILayout.Label("노란 테두리 = 이미지를 놓는 칸 / 빨간 칸 = 막는 칸. 클릭하거나 끌어서 칠하세요.", EditorStyles.miniLabel);
    }

    void HandleInput(Rect area, int xMin, int yMax, int cols, int rows)
    {
        var e = Event.current;

        if (e.type == EventType.MouseUp && e.button == 0 && _drag != 0)
        {
            _drag = 0;
            AssetDatabase.SaveAssets();
            return;
        }

        if (e.button != 0 || (e.type != EventType.MouseDown && e.type != EventType.MouseDrag)) return;
        if (e.type == EventType.MouseDown && !area.Contains(e.mousePosition)) return;
        if (e.type == EventType.MouseDrag && _drag == 0) return;

        int cx = Mathf.FloorToInt((e.mousePosition.x - area.x) / _cellPx);
        int cy = Mathf.FloorToInt((e.mousePosition.y - area.y) / _cellPx);
        if (cx < 0 || cx >= cols || cy < 0 || cy >= rows) return;

        var cell = new Vector2Int(xMin + cx, yMax - cy);

        if (e.type == EventType.MouseDown)
            _drag = _blocked.Contains(cell) ? 2 : 1; // 처음 누른 칸이 정한 값으로 끝까지 칠한다

        bool changed = _drag == 1 ? _blocked.Add(cell) : _blocked.Remove(cell);
        if (changed) Commit();

        e.Use();
        Repaint();
    }

    static void DrawOutline(Rect r, Color color, float t)
    {
        EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, t), color);
        EditorGUI.DrawRect(new Rect(r.x, r.yMax - t, r.width, t), color);
        EditorGUI.DrawRect(new Rect(r.x, r.y, t, r.height), color);
        EditorGUI.DrawRect(new Rect(r.xMax - t, r.y, t, r.height), color);
    }
}
