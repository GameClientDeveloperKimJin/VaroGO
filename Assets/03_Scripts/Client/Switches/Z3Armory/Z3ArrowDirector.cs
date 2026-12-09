using System.Collections.Generic;
using UnityEngine;
using VaroGO.Shared;

namespace VaroGO.Client
{
    /// <summary>
    /// Stage2 Z3 불화살 지휘 (로드맵 22번, 2026-12-10). 발사대 12개(층마다 6) 중 어느 것이 어디로 언제 쏠지 정한다.
    /// - 정하는 PC는 하나: 오프라인은 이 PC, 온라인은 방장(IZ3ArmoryState.CanDecideShots). 정한 발사(좌우각·위아래각·거리·시작 시각)를 공유 상태에 쓰면
    ///   모든 PC의 ArrowLauncher가 같은 시계로 같은 화살을 그린다. 맞음 판정은 그대로 맞은 사람의 PC.
    /// 발사 종류 (22번 후속, 사용자 결정 2026-12-10)
    /// - 노림: 한 사람에게 한 번에 1발. 그 화살이 그 사람 자리를 지나고 restSeconds(1.5초) 뒤에 다음 발사를 정한다.
    ///   같은 층, 조준 범위(벽 정면 기준 좌우·위아래) 안, 가리는 것 없는 쉬는 발사대 중 가장 가까운 것이 쏜다.
    /// - 빗나감: 받침대 위(nearMissAreas) 사람은 노리는 듯 쏘되 머리 옆 nearMissOffset(2m)로 지나가게. 안전 구역이라 맞지도 않는다.
    /// - 분위기: 사람이 있는 층에서 늘 2~3발이 날도록, 사람 몸에서 ambientClearance(2.5m) 넘게 떨어진 길로 멀리 쏜다 (진짜 화살).
    /// - safeAreas(받침대 위, 입구 부활 칸) 안에서는 맞지 않는다(IsSafe → ArrowLauncher). 입구 칸은 노리지도 않는다. 기절한 사람도 노리지 않는다.
    /// - 방패가 꽂혀 발사대가 멈추면(stopState) 더 정하지 않는다.
    /// </summary>
    public class Z3ArrowDirector : MonoBehaviour
    {
        [Tooltip("발사대 (번호 = 배열 순서, 각 발사대의 launcherIndex와 같아야 함)")]
        [SerializeField] ArrowLauncher[] launchers;
        [Tooltip("발사대마다 층 (0 = 1층, 1 = 2층). launchers와 같은 길이")]
        [SerializeField] int[] floors;
        [Tooltip("층마다 노리는 구역 (0 = 1층, 1 = 2층). 이 안에 있는 사람만 그 층 발사대가 노린다")]
        [SerializeField] Bounds[] floorAreas;
        [Tooltip("층마다 바닥 윗면 높이 (분위기 화살 겨냥 높이 기준)")]
        [SerializeField] float[] floorTops = { 6f, 13.2f };
        [Tooltip("맞지 않는 곳 (받침대 위, 입구 부활 칸). 여기 사람은 빗나감 구역이 아니면 노리지도 않는다")]
        [SerializeField] Bounds[] safeAreas;
        [Tooltip("빗나감 구역 (받침대 위): 여기 사람은 노리는 듯 쏘되 머리 옆으로 지나가게")]
        [SerializeField] Bounds[] nearMissAreas;
        [Tooltip("공유 상태가 붙은 오브젝트 (Z3_ShieldArrows)")]
        [SerializeField] GameObject stateObject;

        [Header("노림")]
        [Tooltip("한 사람을 노린 화살이 지나간 뒤 다음 화살 예고까지 쉬는 시간 (초)")]
        [SerializeField] float restSeconds = 1.5f;
        [Tooltip("발사대 정면 기준 좌우로 노릴 수 있는 각 (도)")]
        [SerializeField] float maxYaw = 80f;
        [Tooltip("발사대 정면 기준 위아래로 노릴 수 있는 각 (도)")]
        [SerializeField] float maxPitch = 40f;
        [Tooltip("노리는 높이 = 발 + 이 값 (서 있을 때 가슴, m)")]
        [SerializeField] float aimHeight = 1.1f;
        [Tooltip("엎드렸을 때 노리는 높이 (m)")]
        [SerializeField] float proneAimHeight = 0.4f;
        [Tooltip("발사대가 화살을 끝까지 날린 뒤 다시 쏠 수 있을 때까지 (초)")]
        [SerializeField] float launcherCooldown = 0.2f;
        [Tooltip("화살이 날아가는 최대 거리 (m)")]
        [SerializeField] float maxRange = 60f;

