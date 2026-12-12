using System;
using System.IO;
using System.Collections;
using System.Runtime.InteropServices;
using CardboardXR.Stereo;
using System.Collections.Generic;
using CardboardXR.Interaction;
using CardboardXR.UI;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Video;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using TMPro;

namespace CardboardXR.Demos
{
    // Environment-only preview and local cinema. No physical locomotion or collision guarantees.
    public sealed class SkunkJamStudioDemo : Demo
    {
        public enum StudioMode { Arena, Room, Cinema, Settings }
        public StudioMode Mode;
        public Transform EnvironmentRoot;
        public Material LineMaterial, CinemaMaterial;
        CoreServices core;
        SkunkJamArenaPlay arena; bool arenaDock;
        RectTransform panel;
        TMP_Text status;
        Transform mapRoot, screenRoot;
        VideoPlayer player;
        RenderTexture videoTexture;
        Material screenMaterial;
        static readonly List<Material> roomMaterials=new();
        float volume=0.65f;
        string cinemaMessage="Select a video";
        TouchScreenKeyboard keyboard;
        string[] videos=Array.Empty<string>();
        int videoIndex=-1, viewIndex, screenSize=1;
        bool follow, playing, roomSaved, returnToPass;
        float nextStatus;
        Vector3 screenOffset;
        static readonly List<Surface> surfaces=new();
        public static void InvalidateRoomPreview()
        {
            surfaces.Clear();foreach(var material in roomMaterials)if(material!=null)Destroy(material);roomMaterials.Clear();
        }
        [Serializable] class Surface { public Vector3 position,size; public Quaternion rotation; }
        [Serializable] class Layout { public List<Surface> surfaces=new(); }
        bool nativeScanning;
        CoreState scanPrevious;
        [Serializable] class NativeObject { public string category; public float[] dimensions,matrix; }
        [Serializable] class NativeRoom { public string status,message; public NativeObject[] objects; }
#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern int SkunkJamRoomPlanSupported();
        [DllImport("__Internal")] static extern void SkunkJamStartRoomPlan(string path);
#endif
        string NativePath=>Path.Combine(Application.persistentDataPath,"roomplan-result.json");
        string NativePending=>Path.Combine(Application.persistentDataPath,"roomplan-pending.json");
        string MapFile=>Path.Combine(Application.persistentDataPath,"skunkjam-room-preview.json");
        string VideoFolder=>Path.Combine(Application.persistentDataPath,"Videos");
        static readonly Color Accent=new(0.59f,0.80f,1f);
        public override void OnDemoEnter(CoreServices services)
        {
            core=services;
            if(core.Settings!=null){core.Settings.Recalled+=RecallPanel;core.Settings.OpenChanged+=OnDockChanged;}
            switch(Mode)
            {
                case StudioMode.Arena:
                    MakePanel("SKUNKJAM / ARENA","Game settings • seated virtual play");
                    if(EnvironmentRoot!=null)EnvironmentRoot.position=core.Head.position+new Vector3(0,-1.35f,1.5f);
                    arena=gameObject.AddComponent<SkunkJamArenaPlay>();
                    arena.Begin(core,EnvironmentRoot,RecallPanel,ExitArena,()=>core.Demos.ExitToLobby());
                    Add("Resume",0,0,()=>M3Fade.Hide(panel.gameObject)); Add("Change model",1,0,arena.ChangeModel);
                    Add("Flip joystick Y",0,1,arena.FlipY); Add("Reset grip",1,1,arena.ResetGrip);
                    Add("Visual IMU",0,2,()=>Message(arena.ToggleIMU())); Add("Reset score",1,2,arena.ResetScore);
                    Add("Passthrough",0,3,ExitArena); Add("Back to apps",1,3,()=>core.Demos.ExitToLobby());
                    PlacePanel();panel.gameObject.SetActive(false);return;
                case StudioMode.Room:
                    mapRoot=SkunkJamWorkspace.Instance!=null?SkunkJamWorkspace.Instance.GetRoomRoot():new GameObject("Room surface previews").transform;
                    if(SkunkJamWorkspace.Instance==null)mapRoot.SetParent(transform,false);
                    MakePanel("SKUNKJAM / ROOM","Scan surfaces while stationary. Keep camera view visible.");
                    Add("Scan",0,0,()=>{core.Boundary.ScanRoom();Message("Scanning surfaces...");});
                    Add("Capture",1,0,Capture);
                    Add("Save preview",0,1,Save);
                    Add("Load preview",1,1,Load);
                    Add("Clear",0,2,ClearMap);
                    Add("Native room scan",1,2,StartNativeScan);
                    Add("Room model",0,3,LoadNativeModel);
                    Add("Recall displays",1,3,()=>SkunkJamWorkspace.Instance?.RecallAll());
                    break;
                case StudioMode.Cinema:
                    MakePanel("SKUNKJAM / WORKSPACE","Laptop mirror: start sharing on Windows, then select Connect laptop.");
                    Add("Connect laptop",0,0,()=>{var w=SkunkJamWorkspace.Instance;if(w!=null){w.MirrorSelected();if(w.Count>0)M3Fade.Hide(panel.gameObject);else Message(w.MirrorStatus);}});
                    Add("Recall displays",1,0,()=>SkunkJamWorkspace.Instance?.RecallAll());
                    Add("Manual IP",0,1,()=>SkunkJamWorkspace.Instance?.ManualMirrorSelected());
                    Add("Play / mute",1,1,()=>SkunkJamWorkspace.Instance?.ToggleSelected());
                    Add("New movie display",0,2,()=>{var w=SkunkJamWorkspace.Instance;if(w==null||!w.OpenWindow())Message("Tracking required or display limit reached.");});
                    Add("Movie mode",1,2,()=>SkunkJamWorkspace.Instance?.ToggleCinema());
                    Add("Screen curve",0,3,()=>SkunkJamWorkspace.Instance?.CurveSelected());
                    Add("Hide controls",1,3,()=>{SkunkJamWorkspace.Instance?.ToggleBars();M3Fade.Hide(panel.gameObject);});
                    break;
                default:
                    MakePanel("SKUNKJAM / SYSTEM","Camera recovery and display controls.");
                    Add("Quality mode",0,0,()=>SkunkJamRuntime.Instance.CycleProfile());
                    Add("Fill / scale",1,0,core.Passthrough.CyclePresentation);
                    Add("Recenter",0,1,core.Fusion.Recenter);Add("Passthrough",1,1,core.Passthrough.Toggle);
                    Add("Test optical lens",0,2,core.Passthrough.CycleLens);
                    Add("Recall displays",1,2,()=>SkunkJamWorkspace.Instance?.RecallAll());
                    Add("People depth",0,3,()=>SkunkJamRuntime.Instance.ToggleOcclusion());
                    Add("Switch aim",1,3,()=>{if(core.Settings!=null)core.Settings.ToggleAim();Message(CardboardXR.Hands.HandInteractorRig.HandAimEnabled?"Hand aim: move fingertip, pinch once":"Look aim: center ring, pinch once");});
                    break;
            }
            Add("Back to apps",0,4,()=>core.Demos.ExitToLobby());
            Add(Mode==StudioMode.Cinema?"Close displays":"Recall panel",1,4,()=>{if(Mode==StudioMode.Cinema)SkunkJamWorkspace.Instance?.CloseAll();else PlacePanel();});
            PlacePanel();
        }
        void MakePanel(string title,string subtitle)
        {
            panel=M3.Canvas("SkunkJam "+Mode,transform,new Vector2(450,442),0.78f,new Color(0.077f,0.083f,0.113f,0.97f),24);
            panel.gameObject.AddComponent<GazeCanvas>();
            M3.Text("Header",panel,title,M3Theme.Type.TitleLarge,new Vector2(0,181),new Vector2(414,36),Accent);
            status=M3.Text("Status",panel,subtitle,M3Theme.Type.BodyMedium,new Vector2(0,140),new Vector2(414,56),M3Theme.OnSurface);
        }
        void Add(string label,int column,int row,UnityEngine.Events.UnityAction action)
        {
            M3.Button(label,panel,label,M3Button.Variant.Tonal,new Vector2(column==0?-104:104,80-row*63),action,width:198);
        }
        void Message(string value){if(Mode==StudioMode.Cinema)cinemaMessage=value;if(status!=null)status.text=value;}
        Quaternion Heading()
        {
            var direction=Vector3.ProjectOnPlane(core.Head.forward,Vector3.up);
            return direction.sqrMagnitude<0.001f?Quaternion.identity:Quaternion.LookRotation(direction.normalized,Vector3.up);
        }
        bool hiddenByDock;
        void OnDockChanged(bool open){arenaDock=open;if(panel==null)return;if(open){hiddenByDock=M3Fade.IsShown(panel.gameObject);M3Fade.Hide(panel.gameObject);}else if(hiddenByDock){hiddenByDock=false;M3Fade.Show(panel.gameObject);}}
        void RecallPanel(){if(arena!=null){arena.OpenMenu();return;}if(panel!=null){PlacePanel();M3Fade.Show(panel.gameObject);}}
        float panelZoom=-1f,offscreenSince=-1f;
        void FitPanel()
        {
            if(panel==null||core==null)return;
            float zoom=Mathf.Max(1f,core.Rig.ViewMagnification);
            if(Mathf.Abs(zoom-panelZoom)<.01f)return;
            panelZoom=zoom;
            panel.GetComponent<M3Fade>().SetBaseScale(Vector3.one*(M3Theme.DpToMeters(1f,.78f)*.72f/zoom));
        }
        void PlacePanel()
        {
            if(core==null||panel==null)return;
            FitPanel();
            var rot=core.Head.rotation;
            panel.SetPositionAndRotation(core.Head.position+rot*new Vector3(0,.06f,.85f),rot);
            offscreenSince=-1f;
        }
        void NextArenaView()
        {
            if(EnvironmentRoot==null)return;
            // Reposition the virtual exhibit around the seated viewer, not the XR tracking origin.
            Vector3[] viewpoints={new(0,0,-1.5f),new(-1.7f,0,1.25f),new(1.7f,0,1.25f)};
            viewIndex=(viewIndex+1)%viewpoints.Length;
            var point=viewpoints[viewIndex];
            var h=core.Head.position;
            EnvironmentRoot.position=new Vector3(h.x-point.x,h.y-1.35f,h.z-point.z);
            Message("View "+(viewIndex+1)+" / 3. Remain stationary.");
            PlacePanel();
        }
        void ExitArena(){core.Passthrough.Choose(true);core.Demos.ExitToLobby();}
        void StartNativeScan()
        {
#if UNITY_IOS && !UNITY_EDITOR
            if(nativeScanning)return;
            if(arena!=null)arena.Paused=arenaDock||(panel!=null&&panel.gameObject.activeSelf);
            if(SkunkJamRoomPlanSupported()==0){Message("RoomPlan needs LiDAR and iOS 16+.");return;}
            StartCoroutine(NativeScan());
#else
            Message("Native scan is only available on supported iPhones.");
#endif
        }
        IEnumerator NativeScan()
        {
#if UNITY_IOS && !UNITY_EDITOR
            nativeScanning=true;
            scanPrevious=core.State;
            if(File.Exists(NativePending))File.Delete(NativePending);
            SkunkJamRuntime.Instance.NativeScanActive=true;
            core.PinchInput.enabled=false;
            core.Apply(new CoreState(false,false,false));
            Application.targetFrameRate=15;
            Message("Remove headset and scan using Apple's room scanner.");
            yield return new WaitForSecondsRealtime(1.5f);
            SkunkJamStartRoomPlan(NativePending);
            while(!File.Exists(NativePending))yield return new WaitForSecondsRealtime(.25f);
            NativeRoom result=null;
            try {result=JsonUtility.FromJson<NativeRoom>(File.ReadAllText(NativePending));
                if(result!=null&&result.status=="ok")File.Copy(NativePending,NativePath,true);
            } catch(Exception ex){Debug.LogWarning(ex);}
            yield return new WaitForSecondsRealtime(.7f);
            RestoreScan();
            Message(result!=null&&result.status=="ok"?$"Saved {result.objects.Length} classified items. Open Room model.":"Scan cancelled or failed.");
#else
            yield break;
#endif
        }
        void RestoreScan()
        {
            if(!nativeScanning)return;
            nativeScanning=false;
            if(core!=null){core.Apply(scanPrevious);core.PinchInput.enabled=true;}
            var runtime=SkunkJamRuntime.Instance;
            if(runtime!=null){runtime.NativeScanActive=false;runtime.RefreshProfile();}
        }
        void LoadNativeModel()
        {
            try
            {
                if(!File.Exists(NativePath)){Message("Complete a native room scan first.");return;}
                var result=JsonUtility.FromJson<NativeRoom>(File.ReadAllText(NativePath));
                if(result==null||result.status!="ok"||result.objects==null){Message("Invalid room capture.");return;}
                ClearMap();
                // This is a genuine dimensioned RoomPlan model, displayed as a tabletop
                // miniature. A separate scanning session cannot guarantee real-world alignment.
                mapRoot.SetPositionAndRotation(core.Head.position+Heading()*new Vector3(0,-.3f,1.4f),Heading());
                mapRoot.localScale=Vector3.one*.18f;
                foreach(var item in result.objects)
                {
                    if(item.matrix==null||item.matrix.Length!=16||item.dimensions==null||item.dimensions.Length!=3)continue;
                    var m=item.matrix;
                    var forward=new Vector3(-m[8],-m[9],m[10]);
                    var up=new Vector3(m[4],m[5],-m[6]);
                    if(forward.sqrMagnitude<.1f||up.sqrMagnitude<.1f)continue;
                    var s=new Surface{position=new Vector3(m[12],m[13],-m[14]),rotation=Quaternion.LookRotation(forward,up),
                        size=new Vector3(Mathf.Max(.025f,item.dimensions[0]),Mathf.Max(.025f,item.dimensions[1]),Mathf.Max(.025f,item.dimensions[2]))};
                    surfaces.Add(s);DrawNativeObject(s,item.category);
                }
                Message($"{surfaces.Count} classified surfaces and objects. Scale 1:5.6. Preview only.");
            }
            catch(Exception ex){Message("Room model failed: "+ex.Message);}
        }
        void DrawNativeObject(Surface s,string category)
        {
            var go=GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name=string.IsNullOrEmpty(category)?"RoomPlan object":category;
            go.transform.SetParent(mapRoot,false);
            go.transform.localPosition=s.position;
            go.transform.localRotation=s.rotation;
            go.transform.localScale=s.size;
            Destroy(go.GetComponent<Collider>());
            var mat=new Material(CinemaMaterial);
            string kind=(category??"").ToLowerInvariant();
            mat.color=kind=="wall"?new Color(.25f,.31f,.4f):kind=="door"?new Color(.63f,.44f,.25f):
                kind=="window"?new Color(.3f,.67f,.83f):kind.Contains("chair")?new Color(.86f,.55f,.3f):
                kind.Contains("table")?new Color(.62f,.47f,.32f):new Color(.35f,.68f,.72f);
            roomMaterials.Add(mat);
            var renderer=go.GetComponent<MeshRenderer>();
            renderer.sharedMaterial=mat;renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.receiveShadows=false;
            DrawSurface(s);
        }
        void Capture()
        {
            if(!core.Fusion.IsArTracking){Message("Tracking unavailable. Scan again.");return;}
            core.Boundary.FinishScan();
            ClearMap();
            var manager=FindFirstObjectByType<ARPlaneManager>();
            if(manager==null){Message("No AR plane manager");return;}
            var anchor=Heading();
            mapRoot.localScale=Vector3.one;
            mapRoot.SetPositionAndRotation(core.Head.position,anchor);
            foreach(var plane in manager.trackables)
            {
                if(surfaces.Count>=64)break;
                if(plane==null||plane.subsumedBy!=null||plane.trackingState!=TrackingState.Tracking)continue;
                var size=plane.size;
                if(size.x<0.15f||size.y<0.15f)continue;
                Vector2 center=plane.centerInPlaneSpace;
                var world=plane.transform.TransformPoint(new Vector3(center.x,0,center.y));
                // A surface slab, not an inferred solid piece of furniture.
                var s=new Surface{position=mapRoot.InverseTransformPoint(world),rotation=Quaternion.Inverse(anchor)*plane.transform.rotation,
                    size=new Vector3(Mathf.Min(size.x,12f),0.025f,Mathf.Min(size.y,12f))};
                surfaces.Add(s);DrawSurface(s);
            }
            Message(surfaces.Count+" surface previews. Not obstacle detection.");
        }
        // Explicit user-selected approximation of a detected horizontal furniture top.
        // This is a visualization, never a safety boundary.
        void EstimateBox()
        {
            if(!core.Fusion.IsArTracking || !core.Boundary.HasFloor)
            { Message("Find the floor and capture surfaces first."); return; }
            if(surfaces.Count==0){Message("Capture some surfaces first.");return;}
            Surface best=null;float nearest=3f;
            foreach(var s in surfaces)
            {
                if(s.size.y>0.04f)continue;
                var rot=mapRoot.rotation*s.rotation;
                if(Vector3.Dot(rot*Vector3.up,Vector3.up)<0.9f)continue;
                var w=mapRoot.TransformPoint(s.position);
                float h=w.y+1.6f;
                if(h<0.2f||h>1.4f)continue;
                var d=w-core.Head.position;
                if(d.sqrMagnitude<0.01f || Vector3.Dot(d.normalized,core.Head.forward)<0.55f)continue;
                if(d.magnitude<nearest){nearest=d.magnitude;best=s;}
            }
            if(best==null){Message("Look toward a detected tabletop; no suitable top found.");return;}
            if(surfaces.Count>=64){Message("Preview limit reached.");return;}
            var top=mapRoot.TransformPoint(best.position);
            float height=Mathf.Clamp(top.y+1.6f,0.2f,1.4f);
            var box=new Surface{position=mapRoot.InverseTransformPoint(top-Vector3.up*height*0.5f),
                rotation=best.rotation,size=new Vector3(best.size.x,height,best.size.z)};
            surfaces.Add(box);DrawSurface(box);Message("Estimated box added. Verify against the real object.");
        }
        void DrawSurface(Surface s)
        {
            var go=new GameObject("Detected surface outline");go.transform.SetParent(mapRoot,false);
            go.transform.localPosition=s.position;go.transform.localRotation=s.rotation;
            var line=go.AddComponent<LineRenderer>();line.useWorldSpace=false;
            line.sharedMaterial=LineMaterial;line.startColor=line.endColor=Accent;
            line.widthMultiplier=0.012f;line.shadowCastingMode=ShadowCastingMode.Off;
            var e=s.size*0.5f;
            Vector3[] v={new(-e.x,-e.y,-e.z),new(e.x,-e.y,-e.z),new(e.x,-e.y,e.z),new(-e.x,-e.y,e.z),
                new(-e.x,e.y,-e.z),new(e.x,e.y,-e.z),new(e.x,e.y,e.z),new(-e.x,e.y,e.z)};
            int[] seq={0,1,2,3,0,4,5,1,5,6,2,6,7,3,7,4};
            var points=new Vector3[seq.Length];for(int i=0;i<seq.Length;i++)points[i]=v[seq[i]];
            line.positionCount=points.Length;line.SetPositions(points);
        }
        void ClearMap()
        {
            if(mapRoot!=null)for(int i=mapRoot.childCount-1;i>=0;i--)Destroy(mapRoot.GetChild(i).gameObject);
            surfaces.Clear();
            foreach(var material in roomMaterials)if(material!=null)Destroy(material);
            roomMaterials.Clear();
        }
        void Save()
        {
            if(surfaces.Count==0){Message("Capture some surfaces first.");return;}
            try{File.WriteAllText(MapFile,JsonUtility.ToJson(new Layout{surfaces=new List<Surface>(surfaces)},true));Message("Saved relative layout preview.");}
            catch(Exception e){Message("Save failed: "+e.Message);}
        }
        void Load()
        {
            try
            {
                if(!File.Exists(MapFile)){Message("No saved preview.");return;}
                var layout=JsonUtility.FromJson<Layout>(File.ReadAllText(MapFile));
                ClearMap();mapRoot.localScale=Vector3.one;mapRoot.SetPositionAndRotation(core.Head.position,Heading());
                foreach(var s in layout.surfaces){if(surfaces.Count>=64)break;surfaces.Add(s);DrawSurface(s);}
                Message("Preview placed relative to you. Not room relocalization.");
            }
            catch(Exception e){Message("Load failed: "+e.Message);}
        }
        void CreateCinema()
        {
            screenRoot=new GameObject("Spatial Cinema").transform;screenRoot.SetParent(transform,false);
            var screen=GameObject.CreatePrimitive(PrimitiveType.Quad);screen.name="16:9 screen";
            screen.transform.SetParent(screenRoot,false);Destroy(screen.GetComponent<Collider>());
            screenMaterial=new Material(CinemaMaterial);screen.GetComponent<MeshRenderer>().sharedMaterial=screenMaterial;
            videoTexture=new RenderTexture(960,540,0){name="Cinema 960x540"};videoTexture.Create();
            screenMaterial.mainTexture=videoTexture;
            player=screenRoot.gameObject.AddComponent<VideoPlayer>();
            player.playOnAwake=false;player.source=VideoSource.Url;player.renderMode=VideoRenderMode.RenderTexture;
            player.targetTexture=videoTexture;player.aspectRatio=VideoAspectRatio.FitInside;
            player.audioOutputMode=VideoAudioOutputMode.Direct;
            player.waitForFirstFrame=true;player.skipOnDrop=true;player.isLooping=false;
            player.prepareCompleted+=p=>{if(p.audioTrackCount>0)p.SetDirectAudioVolume(0,volume);p.Play();playing=true;Message("Playing");};
            player.errorReceived+=(p,e)=>{playing=false;Message("Video error. Check file or URL.");Debug.LogWarning("[Cinema] "+e);};
            ResizeScreen();PlaceScreen();
        }
        void PlaceScreen()
        {
            if(screenRoot==null)return;
            var rot=Heading();screenRoot.SetPositionAndRotation(core.Head.position+rot*new Vector3(0,0.35f,2.1f),rot);
        }
        void ResizeScreen()
        {
            if(screenRoot==null)return;
            screenSize=(screenSize+1)%3;float width=new[]{1.1f,1.65f,2.2f}[screenSize];
            screenRoot.GetChild(0).localScale=new Vector3(width,width*9f/16f,1);
        }
        void RefreshVideos()
        {
            try
            {
                Directory.CreateDirectory(VideoFolder);
                var list=new List<string>();
                foreach(var path in Directory.GetFiles(VideoFolder))
                {
                    var ext=Path.GetExtension(path).ToLowerInvariant();
                    if(ext==".mp4"||ext==".mov"||ext==".m4v")list.Add(path);
                }
                list.Sort(StringComparer.OrdinalIgnoreCase);
                var sample=Path.Combine(Application.streamingAssetsPath,"SkunkJamCinema.mp4");
                if(File.Exists(sample))list.Insert(0,sample);
                videos=list.ToArray();
                Message(videos.Length+" videos. Files > On My iPhone > SkunkJam XR > Videos.");
            }
            catch(Exception e){Message("File access failed: "+e.Message);}
        }
        void NextVideo()
        {
            RefreshVideos();if(videos.Length==0)return;
            videoIndex=(videoIndex+1)%videos.Length;PlayURL(new Uri(videos[videoIndex]).AbsoluteUri);
        }
        void PlayURL(string url){player.Stop();player.url=url;Message("Loading video...");player.Prepare();}
        void TogglePlay(){if(player.isPlaying){player.Pause();playing=false;}else if(player.isPrepared){player.Play();playing=true;}else NextVideo();}
        void EnterURL(){keyboard=TouchScreenKeyboard.Open("",TouchScreenKeyboardType.URL,false,false,false,false,"Direct HTTPS MP4 URL");}
        void Seek(double seconds)
        {
            if(player==null||!player.isPrepared||!player.canSetTime||player.length<=0)return;
            player.time=Math.Max(0,Math.Min(player.length-.1,player.time+seconds));
        }
        void CycleVolume()
        {
            volume=volume>=.99f?0f:Mathf.Min(1f,volume+.25f);
            if(player!=null&&player.isPrepared&&player.audioTrackCount>0)player.SetDirectAudioVolume(0,volume);
            Message($"Volume {volume:P0}");
        }
        void Update()
        {
            if(core==null)return;
            if(nativeScanning)return;
            if(keyboard!=null && keyboard.status!=TouchScreenKeyboard.Status.Visible)
            {
                if(keyboard.status==TouchScreenKeyboard.Status.Done)
                {
                    if(Uri.TryCreate(keyboard.text,UriKind.Absolute,out var uri)&&uri.Scheme=="https" &&
                       (uri.AbsolutePath.EndsWith(".mp4",StringComparison.OrdinalIgnoreCase)||uri.AbsolutePath.EndsWith(".mov",StringComparison.OrdinalIgnoreCase)))
                        PlayURL(uri.AbsoluteUri);
                    else Message("Use a direct HTTPS MP4 or MOV link.");
                }
                keyboard=null;
            }
            if(Mode==StudioMode.Cinema && player!=null && player.isPrepared && Time.unscaledTime>=nextStatus)
            {
                nextStatus=Time.unscaledTime+.5f;
                if(status!=null){int elapsed=(int)Math.Max(0,player.time);string state=player.isPlaying?"Playing":"Paused";status.text=$"{state}  •  {elapsed/60:00}:{elapsed%60:00}  •  {volume:P0} volume";}
            }
            if(Mode==StudioMode.Settings && Time.unscaledTime>=nextStatus)
            {
                nextStatus=Time.unscaledTime+0.5f;
                var r=SkunkJamRuntime.Instance;
                if(r!=null)Message($"{r.ProfileName} • {r.FPS:F0} FPS • {r.ThermalLabel}\n{core.Passthrough.LensStatus}\nDepth: {core.Passthrough.DepthStatus}");
            }
        }
        void LateUpdate()
        {
            if(follow&&screenRoot!=null&&core!=null)
            {
                var rot=Heading();var dt=1f-Mathf.Exp(-Time.unscaledDeltaTime*3f);
                screenRoot.position=Vector3.Lerp(screenRoot.position,core.Head.position+rot*new Vector3(0,0.35f,2.1f),dt);
                screenRoot.rotation=Quaternion.Slerp(screenRoot.rotation,rot,dt);
            }
        }
        public override void OnDemoExit(CoreServices services)
        {
            if(arena!=null){arena.End();Destroy(arena);arena=null;}
            RestoreScan();
            if(core!=null&&core.Settings!=null){core.Settings.Recalled-=RecallPanel;core.Settings.OpenChanged-=OnDockChanged;}
            if(player!=null)player.Stop();
            if(videoTexture!=null){videoTexture.Release();Destroy(videoTexture);}
            if(screenMaterial!=null)Destroy(screenMaterial);
            if(Mode==StudioMode.Room&&SkunkJamWorkspace.Instance==null)InvalidateRoomPreview();
            core=null;
        }
    }
}
