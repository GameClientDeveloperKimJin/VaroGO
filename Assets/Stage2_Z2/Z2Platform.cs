using UnityEngine;
using VaroGO.Client;
using VaroGO.Shared;

namespace HiddenPath.Stage2Z2
{
    public enum Z2Motion {Vertical,Horizontal,Spawn}
    // Retains the existing player's ClockDrivenObstacle riding/velocity contract.
    public class Z2Platform : ClockDrivenObstacle
    {
        public Z2Sequence sequence;
        public PlayerRole role;
        public int index;
        public Z2Motion motion;
        public Vector3 travel;
        public float moveSeconds=2.5f,pauseSeconds=.8f;
        public BoxCollider surface;
        public BoxCollider[] surfaces;
        public Transform visible;
        public Renderer rim;
        public bool IsActive {get;private set;}
        public double ActivatedAt {get;private set;}
        public bool Consumed {get;private set;}
        public Vector3 Origin => originPos;
        MaterialPropertyBlock block;
        public Vector3 PositionAt(double time){Evaluate(time,out var p,out _);return p;}
        protected override void Evaluate(double t,out Vector3 p,out Quaternion r)
        {
            r=originRot;p=originPos;
            if(!IsActive){if(frozen){p=frozenPos;r=frozenRot;}return;} // 사라지는 중에는 꺼진 자리에 멈춰 녹는다 (2026-12-10)
            if(motion==Z2Motion.Spawn)return;
            double elapsed=System.Math.Max(0,t-ActivatedAt);float leg=moveSeconds+pauseSeconds;
            float cycle=(float)Repeat(elapsed,leg*2);
            float u=cycle<leg?Mathf.SmoothStep(0,1,Mathf.Clamp01(cycle/moveSeconds)):1-Mathf.SmoothStep(0,1,Mathf.Clamp01((cycle-leg)/moveSeconds));
            p+=originRot*travel*u;
        }
        // 2026-12-10 팀 피드백: 파트너 때문에 발판이 생기고 없어질 때 디졸브 (사용자 결정: 0.6초, 충돌체도 효과에 맞춤).
        // - 나타날 때: 0.6초 동안 녹아 나타나고, 절반(0.3초)부터 밟힌다.
        // - 사라질 때: 그 자리에 멈춘 채 0.6초 동안 녹고, 다 녹은 순간 충돌체가 꺼지고 원위치로 돌아간다.
        // - 진행도는 상태가 바뀐 시각(스냅샷의 time, 게임 시계)에서 잰다 → 두 PC가 같은 순간 같은 모습. 늦게 들어온 PC·첫 상태는 효과 없이 바로.
        // - 상태가 그대로인 발판(Refresh가 매번 모두에 부름)은 효과를 다시 내지 않는다.
        // 겉모습: VAROGO/MagicCrystalDissolve 재질(렌더러별 복사본, GPU Resident Drawer라 MaterialPropertyBlock 대신)의 _Dissolve. 그 밖의 렌더러(표시등)는 충돌체와 같이 켜고 끈다.
        public const float FadeSeconds=.6f;
        static readonly int DissolveId=Shader.PropertyToID("_Dissolve");
        bool stateInit,frozen;double fadeStart=double.NegativeInfinity;Vector3 frozenPos;Quaternion frozenRot;
        Material[] fadeMats;Renderer[] plainRenderers;float lastDissolve=-1f;int lastSolid=-1,lastPlain=-1;
        public void SetState(bool active,double time,bool used)
        {
            bool was=IsActive;bool wasUsed=Consumed;
            if(Application.isPlaying&&stateInit)
            {
                if(used&&!wasUsed)GameAudio.PlayAt("sfx_s2_z2_step_ok",transform.position,.9f);
                if(active!=was)GameAudio.PlayAt(active?"sfx_s2_z2_platform_on":"sfx_s2_z2_platform_off",transform.position,.8f);
                if(!active&&moveSound!=null){moveSound.Stop(.1f);moveSound=null;}
            }
            IsActive=active;ActivatedAt=time;Consumed=used;
            if(rim){if(block==null)block=new MaterialPropertyBlock();rim.GetPropertyBlock(block);var c=role==PlayerRole.A_Red?new Color(1,.13f,.08f):new Color(.06f,.55f,1);if(used)c*=.45f;block.SetColor("_BaseColor",c);block.SetColor("_EmissionColor",c*1.5f);rim.SetPropertyBlock(block);}
            if(!Application.isPlaying||!stateInit)
            {
                // 편집 중·처음 상태: 효과 없이 바로
                stateInit=Application.isPlaying;frozen=false;fadeStart=double.NegativeInfinity;
                ApplyFade(true);
                if(!active&&Application.isPlaying)SnapToOrigin();
                return;
            }
            if(active==was)return;
            fadeStart=time;
            if(active)frozen=false;
            else{frozen=true;frozenPos=transform.position;frozenRot=transform.rotation;} // 꺼진 발판은 그 자리에 멈춘다 (위에 사람이 있어도)
            ApplyFade(false);
        }
        void Update(){if(stateInit){ApplyFade(false);UpdateSound();}}
        // 왕복 1회분 이동음 + 끝점 도착음 (공유 시계 기준이라 두 PC가 같은 때 낸다)
        GameAudio.AudioLoop moveSound;int soundLeg=-1;bool arrived=true;bool? isLift;
        void UpdateSound()
        {
            if(!IsActive||motion==Z2Motion.Spawn){soundLeg=-1;return;}
            double elapsed=System.Math.Max(0,Z2Sequence.Now-ActivatedAt);float leg=moveSeconds+pauseSeconds;
            if(leg<=0f)return;
            int n=(int)(elapsed/leg);float into=(float)(elapsed-n*(double)leg);
            if(n!=soundLeg)
            {
                soundLeg=n;arrived=into>=moveSeconds;
                if(into<.3f)
                {
                    if(isLift==null)isLift=GetComponent<Z2EntryLift>()!=null;
                    var name=isLift==true?"amb_s2_z2_lift":motion==Z2Motion.Vertical?"amb_s2_z2_vertical":"amb_s2_z2_horizontal";
                    moveSound?.Stop(.1f);
                    moveSound=GameAudio.Loop(name,AudioKind.Sfx,.7f,.05f,false,()=>this!=null?transform.position:Vector3.zero,3f,30f);
                }
            }
            if(!arrived&&into>=moveSeconds){arrived=true;GameAudio.PlayAt("sfx_s2_z2_move_end",transform.position,.7f,1f,null,3f,30f);}
        }
        void OnDisable(){moveSound?.Stop(.1f);moveSound=null;}
        void SnapToOrigin(){GetComponent<Rigidbody>().position=originPos;transform.SetPositionAndRotation(originPos,originRot);}
        void ApplyFade(bool force)
        {
            float u=(float)System.Math.Max(0.0,System.Math.Min(1.0,(Z2Sequence.Now-fadeStart)/FadeSeconds));
            if(double.IsNegativeInfinity(fadeStart))u=1f;
            float vis=IsActive?u:1f-u;
            bool solid=IsActive?u>=.5f:u<1f;
            if(force||lastSolid!=(solid?1:0))
            {
                lastSolid=solid?1:0;
                if(surface)surface.enabled=solid;
                if(surfaces!=null)foreach(var part in surfaces)if(part)part.enabled=solid;
            }
            // 디졸브 안 되는 부품(밟는 판·표시등)은 겉모습이 반쯤 찼을 때 켜고 끈다 (예전엔 충돌체와 같이 꺼져 사라지는 발판 위에 판만 남아 보였다, 2026-12-10 온라인 검수)
            bool plainOn=vis>=.5f;
            if(Application.isPlaying&&(force||lastPlain!=(plainOn?1:0))){lastPlain=plainOn?1:0;InitFade();foreach(var r in plainRenderers)if(r)r.enabled=plainOn;}
            if(visible&&visible.gameObject.activeSelf!=(vis>0f||solid))visible.gameObject.SetActive(vis>0f||solid);
            if(Application.isPlaying)
            {
                InitFade();
                float d=1f-vis;
                if(force||!Mathf.Approximately(d,lastDissolve)){lastDissolve=d;foreach(var m in fadeMats)if(m)m.SetFloat(DissolveId,d);}
            }
            if(!IsActive&&frozen&&u>=1f){frozen=false;SnapToOrigin();}
        }
        void InitFade()
        {
            if(fadeMats!=null||!visible)return;
            var mats=new System.Collections.Generic.List<Material>();var plain=new System.Collections.Generic.List<Renderer>();
            foreach(var r in visible.GetComponentsInChildren<Renderer>(true))
            {
                if(!r.enabled)continue; // 꺼 둔 회색 판(Deck·Rim)은 그대로
                if(r.sharedMaterial!=null&&r.sharedMaterial.HasProperty(DissolveId))mats.Add(r.material);else plain.Add(r);
            }
            fadeMats=mats.ToArray();plainRenderers=plain.ToArray();
        }
        void OnDestroy(){if(fadeMats!=null)foreach(var m in fadeMats)if(m)Destroy(m);}
        void OnTriggerStay(Collider other){Contact(other);}
        void OnTriggerEnter(Collider other){Contact(other);}
        void Contact(Collider other)
        {
            if(!IsActive||Consumed||sequence==null)return;
            // 켜진 직후 0.5초는 밟음으로 치지 않는다: 옆 턱 끝에 서 있던 사람이 켜지는 순간 밟은 것으로 처리돼
            // 상대 발판이 바로 꺼지는 문제 (2026-12-03 온라인 시험 준비 중 발견, 사용자 결정)
            // 2026-12-10: 충돌체가 디졸브 절반(FadeSeconds/2) 뒤에 켜지므로 그때부터 0.5초
            if(Z2Sequence.Now-ActivatedAt<FadeSeconds*.5f+.5f)return;
            var player=other.GetComponentInParent<PlayerController>();
            if(!player||!player.IsLocal||player.IsDead||!player.IsGrounded)return;
            if(GameServices.Role==null||player.Role!=role)return; // 로컬이면 내 역할과 같다 (한 에디터 2인 테스트는 몸마다 역할)
            var cc=player.GetComponent<CharacterController>();
            float feet=cc.bounds.min.y;
            var p=player.transform.position;bool onTop=false;
            var parts=surfaces!=null&&surfaces.Length>0?surfaces:new[]{surface};
            // 면 위에 있는지는 발판 기준 좌표로 잰다. 월드 축 상자(bounds)로 재면 돌아간 발판(R3·B3·R6·B6)은 실제 면보다 0.3~0.5m 넓어
            // 발판 옆에 서 있어도 밟은 것으로 처리됐다 (2026-12-09)
            foreach(var part in parts)
            {
                if(!part||!part.enabled)continue;
                float top=part.bounds.max.y;if(feet<top-.18f||feet>top+.22f)continue;
                var d=part.transform.InverseTransformPoint(p)-part.center;var s=part.transform.lossyScale;
                float mx=cc.radius/Mathf.Max(.01f,Mathf.Abs(s.x)),mz=cc.radius/Mathf.Max(.01f,Mathf.Abs(s.z));
                if(Mathf.Abs(d.x)<=part.size.x*.5f+mx&&Mathf.Abs(d.z)<=part.size.z*.5f+mz){onTop=true;break;}
            }
            if(!onTop)return;
            sequence.TryStep(role,index);
        }
    }
}
