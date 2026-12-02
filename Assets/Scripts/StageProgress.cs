using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 스테이지 클리어 기록. 맵 이름("Map00")을 키로 PlayerPrefs 에 저장한다.
///
///   첫 스테이지는 항상 열려 있고, 그 다음부터는 "바로 앞 스테이지를 클리어했을 때"만 열린다.
///   기록 지우기: 에디터 메뉴 Tools ▸ Sokoban ▸ Reset Stage Progress
/// </summary>
public static class StageProgress
{
    const string Key = "Sokoban.ClearedMaps";
    const char Separator = '|';

    public static bool IsCleared(string mapName) => Load().Contains(mapName);

    public static void MarkCleared(string mapName)
    {
        var set = Load();
        if (!set.Add(mapName)) return;
        PlayerPrefs.SetString(Key, string.Join(Separator.ToString(), set));
        PlayerPrefs.Save();
    }

    /// <summary>index 번째(0부터) 스테이지가 열려 있는지. maps 는 스테이지 순서대로의 맵 이름.</summary>
    public static bool IsUnlocked(int index, IReadOnlyList<string> maps) =>
        index <= 0 || IsCleared(maps[index - 1]);

    public static void Reset()
    {
        PlayerPrefs.DeleteKey(Key);
        PlayerPrefs.Save();
    }

    static HashSet<string> Load()
    {
        var set = new HashSet<string>();
        foreach (var name in PlayerPrefs.GetString(Key, string.Empty).Split(Separator))
            if (name.Length > 0) set.Add(name);
        return set;
    }
}
