using System;
using UnityEngine;
using UnityEngine.Rendering;
namespace CardboardXR.Demos {
    // Fictional game motion, not a ballistic solver. All values are visual/game tuning.
    public sealed class SJGameShots : MonoBehaviour {
        const int Count=96, PuffCount=36;
        sealed class Dot {public bool live;public float age,hop;public Vector3 p,v;public Transform mesh,glow;public LineRenderer trail;}
        sealed class Puff {public float age,life;public Transform mesh;public Vector3 p,v;public MaterialPropertyBlock block;public MeshRenderer renderer;public Color color;}
        readonly Dot[] dots=new Dot[Count];readonly Puff[] puffs=new Puff[PuffCount];readonly RaycastHit[] hits=new RaycastHit[48];
        Func<Collider,bool> accept;Action<Transform> onHit;Func<float> ground;Transform viewer;Material dotMat,trailMat,puffMat,glowMat;Mesh sphere,quad;int cursor,puffCursor;float hop;
        public bool Tracer{get;set;}=true;public float Hop{get=>hop;set=>hop=Mathf.Clamp(value,0,5);}
        public void Init(Transform head,Func<Collider,bool> filter,Action<Transform> hit,Func<float> floor){
            viewer=head;accept=filter;onHit=hit;ground=floor;var shader=Shader.Find("Universal Render Pipeline/Unlit");
            dotMat=new Material(shader);dotMat.SetColor("_BaseColor",new Color(.91f,.95f,.93f));
            trailMat=new Material(shader);trailMat.SetColor("_BaseColor",new Color(.08f,2.7f,.19f,1f));
            var vapor=Resources.Load<Shader>("SJGame/SoftVapor");if(vapor!=null)puffMat=new Material(vapor);
            sphere=CreateDot();quad=CreateQuad();var glowShader=Resources.Load<Shader>("SJGame/TracerGlow");if(glowShader)glowMat=new Material(glowShader);
            for(int i=0;i<dots.Length;i++){
                var o=Part("Pooled virtual pellet",sphere,dotMat);
                var trail=o.gameObject.AddComponent<LineRenderer>();trail.sharedMaterial=trailMat;trail.positionCount=2;trail.startWidth=.018f;trail.endWidth=.004f;trail.useWorldSpace=true;trail.shadowCastingMode=ShadowCastingMode.Off;trail.enabled=false;
                o.localScale=Vector3.one*.014f;o.gameObject.SetActive(false);var glow=glowMat?Part("Tracer glow",quad,glowMat):null;if(glow)glow.gameObject.SetActive(false);dots[i]=new Dot{mesh=o,trail=trail,glow=glow};
            }
            if(puffMat!=null)for(int i=0;i<puffs.Length;i++){var o=Part("Pooled virtual vapor",quad,puffMat);o.gameObject.SetActive(false);puffs[i]=new Puff{mesh=o,renderer=o.GetComponent<MeshRenderer>(),block=new MaterialPropertyBlock()};}
        }
        Transform Part(string name,Mesh m,Material mat){
            var o=new GameObject(name);o.transform.SetParent(transform,false);o.AddComponent<MeshFilter>().sharedMesh=m;var mr=o.AddComponent<MeshRenderer>();mr.sharedMaterial=mat;mr.shadowCastingMode=ShadowCastingMode.Off;mr.receiveShadows=false;return o.transform;
        }
        static Mesh CreateDot(){
            // Shared low-poly UV sphere, round silhouette from every direction.
            const int rings=8,sectors=16;
            var v=new System.Collections.Generic.List<Vector3>();
            var t=new System.Collections.Generic.List<int>();
            for(int r=0;r<=rings;r++)for(int j=0;j<=sectors;j++){
                float theta=Mathf.PI*r/rings,phi=2*Mathf.PI*j/sectors;
                v.Add(new Vector3(Mathf.Sin(theta)*Mathf.Cos(phi),Mathf.Cos(theta),Mathf.Sin(theta)*Mathf.Sin(phi)));
            }
            for(int r=0;r<rings;r++)for(int j=0;j<sectors;j++){
                int a=r*(sectors+1)+j,b=a+sectors+1;
                if(r!=0){t.Add(a);t.Add(a+1);t.Add(b);}
                if(r!=rings-1){t.Add(a+1);t.Add(b+1);t.Add(b);}
            }
            var m=new Mesh{name="Round virtual BB"};m.SetVertices(v);m.SetNormals(v);m.SetTriangles(t,0);
            m.RecalculateBounds();return m;
        }
        static Mesh CreateQuad(){
            var m=new Mesh{name="Vapor billboard"};m.vertices=new[]{new Vector3(-.5f,-.5f,0),new Vector3(.5f,-.5f,0),new Vector3(.5f,.5f,0),new Vector3(-.5f,.5f,0)};
            m.uv=new[]{Vector2.zero,Vector2.right,Vector2.one,Vector2.up};m.triangles=new[]{0,2,1,0,3,2};m.RecalculateBounds();return m;
        }
        public void Emit(Vector3 origin,Vector3 direction){
            var d=dots[cursor++%dots.Length];d.live=true;d.age=0;d.hop=hop;d.p=origin;d.v=direction.normalized*55f;d.mesh.position=origin;d.mesh.GetComponent<MeshRenderer>().sharedMaterial=Tracer?trailMat:dotMat;d.mesh.localScale=Vector3.one*(Tracer?.020f:.014f);d.mesh.gameObject.SetActive(true);d.trail.enabled=false;
            Burst(origin,direction,false);
        }
        void Burst(Vector3 origin,Vector3 direction,bool impact){
            if(puffMat==null)return;
            for(int i=0;i<3;i++){
                var p=puffs[puffCursor++%puffs.Length];p.age=0;p.life=.16f+i*.045f;p.p=origin;p.v=direction*(.4f+i*.22f)+UnityEngine.Random.insideUnitSphere*.18f;p.color=impact?new Color(.64f,1,.85f,.36f):new Color(.75f,.88f,1f,.30f);p.mesh.position=origin;p.mesh.localScale=Vector3.one*.025f;p.block.SetColor("_Tint",p.color);p.renderer.SetPropertyBlock(p.block);p.mesh.gameObject.SetActive(true);
            }
        }
        void Kill(Dot d){d.live=false;d.trail.enabled=false;d.mesh.gameObject.SetActive(false);if(d.glow)d.glow.gameObject.SetActive(false);}
        public void Clear(){foreach(var d in dots)if(d!=null)Kill(d);foreach(var p in puffs)if(p!=null)p.mesh.gameObject.SetActive(false);}
        void Update(){
            float dt=Mathf.Min(Time.unscaledDeltaTime,.05f);if(dt<=0||dots[0]==null)return;
            float gameDt=dt*1.7f;int steps=Mathf.Max(1,Mathf.CeilToInt(gameDt/.0125f));float step=gameDt/steps;
            foreach(var d in dots){
                if(!d.live)continue;
                for(int i=0;i<steps&&d.live;i++){
                    d.age+=step;
                    // A gentle adjustable game arc: higher settings flatten the early arc and then decay.
                    float lift=d.hop*.36f*Mathf.Exp(-d.age*.65f);
                    d.v+=Vector3.up*(lift-1.25f)*step;d.v*=Mathf.Exp(-.28f*step);
                    Vector3 delta=d.v*step;float length=delta.magnitude;
                    int count=length>.0001f?Physics.RaycastNonAlloc(d.p,delta/length,hits,length,~0,QueryTriggerInteraction.Ignore):0;
                    Transform nearest=null;float dist=length+.001f;
                    for(int j=0;j<count;j++)if(accept(hits[j].collider)&&hits[j].distance<dist){nearest=hits[j].collider.transform;dist=hits[j].distance;}
                    if(nearest!=null){Burst(d.p+delta.normalized*dist,-delta.normalized,true);onHit(nearest);Kill(d);break;}
                    d.p+=delta;if(d.age>3.6f||d.p.y<(ground!=null?ground()-25f:-20))Kill(d);
                }
                if(!d.live)continue;
                d.mesh.position=d.p;d.trail.enabled=false;
                d.mesh.GetComponent<MeshRenderer>().sharedMaterial=Tracer?trailMat:dotMat;
                d.mesh.localScale=Vector3.one*(Tracer?.020f:.014f);
                if(d.glow){d.glow.gameObject.SetActive(Tracer);d.glow.position=d.p;d.glow.localScale=Vector3.one*.12f;if(viewer)d.glow.rotation=viewer.rotation;}
            }
            foreach(var p in puffs){
                if(p==null||!p.mesh.gameObject.activeSelf)continue;p.age+=dt;if(p.age>=p.life){p.mesh.gameObject.SetActive(false);continue;}
                float a=p.age/p.life;p.p+=p.v*dt+Vector3.up*.12f*dt;p.mesh.position=p.p;p.mesh.localScale=Vector3.one*Mathf.Lerp(.035f,.17f,a);
                if(viewer!=null)p.mesh.rotation=viewer.rotation;
                Color tint=p.color;tint.a*=1-a;p.block.SetColor("_Tint",tint);p.renderer.SetPropertyBlock(p.block);
            }
        }
        void OnDestroy(){if(dotMat)Destroy(dotMat);if(trailMat)Destroy(trailMat);if(glowMat)Destroy(glowMat);if(puffMat)Destroy(puffMat);if(sphere)Destroy(sphere);if(quad)Destroy(quad);}
    }
}
