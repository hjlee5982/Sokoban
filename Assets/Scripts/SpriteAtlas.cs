using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;

/// <summary>
/// "boomhill-open-assets/atlas/v1" 스키마의 JSON + PNG 쌍을 Addressables에서 읽어 프레임별 Sprite로 만든다.
/// JSON의 frames(x,y,w,h)로 시트를 자르고, animations로 프레임 순서/시간을 제공한다.
///
/// 주소 규칙(에디터 스크립트 TileAddressablesSync가 자동 등록):
///   "Village/Tile00__Grass00.json", "Village/Tile00__Grass00.png"  / 라벨: "Village"
///
/// 사용 예)
///   await SpriteAtlas.LoadFolderAsync("Village");          // 폴더 전체 미리 로드
///   var grass = SpriteAtlas.Get("Tile00__Grass00");         // 이후엔 동기 조회
///   Sprite s = grass.Idle;
///   // 하나만: var a = await SpriteAtlas.LoadAsync("Village/Tile00__Grass00");
/// </summary>
public class SpriteAtlas
{
    // ── JSON 스키마 (JsonUtility용) ──
    [Serializable] class Vec { public int x; public int y; }
    [Serializable] class FrameData { public int index; public int x; public int y; public int w; public int h; public Vec origin; public Vec center; public string role; }
    [Serializable] class AnimData { public string name; public int[] frames; public int[] frame_ms; public bool loop; }
    [Serializable] class SheetData { public string file; public int w; public int h; }
    [Serializable] class AtlasData { public string name; public SheetData sheet; public FrameData[] frames; public AnimData[] animations; }

    public const float PixelsPerUnit = 40f; // 타일 한 칸(40px) = 월드 1 유닛

    public string Name { get; private set; }
    /// <summary>JSON frames 순서(index)대로의 스프라이트. 크기 0인 프레임은 null.</summary>
    public Sprite[] Frames { get; private set; }

    public class Animation
    {
        public string Name;
        public Sprite[] Sprites;
        public float[] Seconds;
        public bool Loop;
    }
    public Dictionary<string, Animation> Animations { get; } = new Dictionary<string, Animation>();

    /// <summary>첫 번째 애니메이션의 첫 프레임 (정지 상태 모습).</summary>
    public Sprite Idle { get; private set; }

    // ── 캐시 / 핸들 관리 ──
    static readonly Dictionary<string, Task<SpriteAtlas>> loading = new Dictionary<string, Task<SpriteAtlas>>(); // "Village/Tile00__Grass00"
    static readonly Dictionary<string, SpriteAtlas> byShortName = new Dictionary<string, SpriteAtlas>();        // "Tile00__Grass00"
    static readonly List<AsyncOperationHandle> handles = new List<AsyncOperationHandle>();

    /// <summary>
    /// JSON 에서 "정지 상태 모습"(= Idle: 첫 애니메이션의 첫 프레임)이 시트의 어느 영역인지 읽는다.
    /// 게임이 그리는 것과 같은 프레임이라, 에디터가 게임과 똑같은 크기로 미리 그리는 데 쓴다.
    /// frame 은 JSON 좌표(원점이 왼쪽 위, 픽셀 단위)이고 sheetHeight 는 시트 전체 높이.
    /// </summary>
    public static bool TryGetIdleFrame(string json, out RectInt frame, out int sheetHeight)
    {
        frame = default;
        sheetHeight = 0;

        AtlasData data;
        try { data = JsonUtility.FromJson<AtlasData>(json); }
        catch (Exception) { return false; }
        if (data == null || data.frames == null || data.animations == null ||
            data.animations.Length == 0 || data.animations[0].frames == null ||
            data.animations[0].frames.Length == 0 || data.sheet == null)
            return false;

        int index = data.animations[0].frames[0];
        foreach (var f in data.frames)
        {
            if (f.index != index) continue;
            if (f.w <= 0 || f.h <= 0) return false;
            frame = new RectInt(f.x, f.y, f.w, f.h);
            sheetHeight = data.sheet.h;
            return true;
        }
        return false;
    }

    /// <summary>이미 로드된 아틀라스를 짧은 이름("Tile00__Grass00")으로 조회. 없으면 null.</summary>
    public static SpriteAtlas Get(string shortName)
    {
        if (byShortName.TryGetValue(shortName, out var a)) return a;
        Debug.LogWarning($"[SpriteAtlas] '{shortName}'는 아직 로드되지 않았습니다. LoadFolderAsync/LoadAsync를 먼저 기다리세요.");
        return null;
    }

