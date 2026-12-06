using System.Collections;
using System.Collections.Generic;
using Unity.Cinemachine;
using UnityEngine;

namespace VaroGO.Client
{
    /// <summary>
    /// 바다 청상아리(SharkSea) 물 연출 (연출 세션, 2026-12-04). 각 PC 로컬, timeScale 무관.
    /// SharkSea 코드는 건드리지 않고, 상어 몸의 높이를 지켜보다가 수면을 지날 때 물보라를 낸다. 실행 중 SharkSea에 자동으로 붙는다.
    ///  - 헤엄: 등지느러미가 떠오를 때·잠수할 때 작은 물보라, 떠 있는 동안 지느러미 뒤 물살(루프)
    ///  - 겁주기 점프: 수면을 뚫고 나올 때·첨벙 들어갈 때 큰 물보라 + 물 소리 + 약한 카메라 흔들림
    /// 물보라 프리팹은 씬의 SharkAttackFx(SharkAttack 프리팹)에 넣어 둔 것을 같이 쓴다.
    /// </summary>
    [DisallowMultipleComponent]
    public class SharkSeaFx : MonoBehaviour
    {
        // 스테이지 내용은 Addressables로 늦게 생기므로 1초마다 찾아 붙인다
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot() => FxAutoAttach.Register<SharkSea, SharkSeaFx>();

        const float FinMargin = 0.6f;          // 몸 중심이 (수면 - 헤엄 깊이 - 이 값) 위로 오면 지느러미가 물 위
        const float ScareImpulse = 0.15f, ImpulseRange = 18f;
        const float SplashVolume = 0.7f, SmallVolume = 0.35f;

        SharkSea sea;
        float waterY, swimDepth;
        System.Collections.IList sharks, scares;
        System.Reflection.FieldInfo sharkRoot, scareRoot;
        GameObject big, small, wake;
        CinemachineImpulseSource impulse;

        // 상어 몸(Transform)별 지난 상태
        readonly Dictionary<Transform, bool> finUp = new();
        readonly Dictionary<Transform, float> lastY = new();
        readonly Dictionary<Transform, ParticleSystem> wakes = new();

        IEnumerator Start()
        {
            sea = GetComponent<SharkSea>();
            var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var t = typeof(SharkSea);
            waterY = (float)(t.GetField("waterY", bf)?.GetValue(sea) ?? -13f);
            swimDepth = (float)(t.GetField("swimDepth", bf)?.GetValue(sea) ?? 0.55f);
            sharks = t.GetField("sharks", bf)?.GetValue(sea) as System.Collections.IList;
            scares = t.GetField("scares", bf)?.GetValue(sea) as System.Collections.IList;

            impulse = gameObject.AddComponent<CinemachineImpulseSource>();
            var def = impulse.ImpulseDefinition;
            def.ImpulseType = CinemachineImpulseDefinition.ImpulseTypes.Uniform;
            def.ImpulseShape = CinemachineImpulseDefinition.ImpulseShapes.Bump;
            def.ImpulseDuration = 0.25f;

            // 물보라 프리팹은 SharkAttackFx에서 (씬 로드·Addressable 늦게 올 수 있어 잠깐 기다림)
            for (float w = 0f; w < 10f && big == null; w += 0.5f)
            {
                var src = FindAnyObjectByType<SharkAttackFx>(FindObjectsInactive.Include);
                if (src != null) { big = src.SplashBigPrefab; small = src.SplashSmallPrefab; wake = src.WakePrefab; }
                if (big == null) yield return new WaitForSeconds(0.5f);
            }
        }

        void LateUpdate()
        {
            if (sharks != null)
                foreach (var s in sharks) Swimmer(Root(s, ref sharkRoot));
            if (scares != null)
                foreach (var s in scares) Scare(Root(s, ref scareRoot));
        }

        static Transform Root(object o, ref System.Reflection.FieldInfo f)
        {
            if (o == null) return null;
            if (f == null) f = o.GetType().GetField("root");
            return f?.GetValue(o) as Transform;
        }

        // ---------- 헤엄 ----------
        void Swimmer(Transform root)
        {
            if (root == null) return;
            bool active = root.gameObject.activeInHierarchy;
            bool up = active && root.position.y > waterY - swimDepth - FinMargin;
            finUp.TryGetValue(root, out bool was);
            if (up != was)
            {
                if (active) Spawn(small, root.position, SmallVolume, false);
                finUp[root] = up;
            }
            SetWake(root, up);
        }

        void SetWake(Transform root, bool on)
        {
            if (wake == null) return;
            if (!wakes.TryGetValue(root, out var ps) || ps == null)
            {
                if (!on) return;
                var go = Instantiate(wake, root);
                go.transform.localPosition = Vector3.zero;
                ps = go.GetComponent<ParticleSystem>();
                if (ps == null) ps = go.GetComponentInChildren<ParticleSystem>();
                wakes[root] = ps;
                if (ps == null) return;
            }
            // 물살은 수면 높이에서 (몸은 물속)
            var p = root.position; p.y = waterY;
            ps.transform.position = p;
            ps.transform.rotation = Quaternion.identity;
            if (on && !ps.isEmitting) ps.Play(true);
            else if (!on && ps.isEmitting) ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }

        // ---------- 겁주기 점프 ----------
        void Scare(Transform root)
        {
            if (root == null) return;
            if (!root.gameObject.activeInHierarchy) { lastY.Remove(root); return; }
            float y = root.position.y;
            if (lastY.TryGetValue(root, out float prev))
            {
                bool rose = prev < waterY && y >= waterY;
                bool fell = prev >= waterY && y < waterY;
                if (rose || fell) Spawn(big, root.position, SplashVolume, true);
            }
            lastY[root] = y;
        }

        void Spawn(GameObject prefab, Vector3 at, float volume, bool shake)
        {
            var p = new Vector3(at.x, waterY, at.z);
            if (prefab != null)
            {
                var fx = Instantiate(prefab, p, Quaternion.identity);
                Destroy(fx, 3f);
            }
            else FlightFx.Burst(p, new Color(0.8f, 0.9f, 1f), shake ? 3.5f : 1.5f, 0.6f);

            var clip = TempSfx.Thud;
            if (clip != null) AudioSource.PlayClipAtPoint(clip, p, volume);

            if (!shake || impulse == null) return;
            var me = LocalPlayer();
            if (me == null || (me.transform.position - p).sqrMagnitude > ImpulseRange * ImpulseRange) return;
            impulse.GenerateImpulseAt(me.transform.position, Vector3.down * ScareImpulse);
        }

        static PlayerController LocalPlayer()
        {
            var all = PlayerController.All;
            for (int i = 0; i < all.Count; i++) if (all[i].IsLocal) return all[i];
            return null;
        }

        void OnDestroy()
        {
            foreach (var kv in wakes) if (kv.Value != null) Destroy(kv.Value.gameObject);
        }
    }
}
