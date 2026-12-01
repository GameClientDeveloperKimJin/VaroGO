using UnityEngine;
using VaroGO.Client;
namespace HiddenPath.Stage2Z6
{
    public sealed class Z6Swing : ClockDrivenObstacle
    {
        public float amplitude=1.4f,period=6,phase;
        public Transform[] chains;
        public Vector3[] anchors;
        public Vector3 DesignOrigin {get;private set;}
        float SuspensionLength => anchors!=null&&anchors.Length>0?Mathf.Max(1,anchors[0].y-originPos.y):10;
        float AngleAt(double time) => Mathf.Asin(Mathf.Clamp(amplitude/SuspensionLength,0,.8f))*Mathf.Sin((float)(time+phase)*Mathf.PI*2/period);
        protected override void Awake(){base.Awake();DesignOrigin=originPos;}
        public Vector3 PositionAt(double time)
        {
            float angle=AngleAt(time),length=SuspensionLength;
            return originPos+new Vector3(length*Mathf.Sin(angle),length*(1-Mathf.Cos(angle)),0);
        }
        protected override void Evaluate(double t,out Vector3 p,out Quaternion r){p=PositionAt(t);r=Quaternion.AngleAxis(AngleAt(t)*Mathf.Rad2Deg,Vector3.forward)*originRot;}
        void LateUpdate()
        {
            if(chains==null)return;
            for(int i=0;i<chains.Length;i++)
            {
                if(!chains[i]||anchors==null||i>=anchors.Length)continue;
                Vector3 bottom=transform.TransformPoint(new Vector3(0,.5f,0));
                var delta=anchors[i]-bottom;chains[i].position=(bottom+anchors[i])*.5f;
                chains[i].rotation=Quaternion.FromToRotation(Vector3.up,delta);
                chains[i].localScale=new Vector3(.09f,delta.magnitude*.5f,.09f);
            }
        }
    }
}