    /// <summary>폴더(= Addressables 라벨) 안의 모든 아틀라스를 로드한다. 예: "Village"</summary>
    public static async Task LoadFolderAsync(string label)
    {
        var locHandle = Addressables.LoadResourceLocationsAsync(label, typeof(TextAsset));
        var locations = await locHandle.Task;
        var names = new List<string>();
        foreach (IResourceLocation loc in locations)
            if (loc.PrimaryKey.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                names.Add(loc.PrimaryKey.Substring(0, loc.PrimaryKey.Length - ".json".Length));
        Addressables.Release(locHandle);

        if (names.Count == 0)
            Debug.LogWarning($"[SpriteAtlas] 라벨 '{label}'에 등록된 JSON이 없습니다. (Tools ▸ Sokoban ▸ Sync Tile Addressables)");

        var tasks = new List<Task<SpriteAtlas>>();
        foreach (var n in names) tasks.Add(LoadAsync(n));
        await Task.WhenAll(tasks);
    }

    /// <param name="path">폴더 포함 이름(확장자 제외). 예: "Village/Tile00__Grass00"</param>
    public static Task<SpriteAtlas> LoadAsync(string path)
    {
        // 같은 에셋을 동시에 여러 번 요청해도 한 번만 로드
        if (!loading.TryGetValue(path, out var task))
        {
            task = LoadInternal(path);
            loading[path] = task;
        }
        return task;
    }

    static async Task<SpriteAtlas> LoadInternal(string path)
    {
        var jsonHandle = Addressables.LoadAssetAsync<TextAsset>(path + ".json");
        var texHandle = Addressables.LoadAssetAsync<Texture2D>(path + ".png");
        handles.Add(jsonHandle);
        handles.Add(texHandle);

        TextAsset json;
        Texture2D tex;
        try
        {
            json = await jsonHandle.Task;
            tex = await texHandle.Task;
        }
        catch (Exception e)
        {
            Debug.LogError($"[SpriteAtlas] '{path}' 로드 실패: {e.Message}");
            return null;
        }

        if (json == null || tex == null)
        {
            Debug.LogError($"[SpriteAtlas] '{path}' 로드 실패: json/png 주소를 찾지 못했습니다.");
            return null;
        }

        var data = JsonUtility.FromJson<AtlasData>(json.text);
        tex.filterMode = FilterMode.Point; // 픽셀아트

        var atlas = new SpriteAtlas { Name = data.name };
        atlas.Frames = new Sprite[data.frames.Length];
        foreach (var f in data.frames)
        {
            if (f.w <= 0 || f.h <= 0) continue; // 빈 프레임
            // JSON의 y는 위에서 아래, Unity 텍스처 rect의 y는 아래에서 위
            var rect = new Rect(f.x, data.sheet.h - (f.y + f.h), f.w, f.h);
            // 피벗: 프레임 하단 중앙 → 셀 바닥 중앙에 놓으면 키 큰 스프라이트가 위로 자란다
            var sprite = Sprite.Create(tex, rect, new Vector2(0.5f, 0f), PixelsPerUnit);
            sprite.name = $"{data.name}#{f.index}";
            atlas.Frames[f.index] = sprite;
        }

        foreach (var a in data.animations)
        {
            var sprites = new Sprite[a.frames.Length];
            var secs = new float[a.frames.Length];
            for (int i = 0; i < a.frames.Length; i++)
            {
                sprites[i] = atlas.Frames[a.frames[i]];
                secs[i] = a.frame_ms[i] / 1000f;
            }
            atlas.Animations[a.name] = new Animation { Name = a.name, Sprites = sprites, Seconds = secs, Loop = a.loop };
        }

        if (data.animations.Length > 0) atlas.Idle = atlas.Animations[data.animations[0].name].Sprites[0];

        // "Village/Tile00__Grass00" → "Tile00__Grass00"
        byShortName[path.Substring(path.LastIndexOf('/') + 1)] = atlas;
        return atlas;
    }

    /// <summary>로드한 모든 에셋을 해제한다 (씬/스테이지 전환 시 호출).</summary>
    public static void ReleaseAll()
    {
        foreach (var h in handles) if (h.IsValid()) Addressables.Release(h);
        handles.Clear();
        loading.Clear();
        byShortName.Clear();
    }
}
