using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 에디터에서 타일 이미지를 게임(SpriteAtlas)과 같은 규칙으로 읽는다.
///   · JSON 의 첫 애니메이션 첫 프레임을 쓴다 (여러 장이면 첫 장만)
///   · 타일 한 칸 = 40px (SpriteAtlas.PixelsPerUnit)
///   · 기준점은 프레임 하단 중앙 → 칸의 바닥 중앙에 놓이고, 큰 이미지는 위/옆으로 칸 밖까지 뻗는다
/// JSON 이 없으면 Unity 가 임포트한 스프라이트(맨 윗줄 왼쪽 칸)를 쓴다.
/// 맵 에디터와 타일 에디터가 같이 쓴다.
/// </summary>
public class TileFrame
{
    public Texture2D tex;
    public Rect uv;       // 텍스처에서 이 프레임이 차지하는 영역 (0~1)
    public float pw, ph;  // 프레임의 픽셀 크기

    /// <summary>프레임이 가로로 차지하는 칸 수, 세로로 차지하는 칸 수 (올림).</summary>
    public int CellsWide => Mathf.Max(1, Mathf.CeilToInt(pw / SpriteAtlas.PixelsPerUnit - 1e-4f));
    public int CellsHigh => Mathf.Max(1, Mathf.CeilToInt(ph / SpriteAtlas.PixelsPerUnit - 1e-4f));

    /// <summary>
    /// 기준 칸(cell)에 게임과 같은 크기로 그릴 영역: 하단 중앙이 칸의 바닥 중앙에 닿는다.
    /// cell.width 가 40px 에 해당하는 화면 크기가 된다.
    /// </summary>
    public Rect RectIn(Rect cell)
    {
        float s = cell.width / SpriteAtlas.PixelsPerUnit;
        float w = pw * s;
        float h = ph * s;
        return new Rect(cell.center.x - w * 0.5f, cell.yMax - h, w, h);
    }

    public static TileFrame Load(string path)
    {
        var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        if (tex == null) return null;

        // 1) 게임과 같은 JSON 프레임
        string jsonPath = Path.ChangeExtension(path, ".json");
        if (File.Exists(jsonPath) &&
            SpriteAtlas.TryGetIdleFrame(File.ReadAllText(jsonPath), out var f, out int sheetH))
        {
            // JSON 의 y 는 위에서 아래, 텍스처 좌표의 y 는 아래에서 위
            float bottom = sheetH - (f.y + f.height);
            return new TileFrame
            {
                tex = tex,
                uv = new Rect(f.x / (float)tex.width, bottom / tex.height, f.width / (float)tex.width, f.height / (float)tex.height),
                pw = f.width,
                ph = f.height,
            };
        }

        // 2) JSON 이 없으면 임포트된 스프라이트 중 첫 장
        var sprite = LoadFirstSprite(path);
        if (sprite != null)
        {
            var r = sprite.rect;
            return new TileFrame
            {
                tex = tex,
                uv = new Rect(r.x / tex.width, r.y / tex.height, r.width / tex.width, r.height / tex.height),
                pw = r.width,
                ph = r.height,
            };
        }

        // 3) 스프라이트가 아니면 이미지 전체
        return new TileFrame { tex = tex, uv = new Rect(0f, 0f, 1f, 1f), pw = tex.width, ph = tex.height };
    }

    /// <summary>한 PNG에 스프라이트가 여러 장(Multiple)이면 맨 윗줄 왼쪽 칸을 첫 장으로 본다.</summary>
    static Sprite LoadFirstSprite(string path)
    {
        Sprite first = null;
        foreach (var obj in AssetDatabase.LoadAllAssetRepresentationsAtPath(path))
        {
            if (!(obj is Sprite s)) continue;
            if (first == null || IsBefore(s.rect, first.rect)) first = s;
        }
        return first;
    }

    // 텍스처 좌표는 아래가 y=0 이라서, y가 클수록 위쪽 줄이다.
    static bool IsBefore(Rect a, Rect b)
    {
        const float rowTolerance = 0.5f;
        if (Mathf.Abs(a.yMax - b.yMax) > rowTolerance) return a.yMax > b.yMax;
        return a.x < b.x;
    }
}
