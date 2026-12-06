using UnityEngine;

namespace VaroGO.Client.Loading
{
    // 에디터에서 Addressable 배경(로비 숲 등)을 눈으로 보고 고칠 수 있게 씬에 둔 미리보기 인스턴스용.
    // 태그를 EditorOnly로 두면 빌드에서 빠지고, 에디터 Play 때는 진짜 배경(AddressablePrefabLoader)이 생기므로 여기서 스스로 지운다.
    // 고친 내용은 인스턴스 Overrides → Apply All 로 원본 프리팹에 넣어야 실제 게임에 반영된다.
    public class EditorOnlyPreview : MonoBehaviour
    {
        void Awake()
        {
            if (Application.isPlaying) Destroy(gameObject);
        }
    }
}
