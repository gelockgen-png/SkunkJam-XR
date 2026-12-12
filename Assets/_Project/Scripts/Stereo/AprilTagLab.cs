using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Unity.Collections;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace CardboardXR.Stereo
{
    // Standalone phone-screen optical lab. Uses raw camera coordinates, not headset/world
    // coordinates. All video remains on the phone; no second camera session.
    public sealed class AprilTagLab : MonoBehaviour
    {
        const double TagSize = 0.048; // black border outer edge to outer edge, meters
        const int MaxWidth = 960;
        const float ScanInterval = 0.05f;
        const float Timeout = 0.5f;
        static AprilTagLab instance;

#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal", EntryPoint="sj_apriltag_detect")]
        static extern int DetectNative([In] byte[] gray, int w, int h,
            double fx, double fy, double cx, double cy, double size, [Out] double[] pose);
#endif

        sealed class Frame
        {
            public byte[] gray;
            public int w, h;
            public double fx, fy, cx, cy;
            public float captured;
            public double[] pose = new double[13]; // t[3], R[9] row-major, error
            public bool found;
            public string error;
            public float computeMs;
        }

        ARCameraManager cameraManager;
        HeadPoseFusion fusion;
        HeadPoseFusion.Mode oldMode;
        bool changedMode, open;
        float nextScan, lastResult, lastDetection, rateStart;
        int scans, detections;
        float scanHz, detectHz;
        double lastTimestamp = -1;
        Task<Frame> pending;
        Frame shown;
        Texture2D preview;
        Color32[] colors;
        string status = "Waiting for camera";
        float motionMm;
        Vector3 previousPosition;
        bool havePrevious;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            if (instance != null) return;
            var go = new GameObject("AprilTag optical diagnostics");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<AprilTagLab>();
        }

        void Start()
        {
            if (LaunchOptions.GetInt("tagLab", 0) != 0) Open();
        }

        void Open()
        {
            if (pending != null) return;
            cameraManager = FindFirstObjectByType<ARCameraManager>(FindObjectsInactive.Include);
            fusion = FindFirstObjectByType<HeadPoseFusion>(FindObjectsInactive.Include);
            if (cameraManager == null || fusion == null)
            {
                status = "AR camera or head tracker not available";
                open = true;
                return;
            }
            oldMode = fusion.CurrentMode;
            changedMode = oldMode != HeadPoseFusion.Mode.SixDof;
            if (changedMode) fusion.SetMode(HeadPoseFusion.Mode.SixDof);
            open = true;
            shown = null;
            havePrevious = false;
            scanHz = detectHz = 0;
            motionMm = 0;
            nextScan = lastResult = lastDetection = 0;
            lastTimestamp = -1;
            scans = detections = 0;
            rateStart = Time.realtimeSinceStartup;
            status = "Waiting for camera";
        }

        void Close()
        {
            open = false;
            shown = null;
            if (changedMode && fusion != null) fusion.SetMode(oldMode);
            changedMode = false;
        }

        void OnDestroy()
        {
            Close();
            if (preview != null) Destroy(preview);
            if (instance == this) instance = null;
        }

        void Update()
        {
            if (pending != null && pending.IsCompleted)
            {
                var done = pending;
                pending = null;
                if (open)
                {
                    if (done.Status == TaskStatus.RanToCompletion) Accept(done.Result);
                    else status = "Detector task failed: " + done.Exception?.GetBaseException().Message;
                }
            }
            if (!open || cameraManager == null) return;
            var now = Time.realtimeSinceStartup;
            var elapsed = now - rateStart;
            if (elapsed >= 1f)
            {
                scanHz = scans / elapsed; detectHz = detections / elapsed;
                scans = detections = 0; rateStart = now;
            }
            if (pending != null || now < nextScan || !cameraManager.enabled) return;
            nextScan = now + ScanInterval;
            if (!cameraManager.TryAcquireLatestCpuImage(out var image)) return;
            using (image)
            {
                if (image.timestamp == lastTimestamp || !cameraManager.TryGetIntrinsics(out var intr)
                    || intr.resolution.x <= 0 || intr.resolution.y <= 0 || image.planeCount < 1) return;
                lastTimestamp = image.timestamp;
                var divisor = Mathf.Max(1, Mathf.CeilToInt(image.width / (float)MaxWidth));
                var w = image.width / divisor;
                var h = image.height / divisor;
                if (w < 16 || h < 16) return;
                var sx = w / (double)intr.resolution.x;
                var sy = h / (double)intr.resolution.y;
                var f = new Frame { w=w, h=h, gray=new byte[w*h],
                    fx=intr.focalLength.x*sx, fy=intr.focalLength.y*sy,
                    cx=(intr.principalPoint.x+0.5)*sx-0.5,
                    cy=(intr.principalPoint.y+0.5)*sy-0.5, captured=now };
                // Sample the original luma plane. Retain native sensor orientation for both
                // intrinsics and display. No Unity objects are passed to the worker.
                var p = image.GetPlane(0);
                if (p.pixelStride <= 0 || p.rowStride <= 0) return;
                for (int y=0; y<h; y++)
                {
                    int row = Mathf.Min(image.height-1, (int)((y+0.5)*image.height/h))*p.rowStride;
                    for (int x=0; x<w; x++)
                    {
                        int index=row+Mathf.Min(image.width-1,(int)((x+0.5)*image.width/w))*p.pixelStride;
                        if ((uint)index >= (uint)p.data.Length) return;
                        f.gray[y*w+x]=p.data[index];
                    }
                }
                pending=Task.Run(() => Process(f));
            }
        }

        static Frame Process(Frame f)
        {
            var clock = Stopwatch.StartNew();
            try
            {
#if UNITY_IOS && !UNITY_EDITOR
                int result=DetectNative(f.gray,f.w,f.h,f.fx,f.fy,f.cx,f.cy,TagSize,f.pose);
                f.found=result==1;
                if (result<0) f.error="Native detector initialization or pose failure";
#else
                f.error="Native detector is enabled in iOS device builds only";
#endif
            }
            catch (Exception e) { f.error=e.Message; }
            f.computeMs=(float)clock.Elapsed.TotalMilliseconds;
            return f;
        }

        void Accept(Frame f)
        {
            shown=f;
            lastResult=Time.realtimeSinceStartup;
            scans++;
            if (f.found)
            {
                detections++;
                lastDetection=lastResult;
                var pos=Position(f);
                motionMm=havePrevious ? Vector3.Distance(previousPosition,pos)*1000f : 0;
                previousPosition=pos;
                havePrevious=true;
                status="LOCKED: 36h11 / ID 0";
            }
            else
            {
                havePrevious=false;
                motionMm=0;
                status=f.error ?? "Searching for tag 36h11 / ID 0";
            }
            if (preview==null || preview.width!=f.w || preview.height!=f.h)
            {
                if (preview!=null) Destroy(preview);
                preview=new Texture2D(f.w,f.h,TextureFormat.RGBA32,false);
                colors=new Color32[f.w*f.h];
            }
            for (int y=0;y<f.h;y++)
                for (int x=0;x<f.w;x++)
                {
                    byte v=f.gray[y*f.w+x];
                    colors[(f.h-1-y)*f.w+x]=new Color32(v,v,v,255);
                }
            preview.SetPixels32(colors); preview.Apply(false);
        }

        static Vector3 Position(Frame f) => new Vector3((float)f.pose[0],-(float)f.pose[1],(float)f.pose[2]);
        static Quaternion Rotation(Frame f)
        {
            // CV camera x right/y down/z forward -> Unity camera x right/y up/z forward;
            // reflect the tag's local Y as well, preserving a proper rotation.
            var forward=new Vector3((float)f.pose[5],-(float)f.pose[8],(float)f.pose[11]);
            var up=new Vector3(-(float)f.pose[4],(float)f.pose[7],-(float)f.pose[10]);
            return Quaternion.LookRotation(forward,up);
        }

        static float Signed(float a) => Mathf.DeltaAngle(0,a);

        void OnGUI()
        {
            GUI.depth=-1000;
            float scale=Mathf.Max(1f,Screen.height/420f);
            var previousMatrix=GUI.matrix;
            var previousColor=GUI.color;
            GUI.matrix=Matrix4x4.Scale(new Vector3(scale,scale,1));
            float w=Screen.width/scale, h=Screen.height/scale;
            if (!open)
            {
                if (pending==null && GUI.Button(new Rect(w-118, h-52,108,40),"Tag lab")) Open();
                GUI.matrix=previousMatrix; GUI.color=previousColor; return;
            }
            GUI.color=new Color(.035f,.045f,.06f,1);
            GUI.DrawTexture(new Rect(0,0,w,h),Texture2D.whiteTexture);
            GUI.color=Color.white;
            GUI.Label(new Rect(12,4,w-100,25),"SKUNKJAM XR  /  OPTICAL TRACKING LAB");
            if (GUI.Button(new Rect(w-76,4,64,30),"Close"))
            {
                Close(); GUI.matrix=previousMatrix; GUI.color=previousColor; return;
            }
            bool wide=w>=600;
            float panelW=wide?240:w-24;
            Rect area=wide?new Rect(12,42,w-panelW-36,h-54):new Rect(12,42,w-24,Mathf.Max(60,h-190));
            Rect view=area;
            if (shown!=null && preview!=null)
            {
                float s=Mathf.Min(area.width/shown.w,area.height/shown.h);
                view=new Rect(area.center.x-shown.w*s/2,area.center.y-shown.h*s/2,shown.w*s,shown.h*s);
                GUI.DrawTexture(view,preview);
            }
            bool locked=shown!=null && shown.found && Time.realtimeSinceStartup-lastResult<Timeout;
            if (locked) DrawCube(shown,view);
            var panel=wide?new Rect(w-panelW-12,42,panelW,h-54):new Rect(12,area.yMax+4,panelW,h-area.yMax-8);
            GUILayout.BeginArea(panel);
            var style=new GUIStyle(GUI.skin.label){wordWrap=true};
            style.normal.textColor=locked?new Color(.32f,1,.68f):new Color(1,.77f,.38f);
            GUILayout.Label(locked?status:(shown!=null&&shown.found?"Tracking stale":status),style);
            GUILayout.Label("48 mm optical size  |  ID 0");
            GUILayout.Label($"Scan {scanHz:F1} Hz   |   lock {detectHz:F1} Hz");
            if (locked)
            {
                var p=Position(shown); var r=Rotation(shown).eulerAngles;
                GUILayout.Label($"X {p.x*1000:F1}  Y {p.y*1000:F1}  Z {p.z*1000:F1} mm");
                GUILayout.Label($"Pitch {Signed(r.x):F1}°  Yaw {Signed(r.y):F1}°  Roll {Signed(r.z):F1}°");
                GUILayout.Label($"Distance {p.magnitude*100:F1} cm  |  delta {motionMm:F1} mm");
            }
            else GUILayout.Label("Pose unavailable");
            if (shown!=null)
                GUILayout.Label($"CPU detect {shown.computeMs:F1} ms  |  result age {(Time.realtimeSinceStartup-shown.captured)*1000:F0} ms");
            GUILayout.Label("Raw camera axes. Keep tag in view; test on phone without headset.");
            GUILayout.EndArea();
            GUI.matrix=previousMatrix; GUI.color=previousColor;
        }

        // Wireframe 3D cube is projected with the same intrinsics and pose as the native
        // detector, onto the exact analyzed image. Its face is anchored to the marker.
        static void DrawCube(Frame f,Rect view)
        {
            var points=new Vector2[8];
            for(int i=0;i<8;i++)
            {
                double x=(i&1)==0?-TagSize/2:TagSize/2;
                double y=(i&2)==0?-TagSize/2:TagSize/2;
                double z=(i&4)==0?0:-TagSize;
                double X=f.pose[0]+f.pose[3]*x+f.pose[4]*y+f.pose[5]*z;
                double Y=f.pose[1]+f.pose[6]*x+f.pose[7]*y+f.pose[8]*z;
                double Z=f.pose[2]+f.pose[9]*x+f.pose[10]*y+f.pose[11]*z;
                if(Z<=.01) return;
                points[i]=new Vector2(view.x+(float)((f.fx*X/Z+f.cx)/f.w)*view.width,
                    view.y+(float)((f.fy*Y/Z+f.cy)/f.h)*view.height);
            }
            GUI.BeginClip(view);
            for(int i=0;i<8;i++)
                for(int bit=1;bit<=4;bit*=2)
                    if((i&bit)==0) Line(points[i]-view.position,points[i|bit]-view.position,bit==4?Color.cyan:new Color(.25f,1,.5f));
            GUI.EndClip();
        }

        static void Line(Vector2 a,Vector2 b,Color c)
        {
            var m=GUI.matrix; var old=GUI.color;
            GUI.color=c;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(b.y-a.y,b.x-a.x)*Mathf.Rad2Deg,a);
            GUI.DrawTexture(new Rect(a.x,a.y,(b-a).magnitude,2),Texture2D.whiteTexture);
            GUI.matrix=m; GUI.color=old;
        }
    }
}
