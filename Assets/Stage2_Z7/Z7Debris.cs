using UnityEngine;
using VaroGO.Client;
namespace HiddenPath.Stage2Z7
{
    [RequireComponent(typeof(Rigidbody))]
    public sealed class Z7Debris : MonoBehaviour
    {
        public float speed=8,radius=1,bounce,lane;
        public Transform visual;
        public PhysicsMaterial rollingMaterial,bouncyMaterial;
        Rigidbody body;float born;
        readonly System.Collections.Generic.Dictionary<PlayerController,float> hits=new System.Collections.Generic.Dictionary<PlayerController,float>();
        void Awake(){body=GetComponent<Rigidbody>();Configure();}
        void Configure(){body.isKinematic=false;body.useGravity=true;body.interpolation=RigidbodyInterpolation.Interpolate;body.collisionDetectionMode=CollisionDetectionMode.ContinuousDynamic;body.linearDamping=.015f;body.angularDamping=.025f;body.maxAngularVelocity=30;}
        public void Launch(double now,float x,float size,float velocity,float hop)
        {
            radius=size;lane=x;bounce=hop;born=Time.time;hits.Clear();
            transform.localScale=Vector3.one*size;gameObject.SetActive(true);if(!body)body=GetComponent<Rigidbody>();Configure();
            body.mass=35*size*size*size;
            foreach(var c in GetComponents<Collider>())c.sharedMaterial=hop>0?bouncyMaterial:rollingMaterial;
            if(visual)visual.localRotation=Quaternion.identity;
            // Release at rest above the incline: gravity/contact friction generate all motion.
            body.position=new Vector3(x,20.4f+size+.5f,291);body.rotation=Quaternion.Euler(0,0,90);
            body.linearVelocity=Vector3.zero;body.angularVelocity=Vector3.zero;body.WakeUp();
        }
        void FixedUpdate()
        {
            speed=body.linearVelocity.magnitude;
            // CharacterController is not a dynamic body: translate a physical impact into its existing launch response.
            if(speed>2)foreach(var p in PlayerController.All)
            {
                if(!p||!p.Simulated||p.IsDead||p.IsSeated)continue;
                if(hits.TryGetValue(p,out float time)&&Time.time-time<1)continue;
                Vector3 chest=p.transform.position+Vector3.up*.9f;
                var col=GetComponent<Collider>();Vector3 point=col.ClosestPoint(chest);
                if(Vector3.Distance(chest,point)>.55f)continue;
                Vector3 v=body.linearVelocity;Vector3 flat=new Vector3(v.x,0,v.z);
                if(Vector3.Dot(flat,chest-body.position)<=0)continue;
                if(p.Launch(flat.normalized*Mathf.Clamp(speed*1.4f,5,16)+Vector3.up*4))hits[p]=Time.time;
            }
            if(body.position.z<233||body.position.y<0||Mathf.Abs(body.position.x)>22||Time.time-born>28)gameObject.SetActive(false);
        }
    }
}
