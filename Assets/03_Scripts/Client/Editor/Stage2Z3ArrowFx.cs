#if UNITY_EDITOR
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace VaroGO.Client.EditorTools
{
    /// <summary>
    /// Z3 불화살 효과 (2026-12-09 퀄리티 개선) + 방패 크기 다시 맞추기.
    /// 재질은 프로젝트에 있는 것만 쓴다: Z6 용암탄 불(가산, 안개 없음) · 연기 퍼프.
    /// - 화살: 촉 뒤 불꽃 덩어리 + 흩날리는 불꽃 + 불씨 + 옅은 연기(모두 월드 공간이라 지나간 자리에 남음) + 빛 꼬리 + 주황 빛
    /// - 예고: 포구로 빨려 드는 불씨 + 커지는 불꽃 (빛 세기는 ArrowLauncher가 0 → 최대로 올림)
    /// - 막힘(방패): 큰 불꽃 터짐 + 불티 + 연기 / 닿음(벽·상자·끝): 작은 터짐
    /// 메뉴로 지금 씬의 발사대 4개와 방패 2개에만 다시 적용할 수 있다 (빌더 전체를 다시 돌리지 않음).
    /// </summary>
    public static partial class Stage2Z3Armory
    {
        const string FireMatPath = "Assets/04_Resources/Map/Stage2/FX/M_Stage2_LavaBall_Fire.mat";
        const string SmokeMatName = "M_VFX_Puff";

        [MenuItem("VaroGO/Stage2/Z3 불화살 효과·방패 크기 다시 적용")]
        static void ApplyLookMenu() => Debug.Log(ApplyLook());

        /// <summary>지금 씬의 Z3 발사대 효과와 방패 크기만 다시 맞춘다</summary>
        public static string ApplyLook()
        {
            var log = new StringBuilder();
            int launchers = 0, shields = 0;
            foreach (var l in Object.FindObjectsByType<ArrowLauncher>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                var so = new SerializedObject(l);
                var arrow = so.FindProperty("arrow").objectReferenceValue as Transform;
                var warnGo = so.FindProperty("warnObject").objectReferenceValue as GameObject;
                if (arrow == null || warnGo == null) { log.Append($"건너뜀(화살·예고 없음): {l.name}\n"); continue; }
                Clear(l.transform, "BlockFx"); Clear(l.transform, "ImpactFx");
                var bfx = Child(l.transform, "BlockFx");
                var ifx = Child(l.transform, "ImpactFx");
                ArrowFx(arrow, warnGo.transform, bfx, ifx);
                so.FindProperty("blockFx").objectReferenceValue = bfx.gameObject;
                so.FindProperty("impactFx").objectReferenceValue = ifx.gameObject;
                so.ApplyModifiedProperties();
                EditorUtility.SetDirty(l);
                launchers++;
            }
            foreach (var s in Object.FindObjectsByType<CarryShield>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (EditorUtility.IsPersistent(s)) continue;
                var box = s.GetComponent<BoxCollider>();
                if (box != null) { Undo.RecordObject(box, "Z3 shield"); box.size = ShieldSize; box.center = Vector3.zero; }
                FitVisual(s.transform, ShieldVisualPath, ShieldSize, Quaternion.Euler(0f, 180f, 0f));
                var so = new SerializedObject(s);
                so.FindProperty("plateSize").vector2Value = new Vector2(1.4f, 2.0f);
                so.ApplyModifiedProperties();
                EditorUtility.SetDirty(s);
                shields++;
            }
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
            return $"[Z3] 효과·방패 다시 적용: 발사대 {launchers}개, 방패 {shields}개\n" + log;
        }

        static void ArrowFx(Transform arrow, Transform warn, Transform blockFx, Transform impactFx)
        {
            var fire = AssetDatabase.LoadAssetAtPath<Material>(FireMatPath);
            if (fire == null) throw new System.Exception("에셋 없음: " + FireMatPath);
            Material smoke = null;
            foreach (var g in AssetDatabase.FindAssets(SmokeMatName + " t:Material"))
            { smoke = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(g)); if (smoke != null) break; }

            // 옛 효과 지우기
            Clear(arrow, "Flame"); Clear(arrow, "Trail"); Clear(arrow, "FireCore"); Clear(arrow, "FireTrail");
            Clear(arrow, "Embers"); Clear(arrow, "Smoke"); Clear(arrow, "ArrowLight");
            Clear(warn, "Charge"); Clear(warn, "ChargeFlame");

            var hot = new Color(1.6f, 1.25f, 0.8f, 1f);       // 가산이라 1 넘게 → 가운데가 하얗게
            var orange = new Color(1f, 0.5f, 0.12f, 0.9f);
            var red = new Color(0.8f, 0.12f, 0.03f, 0f);

            // ---- 화살 (촉이 +z, 기름천 자리 z +0.22) ----
            var core = Ps(arrow, "FireCore", new Vector3(0f, 0f, 0.22f), fire, true, ParticleSystemSimulationSpace.World, 40);
            Main(core, 0.12f, 0.22f, 0.35f, 0.55f, 0f, 0f);
            Rate(core, 70f);
            Sphere(core, 0.06f);
            Fade(core, hot, orange, red);
            Shrink(core, 1f, 0.3f);

            var flick = Ps(arrow, "FireTrail", new Vector3(0f, 0f, 0.1f), fire, true, ParticleSystemSimulationSpace.World, 30);
            Main(flick, 0.2f, 0.35f, 0.18f, 0.32f, 0.2f, 0.6f);
            Rate(flick, 45f);
            Sphere(flick, 0.1f);
            Fade(flick, orange, new Color(1f, 0.3f, 0.06f, 0.7f), red);
            Shrink(flick, 1f, 0.2f);

            var embers = Ps(arrow, "Embers", new Vector3(0f, 0f, 0.15f), fire, true, ParticleSystemSimulationSpace.World, 25, ParticleSystemRenderMode.Stretch);
            Main(embers, 0.4f, 0.8f, 0.04f, 0.08f, 0.5f, 2f, -0.25f);
            Rate(embers, 28f);
            Sphere(embers, 0.12f);
            Fade(embers, hot, orange, red);

            if (smoke != null)
            {
                var sm = Ps(arrow, "Smoke", new Vector3(0f, 0f, 0f), smoke, true, ParticleSystemSimulationSpace.World, 12);
                Main(sm, 0.6f, 1.0f, 0.3f, 0.5f, 0.1f, 0.3f, -0.05f);
                Rate(sm, 10f);
                Sphere(sm, 0.1f);
                Fade(sm, new Color(0.25f, 0.2f, 0.17f, 0f), new Color(0.2f, 0.17f, 0.15f, 0.3f), new Color(0.15f, 0.13f, 0.12f, 0f));
                Shrink(sm, 0.6f, 1.6f);
            }

            var trailGo = new GameObject("Trail");
            Undo.RegisterCreatedObjectUndo(trailGo, "Z3 arrow fx");
            trailGo.transform.SetParent(arrow, false);
            trailGo.transform.localPosition = new Vector3(0f, 0f, 0.2f);
            var tr = trailGo.AddComponent<TrailRenderer>();
            tr.time = 0.25f; tr.startWidth = 0.3f; tr.endWidth = 0f; tr.minVertexDistance = 0.1f;
            tr.sharedMaterial = fire; tr.emitting = false;
            tr.shadowCastingMode = ShadowCastingMode.Off; tr.receiveShadows = false;
            var tg = new Gradient();
            tg.SetKeys(new[] { new GradientColorKey(new Color(1f, 0.8f, 0.4f), 0f), new GradientColorKey(new Color(1f, 0.35f, 0.08f), 0.4f), new GradientColorKey(new Color(0.6f, 0.08f, 0.02f), 1f) },
                       new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0.5f, 0.5f), new GradientAlphaKey(0f, 1f) });
            tr.colorGradient = tg;

            var lightGo = new GameObject("ArrowLight");
            Undo.RegisterCreatedObjectUndo(lightGo, "Z3 arrow fx");
            lightGo.transform.SetParent(arrow, false);
            lightGo.transform.localPosition = new Vector3(0f, 0f, 0.2f);
            var li = lightGo.AddComponent<Light>();
            li.type = LightType.Point; li.color = new Color(1f, 0.5f, 0.15f); li.range = 4f; li.intensity = 2.5f; li.shadows = LightShadows.None;

            // ---- 예고: 포구(로컬 원점 앞)로 불씨가 모이고 불꽃이 커진다 ----
            var charge = Ps(warn, "Charge", new Vector3(0f, 0f, 0.3f), fire, true, ParticleSystemSimulationSpace.Local, 30, ParticleSystemRenderMode.Stretch);
            Main(charge, 0.4f, 0.5f, 0.05f, 0.09f, -2.2f, -1.6f);
            Rate(charge, 40f);
            Sphere(charge, 0.9f, true);
            Fade(charge, new Color(1f, 0.5f, 0.12f, 0f), orange, hot);
            var cflame = Ps(warn, "ChargeFlame", new Vector3(0f, 0f, 0.25f), fire, true, ParticleSystemSimulationSpace.Local, 20);
            Main(cflame, 0.2f, 0.3f, 0.25f, 0.4f, 0f, 0.2f);
            Rate(cflame, 30f);
            Sphere(cflame, 0.05f);
            Fade(cflame, hot, orange, red);
            var sz = cflame.sizeOverLifetime; sz.enabled = true; sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.4f), new Keyframe(1f, 1.3f)));

            // ---- 막힘(방패)·닿음 ----
            Burst(blockFx, fire, smoke, 1f, hot, orange, red);
            Burst(impactFx, fire, smoke, 0.55f, hot, orange, red);
        }

        // 한 번 터지는 연출 (켜질 때마다 처음부터). k = 크기·개수 배율
        static void Burst(Transform root, Material fire, Material smoke, float k, Color hot, Color orange, Color red)
        {
            foreach (var n in new[] { "Spark", "Burst", "Sparks", "Smoke" }) Clear(root, n);
            var b = Ps(root, "Burst", Vector3.zero, fire, false, ParticleSystemSimulationSpace.World, 20);
            Main(b, 0.25f, 0.4f, 0.5f * k, 0.9f * k, 1f * k, 2.5f * k);
            Bursts(b, Mathf.RoundToInt(12 * k));
            Sphere(b, 0.15f);
            Fade(b, hot, orange, red);
            Shrink(b, 1f, 0.4f);
            var s = Ps(root, "Sparks", Vector3.zero, fire, false, ParticleSystemSimulationSpace.World, 40, ParticleSystemRenderMode.Stretch);
            Main(s, 0.3f, 0.6f, 0.05f, 0.1f, 4f * k, 8f * k, 1.5f);
            Bursts(s, Mathf.RoundToInt(30 * k));
            Sphere(s, 0.1f);
            Fade(s, hot, orange, red);
            if (smoke != null)
            {
                var sm = Ps(root, "Smoke", Vector3.zero, smoke, false, ParticleSystemSimulationSpace.World, 8);
                Main(sm, 0.6f, 0.9f, 0.4f * k, 0.7f * k, 0.3f, 0.8f, -0.1f);
                Bursts(sm, Mathf.Max(2, Mathf.RoundToInt(5 * k)));
                Sphere(sm, 0.2f);
                Fade(sm, new Color(0.25f, 0.2f, 0.17f, 0f), new Color(0.2f, 0.17f, 0.15f, 0.35f), new Color(0.15f, 0.13f, 0.12f, 0f));
                Shrink(sm, 0.6f, 1.5f);
            }
        }

        // ---- 입자 도우미 ----
        static ParticleSystem Ps(Transform parent, string name, Vector3 localPos, Material mat, bool loop, ParticleSystemSimulationSpace space, int max,
            ParticleSystemRenderMode mode = ParticleSystemRenderMode.Billboard)
        {
            var go = new GameObject(name);
            Undo.RegisterCreatedObjectUndo(go, "Z3 arrow fx");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var m = ps.main;
            m.loop = loop; m.playOnAwake = true; m.simulationSpace = space; m.maxParticles = max;
            m.scalingMode = ParticleSystemScalingMode.Hierarchy;
            if (!loop) m.duration = 0.2f;
            var em = ps.emission; em.rateOverTime = 0f;
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = mat; r.renderMode = mode;
            if (mode == ParticleSystemRenderMode.Stretch) { r.velocityScale = 0.05f; r.lengthScale = 2f; }
            r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false;
            return ps;
        }

        static void Main(ParticleSystem ps, float lifeMin, float lifeMax, float sizeMin, float sizeMax, float speedMin, float speedMax, float gravity = 0f)
        {
            var m = ps.main;
            m.startLifetime = new ParticleSystem.MinMaxCurve(lifeMin, lifeMax);
            m.startSize = new ParticleSystem.MinMaxCurve(sizeMin, sizeMax);
            m.startSpeed = new ParticleSystem.MinMaxCurve(speedMin, speedMax);
            m.gravityModifier = gravity;
            m.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        }

        static void Rate(ParticleSystem ps, float rate) { var em = ps.emission; em.rateOverTime = rate; }

        static void Bursts(ParticleSystem ps, int count)
        {
            var em = ps.emission; em.rateOverTime = 0f;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)Mathf.Max(1, count)) });
        }

        static void Sphere(ParticleSystem ps, float radius, bool shell = false)
        {
            var sh = ps.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = radius;
            sh.radiusThickness = shell ? 0f : 1f;
        }

        static void Fade(ParticleSystem ps, Color a, Color b, Color c)
        {
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(a, 0f), new GradientColorKey(b, 0.4f), new GradientColorKey(c, 1f) },
                      new[] { new GradientAlphaKey(a.a, 0f), new GradientAlphaKey(b.a, 0.4f), new GradientAlphaKey(c.a, 1f) });
            col.color = g;
            var m = ps.main; m.startColor = Color.white;
        }

        static void Shrink(ParticleSystem ps, float from, float to)
        {
            var sz = ps.sizeOverLifetime; sz.enabled = true;
            sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, from), new Keyframe(1f, to)));
        }
    }
}
#endif
