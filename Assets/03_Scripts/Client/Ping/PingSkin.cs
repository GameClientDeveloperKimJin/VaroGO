using TMPro;
using UnityEngine;

namespace VaroGO.Client
{
    /// <summary>
    /// 핑 화면 그림 묶음 (원형 메뉴·찍힌 핑). PlayerTuning.pingSkin으로 연결한다.
    /// 비어 있으면 PingWheel·PingMarkers가 예전 OnGUI 그레이박스로 그린다.
    /// </summary>
    [CreateAssetMenu(menuName = "VaroGO/Ping Skin", fileName = "PingSkin")]
    public class PingSkin : ScriptableObject
    {
        [Header("원형 메뉴")]
        public Sprite wheelBg;
        [Tooltip("위쪽 반원 강조 (흰색). 아래쪽은 180° 돌려서 쓴다")]
        public Sprite wheelHalf;
        public Sprite iconStep;
        public Sprite iconDanger;
        public Sprite cooldownRing;
        public Sprite cursor;

        [Header("찍힌 핑")]
        public Sprite markerStep;
        public Sprite markerDanger;
        [Tooltip("오른쪽을 가리키는 흰색 화살표 (색을 곱함)")]
        public Sprite edgeArrow;

        [Header("글자")]
        public TMP_FontAsset font;
    }
}
