using System;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using UnityEngine.Rendering;

namespace CardboardXR.Demos
{
    // Pixel stencil/depth, not a skeleton proxy or low-resolution triangle grid.
    // If the provider cannot supply synchronized images, leave the camera and UI intact.
    [DefaultExecutionOrder(200)]
    public sealed class SkunkJamMeasuredDepth:MonoBehaviour
    {
        public ARCameraManager CameraManager;
        public AROcclusionManager OcclusionManager;
        public Material DepthMaterial;
        CoreServices core;
        MeshRenderer mask;
        Material material;
        long checkedStamp;
        bool valid;
        void Start()
        {
            core=CoreServices.Instance;
            if(core==null)return;
            if(CameraManager==null||OcclusionManager==null||DepthMaterial==null||!DepthMaterial.shader.isSupported){core.Passthrough.SetMeasuredDepthStatus("Pixel depth unavailable");return;}
            var screen=core.Passthrough.CameraScreen;
            if(screen==null||!screen.TryGetComponent<MeshFilter>(out var filter))return;
            var go=new GameObject("Pixel occlusion (depth only)");
            go.layer=screen.gameObject.layer;
            go.transform.SetParent(screen.transform,false);
            go.AddComponent<MeshFilter>().sharedMesh=filter.sharedMesh;
            mask=go.AddComponent<MeshRenderer>();
            material=new Material(DepthMaterial);mask.sharedMaterial=material;
            mask.shadowCastingMode=ShadowCastingMode.Off;mask.receiveShadows=false;mask.enabled=false;
        }
        bool Requested=>core!=null&&SkunkJamRuntime.Instance!=null&&SkunkJamRuntime.Instance.Occlusion&&SkunkJamRuntime.Instance.DepthBudgetAvailable&&
            core.Passthrough.IsOn&&core.Fusion.IsArTracking&&!SkunkJamRuntime.Instance.NativeScanActive;
        void Update()
        {
            if(core==null||mask==null)return;
            bool human=Requested&&!core.Passthrough.SupportsMeasuredDepth&&core.Passthrough.SupportsPeopleDepth;
            if(Requested&&!OcclusionManager.enabled)OcclusionManager.enabled=true;
            if(!OcclusionManager.enabled)return;
            var preference=human?OcclusionPreferenceMode.PreferHumanOcclusion:Requested?OcclusionPreferenceMode.PreferEnvironmentOcclusion:OcclusionPreferenceMode.NoOcclusion;
            if(OcclusionManager.requestedOcclusionPreferenceMode!=preference)OcclusionManager.requestedOcclusionPreferenceMode=preference;
            var depth=human?HumanSegmentationDepthMode.Best:HumanSegmentationDepthMode.Disabled;
            var stencil=human?HumanSegmentationStencilMode.Best:HumanSegmentationStencilMode.Disabled;
            if(OcclusionManager.requestedHumanDepthMode!=depth)OcclusionManager.requestedHumanDepthMode=depth;
            if(OcclusionManager.requestedHumanStencilMode!=stencil)OcclusionManager.requestedHumanStencilMode=stencil;
        }
        void LateUpdate()
        {
            if(core==null||mask==null)return;
            mask.enabled=false;
            var pass=core.Passthrough;
            if(!Requested||!OcclusionManager.enabled||!pass.CameraScreen.enabled||pass.CameraFrameAge>.15f)
            {checkedStamp=0;valid=false;pass.SetMeasuredDepthStatus("Depth off / unavailable");return;}
            bool lidar=pass.SupportsMeasuredDepth;
            bool people=!lidar&&pass.SupportsPeopleDepth;
            if(!lidar&&!people){pass.SetMeasuredDepthStatus("No supported depth");return;}
            long stamp=pass.CameraTimestampNs;
            if(stamp<=0)return;
            if(checkedStamp!=stamp)
            {
                checkedStamp=stamp;valid=false;
                if(lidar)
                {
                    if(OcclusionManager.TryAcquireEnvironmentDepthCpuImage(out var image))
                        using(image)valid=Fresh(image.timestamp,stamp);
                }
                else
                {
                    bool depthOk=false,stencilOk=false;
                    if(OcclusionManager.TryAcquireHumanDepthCpuImage(out var depthImage))
                        using(depthImage)depthOk=Fresh(depthImage.timestamp,stamp);
                    if(OcclusionManager.TryAcquireHumanStencilCpuImage(out var stencilImage))
                        using(stencilImage)stencilOk=Fresh(stencilImage.timestamp,stamp);
                    valid=depthOk&&stencilOk;
                }
            }
            if(!valid){pass.SetMeasuredDepthStatus("Waiting for synchronized depth");return;}
            var depth=lidar?OcclusionManager.environmentDepthTexture:OcclusionManager.humanDepthTexture;
            var stencil=people?OcclusionManager.humanStencilTexture:null;
            if(depth==null||(people&&stencil==null))return;
            material.SetTexture("_MetricDepth",depth);
            if(stencil!=null)material.SetTexture("_HumanStencil",stencil);
            material.SetMatrix("_CameraUv",pass.CameraImageUv);
            var t=CameraManager.transform;
            material.SetVector("_CaptureOrigin",new Vector4(t.position.x,t.position.y,t.position.z,1));
            material.SetVector("_CaptureForward",new Vector4(t.forward.x,t.forward.y,t.forward.z,0));
            material.SetFloat("_UseStencil",people?1f:0f);
            mask.enabled=true;
            pass.SetMeasuredDepthStatus(people?"People pixel depth (experimental)":"LiDAR pixel depth");
        }
        static bool Fresh(double timestamp,long stamp)=>Math.Abs(timestamp-stamp*1e-9)<=.055;
        void OnDestroy(){if(mask!=null)Destroy(mask.gameObject);if(material!=null)Destroy(material);}
    }
}
