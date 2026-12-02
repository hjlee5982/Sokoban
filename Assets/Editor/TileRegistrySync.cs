using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;

/// <summary>
/// "Assets/01. Resources/00. Tiles" 의 PNG 를 스캔해 TileRegistry 에 ID 를 부여/갱신한다.
///
///   새 타일          → 새 ID 부여 (기존 ID 는 건드리지 않음)
///   이름/폴더 변경   → GUID 로 같은 항목을 찾아 address 만 갱신 (ID 유지)
///   파일 삭제        → removed 표시만 한다 (ID 는 영구 예약, 파일이 돌아오면 되살림)
///
/// 타일 파일이 임포트/이동/삭제되면 자동으로 실행되고,
/// 수동 실행은 메뉴 Tools ▸ Sokoban ▸ Sync Tile Registry.
/// </summary>
public static class TileRegistrySync
{
    static bool _queued;

    /// <summary>타일의 막는 칸 설정이 바뀌었을 때 (맵 에디터가 표시를 다시 그리도록).</summary>
    public static event System.Action BlockChanged;
    public static void NotifyBlockChanged() => BlockChanged?.Invoke();

    [InitializeOnLoadMethod]
    static void AutoSync() => Queue();

    [MenuItem("Tools/Sokoban/Sync Tile Registry")]
    static void MenuSync()
    {
        var r = Sync(true);
        if (r != null) Debug.Log($"[TileRegistry] 동기화 완료 (항목 {r.Entries.Count}개)");
    }

    /// <summary>변경이 몰려도 한 번만 돌도록 한 박자 늦춰서 실행한다.</summary>
    static void Queue()
    {
        if (_queued) return;
        _queued = true;
        EditorApplication.delayCall += () =>
        {
            _queued = false;
            Sync(false);
        };
    }

    /// <summary>레지스트리를 불러오거나(없으면 새로 만들고) 최신 상태로 맞춰서 돌려준다.</summary>
    public static TileRegistry Sync(bool log)
    {
        var registry = LoadOrCreate();
        if (registry == null) return null;

        int added = 0, updated = 0, removed = 0, revived = 0;

        var paths = new List<string>();
        if (AssetDatabase.IsValidFolder(TileAddressablesSync.TilesRoot))
        {
            foreach (var g in AssetDatabase.FindAssets("t:Texture2D", new[] { TileAddressablesSync.TilesRoot }))
                paths.Add(AssetDatabase.GUIDToAssetPath(g));
        }
        paths.Sort(string.CompareOrdinal); // 처음 ID 부여 순서를 항상 같게

        var seen = new HashSet<string>();
        foreach (var path in paths)
        {
            string guid = AssetDatabase.AssetPathToGUID(path);
            string address = TileAddressablesSync.ToAddress(path);
            seen.Add(guid);

            var e = registry.FindByGuid(guid);
            if (e == null) { registry.Add(guid, address); added++; continue; }

            if (e.removed) { e.removed = false; revived++; }
            if (e.address != address) { e.address = address; updated++; }
        }

        foreach (var e in registry.Entries)
        {
            if (!e.removed && !seen.Contains(e.guid)) { e.removed = true; removed++; }
        }

        if (added + updated + removed + revived > 0)
        {
            EditorUtility.SetDirty(registry);
            AssetDatabase.SaveAssets();
            if (log || added > 0)
                Debug.Log($"[TileRegistry] 추가 {added} / 주소 갱신 {updated} / 삭제 표시 {removed} / 복구 {revived}");
        }

        RegisterData();
        return registry;
    }

    // ── Addressables 등록 (게임이 런타임에 불러올 수 있게) ──
    //   레지스트리 에셋 → 주소 "TileRegistry"
    //   맵 JSON         → 주소 "Map/{맵 이름}", 라벨 "Map"

