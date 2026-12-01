using UnityEngine;
using VaroGO.Client;
namespace HiddenPath.Stage2Z6
{
    public sealed class Z6Bat : MonoBehaviour
    {
        public Z6Course course;
        public int visibleRole=-1;
        public float period=7,phase,grabSeconds=2;
        public Transform leftWing,rightWing;
        public PlayerController Victim {get;private set;}
        Vector3 home,start,end,direction;float grabbedAt,nextSpawn,launchedAt;
        public bool Flying {get;private set;}
        public float flightSpeed=8.5f;
        PlayerController target;int viewer;
        Transform carrier;
        void Awake(){home=transform.position;nextSpawn=Time.time+phase;var g=new GameObject("Bat_Carry_Anchor");carrier=g.transform;carrier.SetParent(transform.parent);RefreshView();}
        public void LaunchAt(PlayerController p){target=p;transform.position=home;direction=(p.transform.position+Vector3.up*1.2f-home).normalized;Flying=true;launchedAt=Time.time;RefreshView();}
        void Despawn(){Flying=false;target=null;transform.position=home;nextSpawn=Time.time+period;RefreshView();}
        public bool Grab(PlayerController player)
        {
            if(Victim||!course.CanGrab(player))return false;
            Victim=player;grabbedAt=Time.time;start=player.transform.position;
            var target=course.NearestSwing(start);
            end=target.PositionAt(course.ClockNow+grabSeconds+.4f)+new Vector3(visibleRole==0?-.5f:.5f,3,0);
            carrier.position=start;carrier.rotation=player.transform.rotation;player.SetSeat(carrier,false);
            course.Notify("박쥐에게 붙잡혔습니다! 2초 뒤 놓입니다. 아래 그네를 확인하세요.");return true;
        }
        public void Release()
        {
            if(!Victim)return;var p=Victim;Victim=null;p.SetSeat(null);course.Protect(p,3);
            course.Notify("박쥐가 놓았습니다. 공중에서 방향을 조절해 그네로 착지하세요.");Despawn();
        }
        void Update()
        {
            if(Victim)
            {
                float u=Mathf.Clamp01((Time.time-grabbedAt)/grabSeconds);
                carrier.position=Vector3.Lerp(start,end,Mathf.SmoothStep(0,1,u))+Vector3.up*(Mathf.Sin(u*Mathf.PI)*1.2f);
                transform.position=carrier.position+Vector3.up*2;
                if(u>=1)Release();
            }
            else
            {
                if(!Flying){if(Time.time>=nextSpawn)foreach(var p in course.Players)if(p.transform.position.z>186&&p.transform.position.z<220&&course.CanGrab(p)){LaunchAt(p);break;}}
                else
                {
                    if(Time.time-launchedAt>8||transform.position.z<180){Despawn();return;}
                    if(target&&Time.time-launchedAt<1.2f)direction=Vector3.RotateTowards(direction,(target.transform.position+Vector3.up*1.2f-transform.position).normalized,1.4f*Time.deltaTime,0);
                    Vector3 previous=transform.position;transform.position+=direction*flightSpeed*Time.deltaTime;transform.rotation=Quaternion.LookRotation(-direction);
                    Vector3 delta=transform.position-previous;
                    foreach(var p in course.Players){Vector3 chest=p.transform.position+Vector3.up*1.2f;float u=Mathf.Clamp01(Vector3.Dot(chest-previous,delta)/Mathf.Max(delta.sqrMagnitude,.0001f));if(Vector3.Distance(chest,previous+delta*u)<1.1f&&Grab(p))break;}
                }
            }
            float flap=Mathf.Sin(Time.time*13)*25;
            leftWing.localRotation=Quaternion.Euler(0,0,-15-flap);rightWing.localRotation=Quaternion.Euler(0,0,15+flap);
        }
        void RefreshView(){foreach(var r in GetComponentsInChildren<Renderer>())r.enabled=(Flying||Victim!=null)&&(visibleRole<0||visibleRole==viewer);}
        public void ViewAs(int role){viewer=role;RefreshView();}
        void OnDisable(){Release();}
        void OnDestroy(){if(carrier)Destroy(carrier.gameObject);}
    }
}
