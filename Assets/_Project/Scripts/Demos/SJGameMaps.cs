using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using TMPro;
namespace CardboardXR.Demos {
    // Authored game scenery. Nothing here is an exportable physical device or real-world range design.
    internal static class SJGameMaps {
        static readonly Color Concrete=new Color(.28f,.32f,.35f),Dark=new Color(.085f,.11f,.14f),Steel=new Color(.34f,.43f,.48f),Teal=new Color(.07f,.58f,.62f),Amber=new Color(.92f,.58f,.19f),Wood=new Color(.58f,.39f,.22f),White=new Color(.88f,.91f,.92f);
        internal static readonly string[] Names={"ORIGINAL WAREHOUSE","NEON RANGE","FREIGHT DEPOT","ROOFTOP SKYLINE"};
        sealed class Art {
            readonly List<Vector3> v=new();readonly List<int> t=new();readonly List<Color> c=new();
            public void Quad(Vector3 a,Vector3 b,Vector3 d,Vector3 e,Color color){
                int i=v.Count;v.Add(a);v.Add(b);v.Add(d);v.Add(e);for(int j=0;j<4;j++)c.Add(color);
                t.Add(i);t.Add(i+1);t.Add(i+2);t.Add(i);t.Add(i+2);t.Add(i+3);
            }
            public void Box(Vector3 p,Vector3 size,Color color){
                Vector3 h=size*.5f;
                Vector3 a=p+new Vector3(-h.x,-h.y,-h.z),b=p+new Vector3(h.x,-h.y,-h.z),d=p+new Vector3(h.x,h.y,-h.z),e=p+new Vector3(-h.x,h.y,-h.z);
                Vector3 f=a+Vector3.forward*size.z,g=b+Vector3.forward*size.z,j=d+Vector3.forward*size.z,k=e+Vector3.forward*size.z;
                Quad(a,e,d,b,color);Quad(f,g,j,k,color*.91f);Quad(a,f,k,e,color*.88f);Quad(b,d,j,g,color*.78f);Quad(e,k,j,d,color*1.08f);Quad(a,b,g,f,color*.65f);
            }
            public void Ring(float z,float outer,float inner,Color col,int segments=40){
                for(int i=0;i<segments;i++){
                    float a=i*2*Mathf.PI/segments,b=(i+1)*2*Mathf.PI/segments;
                    Vector3 A(float angle,float radius)=>new Vector3(Mathf.Cos(angle)*radius,Mathf.Sin(angle)*radius,z);
                    Quad(A(a,inner),A(b,inner),A(b,outer),A(a,outer),col);
                }
            }
            public Mesh Finish(string name){
                var m=new Mesh{name=name};if(v.Count>65535)m.indexFormat=IndexFormat.UInt32;m.SetVertices(v);m.SetColors(c);m.SetTriangles(t,0);m.RecalculateNormals();m.RecalculateBounds();return m;
            }
        }
        static void Render(Transform parent,string name,Art art,Material paint,List<Mesh> owned){
            var o=new GameObject(name);o.transform.SetParent(parent,false);
            Mesh m=art.Finish(name);owned.Add(m);o.AddComponent<MeshFilter>().sharedMesh=m;
            var mr=o.AddComponent<MeshRenderer>();mr.sharedMaterial=paint;mr.shadowCastingMode=ShadowCastingMode.Off;mr.receiveShadows=false;
        }
        static void Collision(Transform parent,string name,Vector3 p,Vector3 size){
            var o=new GameObject(name);o.transform.SetParent(parent,false);o.transform.localPosition=p;var c=o.AddComponent<BoxCollider>();c.size=size;
        }
        static void Solid(Art art,Transform root,string name,Vector3 p,Vector3 size,Color color){art.Box(p,size,color);Collision(root,name,p,size);}
        static void Label(Transform root,string value,Vector3 p,float size,Color color){
            var o=new GameObject("Sign "+value);o.transform.SetParent(root,false);o.transform.localPosition=p;
            var text=o.AddComponent<TextMeshPro>();text.text=value;text.fontSize=size;text.color=color;text.alignment=TextAlignmentOptions.Center;text.rectTransform.sizeDelta=new Vector2(8,2);text.textWrappingMode=TextWrappingModes.NoWrap;
        }
        static void Shell(Art a,Transform root,float width,float length){
            float center=(length-4)*.5f;
            a.Box(new Vector3(0,-.12f,center),new Vector3(width,.24f,length+4),Concrete);
            a.Box(new Vector3(0,3.5f,center),new Vector3(width,.16f,length+4),Dark);
            Solid(a,root,"Wall left",new Vector3(-width*.5f,1.7f,center),new Vector3(.22f,3.4f,length+4),Steel);
            Solid(a,root,"Wall right",new Vector3(width*.5f,1.7f,center),new Vector3(.22f,3.4f,length+4),Steel);
            Solid(a,root,"Wall back",new Vector3(0,1.7f,-4),new Vector3(width,3.4f,.22f),Dark);
            Solid(a,root,"Wall end",new Vector3(0,1.7f,length),new Vector3(width,3.4f,.3f),Dark);
            for(float z=-3;z<length;z+=3){
                a.Box(new Vector3(0,3.25f,z),new Vector3(width,.28f,.16f),Steel);
                a.Box(new Vector3(0,3.08f,z),new Vector3(width*.62f,.055f,.09f),White);
                foreach(float x in new[]{-width*.5f+.18f,width*.5f-.18f}){
                    a.Box(new Vector3(x,1.65f,z),new Vector3(.16f,3.3f,.18f),Dark);
                    a.Box(new Vector3(x,.44f,z+1.45f),new Vector3(.04f,.075f,2.75f),Teal);
                }
            }
            for(float z=-3;z<length;z+=2)a.Box(new Vector3(0,.006f,z),new Vector3(width-.6f,.012f,.025f),Steel);
        }
        public static Transform Target(Transform root,Vector3 p,Material paint,List<Mesh> owned,int id){
            var target=new GameObject("Score ring "+id).transform;target.SetParent(root,false);target.localPosition=p;
            var a=new Art();
            a.Box(new Vector3(0,-.04f,.10f),new Vector3(.68f,.68f,.10f),Dark);
            a.Ring(-.003f,.305f,.255f,Teal);a.Ring(-.005f,.255f,.187f,Dark);a.Ring(-.007f,.187f,.115f,White);a.Ring(-.009f,.115f,.055f,Teal);a.Ring(-.011f,.055f,0,Amber);
            a.Box(new Vector3(0,-.69f,.08f),new Vector3(.065f,.66f,.09f),Steel);
            Render(target,"Custom ring and mount",a,paint,owned);
            var c=target.gameObject.AddComponent<BoxCollider>();c.center=new Vector3(0,0,.045f);c.size=new Vector3(.65f,.65f,.12f);
            return target;
        }
        public static void Build(int map,Transform root,Material paint,List<Mesh> owned,List<Transform> targets){
            var a=new Art();
            if(map==3){
                // Fictional open-air arcade environment, target rings only, no real location.
                a.Box(new Vector3(0,-12.15f,65),new Vector3(170,.3f,180),new Color(.31f,.45f,.29f));
                a.Box(new Vector3(0,-6,0),new Vector3(14,12,12),Concrete);
                a.Box(new Vector3(0,-.1f,0),new Vector3(14,.2f,12),Steel);
                // A visible edge, with invisible containment to keep virtual traversal on the roof.
                foreach(float x in new[]{-6.9f,6.9f})Solid(a,root,"Wall rooftop side",new Vector3(x,.42f,0),new Vector3(.2f,.84f,12),Dark);
                Solid(a,root,"Wall rooftop rear",new Vector3(0,.42f,-5.9f),new Vector3(14,.84f,.2f),Dark);
                a.Box(new Vector3(0,.09f,5.9f),new Vector3(14,.18f,.2f),Dark);
                Collision(root,"Roof boundary",new Vector3(0,1.2f,6),new Vector3(14,2.4f,.08f));
                for(int x=-6;x<=6;x+=2)for(int z=-5;z<=5;z+=2)a.Box(new Vector3(x,.006f,z),new Vector3(1.9f,.012f,.024f),Dark);
                for(int i=0;i<2;i++)Solid(a,root,"Wall roof utility",new Vector3(i==0?-5.2f:5.2f,.55f,-3.7f),new Vector3(1.5f,1.1f,1.25f),Steel);
                var rng=new System.Random(18018);
                for(int side=-1;side<=1;side+=2)for(int i=0;i<14;i++){
                    float x=side*(16+i%3*15),z=10+i*10,height=5+(float)rng.NextDouble()*14;
                    a.Box(new Vector3(x,-12+height*.5f,z),new Vector3(7,height,8),i%2==0?Steel:Concrete);
                    for(int floor=0;floor<(int)(height/2.5f);floor++)for(int col=0;col<3;col++)
                        a.Box(new Vector3(x-2.2f+col*2.2f,-10.8f+floor*2.5f,z-4.01f),new Vector3(1.15f,.9f,.035f),new Color(.13f,.26f,.34f));
                    a.Box(new Vector3(x,-12+height+.2f,z),new Vector3(7.3f,.4f,8.3f),Dark);
                }
                for(int i=0;i<12;i++){
                    float x=(i%4-1.5f)*5.2f,z=20+(i/4)*19+(i%2)*3;
                    float platform=-5.5f+(i%3)*2f;
                    a.Box(new Vector3(x,(-12+platform)*.5f,z),new Vector3(2.7f,platform+12,2.7f),Dark);
                    var target=Target(root,new Vector3(x,platform+.85f,z),paint,owned,40+i);
                    target.localScale=Vector3.one*1.6f;
                    // Keep targets front-facing and clearly artificial.
                    target.localRotation=Quaternion.Euler(12f,0,0);targets.Add(target);
                }
                for(int i=0;i<18;i++){float z=10+i*8f; a.Box(new Vector3(-9,-11.98f,z),new Vector3(.13f,.04f,4f),Amber);a.Box(new Vector3(9,-11.98f,z),new Vector3(.13f,.04f,4f),Amber);}
                // Far stylized horizon slabs.
                for(int i=0;i<14;i++){float x=-75+i*11;float height=8+i%5*4;a.Box(new Vector3(x,-12+height*.5f,143),new Vector3(9,height,9),new Color(.28f,.41f,.48f));}
            }else if(map==1){
                Shell(a,root,10,24);
                // Stylized indoor neon exhibit: individually modeled panels, lanes, frames and signage.
                for(int side=-1;side<=1;side+=2){
                    for(int i=0;i<9;i++){
                        float z=-1.5f+i*2.75f;
                        a.Box(new Vector3(side*4.85f,1.83f,z),new Vector3(.06f,1.9f,2.36f),Dark);
                        for(int k=0;k<5;k++)a.Box(new Vector3(side*4.80f,1.0f+k*.37f,z),new Vector3(.035f,.06f,2.19f),Steel);
                        a.Box(new Vector3(side*4.78f,2.83f,z),new Vector3(.04f,.045f,2.33f),Teal);
                    }
                }
                for(int i=0;i<5;i++){
                    float x=(i-2)*1.7f;
                    a.Box(new Vector3(x,.012f,11),new Vector3(.035f,.014f,22),Teal);
                    a.Box(new Vector3(x,.02f,-.7f),new Vector3(1.45f,.025f,.13f),Amber);
                    a.Box(new Vector3(x,.025f,2.5f),new Vector3(1.5f,.02f,.06f),Amber);
                    a.Box(new Vector3(x,2.65f,23.75f),new Vector3(1.32f,.19f,.08f),Teal);
                    a.Box(new Vector3(x,1.25f,23.72f),new Vector3(1.35f,2.1f,.09f),Dark);
                    if(i%2==0)targets.Add(Target(root,new Vector3(x,1.25f,20-i),paint,owned,i+1));
                    else targets.Add(Target(root,new Vector3(x,1.25f,11+i),paint,owned,i+1));
                }
                for(int i=0;i<4;i++){
                    float x=(i-1.5f)*2.15f;
                    Solid(a,root,"Booth divider",new Vector3(x,1.05f,-1.25f),new Vector3(.09f,2.10f,1.7f),Dark);
                    a.Box(new Vector3(x,1.95f,-1.25f),new Vector3(.13f,.055f,1.72f),Teal);
                    a.Box(new Vector3(x,.42f,-1.25f),new Vector3(.12f,.045f,1.72f),Amber);
                }
                for(int i=0;i<4;i++){
                    float x=(i-1.5f)*2.15f;
                    targets.Add(Target(root,new Vector3(x,1.2f,5.5f+i*.8f),paint,owned,10+i));
                }
                a.Box(new Vector3(0,2.78f,23.56f),new Vector3(8.9f,.72f,.12f),Dark);
                a.Box(new Vector3(0,3.13f,23.49f),new Vector3(8.8f,.035f,.03f),Teal);
                Label(root,"SKUNKJAM  /  NEON RANGE",new Vector3(0,2.86f,23.47f),6,White);
                Label(root,"01     •     02     •     03     •     04     •     05",new Vector3(0,2.53f,23.47f),3,Teal);
            }else{
                Shell(a,root,18,20);
                // Authored freight scenery with asymmetric passages, panel ribs, crate frames and signs.
                for(int side=-1;side<=1;side+=2){
                    for(int i=0;i<3;i++){
                        float x=side*(5.8f+(i%2)*.8f),z=2.5f+i*6.1f;
                        Vector3 p=new Vector3(x,1.12f,z);
                        Solid(a,root,"Wall freight container",p,new Vector3(2.5f,2.24f,4.5f),i%2==0?Steel:Wood);
                        for(int j=0;j<10;j++){float zz=z-2.1f+j*.46f;a.Box(new Vector3(x-side*1.27f,1.12f,zz),new Vector3(.06f,2.05f,.08f),Dark);}
                        foreach(float zz in new[]{z-2.28f,z+2.28f})a.Box(new Vector3(x,1.12f,zz),new Vector3(2.62f,.13f,.11f),Amber);
                        Label(root,"FREIGHT  "+(i+1),new Vector3(x,1.8f,z-2.33f),2.4f,White);
                    }
                }
                for(int i=0;i<7;i++){
                    float x=(i%2==0?-1:1)*(2.2f+(i%3)*.43f),z=3+i*2.15f;Vector3 p=new Vector3(x,.54f,z);
                    Solid(a,root,"Crate cover",p,new Vector3(1.30f,1.08f,1.15f),Wood);
                    foreach(float sign in new[]{-1f,1f}){a.Box(p+new Vector3(sign*.64f,0,-.59f),new Vector3(.12f,1.11f,.06f),Dark);a.Box(p+new Vector3(0,sign*.52f,-.59f),new Vector3(1.37f,.11f,.06f),Dark);}
                }
                for(int i=0;i<6;i++)targets.Add(Target(root,new Vector3((i%2==0?-1:1)*(1.1f+(i%3)*1.05f),1.35f,5+i*2.3f),paint,owned,20+i));
                a.Box(new Vector3(0,2.95f,19.77f),new Vector3(8,.33f,.07f),Dark);
                Label(root,"FREIGHT DEPOT  /  02",new Vector3(0,2.93f,19.68f),5,Amber);
            }
            Render(root,Names[map]+" custom scenery",a,paint,owned);
        }
    }
}
