using System;
using System.Collections.Generic;
using CardboardXR.Hands;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.ARFoundation;

namespace CardboardXR.Demos
{
    // An optional, independent, colorless depth renderer. The original camera color
    // shader is never changed. Every vertex comes from a timestamp-matched LiDAR sample.
    // No skeleton capsules, extrapolated furniture, or triangles across depth edges.
    public sealed class SkunkJamMeasuredDepth : MonoBehaviour
    {
        public ARCameraManager CameraManager;
        public AROcclusionManager OcclusionManager;
        public Material DepthMaterial;
        const int Width=80, Height=60;
        readonly DepthSampler sampler=new();
        readonly Vector3[] points=new Vector3[Width*Height];
        readonly bool[] valid=new bool[Width*Height];
        readonly List<int> indices=new((Width-1)*(Height-1)*6);
        Mesh mesh;
        MeshRenderer renderer;
        GameObject depthRoot;
        CoreServices core;
        long lastTimestamp;
        float lastGood=-100f,nextAttempt;
        void Start()
        {
            core=CoreServices.Instance;
            if(CameraManager==null||OcclusionManager==null||DepthMaterial==null)return;
            depthRoot=new GameObject("Optional measured LiDAR occlusion");
            depthRoot.transform.SetParent(CameraManager.transform,false);
            mesh=new Mesh{name="Timestamp matched scene depth"};mesh.MarkDynamic();
            depthRoot.AddComponent<MeshFilter>().sharedMesh=mesh;
            renderer=depthRoot.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=DepthMaterial;
            renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;renderer.enabled=false;
            CameraManager.frameReceived+=OnFrame;
        }
        bool Wanted=>core!=null&&SkunkJamRuntime.Instance!=null&&SkunkJamRuntime.Instance.Occlusion&&
            core.Passthrough.IsOn&&core.Passthrough.SupportsMeasuredDepth&&core.Fusion.IsArTracking&&
            !SkunkJamRuntime.Instance.NativeScanActive&&DepthMaterial!=null&&DepthMaterial.shader.isSupported;
        void Update()
        {
            if(core==null||renderer==null)return;
            if(!Wanted)
            {
                renderer.enabled=false;
                core.Passthrough.SetMeasuredDepthStatus(SkunkJamRuntime.Instance!=null&&SkunkJamRuntime.Instance.Occlusion?
                    "LiDAR depth unavailable":"Depth off");
                return;
            }
            if(!OcclusionManager.enabled)OcclusionManager.enabled=true;
            if(Time.unscaledTime-lastGood>.16f)
            {renderer.enabled=false;core.Passthrough.SetMeasuredDepthStatus("Waiting for synchronized LiDAR");}
        }
        void OnFrame(ARCameraFrameEventArgs args)
        {
            if(!Wanted||renderer==null||!OcclusionManager.enabled||!args.timestampNs.HasValue||
               !args.displayMatrix.HasValue||Time.unscaledTime<nextAttempt)return;
            long stamp=args.timestampNs.Value;
            if(stamp==lastTimestamp)return;
            lastTimestamp=stamp;nextAttempt=Time.unscaledTime+1f/20f;
            if(!sampler.TryTake(OcclusionManager,stamp)||!CameraManager.TryGetIntrinsics(out var k))return;
            if(k.focalLength.x<1||k.focalLength.y<1)return;
            HandGeometry.ImageAxesOnScreen(args.displayMatrix.Value,out var imageX,out var imageY);
            indices.Clear();
            for(int y=0;y<Height;y++)for(int x=0;x<Width;x++)
            {
                int i=y*Width+x;
                var uv=new Vector2((x+.5f)/Width,(y+.5f)/Height);
                valid[i]=sampler.TrySample(uv,0,1,out float d,out _)&&d>=.12f&&d<=8f;
                if(!valid[i]){points[i]=Vector3.zero;continue;}
                float rawX=(uv.x*k.resolution.x-k.principalPoint.x)*d/k.focalLength.x;
                float rawY=(uv.y*k.resolution.y-k.principalPoint.y)*d/k.focalLength.y;
                var xy=imageX*rawX+imageY*rawY;
                points[i]=new Vector3(xy.x,xy.y,d);
            }
            for(int y=0;y<Height-1;y++)for(int x=0;x<Width-1;x++)
            {
                int a=y*Width+x,b=a+1,c=a+Width,d=c+1;
                Triangle(a,b,c);Triangle(b,d,c);
            }
            if(indices.Count==0){renderer.enabled=false;return;}
            mesh.Clear(false);mesh.SetVertices(points);mesh.SetTriangles(indices,0,false);mesh.RecalculateBounds();
            lastGood=Time.unscaledTime;renderer.enabled=true;
            core.Passthrough.SetMeasuredDepthStatus("Measured LiDAR depth (experimental)");
        }
        void Triangle(int a,int b,int c)
        {
            if(!valid[a]||!valid[b]||!valid[c])return;
            float min=Mathf.Min(points[a].z,points[b].z,points[c].z);
            float max=Mathf.Max(points[a].z,points[b].z,points[c].z);
            if(max-min>.045f+.035f*min)return;
            indices.Add(a);indices.Add(b);indices.Add(c);
        }
        void OnDestroy()
        {
            if(CameraManager!=null)CameraManager.frameReceived-=OnFrame;
            if(mesh!=null)Destroy(mesh);
            if(depthRoot!=null)Destroy(depthRoot);
        }
    }
}
