using System.Collections.Generic;
using System.Runtime.InteropServices;
using CardboardXR.Stereo;
using CardboardXR.Hands;
using UnityEngine;
using UnityEngine.Rendering;

namespace CardboardXR.Demos
{
    // Shared controls stay in Core across additive scene transitions.
    public sealed class SkunkJamRuntime : MonoBehaviour
    {
        public Material HandMask;
        public static SkunkJamRuntime Instance { get; private set; }
        public int Profile { get; private set; } = 1;
        public string ProfileName => new[] {"Cool", "Balanced", "Quality"}[Profile];
        public float FPS { get; private set; }
        public string ThermalLabel => new[] {"Nominal", "Fair", "Serious", "Critical"}[Mathf.Clamp(thermal,0,3)];
        public bool Occlusion { get; private set; } = true;
        public bool NativeScanActive { get; set; }
        int thermal, applied = -1;
        float nextCheck, nextFps, accumulated;
        int frames;
        Mesh mesh;
        MeshRenderer maskRenderer;
        readonly List<Vector3> verts = new(180);
        readonly List<int> tris = new(600);
        static readonly int[] bones = {0,1,1,2,2,3,3,4,0,5,5,6,6,7,7,8,5,9,9,10,10,11,11,12,9,13,13,14,14,15,15,16,13,17,17,18,18,19,19,20,0,17};
#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern int SkunkJamThermalState();
#endif
        void Awake()
        {
            Instance = this;
            Profile = Mathf.Clamp(PlayerPrefs.GetInt("SkunkJam.Profile",1),0,2);
            Occlusion = PlayerPrefs.GetInt("SkunkJam.Occlusion",1)!=0;
        }
        void Start()
        {
            if (false && HandMask != null)
            {
                var go = new GameObject("Estimated hand depth mask");
                go.transform.SetParent(transform,false);
                mesh = new Mesh {name="SkunkJam Hand Depth"};
                mesh.MarkDynamic();
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                maskRenderer = go.AddComponent<MeshRenderer>();
                maskRenderer.sharedMaterial = HandMask;
                maskRenderer.shadowCastingMode = ShadowCastingMode.Off;
                maskRenderer.receiveShadows = false;
                maskRenderer.enabled = false;
            }
            CoreServices.Instance?.Passthrough.SetDepthEnabled(Occlusion);
            Apply();
        }
        public void RefreshProfile(){applied=-1;Apply();}
        public void CycleProfile()
        {
            Profile=(Profile+1)%3;
            PlayerPrefs.SetInt("SkunkJam.Profile",Profile);
            applied=-1;
            Apply();
        }
        public void ToggleOcclusion()
        {
            Occlusion=!Occlusion;
            CoreServices.Instance?.Passthrough.SetDepthEnabled(Occlusion);
            PlayerPrefs.SetInt("SkunkJam.Occlusion",Occlusion?1:0);
        }
        void Apply()
        {
            var core=CoreServices.Instance;
            if(core==null || NativeScanActive) return;
            int effective=thermal>=2?0:Profile;
            if(applied==effective)return;
            applied=effective;
            int fps=effective==0?30:60;
            float scale=effective==0?0.65f:effective==1?0.8f:1f;
            core.Rig.SetSkunkJamQuality(fps,scale);
            core.HandTracker.SetSkunkJamRate(effective==0?15:effective==1?24:30);
            Debug.Log($"[SkunkJam] Profile {effective}; target {fps} fps; render scale {scale}");
        }
        void Update()
        {
            accumulated+=Time.unscaledDeltaTime;frames++;
            if(accumulated>=0.8f){FPS=frames/accumulated;frames=0;accumulated=0;}
            if(NativeScanActive)return;
            if(Time.unscaledTime>=nextCheck)
            {
                nextCheck=Time.unscaledTime+2f;
#if UNITY_IOS && !UNITY_EDITOR
                thermal=Mathf.Clamp(SkunkJamThermalState(),0,3);
#endif
                Apply();
                // On a seriously hot phone Unity may enforce a lower target too.
                var core=CoreServices.Instance;
                if(core!=null)core.HandTracker.SetSkunkJamRate(thermal>=2?15:Profile==0?15:Profile==1?24:30);
            }
        }
        void LateUpdate()
        {
            if(maskRenderer==null)return;
            var c=CoreServices.Instance;
            bool valid=Occlusion && c!=null && c.Passthrough.IsOn && c.HandTracker.isActiveAndEnabled &&
                c.HandTracker.IsTracking && c.HandTracker.ShapeFits && c.HandTracker.Presence>=0.7f;
            maskRenderer.enabled=valid;
            if(!valid)return;
            var j=c.HandTracker.Joints;
            verts.Clear();tris.Clear();
            var t=maskRenderer.transform;
            // Approximate visible hand depth, not a pixel-accurate silhouette. No collision volumes.
            // A conservative size reduces accidental holes in the virtual image.
            for(int i=0;i<bones.Length;i+=2)
            {
                int a=bones[i], b=bones[i+1];
                Tube(t.InverseTransformPoint(j[a]),t.InverseTransformPoint(j[b]),a==0?0.014f:0.008f);
            }
            Palm(t,j,0,5,9);Palm(t,j,0,9,13);Palm(t,j,0,13,17);
            mesh.Clear();mesh.SetVertices(verts);mesh.SetTriangles(tris,0);mesh.RecalculateBounds();
        }
        void Palm(Transform t,Vector3[] j,int a,int b,int c)
        {
            int n=verts.Count;verts.Add(t.InverseTransformPoint(j[a]));verts.Add(t.InverseTransformPoint(j[b]));
            verts.Add(t.InverseTransformPoint(j[c]));tris.Add(n);tris.Add(n+1);tris.Add(n+2);
        }
        void Tube(Vector3 a,Vector3 b,float r)
        {
            var axis=b-a;if(axis.sqrMagnitude<0.000001f)return;
            axis.Normalize();
            var x=Vector3.Cross(axis,Mathf.Abs(axis.y)<0.9f?Vector3.up:Vector3.right).normalized;
            var y=Vector3.Cross(axis,x);int n=verts.Count;
            for(int k=0;k<6;k++){float theta=k*Mathf.PI/3f;var v=r*(x*Mathf.Cos(theta)+y*Mathf.Sin(theta));verts.Add(a+v);verts.Add(b+v);}
            for(int k=0;k<6;k++){int i=n+2*k,h=n+2*((k+1)%6);tris.Add(i);tris.Add(h);tris.Add(i+1);tris.Add(i+1);tris.Add(h);tris.Add(h+1);}
        }
        void OnDestroy(){if(mesh!=null)Destroy(mesh);if(Instance==this)Instance=null;}
    }
}
