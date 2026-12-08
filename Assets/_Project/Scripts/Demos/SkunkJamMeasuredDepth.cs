using System;
using System.Collections.Generic;
using CardboardXR.Hands;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using Unity.Collections;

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
        float[] humanDepth=Array.Empty<float>();
        byte[] humanStencil=Array.Empty<byte>();
        int dw,dh,sw,sh;
        bool human;
        Mesh handMesh;MeshRenderer handRenderer;
        readonly List<Vector3> handVertices=new(512);
        readonly List<int> handIndices=new(1500);
        int lastHand=-1;
        float lastHandTime=-100f;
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
            var handRoot=new GameObject("Tracked hand depth proxy");handRoot.transform.SetParent(depthRoot.transform,false);
            handMesh=new Mesh{name="Hand silhouette depth proxy"};handMesh.MarkDynamic();
            handRoot.AddComponent<MeshFilter>().sharedMesh=handMesh;handRenderer=handRoot.AddComponent<MeshRenderer>();
            handRenderer.sharedMaterial=DepthMaterial;handRenderer.shadowCastingMode=ShadowCastingMode.Off;handRenderer.receiveShadows=false;handRenderer.enabled=false;
            CameraManager.frameReceived+=OnFrame;
        }
        bool Wanted=>core!=null&&SkunkJamRuntime.Instance!=null&&SkunkJamRuntime.Instance.Occlusion&&
            core.Passthrough.IsOn&&core.Fusion.IsArTracking&&
            !SkunkJamRuntime.Instance.NativeScanActive&&DepthMaterial!=null&&DepthMaterial.shader.isSupported;
        void Update()
        {
            if(core==null||renderer==null)return;
            if(!Wanted)
            {
                renderer.enabled=false;if(handRenderer!=null)handRenderer.enabled=false;
                if(OcclusionManager!=null&&OcclusionManager.enabled)
                {OcclusionManager.requestedHumanDepthMode=HumanSegmentationDepthMode.Disabled;OcclusionManager.requestedHumanStencilMode=HumanSegmentationStencilMode.Disabled;}
                core.Passthrough.SetMeasuredDepthStatus("Depth off or tracking unavailable");
                return;
            }
            if(!OcclusionManager.enabled)OcclusionManager.enabled=true;
            human=!core.Passthrough.SupportsMeasuredDepth&&core.Passthrough.SupportsPeopleDepth;
            if(human)
            {
                if(OcclusionManager.requestedHumanDepthMode!=HumanSegmentationDepthMode.Fastest)
                    OcclusionManager.requestedHumanDepthMode=HumanSegmentationDepthMode.Fastest;
                if(OcclusionManager.requestedHumanStencilMode!=HumanSegmentationStencilMode.Fastest)
                    OcclusionManager.requestedHumanStencilMode=HumanSegmentationStencilMode.Fastest;
            }
            if(Time.unscaledTime-lastGood>.16f)renderer.enabled=false;
            UpdateHandProxy();
            core.Passthrough.SetMeasuredDepthStatus(renderer.enabled?(human?"People depth":"LiDAR depth")+(handRenderer.enabled?" + hand proxy":""):handRenderer.enabled?"Tracked hand proxy":"Waiting for depth");
        }
        void OnFrame(ARCameraFrameEventArgs args)
        {
            if(!Wanted||renderer==null||!OcclusionManager.enabled||!args.timestampNs.HasValue||
               !args.displayMatrix.HasValue||Time.unscaledTime<nextAttempt)return;
            long stamp=args.timestampNs.Value;
            if(stamp==lastTimestamp)return;
            lastTimestamp=stamp;nextAttempt=Time.unscaledTime+1f/20f;
            if(!CameraManager.TryGetIntrinsics(out var k))return;
            if(human){if(!TakeHuman(stamp))return;}
            else if(!core.Passthrough.SupportsMeasuredDepth||!sampler.TryTake(OcclusionManager,stamp))return;
            if(k.focalLength.x<1||k.focalLength.y<1)return;
            HandGeometry.ImageAxesOnScreen(args.displayMatrix.Value,out var imageX,out var imageY);
            indices.Clear();
            for(int y=0;y<Height;y++)for(int x=0;x<Width;x++)
            {
                int i=y*Width+x;
                var uv=new Vector2((x+.5f)/Width,(y+.5f)/Height);
                float d;
                valid[i]=(human?SampleHuman(uv,out d):sampler.TrySample(uv,0,1,out d,out _))&&d>=.12f&&d<=8f;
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
            core.Passthrough.SetMeasuredDepthStatus(human?"Estimated people depth":"Measured LiDAR depth");
        }
        bool TakeHuman(long stamp)
        {
            if(!OcclusionManager.TryAcquireHumanDepthCpuImage(out var depth))return false;
            using(depth)
            {
                if(depth.format!=XRCpuImage.Format.DepthFloat32||Math.Abs(depth.timestamp-stamp*1e-9)>.10)return false;
                dw=depth.width;dh=depth.height;
                if(humanDepth.Length!=dw*dh)humanDepth=new float[dw*dh];
                var p=depth.GetPlane(0);var values=p.data.Reinterpret<float>(1);
                for(int y=0;y<dh;y++)NativeArray<float>.Copy(values,y*p.rowStride/4,humanDepth,y*dw,dw);
            }
            if(!OcclusionManager.TryAcquireHumanStencilCpuImage(out var stencil))return false;
            using(stencil)
            {
                if(stencil.format!=XRCpuImage.Format.OneComponent8||Math.Abs(stencil.timestamp-stamp*1e-9)>.10)return false;
                sw=stencil.width;sh=stencil.height;if(humanStencil.Length!=sw*sh)humanStencil=new byte[sw*sh];
                var p=stencil.GetPlane(0);
                for(int y=0;y<sh;y++)for(int x=0;x<sw;x++)humanStencil[y*sw+x]=p.data[y*p.rowStride+x*p.pixelStride];
            }
            return true;
        }
        bool SampleHuman(Vector2 uv,out float d)
        {
            d=0;if(dw==0||sw==0)return false;
            int ix=Mathf.Clamp((int)(uv.x*sw),0,sw-1),iy=Mathf.Clamp((int)(uv.y*sh),0,sh-1);
            if(humanStencil[iy*sw+ix]<1)return false;
            d=humanDepth[Mathf.Clamp((int)(uv.y*dh),0,dh-1)*dw+Mathf.Clamp((int)(uv.x*dw),0,dw-1)];
            return !float.IsNaN(d)&&!float.IsInfinity(d);
        }
        // The body segmentation model may miss an isolated hand. This is a
        // conservative depth-only silhouette based on the existing 21 hand joints,
        // not a claim of measured per-pixel hand geometry.
        void UpdateHandProxy()
        {
            var tracker=core.HandTracker;
            if(handRenderer==null||tracker==null||!tracker.IsTracking||!tracker.ShapeFits||tracker.Presence<.7f)
            {if(handRenderer!=null)handRenderer.enabled=false;return;}
            if(lastHand==tracker.ResultCount){handRenderer.enabled=Time.unscaledTime-lastHandTime<.15f;return;}
            lastHand=tracker.ResultCount;lastHandTime=Time.unscaledTime;
            var j=tracker.Joints;var space=depthRoot.transform;
            handVertices.Clear();handIndices.Clear();
            Vector3[] q=new Vector3[21];
            for(int i=0;i<21;i++)q[i]=space.InverseTransformPoint(j[i]);
            if(q[0].z<.12f||q[9].z>1.5f){handRenderer.enabled=false;return;}
            float palm=Mathf.Clamp(Vector3.Distance(q[5],q[17]),.045f,.105f);
            // Palm fan with modest margins; no extrapolated wrist or arm.
            int[] hull={0,1,5,9,13,17};
            for(int i=1;i<hull.Length-1;i++)AddHandTriangle(q[hull[0]],q[hull[i]],q[hull[i+1]]);
            int[] starts={1,5,9,13,17};
            foreach(int first in starts)
                for(int i=first;i<first+3;i++)
                    Segment(q[i],q[i+1],palm*(i==first?.105f:i==first+1?.086f:.065f));
            Segment(q[0],q[5],palm*.12f);Segment(q[0],q[17],palm*.12f);
            handMesh.Clear(false);handMesh.SetVertices(handVertices);handMesh.SetTriangles(handIndices,0,false);handMesh.RecalculateBounds();
            handRenderer.enabled=handIndices.Count>0;
        }
        void AddHandTriangle(Vector3 a,Vector3 b,Vector3 c)
        {
            int i=handVertices.Count;handVertices.Add(a);handVertices.Add(b);handVertices.Add(c);
            handIndices.Add(i);handIndices.Add(i+1);handIndices.Add(i+2);
        }
        void Segment(Vector3 a,Vector3 b,float r)
        {
            var line=b-a;if(line.sqrMagnitude<.00001f)return;
            var side=Vector3.Cross(line,(a+b)*.5f).normalized*r;
            if(side.sqrMagnitude<.0000001f)side=Vector3.right*r;
            AddHandTriangle(a-side,b-side,b+side);AddHandTriangle(a-side,b+side,a+side);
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
            if(mesh!=null)Destroy(mesh);if(handMesh!=null)Destroy(handMesh);
            if(depthRoot!=null)Destroy(depthRoot);
        }
    }
}
