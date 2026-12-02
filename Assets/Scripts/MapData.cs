using System;

/// <summary>
/// 맵 파일(JSON) 한 개의 내용. 맵 에디터가 저장하고 게임이 읽는다.
///   tile / obj : 레이어별 칸 배열. 값은 TileRegistry 의 타일 ID, 0 = 빈 칸.
///                칸 순서는 "위쪽 줄부터, 왼쪽→오른쪽" (index = row * width + col, row 0 이 맨 윗줄).
///   tile = 맨 뒤 레이어, obj = 그 위(앞) 레이어(길을 막는 것), box = 밀 수 있는 상자 레이어.
///   start = 플레이어 시작 위치(한 칸만 1), point = 상자 도착 지점(1인 칸들). 둘 다 타일이 아니라 표식이라
///   값은 0/1 이다. start/point/box 가 없는 옛 맵 파일은 해당 표식이 없는 맵으로 읽힌다.
/// 타일 이미지의 경로/이름은 맵이 들고 있지 않고, ID 로 TileRegistry 를 거쳐 찾는다.
/// </summary>
[Serializable]
public class MapData
{
    public int width;
    public int height;
    public int[] tile;
    public int[] obj;
    public int[] box;
    public int[] start;
    public int[] point;

    /// <summary>레이어 배열 길이가 width*height 와 맞는지 (손상된 파일 방지).</summary>
    public bool IsValid =>
        width > 0 && height > 0 &&
        (tile == null || tile.Length == width * height) &&
        (obj == null || obj.Length == width * height) &&
        (box == null || box.Length == width * height) &&
        (start == null || start.Length == width * height) &&
        (point == null || point.Length == width * height);
}
