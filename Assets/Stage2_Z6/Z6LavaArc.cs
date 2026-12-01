using UnityEngine;
using VaroGO.Client;
namespace HiddenPath.Stage2Z6
{
    public sealed class Z6LavaArc : MonoBehaviour
    {
        public Z6Course course;
        public Transform projectile,warning;
        public Vector3 left,right;
        public float period=7,phase,flightSeconds=2.5f,arcHeight=8;
        public bool Active {get;private set;}
        public bool LeftToRight {get;private set;}
        Vector3 previous;int lastCycle=-1;bool wasActive;
        public Vector3 Sample(float u,bool forward){return Vector3.Lerp(forward?left:right,forward?right:left,u)+Vector3.up*(4*arcHeight*u*(1-u));}
        void Update()
        {
            float t=(float)course.ClockNow+phase;int cycle=Mathf.FloorToInt(t/period);float local=Mathf.Repeat(t,period);
            LeftToRight=cycle%2==0;Active=local>=1.1f&&local<1.1f+flightSeconds;
            warning.gameObject.SetActive(local<1.1f);warning.position=LeftToRight?left:right;
            projectile.gameObject.SetActive(Active);
            if(Active)
            {
                Vector3 p=Sample((local-1.1f)/flightSeconds,LeftToRight);
                if(!wasActive||cycle!=lastCycle){previous=p;var trail=projectile.GetComponent<TrailRenderer>();if(trail)trail.Clear();}
                projectile.position=p;Vector3 d=p-previous;
                foreach(var actor in course.Players){Vector3 chest=actor.transform.position+Vector3.up*.9f;float u=Mathf.Clamp01(Vector3.Dot(chest-previous,d)/Mathf.Max(d.sqrMagnitude,.0001f));if(!actor.IsSeated&&Vector3.Distance(chest,previous+d*u)<1.05f)course.Fail(actor);}
                previous=p;
            }
            wasActive=Active;lastCycle=cycle;
        }
    }
}