        [Header("빗나감 (받침대 위)")]
        [Tooltip("머리 옆으로 떨어져 지나가는 거리 (m)")]
        [SerializeField] float nearMissOffset = 2f;
        [Tooltip("머리(발 + 1.7m)보다 이만큼 위로 (m)")]
        [SerializeField] float nearMissUp = 0.3f;

        [Header("분위기 화살")]
        [Tooltip("사람이 있는 층에서 동시에 날고 있는 분위기 화살 수 (최소~최대, 그때그때 무작위)")]
        [SerializeField] int ambientMin = 2;
        [SerializeField] int ambientMax = 3;
        [Tooltip("분위기 화살끼리 최소 간격 (초, 한꺼번에 몰려 나가지 않게)")]
        [SerializeField] float ambientGap = 0.5f;
        [Tooltip("분위기 화살 길이 사람 몸에서 떨어져야 하는 거리 (m)")]
        [SerializeField] float ambientClearance = 2.5f;
        [Tooltip("분위기 화살 겨냥점이 발사대에서 떨어진 최소 거리 (m, 멀리서 날아오게)")]
        [SerializeField] float ambientMinDistance = 12f;
        [Tooltip("분위기 화살 겨냥 높이 = 그 층 바닥 + 이 값 (m)")]
        [SerializeField] float ambientHeight = 1.2f;

        IZ3ArmoryState state;
        readonly Dictionary<PlayerController, double> targetFreeAt = new Dictionary<PlayerController, double>();
        double[] launcherFreeAt;
        readonly List<double>[] ambientEnds = { new List<double>(), new List<double>() };
        readonly double[] ambientLastAt = { double.MinValue, double.MinValue };
        readonly int[] ambientWant = { -1, -1 };
        readonly RaycastHit[] hits = new RaycastHit[16];
        readonly List<int> candidates = new List<int>();

        public float RestSeconds => restSeconds;
        public int Count => launchers != null ? launchers.Length : 0;
        public ArrowLauncher Launcher(int i) => launchers != null && i >= 0 && i < launchers.Length ? launchers[i] : null;

        IZ3ArmoryState State
        {
            get
            {
                if (state == null) state = SwitchStates.Pick<IZ3ArmoryState, LocalZ3ArmoryState>(stateObject != null ? stateObject : gameObject, null, this);
                return state;
            }
        }

        /// <summary>발사대 번호의 마지막 발사 (ArrowLauncher가 읽음)</summary>
        public bool Shot(int launcher, out Vector4 shot)
        {
            shot = default;
            var s = State;
            return s != null && s.Ready && s.Shot(launcher, out shot);
        }

        /// <summary>여기 선 사람은 화살에 맞지 않는다 (받침대 위, 입구 부활 칸)</summary>
        public bool IsSafe(Vector3 feet) => In(safeAreas, feet);

        static bool In(Bounds[] areas, Vector3 p)
        {
            if (areas != null) foreach (var b in areas) if (b.Contains(p)) return true;
            return false;
        }

        void OnDisable()
        {
            targetFreeAt.Clear();
            launcherFreeAt = null;
            foreach (var l in ambientEnds) l.Clear();
        }