    /// <summary>레지스트리와 맵 JSON 들을 Addressables 에 등록/갱신한다. 이미 맞으면 아무것도 하지 않는다.</summary>
    public static void RegisterData()
    {
        var settings = AddressableAssetSettingsDefaultObject.GetSettings(true);
        if (settings == null) return;

        const string mapLabel = "Map";
        bool changed = false;

        changed |= RegisterEntry(settings, TileRegistry.AssetPath, TileResourceManager.RegistryAddress, null);

        if (Directory.Exists(MapEditorWindow.MapDir))
        {
            if (!settings.GetLabels().Contains(mapLabel)) { settings.AddLabel(mapLabel, false); changed = true; }

            foreach (var file in Directory.GetFiles(MapEditorWindow.MapDir, "*.json"))
            {
                string assetPath = MapEditorWindow.MapDir + "/" + Path.GetFileName(file);
                string address = TileResourceManager.MapAddressPrefix + Path.GetFileNameWithoutExtension(file);
                changed |= RegisterEntry(settings, assetPath, address, mapLabel);
            }
        }

        if (changed)
        {
            settings.SetDirty(AddressableAssetSettings.ModificationEvent.BatchModification, null, true);
            AssetDatabase.SaveAssets();
        }
    }

    static bool RegisterEntry(AddressableAssetSettings settings, string assetPath, string address, string label)
    {
        string guid = AssetDatabase.AssetPathToGUID(assetPath);
        if (string.IsNullOrEmpty(guid)) return false; // 에셋이 아직 없음

        bool changed = false;
        var entry = settings.FindAssetEntry(guid);
        if (entry == null)
        {
            entry = settings.CreateOrMoveEntry(guid, settings.DefaultGroup, false, false);
            changed = true;
        }
        if (entry.address != address) { entry.SetAddress(address, false); changed = true; }
        if (label != null && !entry.labels.Contains(label)) { entry.SetLabel(label, true, true, false); changed = true; }
        return changed;
    }

    static TileRegistry LoadOrCreate()
    {
        var registry = AssetDatabase.LoadAssetAtPath<TileRegistry>(TileRegistry.AssetPath);
        if (registry != null) return registry;

        string dir = Path.GetDirectoryName(TileRegistry.AssetPath).Replace('\\', '/');
        if (!AssetDatabase.IsValidFolder(dir))
        {
            Debug.LogWarning($"[TileRegistry] 폴더가 없어 만들지 못했습니다: {dir}");
            return null;
        }

        registry = ScriptableObject.CreateInstance<TileRegistry>();
        AssetDatabase.CreateAsset(registry, TileRegistry.AssetPath);
        return registry;
    }

    // ── 맵 에디터용 변환 ──

    /// <summary>타일 에셋 경로 → 레지스트리 ID. 없으면 0.</summary>
    public static int IdOf(TileRegistry registry, string assetPath)
    {
        if (registry == null || string.IsNullOrEmpty(assetPath)) return 0;
        var e = registry.FindByGuid(AssetDatabase.AssetPathToGUID(assetPath));
        return e != null && !e.removed ? e.id : 0;
    }

    /// <summary>레지스트리 ID → 타일 에셋 경로. 없거나 파일이 사라졌으면 null.</summary>
    public static string PathOf(TileRegistry registry, int id)
    {
        if (registry == null || !registry.TryGet(id, out var e)) return null;
        string p = AssetDatabase.GUIDToAssetPath(e.guid);
        return !string.IsNullOrEmpty(p) && p.StartsWith(TileAddressablesSync.TilesRoot + "/") ? p : null;
    }

    /// <summary>타일 파일이 추가/이동/삭제되면 자동 동기화.</summary>
    class Postprocessor : AssetPostprocessor
    {
        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            if (Touches(imported) || Touches(deleted) || Touches(moved) || Touches(movedFrom))
                Queue();
        }

        static bool Touches(string[] paths)
        {
            foreach (var p in paths)
            {
                bool tilePng = p.StartsWith(TileAddressablesSync.TilesRoot + "/") &&
                               p.EndsWith(".png", System.StringComparison.OrdinalIgnoreCase);
                bool mapJson = p.StartsWith(MapEditorWindow.MapDir + "/") &&
                               p.EndsWith(".json", System.StringComparison.OrdinalIgnoreCase);
                if (tilePng || mapJson) return true;
            }
            return false;
        }
    }
}
