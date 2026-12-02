using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;

/// <summary>
/// "Assets/01. Resources/00. Tiles" 아래의 PNG/JSON을 Addressables에 자동 등록한다.
///
///   파일   : Assets/01. Resources/00. Tiles/00. Village/Tile00__Grass00.png
///   주소   : Village/Tile00__Grass00.png      (폴더/파일명의 "00. " 숫자 접두사는 제거)
///   라벨   : Village                           (폴더 이름 = 라벨 → 폴더 단위 일괄 로드용)
///
/// 새 타일 파일을 폴더에 넣으면 임포트 시 자동 등록된다.
/// 수동 실행: 메뉴 Tools ▸ Sokoban ▸ Sync Tile Addressables
/// </summary>
public static class TileAddressablesSync
{
    public const string TilesRoot = "Assets/01. Resources/00. Tiles";

    static readonly Regex NumberPrefix = new Regex(@"^\d+\.\s*");

    // 에디터를 열거나 스크립트가 다시 컴파일될 때 한 번 맞춘다 (이미 등록된 건 건너뛰므로 부담 없음)
    [InitializeOnLoadMethod]
    static void AutoSync() => EditorApplication.delayCall += SyncAll;

    [MenuItem("Tools/Sokoban/Sync Tile Addressables")]
    public static void SyncAll()
    {
        if (!AssetDatabase.IsValidFolder(TilesRoot))
        {
            Debug.LogWarning($"[TileAddressablesSync] 폴더가 없습니다: {TilesRoot}");
            return;
        }

        var guids = AssetDatabase.FindAssets("", new[] { TilesRoot });
        var paths = new List<string>();
        foreach (var g in guids) paths.Add(AssetDatabase.GUIDToAssetPath(g));
        Register(paths);
    }

    /// <summary>주소 = 루트 기준 상대 경로에서 각 구간의 "00. " 접두사를 뗀 것.</summary>
    public static string ToAddress(string assetPath)
    {
        var rel = assetPath.Substring(TilesRoot.Length).TrimStart('/');
        var parts = rel.Split('/');
        for (int i = 0; i < parts.Length; i++) parts[i] = NumberPrefix.Replace(parts[i], "");
        return string.Join("/", parts);
    }

    static string ToLabel(string assetPath)
    {
        var dir = Path.GetDirectoryName(assetPath).Replace('\\', '/');
        return NumberPrefix.Replace(Path.GetFileName(dir), "");
    }

    static bool IsTileFile(string path)
    {
        if (!path.StartsWith(TilesRoot + "/")) return false;
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext == ".png" || ext == ".json";
    }

    static void Register(IEnumerable<string> paths)
    {
        AddressableAssetSettings settings = null;
        int count = 0;
        foreach (var path in paths)
        {
            if (!IsTileFile(path)) continue;
            // 설정은 실제 등록할 파일이 있을 때만 만든다
            settings ??= AddressableAssetSettingsDefaultObject.GetSettings(true);
            if (settings == null) return;

            var guid = AssetDatabase.AssetPathToGUID(path);
            var entry = settings.FindAssetEntry(guid) ?? settings.CreateOrMoveEntry(guid, settings.DefaultGroup, false, false);
            var address = ToAddress(path);
            var label = ToLabel(path);

            bool changed = false;
            if (entry.address != address) { entry.SetAddress(address, false); changed = true; }
            if (!settings.GetLabels().Contains(label)) settings.AddLabel(label, false);
            if (!entry.labels.Contains(label)) { entry.SetLabel(label, true, true, false); changed = true; }
            if (changed) count++;
        }

        if (settings != null && count > 0)
        {
            settings.SetDirty(AddressableAssetSettings.ModificationEvent.BatchModification, null, true);
            AssetDatabase.SaveAssets();
            Debug.Log($"[TileAddressablesSync] 타일 {count}개를 Addressables에 등록/갱신했습니다.");
        }
    }

    /// <summary>타일 파일이 새로 임포트/이동되면 자동 등록.</summary>
    class Postprocessor : AssetPostprocessor
    {
        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            var targets = new List<string>();
            foreach (var p in imported) if (IsTileFile(p)) targets.Add(p);
            foreach (var p in moved) if (IsTileFile(p)) targets.Add(p);
            if (targets.Count == 0) return;
            // 임포트 도중에 설정 에셋을 만들지 않도록 한 박자 늦춘다
            EditorApplication.delayCall += () => Register(targets);
        }
    }
}