        void Update()
        {
            var s = State;
            if (s == null || !s.Ready || !s.CanDecideShots || GameServices.Clock == null || launchers == null || launchers.Length == 0) return;
            if (launchers[0] != null && launchers[0].IsStopped) return;
            if (launcherFreeAt == null || launcherFreeAt.Length != launchers.Length) launcherFreeAt = new double[launchers.Length];
            double now = GameServices.Clock.Now;

            // 1) 사람마다 노림 / 빗나감
            foreach (var p in PlayerController.All)
            {
                if (p == null || p.IsDead || p.IsSeated || p.IsStunned) continue;
                if (targetFreeAt.TryGetValue(p, out var free) && now < free) continue;
                Vector3 feet = p.transform.position;
                int floor = FloorOf(feet);
                if (floor < 0) continue;
                bool nearMiss = In(nearMissAreas, feet);
                if (IsSafe(feet) && !nearMiss) continue; // 입구 부활 칸은 안 노림
                Vector3 body = feet + Vector3.up * (p.IsProne ? proneAimHeight : aimHeight);

                int best = -1; float bestDist = float.MaxValue; Vector3 bestAim = default;
                for (int i = 0; i < launchers.Length; i++)
                {
                    if (!Idle(i, now, floor)) continue;
                    var l = launchers[i];
                    Vector3 o = l.Muzzle;
                    float dist = (body - o).magnitude;
                    if (dist < 0.5f || dist >= bestDist || dist > maxRange) continue;
                    Vector3 aim = body;
                    if (nearMiss)
                    {
                        // 발사대 → 사람 방향에 수직인 수평 쪽으로 머리 옆 2m (좌우는 무작위, 안 되면 반대쪽)
                        var flat = Vector3.ProjectOnPlane(feet - o, Vector3.up);
                        var side = Vector3.Cross(Vector3.up, flat.sqrMagnitude > 0.01f ? flat.normalized : l.transform.forward);
                        if (Random.value < 0.5f) side = -side;
                        Vector3 head = feet + Vector3.up * (1.7f + nearMissUp);
                        aim = head + side * nearMissOffset;
                        if (!Aimable(l, aim)) aim = head - side * nearMissOffset;
                    }
                    if (!Aimable(l, aim)) continue;
                    best = i; bestDist = dist; bestAim = aim;
                }
                if (best < 0) continue;
                Fire(s, best, bestAim, now, nearMiss ? "빗나감" : "노림", p, out float range);
                var bl = launchers[best];
                float speed = Mathf.Max(0.1f, bl.Speed);
                // 그 사람 자리를 지나고 쉼
                targetFreeAt[p] = now + bl.WarnSeconds + Mathf.Min(bestDist + 1f, range) / speed + restSeconds;
            }

            // 2) 분위기 화살: 사람이 있는 층마다 늘 2~3발
            int floorCount = floorAreas != null ? Mathf.Min(floorAreas.Length, ambientEnds.Length) : 0;
            for (int f = 0; f < floorCount; f++)
            {
                var ends = ambientEnds[f];
                ends.RemoveAll(e => e <= now);
                if (!Occupied(f)) continue;
                if (ambientWant[f] < 0) ambientWant[f] = Random.Range(ambientMin, ambientMax + 1);
                if (ends.Count >= ambientWant[f] || now - ambientLastAt[f] < ambientGap) continue;
                if (TryAmbient(s, f, now)) ambientWant[f] = Random.Range(ambientMin, ambientMax + 1);
            }
        }

        bool Idle(int i, double now, int floor)
        {
            var l = launchers[i];
            if (l == null || !l.isActiveAndEnabled || now < launcherFreeAt[i]) return false;
            return floors != null && i < floors.Length && floors[i] == floor;
        }

        // 조준 범위 안이고 가리는 것이 없으면 true
        bool Aimable(ArrowLauncher l, Vector3 aim)
        {
            Vector3 to = aim - l.Muzzle;
            float dist = to.magnitude;
            if (dist < 0.5f || !Angles(l.transform, to, out _, out _)) return false;
            return !Blocked(l.Muzzle, to / dist, dist, l.transform);
        }

        void Fire(IZ3ArmoryState s, int i, Vector3 aim, double now, string kind, PlayerController target, out float range)
        {
            var l = launchers[i];
            Vector3 to = aim - l.Muzzle;
            Angles(l.transform, to, out float yaw, out float pitch);
            Vector3 dir = l.AimDirection(yaw, pitch);
            range = RangeTo(l.Muzzle, dir, l.transform);
            float speed = Mathf.Max(0.1f, l.Speed);
            s.PublishShot(i, new Vector4(yaw, pitch, range, (float)now));
            launcherFreeAt[i] = now + l.WarnSeconds + range / speed + launcherCooldown;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log($"[Z3] 화살 지휘({kind}): {l.name}({i}) → {(target != null ? target.Role.ToString() : "빈 곳")} 거리={to.magnitude:F1} 좌우={yaw:F0}° 위아래={pitch:F0}° 날림={range:F1}m 시각={now:F2}");
#endif
        }

