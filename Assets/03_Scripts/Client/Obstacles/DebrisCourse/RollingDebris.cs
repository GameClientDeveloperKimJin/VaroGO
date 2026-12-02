using System.Collections.Generic;
using UnityEngine;

namespace VaroGO.Client
{
    // Stage2 Z7 굴러오는 물건 하나 (바위·항아리·통·석상 조각·부러진 기둥·쇠붙이). DebrisCourse가 켜고 끈다.
    // 판정 주인 PC만 물리로 굴리고(중력·마찰·튀는 물리 재질), 다른 PC는 NetworkTransform 위치를 그대로 그린다.
    // 맞으면 넉백 (사용자 결정 2026-12-02: 시제품대로). 튀는 물건은 엎드린 사람을 넘어간다 (PDF).
    // 출처: 기획자 시제품 Assets/Stage2_Z7/Z7Debris.cs (2026-12-02).
    [RequireComponent(typeof(Rigidbody))]
    public class RollingDebris : MonoBehaviour
    {
        [Tooltip("겉모습 묶음 (레드만/블루만 보이는 물건은 여기에 MagicVisibility)")]
        [SerializeField] GameObject visual;
        [SerializeField] PhysicsMaterial rollingMaterial;
        [SerializeField] PhysicsMaterial bouncyMaterial;
        [Tooltip("이 빠르기(m/s)보다 느리면 맞아도 넉백하지 않는다")]
        [SerializeField] float minHitSpeed = 2f;
        [Tooltip("맞았다고 보는 거리: 물건 표면에서 캐릭터 가슴까지 (m)")]
        [SerializeField] float hitDistance = 0.55f;
        [Tooltip("넉백 수평 빠르기 = 물건 빠르기 × 이 값 (최소·최대로 자름)")]
        [SerializeField] float knockScale = 1.4f;
        [SerializeField] float knockMin = 5f, knockMax = 16f;
        [SerializeField] float knockUp = 4f;
        [Tooltip("튀는 물건이 엎드린 사람 앞 이 거리(m)에서 뛰어오른다 (판정 주인 PC)")]
        [SerializeField] float hopAheadDistance = 3f;
        [SerializeField] float hopUpSpeed = 6f;

        Rigidbody body;
        Collider[] colliders;
        Vector3 home;
        Quaternion homeRot;
        float born, lastHopAt;
        bool active, hop;
        Vector3 lastPos, velocity;
        readonly Dictionary<PlayerController, float> hits = new Dictionary<PlayerController, float>();

        public bool Active => active;

        void Awake()
        {
            body = GetComponent<Rigidbody>();
            colliders = GetComponents<Collider>();
            home = transform.position;
            homeRot = transform.rotation;
            lastPos = transform.position;
        }

        // 모든 PC: 공유 상태대로 보이기·충돌·물리 주인을 맞춘다
        public void ApplyState(bool on, float size, bool hopping, bool authority)
        {
            if (on != active && !on) { hits.Clear(); }
            active = on;
            hop = hopping;
            if (visual && visual.activeSelf != on) visual.SetActive(on);
            foreach (var c in colliders) if (c.enabled != on) c.enabled = on;
            bool kinematic = !authority || !on;
            if (body.isKinematic != kinematic) body.isKinematic = kinematic;
            if (on && Mathf.Abs(transform.localScale.x - size) > 0.001f) transform.localScale = Vector3.one * size;
            if (!on && authority && (transform.position - home).sqrMagnitude > 0.01f) transform.SetPositionAndRotation(home, homeRot);
        }

        // 판정 주인 PC: 경사 위에 가만히 놓는다. 이후 움직임은 중력과 마찰이 만든다 (시제품과 같음)
        public void AuthorityLaunch(Vector3 position, float size, bool hopping)
        {
            born = Time.time;
            hits.Clear();
            transform.localScale = Vector3.one * size;
            body.isKinematic = false;
            body.useGravity = true;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            body.linearDamping = 0.015f;
            body.angularDamping = 0.025f;
            body.maxAngularVelocity = 30f;
            body.mass = 35f * size * size * size;
            foreach (var c in colliders) c.sharedMaterial = hopping ? bouncyMaterial : rollingMaterial;
            if (visual) visual.transform.localRotation = Quaternion.identity;
            body.position = position;
            body.rotation = Quaternion.Euler(0f, 0f, 90f);
            transform.SetPositionAndRotation(position, body.rotation);
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.WakeUp();
            lastPos = position;
        }

        public bool ShouldDespawn(float minZ) =>
            transform.position.z < minZ || transform.position.y < 0f || Mathf.Abs(transform.position.x) > 22f || Time.time - born > 28f;

        void FixedUpdate()
        {
            // 모든 PC에서 같은 방식으로 빠르기를 구한다 (주인이 아니면 Rigidbody 속도가 없다)
            var p = transform.position;
            velocity = (p - lastPos) / Mathf.Max(Time.fixedDeltaTime, 0.0001f);
            lastPos = p;
            if (!active) return;
            if (hop && !body.isKinematic) HopOverProne();
            HitLocalPlayers();
        }

        // 튀는 물건: 앞에 엎드린 사람이 있으면 뛰어올라 넘어간다
        void HopOverProne()
        {
            if (Time.time - lastHopAt < 1f) return;
            var v = body.linearVelocity; var flat = new Vector3(v.x, 0f, v.z);
            if (flat.sqrMagnitude < 1f || Mathf.Abs(v.y) > 1.5f) return;
            foreach (var pl in PlayerController.All)
            {
                if (pl == null || pl.IsDead || !pl.IsProne) continue;
                var to = pl.transform.position - transform.position; to.y = 0f;
                if (to.magnitude < hopAheadDistance + transform.localScale.x && Vector3.Dot(to.normalized, flat.normalized) > 0.6f)
                {
                    body.linearVelocity = new Vector3(v.x, hopUpSpeed, v.z);
                    lastHopAt = Time.time;
                    return;
                }
            }
        }

        // 각 PC가 자기 캐릭터만 판정한다
        void HitLocalPlayers()
        {
            float speed = velocity.magnitude;
            if (speed <= minHitSpeed) return;
            foreach (var pl in PlayerController.All)
            {
                if (pl == null || !pl.IsLocal || pl.IsDead || pl.IsSeated) continue;
                if (hop && pl.IsProne) continue; // 엎드리면 튀는 물건은 넘어간다
                if (hits.TryGetValue(pl, out float t) && Time.time - t < 1f) continue;
                Vector3 chest = pl.transform.position + Vector3.up * 0.9f;
                Vector3 point = colliders.Length > 0 ? colliders[0].ClosestPoint(chest) : transform.position;
                if (Vector3.Distance(chest, point) > hitDistance) continue;
                Vector3 flat = new Vector3(velocity.x, 0f, velocity.z);
                if (Vector3.Dot(flat, chest - transform.position) <= 0f) continue;
                if (pl.Launch(flat.normalized * Mathf.Clamp(speed * knockScale, knockMin, knockMax) + Vector3.up * knockUp))
                {
                    hits[pl] = Time.time;
                    Debug.Log($"[Z7] {name} → {pl.Role} 넉백 (빠르기 {speed:F1})");
                }
            }
        }
    }
}
