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
            r=originRot;p=originPos;if(!IsActive||motion==Z2Motion.Spawn)return;
            double elapsed=System.Math.Max(0,t-ActivatedAt);float leg=moveSeconds+pauseSeconds;
            float cycle=(float)Repeat(elapsed,leg*2);
            float u=cycle<leg?Mathf.SmoothStep(0,1,Mathf.Clamp01(cycle/moveSeconds)):1-Mathf.SmoothStep(0,1,Mathf.Clamp01((cycle-leg)/moveSeconds));
            p+=originRot*travel*u;
        }
        public void SetState(bool active,double time,bool used)
        {
            IsActive=active;ActivatedAt=time;Consumed=used;
            if(surface)surface.enabled=active;
            if(surfaces!=null)foreach(var part in surfaces)if(part)part.enabled=active;
            if(visible)visible.gameObject.SetActive(active);
            if(rim){if(block==null)block=new MaterialPropertyBlock();rim.GetPropertyBlock(block);var c=role==PlayerRole.A_Red?new Color(1,.13f,.08f):new Color(.06f,.55f,1);if(used)c*=.45f;block.SetColor("_BaseColor",c);block.SetColor("_EmissionColor",c*1.5f);rim.SetPropertyBlock(block);}
            // A disabled platform stops immediately, even if somebody is riding it.
            if(!active&&Application.isPlaying){GetComponent<Rigidbody>().position=originPos;transform.position=originPos;}
        }
        void OnTriggerStay(Collider other){Contact(other);}
        void OnTriggerEnter(Collider other){Contact(other);}
        void Contact(Collider other)
        {
            if(!IsActive||Consumed||sequence==null)return;
            // 켜진 직후 0.5초는 밟음으로 치지 않는다: 옆 턱 끝에 서 있던 사람이 켜지는 순간 밟은 것으로 처리돼
            // 상대 발판이 바로 꺼지는 문제 (2026-12-03 온라인 시험 준비 중 발견, 사용자 결정)
            if(Z2Sequence.Now-ActivatedAt<.5)return;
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
