using System;
using System.Runtime.InteropServices;
using CardboardXR.Hands;
using CardboardXR.Stereo;
using CardboardXR.UI;
using TMPro;
using Unity.Collections;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace CardboardXR.Demos.TagLab
{
    // Phone-only optical tracking of a neutral, rigid five-face fiducial object.
    public sealed class TagLabDemo : Demo
    {
#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern int SJTagDetect(byte[] rgba, int w, int h, float fx, float fy, float cx, float cy, float size, [Out] float[] results, int capacity);
        [DllImport("__Internal")] static extern void SJTagRelease();
#endif
        const int Stride = 14;
        readonly float[] results = new float[5 * Stride];
        readonly Pose[] candidates = new Pose[5];
        readonly float[] weights = new float[5];
        readonly int[] ids = new int[5];
        CoreServices core;
        ARCameraManager manager;
        ArPoseSource ar;
        NativeArray<byte> pixels;
        byte[] buffer;
        Vector2 imageX, imageY;
        bool axes, initialized, live, wasLive, recentered;
        float next, last = -100, fps, countStart, ms;
        int frames, seen, accepted, losses, recoveries;
        string idText = "-", note = "Waiting for AR camera.";
        long imageStamp;
        Pose filtered, raw;
        Quaternion recenter = Quaternion.identity;
        GameObject visual;
        Material material;
        TMP_Text status;
        RectTransform panel;
        // Defaults based on the printed 60 mm panels and reported 47.2 mm optical black square.
        float tagSize = .0472f, cubeSize = .060f;
        int axisVariant;
        bool active;

        public override void OnDemoEnter(CoreServices services)
        {
            core = services; active = true;
            core.Placer.ObjectPrefab = null;
            manager = FindFirstObjectByType<ARCameraManager>();
            ar = FindFirstObjectByType<ArPoseSource>();
            tagSize = Mathf.Clamp(PlayerPrefs.GetFloat("TagLabMarkerMm", 47.2f), 25, 100)/1000;
            cubeSize = Mathf.Clamp(PlayerPrefs.GetFloat("TagLabCubeMm", 60f), 30, 120)/1000;
            axisVariant = PlayerPrefs.GetInt("TagLabAxes",0);
            if (manager != null) manager.frameReceived += OnCamera;
            panel = WorldUi.Panel("Tag tracking",transform,new Vector2(520,350),1.3f);
            WorldUi.PlaceInFront(panel,core.Head,1.3f,12f);
            M3.Text("Title",panel,"APRILTAG / PHONE-ONLY",M3Theme.Type.TitleLarge,new Vector2(0,150),new Vector2(500,36));
            status = M3.Text("Status",panel,"",M3Theme.Type.BodyMedium,new Vector2(0,52),new Vector2(500,150));
            M3.Button("Recenter",panel,"Recenter controller",M3Button.Variant.Filled,new Vector2(-115,-43),Recenter,width:220);
            M3.Button("Reset",panel,"Reset orientation",M3Button.Variant.Outlined,new Vector2(120,-43),()=>{recenter=Quaternion.identity;recentered=false;},width:220);
            M3.Button("Axis",panel,"Camera axes",M3Button.Variant.Outlined,new Vector2(-145,-102),CycleAxes,width:190);
            M3.Button("Panel",panel,"Move panel",M3Button.Variant.Outlined,new Vector2(110,-102),()=>WorldUi.PlaceInFront(panel,core.Head,1.3f,12f),width:190);
            M3.Button("Lobby",panel,"Lobby",M3Button.Variant.Outlined,new Vector2(0,-150),()=>core.Demos.ExitToLobby(),width:150);
            visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
            visual.name = "Tracked fiducial cube";
            visual.transform.SetParent(transform);
            visual.transform.localScale = Vector3.one*cubeSize;
            Destroy(visual.GetComponent<Collider>());
            material = new Material(Shader.Find("Universal Render Pipeline/Unlit")) {color = new Color(.15f,.85f,1f)};
            visual.GetComponent<Renderer>().material=material;
            // Axis tabs make orientation observable, rather than relying on a symmetric cube.
            AddAxis(Vector3.forward, new Color(.25f,.6f,1f));
            AddAxis(Vector3.up, new Color(.3f,1f,.4f));
            AddAxis(Vector3.right, new Color(1f,.3f,.3f));
            visual.SetActive(false);
            countStart = Time.unscaledTime;
        }
        void AddAxis(Vector3 axis, Color color)
        {
            var o=GameObject.CreatePrimitive(PrimitiveType.Cube);
            o.name="Orientation axis";
            o.transform.SetParent(visual.transform,false);
            o.transform.localPosition=axis*.75f;
            o.transform.localRotation=Quaternion.FromToRotation(Vector3.forward,axis);
            o.transform.localScale=new Vector3(.12f,.12f,.65f);
            Destroy(o.GetComponent<Collider>());
            var m=new Material(material){color=color};
            o.GetComponent<Renderer>().material=m;
        }
        void OnCamera(ARCameraFrameEventArgs args)
        {
            if (axisVariant >= 1 && axisVariant <= 8)
            {
                HandGeometry.ImageAxesVariant(axisVariant,out imageX,out imageY);
                axes=true;
            }
            else if(args.displayMatrix.HasValue)
            {
                HandGeometry.ImageAxesOnScreen(args.displayMatrix.Value,out imageX,out imageY);
                axes=true;
            }
        }
        void CycleAxes()
        {
            axisVariant=(axisVariant+1)%9;
            PlayerPrefs.SetInt("TagLabAxes",axisVariant);
            axes=initialized=live=false; last=-100; recentered=false; recenter=Quaternion.identity;
            note="Camera axis variant changed. Verify physical X/Y/Z.";
        }
        void Recenter()
        {
            if (!live || Time.unscaledTime-last>.12f){note="Show a tag before recentering.";return;}
            // Orientation calibration only; the optical position stays measured, not head-locked.
            recenter=Quaternion.Inverse(filtered.rotation)*core.Head.rotation;
            recentered=true; note="Controller orientation aligned to view.";
        }
        public static Pose Face(int id,float half)
        {
            switch(id)
            {
                case 0: return new Pose(Vector3.forward*half,Quaternion.LookRotation(Vector3.back,Vector3.up));
                case 1: return new Pose(Vector3.left*half,Quaternion.LookRotation(Vector3.right,Vector3.up));
                case 2: return new Pose(Vector3.right*half,Quaternion.LookRotation(Vector3.left,Vector3.up));
                case 3: return new Pose(Vector3.back*half,Quaternion.LookRotation(Vector3.forward,Vector3.up));
                case 4: return new Pose(Vector3.up*half,Quaternion.LookRotation(Vector3.down,Vector3.back));
                default: throw new ArgumentOutOfRangeException(nameof(id));
            }
        }
        public static Pose CenterFromFace(Pose observed, Pose face)
        {
            var rot=observed.rotation*Quaternion.Inverse(face.rotation);
            return new Pose(observed.position-rot*face.position,rot);
        }
        Vector3 Optical(float x,float y,float z)
        {
            var across=imageX*x+imageY*y;
            return new Vector3(across.x,across.y,z);
        }
        static bool Finite(float n)=>!float.IsNaN(n)&&!float.IsInfinity(n);
        bool ReadFrame()
        {
#if UNITY_IOS && !UNITY_EDITOR
            if(!axes||manager==null||ar==null||!core.Fusion.IsArTracking||!ar.TryGetLatest(out var sample)
                ||!manager.TryGetIntrinsics(out var k)||!manager.TryAcquireLatestCpuImage(out var image))return false;
            using(image)
            {
                var stamp=(long)Math.Round(image.timestamp*1e9);
                if(stamp==imageStamp || Math.Abs(stamp-sample.timestampNs)>50000000L)return false;
                imageStamp=stamp;
                var divisor=Mathf.Max(1,Mathf.CeilToInt(image.width/960f));
                int w=image.width/divisor,h=image.height/divisor;
                var p=new XRCpuImage.ConversionParams{inputRect=new RectInt(0,0,image.width,image.height),
                    outputDimensions=new Vector2Int(w,h),outputFormat=TextureFormat.RGBA32,transformation=XRCpuImage.Transformation.None};
                int length=w*h*4;
                if(!pixels.IsCreated||pixels.Length!=length)
                {
                    if(pixels.IsCreated)pixels.Dispose();
                    pixels=new NativeArray<byte>(length,Allocator.Persistent);
                    buffer=new byte[length];
                }
                image.Convert(p,pixels);pixels.CopyTo(buffer);
                float sx=(float)w/k.resolution.x,sy=(float)h/k.resolution.y;
                var start=Time.realtimeSinceStartup;
                int n=SJTagDetect(buffer,w,h,k.focalLength.x*sx,k.focalLength.y*sy,
                    k.principalPoint.x*sx,k.principalPoint.y*sy,tagSize,results,5);
                ms=(Time.realtimeSinceStartup-start)*1000;
                frames++;
                seen=Mathf.Clamp(n,0,5);accepted=0;idText="";
                var world=core.Fusion.SessionToWorld;
                var cameraRotation=world.rotation*sample.rotation;
                var cameraPosition=world.position+world.rotation*sample.position;
                for(int i=0;i<seen;i++)
                {
                    int j=i*Stride,id=(int)results[j];
                    if(id<0||id>4||results[j+1]<25f)continue;
                    bool finite=true;for(int a=0;a<Stride;a++)finite&=Finite(results[j+a]);if(!finite)continue;
                    var p3=Optical(results[j+2],results[j+3],results[j+4]);
                    if(p3.z<.10f||p3.z>2.5f)continue;
                    var forward=Optical(results[j+5],results[j+6],results[j+7]);
                    var up=Optical(-results[j+8],-results[j+9],-results[j+10]);
                    if(Vector3.Cross(forward,up).sqrMagnitude<.25f)continue;
                    var observed=new Pose(cameraPosition+cameraRotation*p3,cameraRotation*Quaternion.LookRotation(forward,up));
                    candidates[accepted]=CenterFromFace(observed,Face(id,cubeSize*.5f));
                    weights[accepted]=Mathf.Max(1,results[j+1])*Mathf.Clamp01(results[j+11]);
                    ids[accepted++]=id;
                }
                if(accepted==0){note="No reliable marker in view.";return false;}
                int best=0;for(int i=1;i<accepted;i++)if(weights[i]>weights[best])best=i;
                // Reject inconsistent alternate poses; fuse agreeing faces in shared object space.
                if(initialized&&Time.unscaledTime-last<.2f)
                {
                    float bestScore=float.NegativeInfinity;
                    for(int i=0;i<accepted;i++)
                    {
                        float score=weights[i]/(1+Vector3.Distance(filtered.position,candidates[i].position)*5+
                            Quaternion.Angle(filtered.rotation,candidates[i].rotation)/35);
                        if(score>bestScore){bestScore=score;best=i;}
                    }
                }
                raw=candidates[best];float total=weights[best];int used=1;
                idText=ids[best].ToString();
                for(int i=0;i<accepted;i++)
                {
                    if(i==best||Vector3.Distance(candidates[best].position,candidates[i].position)>.045f
                        ||Quaternion.Angle(candidates[best].rotation,candidates[i].rotation)>20f)continue;
                    float t=weights[i]/(total+weights[i]);
                    raw=new Pose(Vector3.Lerp(raw.position,candidates[i].position,t),Quaternion.Slerp(raw.rotation,candidates[i].rotation,t));
                    total+=weights[i];used++;idText+=","+ids[i];
                }
                accepted=used;
                if(!initialized||Time.unscaledTime-last>.25f)filtered=raw;
                else
                {
                    float dt=Mathf.Clamp(Time.unscaledTime-last,.001f,.15f);
                    float speed=Vector3.Distance(filtered.position,raw.position)/dt;
                    float angular=Quaternion.Angle(filtered.rotation,raw.rotation)/dt;
                    float alpha=1-Mathf.Exp(-dt*Mathf.Lerp(12,35,Mathf.Clamp01(speed/.8f)));
                    float beta=1-Mathf.Exp(-dt*Mathf.Lerp(14,40,Mathf.Clamp01(angular/180)));
                    filtered=new Pose(Vector3.Lerp(filtered.position,raw.position,alpha),Quaternion.Slerp(filtered.rotation,raw.rotation,beta));
                }
                initialized=true;last=Time.unscaledTime;note="Optical pose available.";
                return true;
            }
#else
            note="Native AprilTag detector requires the iOS device build.";return false;
#endif
        }
        void Update()
        {
            if(!active)return;
            if(Time.unscaledTime>=next)
            {
                next=Time.unscaledTime+1f/30;
                ReadFrame();
            }
            live=initialized&&core.Fusion.IsArTracking&&Time.unscaledTime-last<.15f;
            if(wasLive&&!live)losses++;
            if(!wasLive&&live&&losses>recoveries)recoveries++;
            wasLive=live;
            visual.SetActive(live);
            if(live)visual.transform.SetPositionAndRotation(filtered.position,filtered.rotation*recenter);
            if(Time.unscaledTime-countStart>=1){fps=frames/(Time.unscaledTime-countStart);frames=0;countStart=Time.unscaledTime;}
            status.text=$"{(live?"TRACKED":"LOST")}  |  IDs {(live?idText:"-")}  |  Used {(live?accepted:0)}/{seen}\n"+
                $"Optical {fps:F1} Hz  |  Detector {ms:F1} ms  |  Loss {losses} / recover {recoveries}\n"+
                $"Tag {tagSize*1000:F1} mm  |  Cube {cubeSize*1000:F1} mm  |  Axes {axisVariant}\n"+
                $"Orientation {(recentered?"RECENTERED":"RAW")}  |  XYZ {(live?filtered.position.ToString("F2"):"--")}\n"+note;
        }
        public override void OnDemoExit(CoreServices services)=>Release();
        void Release()
        {
            if(!active)return;active=false;
            if(manager!=null)manager.frameReceived-=OnCamera;
            if(pixels.IsCreated)pixels.Dispose();
#if UNITY_IOS && !UNITY_EDITOR
            SJTagRelease();
#endif
            if(visual!=null){foreach(var r in visual.GetComponentsInChildren<Renderer>(true))Destroy(r.material);}
        }
        void OnDestroy()=>Release();
        void OnApplicationPause(bool pause){if(pause){initialized=live=false;last=-100;}}
    }
}
