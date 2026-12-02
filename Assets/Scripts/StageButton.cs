using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 스테이지 선택 화면의 버튼 하나. 어떤 맵을 불러올지(mapName)를 들고 있다.
/// 버튼 순서(왼쪽 → 오른쪽)가 곧 스테이지 순서이므로, 순서를 바꾸려면 하이어라키에서 위치를 옮기면 된다.
/// </summary>
public class StageButton : MonoBehaviour
{
    public string mapName = "Map00";
    public Button button;
    public Text label;
}
