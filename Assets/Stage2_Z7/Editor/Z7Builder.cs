using System;
using System.Linq;
using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
namespace HiddenPath.Stage2Z7.Editor
{
    public static class Z7Builder
    {
        static Material stone,clay,wood,iron,gold;
        static Material Mat(string name,Color c){string p="Assets/Stage2_Z7/"+name+".mat";var m=AssetDatabase.LoadAssetAtPath<Material>(p);if(!m){m=new Material(Shader.Find("Universal Render Pipeline/Lit"));AssetDatabase.CreateAsset(m,p);}m.color=c;EditorUtility.SetDirty(m);return m;}
        static Transform Part(Transform parent,string name,PrimitiveType type,Vector3 pos,Vector3 scale,Material mat)
        {var g=GameObject.CreatePrimitive(type);g.name=name;g.transform.SetParent(parent,false);g.transform.localPosition=pos;g.transform.localScale=scale;g.GetComponent<Renderer>().sharedMaterial=mat;UnityEngine.Object.DestroyImmediate(g.GetComponent<Collider>());return g.transform;}
        public static string Build()
        {
            var scene=SceneManager.GetActiveScene();if(Application.isPlaying||scene.path!="Assets/01_Scenes/MapDesign/MapDesign_Stage2.unity")throw new Exception("Wrong scene or mode");
            var old=GameObject.Find("Stage02_Rough_20261127/Z7_Narrowing_Roller_Ascent");if(!old)throw new Exception("Z7 root missing");
            if(old.transform.Find("Z7_Continuous_Debris"))throw new Exception("Already built; preserve edits");
            Undo.RegisterFullObjectHierarchyUndo(old,"Build Z7 debris course");
            foreach(Transform t in old.transform)if(t.name.StartsWith("Hazard_")||t.name.StartsWith("Label_Z7"))t.gameObject.SetActive(false);
            var dressing=GameObject.Find("Stage02_Rough_20261127/Dungeon_Spatial_Pass/Z7_Roller_Gauntlet");if(dressing)foreach(Transform t in dressing.transform)if(t.name.StartsWith("Roller_")){Undo.RecordObject(t.gameObject,"Remove static roller");t.gameObject.SetActive(false);}
            stone=Mat("WeatheredStone",new Color(.32f,.34f,.38f));clay=Mat("Terracotta",new Color(.48f,.23f,.12f));wood=Mat("DarkOak",new Color(.25f,.13f,.065f));iron=Mat("Iron",new Color(.13f,.17f,.21f));gold=Mat("Warning",new Color(1,.55f,.08f));
            var root=new GameObject("Z7_Continuous_Debris");root.transform.SetParent(old.transform,false);var c=root.AddComponent<Z7Course>();c.playerPrefab=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/02_Prefabs/Client/Player.prefab");c.pool=new Z7Debris[12];
            string[] names={"Boulder","AncientJar","OakBarrel","StatueFragment","BrokenColumn","IronRelic"};
            for(int i=0;i<12;i++)
            {
                int kind=i%6;var g=new GameObject(names[kind]+"_Pool_"+i);g.transform.SetParent(root.transform,false);g.transform.position=new Vector3((i%3-1)*2,22.5f,295+(i/3)*2.5f);
                var visual=new GameObject("Visual").transform;visual.SetParent(g.transform,false);
                if(kind==0){Part(visual,"Rock",PrimitiveType.Sphere,Vector3.zero,new Vector3(1.85f,1.7f,1.8f),stone);for(int n=0;n<4;n++)Part(visual,"Facet",PrimitiveType.Cube,new Vector3(Mathf.Sin(n*1.8f)*.5f,.1f,Mathf.Cos(n*1.8f)*.5f),Vector3.one*.8f,stone).localRotation=Quaternion.Euler(n*17,n*53,25);}
                if(kind==1){Part(visual,"JarBelly",PrimitiveType.Sphere,new Vector3(0,-.1f,0),new Vector3(1.6f,1.5f,1.6f),clay);Part(visual,"Neck",PrimitiveType.Cylinder,new Vector3(0,.65f,0),new Vector3(.7f,.22f,.7f),clay);Part(visual,"Lip",PrimitiveType.Cylinder,new Vector3(0,.87f,0),new Vector3(.95f,.08f,.95f),gold);Part(visual,"Mouth",PrimitiveType.Cylinder,new Vector3(0,.96f,0),new Vector3(.62f,.01f,.62f),iron);}
                if(kind==2){Part(visual,"Staves",PrimitiveType.Cylinder,Vector3.zero,new Vector3(1.5f,.85f,1.5f),wood);foreach(float y in new[]{-.65f,0,.65f})Part(visual,"IronHoop",PrimitiveType.Cylinder,new Vector3(0,y,0),new Vector3(1.57f,.065f,1.57f),iron);}
                if(kind==3){Part(visual,"Bust",PrimitiveType.Cube,new Vector3(0,-.35f,0),new Vector3(1.45f,.95f,.85f),stone);Part(visual,"Head",PrimitiveType.Sphere,new Vector3(0,.5f,0),Vector3.one*.85f,stone);Part(visual,"Nose",PrimitiveType.Cube,new Vector3(0,.5f,-.43f),new Vector3(.2f,.25f,.2f),stone);Part(visual,"BrokenArm",PrimitiveType.Capsule,new Vector3(.65f,-.15f,0),new Vector3(.35f,.45f,.4f),stone).localRotation=Quaternion.Euler(0,0,35);}
                if(kind==4){Part(visual,"Shaft",PrimitiveType.Cylinder,Vector3.zero,new Vector3(1.15f,.85f,1.15f),stone);Part(visual,"Capital",PrimitiveType.Cube,new Vector3(0,.65f,0),new Vector3(1.55f,.35f,1.55f),stone);Part(visual,"Base",PrimitiveType.Cylinder,new Vector3(0,-.7f,0),new Vector3(1.5f,.12f,1.5f),stone);}
                if(kind==5){Part(visual,"Core",PrimitiveType.Sphere,Vector3.zero,Vector3.one*1.55f,iron);for(int n=0;n<8;n++)Part(visual,"Stud",PrimitiveType.Cube,new Vector3(Mathf.Sin(n*Mathf.PI/4)*.8f,0,Mathf.Cos(n*Mathf.PI/4)*.8f),Vector3.one*.3f,gold);}
                var collider=g.AddComponent<SphereCollider>();collider.radius=1;
                var d=g.AddComponent<Z7Debris>();d.visual=visual;c.pool[i]=d;
                g.SetActive(false);
            }
            c.warning=Part(root.transform,"Spawn_Warning",PrimitiveType.Cylinder,new Vector3(0,21.1f,294),new Vector3(3,.04f,3),gold);
            var chute=Part(root.transform,"Upper_Debris_Chute",PrimitiveType.Cube,new Vector3(0,22.4f,296),new Vector3(7,.3f,4),iron);chute.rotation=Quaternion.Euler(-20,0,0);
            // Small storage piles identify the source without blocking the exit or refuge bays.
            for(int i=0;i<6;i++)Part(root.transform,"Stored_Rubble",i%2==0?PrimitiveType.Sphere:PrimitiveType.Cube,new Vector3(i%2==0?-5.6f:5.6f,22,295+(i/2)*1.2f),Vector3.one*(.7f+i*.1f),i%2==0?stone:wood);
            EditorSceneManager.MarkSceneDirty(scene);AssetDatabase.SaveAssets();EditorSceneManager.SaveScene(scene);return "Z7: 12 pooled bodies, six object types, continuous varied spawning, existing refuges retained";
        }
    }
}
