using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 모든 타일 이미지를 한곳에서 관리하는 표. 타일마다 "고정 ID"를 하나씩 가진다.
///
///   - 맵 데이터는 타일의 경로/이름 대신 이 ID만 들고 있는다 (0 = 빈 칸, ID는 1부터).
///   - 한 번 부여한 ID는 바꾸거나 재사용하지 않는다. 타일 파일이 지워져도 항목은 removed 로 남는다.
///   - 파일 이름/폴더가 바뀌어도 GUID로 같은 항목을 이어가고, 주소(address)만 갱신한다.
///   - 게임에서는 ID → address 를 찾아 Addressables 로 비동기 로드한다 (TileResourceManager 에서).
///
/// 에셋 위치: Assets/02. Data/TileRegistry.asset  (에디터 도구가 만들고 자동으로 갱신한다)
/// </summary>
public class TileRegistry : ScriptableObject
{
    public const string AssetPath = "Assets/02. Data/TileRegistry.asset";

    [Serializable]
    public class Entry
    {
        public int id;
        public string address;   // Addressables 주소. 예: "Village/Tile00__Grass00.png"
        public string guid;      // 에디터에서 파일 이름이 바뀌어도 같은 타일로 이어가기 위한 키
        public bool removed;     // 파일이 사라진 타일. ID는 계속 예약된다.

        // ── 막힘(Object 레이어에 놓였을 때 지나갈 수 없는 칸) ──
        // blockEdited == false : 설정 전. 이미지를 놓은 칸 하나(0,0)만 막는다.
        // blockEdited == true  : blockCells 가 전부. 비어 있으면 아무 칸도 막지 않는다(장식).
        public bool blockEdited;
        // 이미지를 놓은 칸(기준 칸 = 이미지 하단 중앙이 닿는 칸)을 (0,0)으로 한 상대 좌표.
        // x는 오른쪽, y는 위쪽이 +  (게임 월드와 같은 방향)
        public Vector2Int[] blockCells;
    }

    static readonly Vector2Int[] DefaultBlock = { Vector2Int.zero };

    /// <summary>타일이 막는 칸들(기준 칸 기준 상대 좌표). 설정 전이면 기준 칸 하나.</summary>
    public static Vector2Int[] BlockCellsOf(Entry e) =>
        e == null || !e.blockEdited ? DefaultBlock : (e.blockCells ?? Array.Empty<Vector2Int>());

    /// <summary>ID 로 막는 칸을 찾는다. 레지스트리에 없는 ID 는 기준 칸 하나를 막는다.</summary>
    public Vector2Int[] GetBlockCells(int id) => TryGet(id, out var e) ? BlockCellsOf(e) : DefaultBlock;

    [SerializeField] List<Entry> entries = new List<Entry>();
    [SerializeField] int nextId = 1;

    Dictionary<int, Entry> _byId;

    public IReadOnlyList<Entry> Entries => entries;

    void OnEnable() => _byId = null;
    void OnValidate() => _byId = null;

    /// <summary>ID로 항목을 찾는다. 없거나 removed 이면 false.</summary>
    public bool TryGet(int id, out Entry entry)
    {
        if (_byId == null)
        {
            _byId = new Dictionary<int, Entry>(entries.Count);
            foreach (var e in entries) _byId[e.id] = e;
        }
        return _byId.TryGetValue(id, out entry) && !entry.removed;
    }

    public bool TryGetAddress(int id, out string address)
    {
        if (TryGet(id, out var e)) { address = e.address; return true; }
        address = null;
        return false;
    }

#if UNITY_EDITOR
    // ── 에디터 전용: 항목 추가/조회 (TileRegistrySync 가 사용) ──

    public Entry FindByGuid(string guid)
    {
        foreach (var e in entries) if (e.guid == guid) return e;
        return null;
    }

    public void SetBlockCells(Entry e, IEnumerable<Vector2Int> cells)
    {
        var list = new List<Vector2Int>(cells);
        list.Sort((a, b) => a.y != b.y ? a.y.CompareTo(b.y) : a.x.CompareTo(b.x)); // 파일이 항상 같은 순서로 저장되게
        e.blockEdited = true;
        e.blockCells = list.ToArray();
    }

    /// <summary>설정 전 상태(기준 칸 하나 막기)로 되돌린다.</summary>
    public void ResetBlockCells(Entry e)
    {
        e.blockEdited = false;
        e.blockCells = null;
    }

    public Entry Add(string guid, string address)
    {
        var e = new Entry { id = nextId++, guid = guid, address = address };
        entries.Add(e);
        _byId = null;
        return e;
    }
#endif
}
