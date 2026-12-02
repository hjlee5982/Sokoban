using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

/// <summary>
/// 타일 ID → 스프라이트를 Addressables 로 비동기 로드하고 캐시한다.
///
///   맵 데이터는 타일 ID 만 가지고, 이미지는 여기서 TileRegistry(ID → 주소) 를 거쳐 가져온다.
///
/// 사용 예)
///   var map = await TileResourceManager.LoadMapAsync("Map00");   // "Map/Map00" 주소의 JSON
///   await TileResourceManager.PreloadAsync(map);                 // 맵에 쓰인 타일만 로드
///   Sprite s = TileResourceManager.Get(id);                      // 이후엔 동기 조회 (없으면 null)
///   ...
///   TileResourceManager.ReleaseAll();                            // 씬/스테이지 전환 시
///
/// 에디터 도구(TileRegistrySync)가 TileRegistry 에셋과 맵 JSON 을 Addressables 에 자동 등록한다.
///   레지스트리 주소 : "TileRegistry"      맵 주소 : "Map/{맵 이름}"
/// </summary>
public static class TileResourceManager
{
    public const string RegistryAddress = "TileRegistry";
    public const string MapAddressPrefix = "Map/";

    static TileRegistry registry;
    static Task<TileRegistry> registryTask;
    static AsyncOperationHandle<TileRegistry> registryHandle;
    static readonly Dictionary<int, Sprite> sprites = new Dictionary<int, Sprite>();
    static readonly HashSet<int> warned = new HashSet<int>();

    /// <summary>레지스트리를 한 번만 로드한다. 실패하면 null.</summary>
    public static Task<TileRegistry> LoadRegistryAsync()
    {
        registryTask ??= LoadRegistryInternal();
        return registryTask;
    }

    static async Task<TileRegistry> LoadRegistryInternal()
    {
        try
        {
            registryHandle = Addressables.LoadAssetAsync<TileRegistry>(RegistryAddress);
            registry = await registryHandle.Task;
        }
        catch (Exception e)
        {
            Debug.LogError($"[TileResourceManager] TileRegistry('{RegistryAddress}') 로드 실패: {e.Message}\n" +
                           "에디터에서 Tools ▸ Sokoban ▸ Sync Tile Registry 를 실행해 보세요.");
            if (registryHandle.IsValid()) Addressables.Release(registryHandle);
            registry = null;
            registryTask = null; // 다음에 다시 시도할 수 있게
        }
        return registry;
    }

    /// <summary>맵 JSON 을 읽어 MapData 로 돌려준다. 실패하면 null.</summary>
    public static async Task<MapData> LoadMapAsync(string mapName)
    {
        string address = MapAddressPrefix + mapName;
        AsyncOperationHandle<TextAsset> handle = default;
        try
        {
            handle = Addressables.LoadAssetAsync<TextAsset>(address);
            var text = await handle.Task;
            var map = JsonUtility.FromJson<MapData>(text.text);
            if (map == null || !map.IsValid)
            {
                Debug.LogError($"[TileResourceManager] 맵 형식이 올바르지 않습니다: {address}");
                return null;
            }
            return map;
        }
        catch (Exception e)
        {
            Debug.LogError($"[TileResourceManager] 맵 '{address}' 로드 실패: {e.Message}");
            return null;
        }
        finally
        {
            if (handle.IsValid()) Addressables.Release(handle); // 파싱이 끝났으니 텍스트는 바로 해제
        }
    }

    /// <summary>맵의 두 레이어에 쓰인 타일들을 한꺼번에 로드한다.</summary>
    public static async Task PreloadAsync(MapData map)
    {
        var ids = new HashSet<int>();
        Collect(map.tile, ids);
        Collect(map.obj, ids);
        Collect(map.box, ids);
        await PreloadAsync(ids);
    }

    public static async Task PreloadAsync(IEnumerable<int> ids)
    {
        var reg = await LoadRegistryAsync();
        if (reg == null) return;

        var pending = new List<KeyValuePair<int, Task<SpriteAtlas>>>();
        foreach (int id in ids)
        {
            if (id <= 0 || sprites.ContainsKey(id)) continue;

            if (!reg.TryGetAddress(id, out var address))
            {
                WarnOnce(id, $"레지스트리에 없는(또는 삭제된) 타일 ID {id}: 빈 칸으로 처리합니다.");
                continue;
            }
            pending.Add(new KeyValuePair<int, Task<SpriteAtlas>>(id, SpriteAtlas.LoadAsync(StripExtension(address))));
        }

        foreach (var p in pending)
        {
            var atlas = await p.Value;
            if (atlas != null && atlas.Idle != null) sprites[p.Key] = atlas.Idle;
            else WarnOnce(p.Key, $"타일 ID {p.Key} 이미지를 불러오지 못했습니다.");
        }
    }

    /// <summary>
    /// 이 타일이 Object 레이어에 놓였을 때 막는 칸들. 이미지를 놓은 칸이 (0,0), x는 오른쪽, y는 위쪽이 +.
    /// 레지스트리를 아직 못 불러왔으면 놓은 칸 하나만 막는다.
    /// </summary>
    public static Vector2Int[] GetBlockCells(int id) =>
        registry != null ? registry.GetBlockCells(id) : new[] { Vector2Int.zero };

    /// <summary>로드가 끝난 타일의 스프라이트. 0(빈 칸)이거나 없으면 null.</summary>
    public static Sprite Get(int id) => sprites.TryGetValue(id, out var s) ? s : null;

    public static void ReleaseAll()
    {
        sprites.Clear();
        warned.Clear();
        if (registryHandle.IsValid()) Addressables.Release(registryHandle);
        registry = null;
        registryTask = null;
        // 스프라이트가 속한 아틀라스는 SpriteAtlas.ReleaseAll() 에서 해제된다.
    }

    // 레지스트리 주소는 "Village/Tile00__Grass00.png" → SpriteAtlas 는 확장자 없는 이름을 받는다
    static string StripExtension(string address)
    {
        int dot = address.LastIndexOf('.');
        int slash = address.LastIndexOf('/');
        return dot > slash ? address.Substring(0, dot) : address;
    }

    static void Collect(int[] cells, HashSet<int> ids)
    {
        if (cells == null) return;
        foreach (int id in cells) if (id > 0) ids.Add(id);
    }

    static void WarnOnce(int id, string message)
    {
        if (warned.Add(id)) Debug.LogWarning($"[TileResourceManager] {message}");
    }
}
