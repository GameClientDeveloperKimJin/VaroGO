using TMPro;
using UnityEngine;

namespace VaroGO.Client.UI
{
    /// <summary>
    /// "파트너 재접속 대기 중" 화면(PartnerLostOverlay) 그림 묶음 — 로비 세트 (2026-11-30).
    /// PlayerTuning.partnerLostSkin에 넣으면 로컬 플레이어가 처음 생길 때 화면에 입힌다. 비우면 회색 상자.
    /// </summary>
    [CreateAssetMenu(menuName = "VaroGO/UI/Partner Lost Skin", fileName = "PartnerLostSkin")]
    public class PartnerLostSkin : ScriptableObject
    {
        [Header("판")]
        public Sprite panel;
        [Tooltip("판 9-slice 배율 (클수록 테두리가 얇다). 일시정지 판과 같은 2")]
        public float panelPpu = 2f;
        public Sprite titleBar;
        public float titleBarPpu = 2.6f;

        [Header("나가기 버튼")]
        public Sprite button, buttonHover, buttonPressed;
        public float buttonPpu = 2f;

        [Header("글자")]
        public TMP_FontAsset font;
        [Tooltip("제목 (크림 + 갈색 외곽선)")]
        public Material titleMaterial;
        public Color titleColor = new Color32(255, 247, 230, 255);
        [Tooltip("본문·초 (판 위 갈색 글자)")]
        public Color bodyColor = new Color32(94, 56, 26, 255);
        [Tooltip("나가기 버튼 글자")]
        public Material buttonTextMaterial;
        public Color buttonTextColor = new Color32(94, 56, 26, 255);
    }
}
