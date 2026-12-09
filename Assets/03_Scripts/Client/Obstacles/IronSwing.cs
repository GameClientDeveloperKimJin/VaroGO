using UnityEngine;

namespace VaroGO.Client
{
    // Stage2 Z6 용암 위 철 그네. 위 앵커에 매달린 발판이 좌우(x)로 흔들린다. 시간 함수라 두 PC가 같은 자리에 있다 (동기화 없음).
    // 출처: 기획자 시제품 Assets/Stage2_Z6/Z6Swing.cs (2026-12-02)와 같은 계산. 플레이어는 발판에 타고 이동한다(ClockDrivenObstacle).
    public class IronSwing : ClockDrivenObstacle
    {
        [Tooltip("흔들리는 폭 (m). 줄 길이에 대한 비율로 각도를 정한다")]
        [SerializeField] float amplitude = 1.4f;
        [Tooltip("한 번 왕복하는 시간 (초)")]
        [SerializeField] float period = 6f;
        [Tooltip("시작 어긋남 (초)")]
        [SerializeField] float phase;
        [Tooltip("늘어나는 줄 (발판 위 → 앵커)")]
        [SerializeField] Transform[] chains = new Transform[0];
        [Tooltip("줄이 매달린 위쪽 점 (발판 처음 위치 기준, m)")]
        [SerializeField] Vector3[] anchorOffsets = new Vector3[0];
        [Tooltip("줄 굵기")]
        [SerializeField] float chainThickness = 0.09f;
        [Tooltip("줄 겉모습 (사슬 고리 묶음, 줄마다 하나). 넣으면 줄과 같은 자리·방향으로 따라가고 늘리지 않는다. 비우면 줄 막대를 그대로 보인다")]
        [SerializeField] Transform[] chainVisuals = new Transform[0];
        [Tooltip("켜면 위에 선 사람을 싣고 간다. 끄면 좌우로는 싣지 않아, 가만히 서 있으면 발판이 발밑에서 빠져나간다 (위아래는 따라간다)")]
        [SerializeField] bool carryRiders = true;

        public override Vector3 RiderVelocityAt(Vector3 worldPoint)
        {
            Vector3 v = GetVelocityAt(worldPoint);
            return carryRiders ? v : new Vector3(0f, v.y, 0f);
        }

        Vector3 Anchor(int i) => originPos + anchorOffsets[i];
        float SuspensionLength => anchorOffsets != null && anchorOffsets.Length > 0 ? Mathf.Max(1f, anchorOffsets[0].y) : 10f;
        float AngleAt(double time) => Mathf.Asin(Mathf.Clamp(amplitude / SuspensionLength, 0f, 0.8f)) * Mathf.Sin((float)(time + phase) * Mathf.PI * 2f / period);

        public Vector3 PositionAt(double time)
        {
            float angle = AngleAt(time), length = SuspensionLength;
            return originPos + new Vector3(length * Mathf.Sin(angle), length * (1f - Mathf.Cos(angle)), 0f);
        }

        protected override void Evaluate(double t, out Vector3 p, out Quaternion r)
        {
            p = PositionAt(t);
            r = Quaternion.AngleAxis(AngleAt(t) * Mathf.Rad2Deg, Vector3.forward) * originRot;
        }

        void LateUpdate()
        {
            if (chains == null) return;
            for (int i = 0; i < chains.Length; i++)
            {
                if (!chains[i] || anchorOffsets == null || i >= anchorOffsets.Length) continue;
                Vector3 bottom = transform.TransformPoint(new Vector3(0f, 0.5f, 0f));
                var anchor = Anchor(i);
                var delta = anchor - bottom;
                chains[i].position = (bottom + anchor) * 0.5f;
                chains[i].rotation = Quaternion.FromToRotation(Vector3.up, delta);
                chains[i].localScale = new Vector3(chainThickness, delta.magnitude * 0.5f, chainThickness);
                // 사슬 고리 묶음: 진자라 줄 길이가 거의 일정하므로 위치·방향만 맞춘다 (가운데 기준)
                if (chainVisuals != null && i < chainVisuals.Length && chainVisuals[i])
                    chainVisuals[i].SetPositionAndRotation(chains[i].position, chains[i].rotation);
            }
        }
    }
}