        // 분위기 화살 한 발: 쉬는 발사대 중 무작위, 겨냥점은 그 층 무작위 점 (사람 몸에서 ambientClearance 넘게 떨어진 길만)
        bool TryAmbient(IZ3ArmoryState s, int floor, double now)
        {
            candidates.Clear();
            for (int i = 0; i < launchers.Length; i++) if (Idle(i, now, floor)) candidates.Add(i);
            if (candidates.Count == 0) return false;
            var area = floorAreas[floor];
            float y = (floorTops != null && floor < floorTops.Length ? floorTops[floor] : area.min.y) + ambientHeight;
            for (int tries = 0; tries < 8; tries++)
            {
                int i = candidates[Random.Range(0, candidates.Count)];
                var l = launchers[i];
                var aim = new Vector3(Random.Range(area.min.x, area.max.x), y, Random.Range(area.min.z, area.max.z));
                if ((aim - l.Muzzle).magnitude < ambientMinDistance || !Aimable(l, aim)) continue;
                Vector3 to = aim - l.Muzzle;
                Angles(l.transform, to, out float yaw, out float pitch);
                Vector3 dir = l.AimDirection(yaw, pitch);
                float range = RangeTo(l.Muzzle, dir, l.transform);
                if (!ClearOfPeople(l.Muzzle, l.Muzzle + dir * range)) continue;
                Fire(s, i, aim, now, "분위기", null, out range);
                ambientEnds[floor].Add(now + l.WarnSeconds + range / Mathf.Max(0.1f, l.Speed));
                ambientLastAt[floor] = now;
                return true;
            }
            return false;
        }

        // 화살 길이 살아 있는 모든 사람의 몸(발~머리 선)에서 ambientClearance 넘게 떨어졌나
        bool ClearOfPeople(Vector3 a, Vector3 b)
        {
            foreach (var p in PlayerController.All)
            {
                if (p == null || p.IsDead) continue;
                Vector3 f = p.transform.position;
                if (ArrowLauncher.SegmentDistance(a, b, f, f + Vector3.up * 1.8f) <= ambientClearance) return false;
            }
            return true;
        }

        bool Occupied(int floor)
        {
            foreach (var p in PlayerController.All)
                if (p != null && !p.IsDead && FloorOf(p.transform.position) == floor) return true;
            return false;
        }

        // 층 구역 번호, 밖이면 -1
        int FloorOf(Vector3 feet)
        {
            if (floorAreas == null) return -1;
            for (int i = 0; i < floorAreas.Length; i++) if (floorAreas[i].Contains(feet)) return i;
            return -1;
        }

        // 발사대 앞 기준 좌우·위아래각. 범위를 넘으면 false
        bool Angles(Transform l, Vector3 to, out float yaw, out float pitch)
        {
            Vector3 local = Quaternion.Inverse(l.rotation) * to;
            yaw = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
            pitch = Mathf.Atan2(local.y, new Vector2(local.x, local.z).magnitude) * Mathf.Rad2Deg;
            return Mathf.Abs(yaw) <= maxYaw && Mathf.Abs(pitch) <= maxPitch;
        }

        // 캐릭터·들고 있는 물건·발사대 자신을 뺀 단단한 것 (벽·칸막이·놓인 상자)에 가리면 true
        bool Blocked(Vector3 o, Vector3 dir, float dist, Transform self)
        {
            int n = Physics.RaycastNonAlloc(o, dir, hits, dist - 0.3f, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
                if (Solid(hits[i].collider, self)) return true;
            return false;
        }

        // 그 방향으로 벽까지 거리 (화살이 날아가는 거리)
        float RangeTo(Vector3 o, Vector3 dir, Transform self)
        {
            int n = Physics.RaycastNonAlloc(o, dir, hits, maxRange, ~0, QueryTriggerInteraction.Ignore);
            float best = maxRange;
            for (int i = 0; i < n; i++)
                if (hits[i].distance < best && Solid(hits[i].collider, self) && hits[i].collider.GetComponentInParent<CarryItem>() == null) best = hits[i].distance;
            return Mathf.Max(1f, best);
        }

        static bool Solid(Collider c, Transform self)
        {
            if (c == null || c is CharacterController || c.transform.IsChildOf(self)) return false;
            var item = c.GetComponentInParent<CarryItem>();
            if (item != null && (item is CarryShield || item.Holder != PlayerRole.None)) return false; // 방패(막는 건 화살이 한다)·들린 물건은 안 가림
            return true;
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.6f, 0.1f, 0.6f);
            if (floorAreas != null) foreach (var b in floorAreas) Gizmos.DrawWireCube(b.center, b.size);
            Gizmos.color = new Color(0.2f, 1f, 0.3f, 0.6f);
            if (safeAreas != null) foreach (var b in safeAreas) Gizmos.DrawWireCube(b.center, b.size);
            Gizmos.color = new Color(0.3f, 0.6f, 1f, 0.6f);
            if (nearMissAreas != null) foreach (var b in nearMissAreas) Gizmos.DrawWireCube(b.center, b.size);
        }
    }
}
