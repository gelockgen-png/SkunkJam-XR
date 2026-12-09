using System;
using System.Collections.Generic;
using System.IO;
using CardboardXR.Interaction;
using CardboardXR.Hands;
using CardboardXR.Stereo;
using CardboardXR.UI;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Video;
using UnityEngine.SceneManagement;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace CardboardXR.Demos
{
    // Core-owned, not demo-owned: closing the workspace menu does not destroy its screens.
    public sealed class SkunkJamWorkspace : MonoBehaviour
    {
        public Material VideoMaterial;
        public const int MaxWindows=3;
        public enum Placement { Stay, Follow, Locked }
        sealed class Window
        {
            public int slot, fileIndex=-1, sizeIndex=1, curveIndex;
            public float width=1.8f, distance=2.4f;
            public Mesh videoMesh, rimMesh;
            public float aspect=16f/9f;
            public Transform root, picture;
            public Material material, frameMaterial;
            public SkunkJamMirrorReceiver mirror;
            public Texture lastMirrorFrame;
            public bool controlsVisible=true, focused;
            public RenderTexture texture;
            public VideoPlayer player;
            public TMP_Text title;
            public M3Button audio, mode, play;
            public Placement placement;
            public Pose anchor;
            public ARAnchor nativeAnchor;
            public int anchorRevision;
            public bool anchorPending;
            public bool anchorValid, wantedPlay, suspended, visible=true, allowOrientationOnly;
            public string name="No video", status="Choose a file";
        }
        readonly List<Window> windows=new();
        CoreServices core;
        ARAnchorManager anchorManager;
        Transform roomRoot;
        public Transform GetRoomRoot()
        {
            if(roomRoot==null){roomRoot=new GameObject("Persistent room map").transform;SceneManager.MoveGameObjectToScene(roomRoot.gameObject,gameObject.scene);roomRoot.SetParent(transform,false);}
            return roomRoot;
        }
        Window selected, keyboardOwner;
        RectTransform keyboard;
        TMP_Text keyboardText;
        string entry="";
        bool shift,mirrorEntry;
        Coroutine rtcPump;
        TouchScreenKeyboard nativeKeyboard;
        Window nativeKeyboardOwner;
        UnityEngine.UI.Text phoneStatus;
        RectTransform phoneMenu;
        bool phoneMenuOpen;
        float nextPhoneStatus;
        float nextStatus;
        static readonly Color Panel=new(.09f,.105f,.14f,.97f);
        static readonly Color Accent=new(.65f,.83f,1f);
        public int Count=>windows.Count;
        public string Summary=>windows.Count+" / "+MaxWindows+" displays";
        public void NextSelected(){if(windows.Count==0)return;int i=windows.IndexOf(selected);selected=windows[(i+1)%windows.Count];ApplyAudio();}
        public void ToggleSelected(){if(selected!=null)Toggle(selected);}
        public void NextSelectedFile(){if(selected!=null)NextFile(selected);}
        public void KeyboardSelected(){HideKeyboard();}
        public void MirrorSelected(){var w=MirrorWindow();if(w!=null)StartMirror(w,null);}
        public void ManualMirrorSelected(){var w=MirrorWindow();if(w!=null)ManualMirror(w);}
        string pairingStatus="Start sharing on your laptop first";
        public string MirrorStatus=>selected?.mirror!=null?selected.mirror.Status+(selected.mirror.HasAudio?" • Audio available":" • No audio yet"):pairingStatus;
        public void ToggleBars(){foreach(var w in windows){w.controlsVisible=!w.controlsVisible;w.root.GetChild(2).gameObject.SetActive(w.visible&&w.controlsVisible);}}
        public void SizeSelected(){if(selected!=null){selected.sizeIndex=(selected.sizeIndex+1)%4;SetSize(selected);}}
        public void CurveSelected(){if(selected!=null){selected.curveIndex=(selected.curveIndex+1)%4;SetSize(selected);}}
        public void MoveSelected(){if(selected==null)return;selected.focused=true;Place(selected,true);}
        public void ModeSelected(){if(selected!=null)CycleMode(selected);}
        public void FocusSelected(){if(selected==null)return;selected.focused=true;selected.sizeIndex=3;SetSize(selected);Place(selected,true);}
        public void ToggleCinema(){if(core==null||!core.State.SixDof)return;core.Passthrough.Toggle();if(!core.Passthrough.IsOn&&selected!=null)FocusSelected();}
        public static SkunkJamWorkspace Instance {get;private set;}
        string Folder=>Path.Combine(Application.persistentDataPath,"Videos");

        void Awake()=>Instance=this;
        void Start()
        {
            core=CoreServices.Instance;
            if(core!=null)core.Fusion.ModeChanging+=OnModeChanging;
            anchorManager=FindFirstObjectByType<ARAnchorManager>();
            BuildPhoneControls();
        }
        public bool OpenWindow()=>OpenWindow(true);
        bool OpenWindow(bool loadMovie)
        {
            if(core==null||VideoMaterial==null||windows.Count>=MaxWindows)return false;
            if(loadMovie&&!core.Fusion.IsArTracking)return false;
            int slot=0;
            while(windows.Exists(w=>w.slot==slot))slot++;
            var w=new Window{slot=slot,placement=core.Fusion.IsArTracking?Placement.Stay:Placement.Locked,allowOrientationOnly=!loadMovie};
            w.root=new GameObject("Spatial Display "+(slot+1)).transform;
            SceneManager.MoveGameObjectToScene(w.root.gameObject,gameObject.scene);
            w.root.SetParent(transform,false);
            // Real 3D geometry, same URP camera/depth pipeline as the arena.
            var frame=GameObject.CreatePrimitive(PrimitiveType.Quad);
            frame.name="Thin display rim";frame.transform.SetParent(w.root,false);
            Destroy(frame.GetComponent<Collider>());
            var frameMat=new Material(VideoMaterial){color=new Color(.035f,.045f,.065f)};
            frame.GetComponent<MeshRenderer>().sharedMaterial=frameMat;
            w.picture=GameObject.CreatePrimitive(PrimitiveType.Quad).transform;
            w.picture.name="Video surface";w.picture.SetParent(w.root,false);
            w.picture.localPosition=new Vector3(0,0,-.0025f);
            Destroy(w.picture.GetComponent<Collider>());
            w.material=new Material(VideoMaterial);
            w.picture.GetComponent<MeshRenderer>().sharedMaterial=w.material;
            foreach(var renderer in w.root.GetComponentsInChildren<MeshRenderer>())
            {renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;}
            // Each player owns a separate GPU target. Do not copy video frames through the CPU.
            int width=slot==0?1920:960, height=slot==0?1080:540;
            w.texture=new RenderTexture(width,height,0,RenderTextureFormat.ARGB32)
            {name="SJ Display "+slot,antiAliasing=1,useMipMap=false,autoGenerateMips=false};
            w.texture.Create();w.material.mainTexture=w.texture;
            var old=RenderTexture.active;RenderTexture.active=w.texture;GL.Clear(false,true,Color.black);RenderTexture.active=old;
            w.player=w.root.gameObject.AddComponent<VideoPlayer>();
            var p=w.player;
            p.playOnAwake=false;p.source=VideoSource.Url;p.renderMode=VideoRenderMode.RenderTexture;
            p.targetTexture=w.texture;p.aspectRatio=VideoAspectRatio.FitInside;p.skipOnDrop=true;
            p.waitForFirstFrame=true;p.audioOutputMode=VideoAudioOutputMode.Direct;
            p.prepareCompleted+=_=>{if(!windows.Contains(w))return;w.status="Ready";ApplyAudio();if(w.wantedPlay&&!w.suspended)p.Play();};
            p.errorReceived+=(_,error)=>{w.status="Cannot play source";w.wantedPlay=false;Debug.LogWarning("[Workspace] "+error);};
            p.loopPointReached+=_=>{w.wantedPlay=false;w.status="Ended";};
            // Frame material lifetime follows the individual display.
            w.frameMaterial=frameMat;
            w.videoMesh=new Mesh{name="Rounded spatial screen"};w.rimMesh=new Mesh{name="Floating screen rim"};
            w.picture.GetComponent<MeshFilter>().sharedMesh=w.videoMesh;
            frame.GetComponent<MeshFilter>().sharedMesh=w.rimMesh;
            BuildControls(w);
            windows.Add(w);selected=w;SetSize(w);Place(w);ApplyAudio();
            if(loadMovie)NextFile(w);
            return true;
        }
        void BuildControls(Window w)
        {
            var bar=M3.Canvas("Display controls",w.root,new Vector2(550,146),1f,Panel,22);
            bar.gameObject.AddComponent<GazeCanvas>();
            w.title=M3.Text("Title",bar,"DISPLAY "+(w.slot+1),M3Theme.Type.TitleMedium,new Vector2(0,48),new Vector2(520,35),Accent);
            w.play=M3.Button("Play",bar,"Play",M3Button.Variant.Tonal,new Vector2(-220,0),()=>Toggle(w),width:100);
            M3.Button("File",bar,"File",M3Button.Variant.Tonal,new Vector2(-110,0),()=>NextFile(w),width:100);
            M3.Button("Mirror",bar,"Laptop",M3Button.Variant.Tonal,Vector2.zero,()=>StartMirror(w,null),width:100);
            w.mode=M3.Button("Mode",bar,w.placement.ToString(),M3Button.Variant.Tonal,new Vector2(110,0),()=>CycleMode(w),width:100);
            M3.Button("Close",bar,"Close",M3Button.Variant.Outlined,new Vector2(220,0),()=>Close(w),width:100);
            w.audio=M3.Button("Audio",bar,"Audio",M3Button.Variant.Text,new Vector2(-220,-48),()=>{selected=w;ApplyAudio();},width:100);
            M3.Button("Size",bar,"Size",M3Button.Variant.Text,new Vector2(-110,-48),()=>{w.sizeIndex=(w.sizeIndex+1)%4;SetSize(w);},width:100);
            M3.Button("Curve",bar,"Curve",M3Button.Variant.Text,new Vector2(0,-48),()=>{w.curveIndex=(w.curveIndex+1)%4;SetSize(w);},width:100);
            M3.Button("Manual",bar,"Manual IP",M3Button.Variant.Text,new Vector2(110,-48),()=>ManualMirror(w),width:100);
            M3.Button("Place",bar,"Place",M3Button.Variant.Text,new Vector2(220,-48),()=>Place(w),width:100);
        }
        Window MirrorWindow()
        {
            // Reuse an existing mirror rather than create duplicates on repeated taps.
            var existing=windows.Find(w=>w.mirror!=null);
            if(existing!=null){selected=existing;ApplyAudio();return existing;}
            if(selected!=null)return selected;
            if(OpenWindow(false))return selected;
            pairingStatus="Display limit reached. Close a display and retry.";return null;
        }
        void StartMirror(Window w,string pairing)
        {
            if(w==null||!windows.Contains(w))return;
            if(w.mirror!=null&&w.mirror.Busy&&pairing==null)return;
            if(w.mirror!=null&&w.mirror.Receiving&&pairing==null){selected=w;ApplyAudio();Place(w,true);return;}
            HideKeyboard();w.player.Stop();w.wantedPlay=false;w.allowOrientationOnly=true;
            if(!core.Fusion.IsArTracking){RemoveAnchor(w);w.placement=Placement.Locked;w.mode.Text="Locked";Place(w,true);}
            if(rtcPump==null)rtcPump=StartCoroutine(Unity.WebRTC.WebRTC.Update());
            if(w.mirror==null)w.mirror=w.root.gameObject.AddComponent<SkunkJamMirrorReceiver>();
            w.name="Laptop mirror";w.play.Text="Mute";w.lastMirrorFrame=null;w.material.mainTexture=w.texture;
            var old=RenderTexture.active;RenderTexture.active=w.texture;GL.Clear(false,true,Color.black);RenderTexture.active=old;
            selected=w;ApplyAudio();
            if(pairing==null)w.mirror.Discover();
            else if(SkunkJamMirrorReceiver.Parse(pairing,out var ip,out var code))w.mirror.Connect(ip,code);
            HandInteractorRig.Guard(.45f);
        }
        void ManualMirror(Window w)
        {
            if(w==null||nativeKeyboard!=null)return;
            HideKeyboard();nativeKeyboardOwner=w;
            if(TouchScreenKeyboard.isSupported)
                nativeKeyboard=TouchScreenKeyboard.Open(PlayerPrefs.GetString("SkunkJam.LastMirrorAddress",""),TouchScreenKeyboardType.Default,false,false,false,false,"192.168.1.25/123456");
            else ShowKeyboard(w,true);
        }
        void PollNativeKeyboard()
        {
            if(nativeKeyboard==null)return;
            if(nativeKeyboard.status==TouchScreenKeyboard.Status.Visible)return;
            var value=nativeKeyboard.text;var status=nativeKeyboard.status;var w=nativeKeyboardOwner;
            nativeKeyboard=null;nativeKeyboardOwner=null;
            if(status!=TouchScreenKeyboard.Status.Done||w==null||!windows.Contains(w))return;
            if(!SkunkJamMirrorReceiver.Parse(value,out _,out _)){if(w.mirror!=null){w.mirror.Disconnect();Destroy(w.mirror);w.mirror=null;}pairingStatus=w.status="Invalid IP/code. Example: 192.168.1.25/123456";return;}
            PlayerPrefs.SetString("SkunkJam.LastMirrorAddress",value);StartMirror(w,value);
        }
        // Independent screen-space recovery controls; use the phone in hand before wearing it.
        void BuildPhoneControls()
        {
            var go=new GameObject("Phone mirror recovery",typeof(RectTransform),typeof(Canvas),typeof(UnityEngine.UI.CanvasScaler),typeof(UnityEngine.UI.GraphicRaycaster));
            SceneManager.MoveGameObjectToScene(go,gameObject.scene);go.transform.SetParent(transform,false);
            var canvas=go.GetComponent<Canvas>();canvas.renderMode=RenderMode.ScreenSpaceOverlay;canvas.sortingOrder=32000;
            var scaler=go.GetComponent<UnityEngine.UI.CanvasScaler>();scaler.uiScaleMode=UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;scaler.referenceResolution=new Vector2(1280,720);scaler.matchWidthOrHeight=.5f;
            var root=(RectTransform)go.transform;
            UnityEngine.UI.Button Button(string name,RectTransform parent,Vector2 pos,Vector2 size,UnityEngine.Events.UnityAction action)
            {
                var item=new GameObject(name,typeof(RectTransform),typeof(UnityEngine.UI.Image),typeof(UnityEngine.UI.Button));var rt=(RectTransform)item.transform;rt.SetParent(parent,false);rt.anchorMin=rt.anchorMax=new Vector2(1,0);rt.pivot=new Vector2(1,0);rt.anchoredPosition=pos;rt.sizeDelta=size;
                item.GetComponent<UnityEngine.UI.Image>().color=new Color(.10f,.17f,.25f,.97f);
                var label=new GameObject("Label",typeof(RectTransform),typeof(UnityEngine.UI.Text));label.transform.SetParent(rt,false);var lr=(RectTransform)label.transform;lr.anchorMin=Vector2.zero;lr.anchorMax=Vector2.one;lr.offsetMin=lr.offsetMax=Vector2.zero;var t=label.GetComponent<UnityEngine.UI.Text>();t.font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");t.fontSize=20;t.alignment=TextAnchor.MiddleCenter;t.color=Color.white;t.text=name;t.raycastTarget=false;
                var button=item.GetComponent<UnityEngine.UI.Button>();button.onClick.AddListener(action);return button;
            }
            Button("Laptop",root,new Vector2(-18,18),new Vector2(120,54),()=>{phoneMenuOpen=!phoneMenuOpen;phoneMenu.gameObject.SetActive(phoneMenuOpen);});
            var menu=new GameObject("Laptop connection",typeof(RectTransform),typeof(UnityEngine.UI.Image));phoneMenu=(RectTransform)menu.transform;phoneMenu.SetParent(root,false);phoneMenu.anchorMin=phoneMenu.anchorMax=new Vector2(1,0);phoneMenu.pivot=new Vector2(1,0);phoneMenu.anchoredPosition=new Vector2(-18,84);phoneMenu.sizeDelta=new Vector2(440,340);menu.GetComponent<UnityEngine.UI.Image>().color=new Color(.055f,.09f,.14f,.98f);
            var state=new GameObject("Status",typeof(RectTransform),typeof(UnityEngine.UI.Text));state.transform.SetParent(phoneMenu,false);var sr=(RectTransform)state.transform;sr.anchorMin=new Vector2(0,.66f);sr.anchorMax=Vector2.one;sr.offsetMin=new Vector2(14,0);sr.offsetMax=new Vector2(-14,-10);phoneStatus=state.GetComponent<UnityEngine.UI.Text>();phoneStatus.font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");phoneStatus.fontSize=22;phoneStatus.color=Color.white;phoneStatus.alignment=TextAnchor.MiddleCenter;phoneStatus.raycastTarget=false;
            Button("Find laptop",phoneMenu,new Vector2(-226,166),new Vector2(200,48),MirrorSelected);
            Button("Manual IP",phoneMenu,new Vector2(-14,166),new Vector2(200,48),ManualMirrorSelected);
            Button("Size",phoneMenu,new Vector2(-226,114),new Vector2(200,48),SizeSelected);
            Button("Curve",phoneMenu,new Vector2(-14,114),new Vector2(200,48),CurveSelected);
            Button("Mute / sound",phoneMenu,new Vector2(-226,62),new Vector2(200,48),ToggleSelected);
            Button("Reposition",phoneMenu,new Vector2(-14,62),new Vector2(200,48),()=>{if(selected!=null)Place(selected,true);});
            Button("Disconnect",phoneMenu,new Vector2(-226,10),new Vector2(200,44),()=>{if(selected?.mirror!=null)Close(selected);pairingStatus="Disconnected. Restart sharing to connect again.";});
            Button("Hide",phoneMenu,new Vector2(-14,10),new Vector2(200,44),()=>{phoneMenuOpen=false;phoneMenu.gameObject.SetActive(false);});
            menu.SetActive(false);
        }
        void SetSize(Window w)
        {
            float width=new[]{1.25f,1.8f,2.4f,4.0f}[w.sizeIndex],height=width/Mathf.Clamp(w.aspect,1.33f,2.4f);
            w.width=width;
            float arc=new[]{0f,20f,40f,65f}[w.curveIndex]*Mathf.Deg2Rad;
            BuildPanelMesh(w.videoMesh,width,height,arc,.035f);
            BuildPanelMesh(w.rimMesh,width+.009f,height+.009f,arc,.039f);
            var bar=(RectTransform)w.root.GetChild(2);
            float scale=Mathf.Clamp(width/760f,.0015f,.0036f);
            bar.GetComponent<M3Fade>().SetBaseScale(Vector3.one*scale);
            bar.localPosition=new Vector3(0,-height*.5f-146f*scale*.5f-.025f,-.012f);
        }
        // Circular arc (not a bent cube), rounded edges; a single texture-mapped mesh.
        public static void BuildPanelMesh(Mesh mesh,float width,float height,float arc,float corner)
        {
            const int columns=64;
            var verts=new Vector3[(columns+1)*2];var uv=new Vector2[verts.Length];var triangles=new int[columns*6];
            float radius=arc>1e-5f?width/arc:0;
            corner=Mathf.Min(corner,Mathf.Min(width,height)*.2f);
            for(int i=0;i<=columns;i++)
            {
                float u=i/(float)columns,x=(u-.5f)*width;
                float edge=Mathf.Max(0,Mathf.Abs(x)-(width*.5f-corner));
                float inset=corner-Mathf.Sqrt(Mathf.Max(0,corner*corner-edge*edge));
                float y=height*.5f-inset;
                float t=(u-.5f)*arc;
                float px=radius>0?radius*Mathf.Sin(t):x;
                float z=radius>0?radius*(Mathf.Cos(t)-1):0;
                verts[2*i]=new Vector3(px,-y,z);verts[2*i+1]=new Vector3(px,y,z);
                uv[2*i]=new Vector2(u,inset/height);uv[2*i+1]=new Vector2(u,1-inset/height);
                if(i==columns)continue;
                int j=i*6,k=i*2;
                triangles[j]=k;triangles[j+1]=k+1;triangles[j+2]=k+2;
                triangles[j+3]=k+2;triangles[j+4]=k+1;triangles[j+5]=k+3;
            }
            mesh.Clear();mesh.vertices=verts;mesh.uv=uv;mesh.triangles=triangles;mesh.RecalculateNormals();mesh.RecalculateBounds();
        }
        Quaternion Heading()
        {
            var f=Vector3.ProjectOnPlane(core.Head.forward,Vector3.up);
            return f.sqrMagnitude<.001f?Quaternion.identity:Quaternion.LookRotation(f.normalized,Vector3.up);
        }
        Pose Target(Window w,bool focus=false)
        {
            var heading=w.placement==Placement.Locked?core.Head.rotation:Heading();
            // Slot 0 is centered; secondary displays are arranged on either side.
            float zoom=Mathf.Max(1f,core.Rig.ViewMagnification);
            focus=focus||w.focused;
            float yaw=focus?0:w.slot==0?0:w.slot==1?-34:34;
            var rot=heading*Quaternion.Euler(0,yaw,0);
            float distance=w.distance;
            if(focus&&!core.Passthrough.IsOn)distance=3.4f;
            return new Pose(core.Head.position+rot*new Vector3(0,.22f,distance),rot);
        }
        void Place(Window w,bool focus=false)
        {
            if(core==null||(!core.Fusion.IsArTracking&&!(w.allowOrientationOnly&&w.placement==Placement.Locked)))return;
            w.distance=Mathf.Max(1.6f,w.width*1.05f)*Mathf.Max(1f,core.Rig.ViewMagnification);
            var pose=Target(w,focus);
            w.root.SetPositionAndRotation(pose.position,pose.rotation);
            if(w.placement==Placement.Stay){SaveSessionPose(w,pose);AttachAnchor(w,pose);}
        }
        void SaveSessionPose(Window w,Pose pose){var session=core.Fusion.SessionToWorld;var inv=Quaternion.Inverse(session.rotation);w.anchor=new Pose(inv*(pose.position-session.position),inv*pose.rotation);w.anchorValid=true;}
        void RemoveAnchor(Window w)
        {
            w.anchorRevision++;w.anchorPending=false;w.anchorValid=false;
            if(w.nativeAnchor!=null && anchorManager!=null && anchorManager.enabled)
                anchorManager.TryRemoveAnchor(w.nativeAnchor);
            w.nativeAnchor=null;
        }
        async void AttachAnchor(Window w,Pose pose)
        {
            RemoveAnchor(w);SaveSessionPose(w,pose);
            int revision=w.anchorRevision;
            if(anchorManager==null||!anchorManager.enabled||anchorManager.subsystem==null)
            {w.status="Session-locked (native anchor unavailable)";return;}
            w.anchorPending=true;
            try
            {
                var result=await anchorManager.TryAddAnchorAsync(pose);
                if(this==null)return;
                if(!windows.Contains(w)||revision!=w.anchorRevision)
                {
                    if(result.status.IsSuccess()&&result.value!=null&&anchorManager!=null&&anchorManager.enabled)
                        anchorManager.TryRemoveAnchor(result.value);
                    return;
                }
                w.anchorPending=false;
                if(result.status.IsSuccess()&&result.value!=null)
                {w.nativeAnchor=result.value;w.anchorValid=true;w.status="AR anchor ready";}
                else {w.status="Session-locked (native anchor failed)";}
            }
            catch(Exception e)
            {
                if(this!=null&&windows.Contains(w)&&revision==w.anchorRevision)
                {w.anchorPending=false;w.status="Session-locked";Debug.LogWarning(e.Message);}
            }
        }
        void CycleMode(Window w)
        {
            w.placement=(Placement)(((int)w.placement+1)%3);
            if(!core.Fusion.IsArTracking&&w.allowOrientationOnly){w.placement=Placement.Locked;w.mode.Text="Locked";return;}
            if(w.placement==Placement.Stay)
                AttachAnchor(w,new Pose(w.root.position,w.root.rotation));
            else RemoveAnchor(w);
            w.mode.Text=w.placement.ToString();
        }
        public void RecallAll()
        {
            if(core==null)return;
            foreach(var w in windows){w.focused=false;w.controlsVisible=true;Place(w);w.root.GetChild(2).gameObject.SetActive(w.visible);}
        }
        public void CloseAll()
        {
            HideKeyboard();
            for(int i=windows.Count-1;i>=0;i--)Close(windows[i]);
        }
        void Close(Window w)
        {
            if(!windows.Remove(w))return;
            if(keyboardOwner==w)HideKeyboard();
            if(nativeKeyboardOwner==w){if(nativeKeyboard!=null)nativeKeyboard.active=false;nativeKeyboard=null;nativeKeyboardOwner=null;}
            RemoveAnchor(w);
            if(w.mirror!=null){w.mirror.Disconnect();Destroy(w.mirror);w.mirror=null;}
            w.player.Stop();w.player.targetTexture=null;
            Destroy(w.root.gameObject);
            w.texture.Release();Destroy(w.texture);Destroy(w.material);if(w.frameMaterial!=null)Destroy(w.frameMaterial);if(w.videoMesh!=null)Destroy(w.videoMesh);if(w.rimMesh!=null)Destroy(w.rimMesh);
            if(selected==w)selected=windows.Count==0?null:windows[0];
            ApplyAudio();
        }
        void ApplyAudio()
        {
            foreach(var w in windows)
            {
                bool audible=selected==w;
                w.audio.Text=audible?"Sound on":"Sound off";
                if(w.mirror!=null)w.mirror.Muted=!audible||w.suspended;
                if(w.player.isPrepared)
                    for(ushort i=0;i<w.player.audioTrackCount;i++)w.player.SetDirectAudioMute(i,!audible);
            }
        }
        void Toggle(Window w)
        {
            if(w.mirror!=null){if(selected!=w){selected=w;ApplyAudio();}else w.mirror.Muted=!w.mirror.Muted;w.play.Text=w.mirror.Muted?"Unmute":"Mute";w.audio.Text=w.mirror.Muted?"Sound off":"Sound on";return;}
            if(!w.player.isPrepared){if(string.IsNullOrEmpty(w.player.url))NextFile(w);else w.wantedPlay=!w.wantedPlay;return;}
            w.wantedPlay=!w.player.isPlaying;
            if(w.wantedPlay&&!w.suspended)w.player.Play();else w.player.Pause();
        }
        void Seek(Window w,double seconds)
        {
            var p=w.player;if(p.isPrepared&&p.canSetTime&&p.length>0)
                p.time=Math.Max(0,Math.Min(p.length-.1,p.time+seconds));
        }
        void Play(Window w,string url,string label)
        {
            if(w.mirror!=null){w.mirror.Disconnect();Destroy(w.mirror);w.mirror=null;}
            w.play.Text="Play";w.aspect=16f/9f;w.material.mainTexture=w.texture;SetSize(w);
            w.player.Stop();w.name=label;w.status="Loading";w.wantedPlay=true;
            w.player.isLooping=label.StartsWith("SkunkJamCinema",StringComparison.OrdinalIgnoreCase);
            w.player.url=url;w.player.Prepare();
        }
        void NextFile(Window w)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                var files=new List<string>();
                foreach(var f in Directory.GetFiles(Folder))
                    if(IsVideoPath(f))files.Add(f);
                files.Sort(StringComparer.OrdinalIgnoreCase);
                foreach(var name in new[]{"SkunkJamCinema.mp4","SkunkJamCinema2.mp4"})
                {var sample=Path.Combine(Application.streamingAssetsPath,name);if(File.Exists(sample))files.Add(sample); }
                if(files.Count==0){w.status="Add MP4 in Files / Videos";return;}
                if(w.fileIndex<0)w.fileIndex=w.slot%files.Count;else w.fileIndex=(w.fileIndex+1)%files.Count;
                string file=files[w.fileIndex];Play(w,new Uri(file).AbsoluteUri,Path.GetFileNameWithoutExtension(file));
            }catch(Exception e){w.status="File access failed";Debug.LogWarning(e.Message);}
        }
        static bool IsVideoPath(string path)=>path.EndsWith(".mp4",StringComparison.OrdinalIgnoreCase)||path.EndsWith(".mov",StringComparison.OrdinalIgnoreCase)||path.EndsWith(".m4v",StringComparison.OrdinalIgnoreCase);
        void ShowKeyboard(Window w,bool mirror=false)
        {
            HideKeyboard();
            keyboardOwner=w;entry="";shift=false;mirrorEntry=mirror;
            keyboard=M3.Canvas("Spatial URL keyboard",null,new Vector2(660,410),.7f,Panel,22);
            SceneManager.MoveGameObjectToScene(keyboard.gameObject,gameObject.scene);
            keyboard.SetParent(transform,false);
            keyboard.gameObject.AddComponent<GazeCanvas>();
            keyboardText=M3.Text("URL",keyboard,mirror?"Laptop IP/code or HTTPS media URL":"Enter direct HTTPS media URL",M3Theme.Type.BodyMedium,new Vector2(0,170),new Vector2(620,45),Accent);
            string[] rows={"1234567890","qwertyuiop","asdfghjkl-","zxcvbnm._/"};
            for(int r=0;r<rows.Length;r++)for(int c=0;c<rows[r].Length;c++)
            {
                string key=rows[r][c].ToString();
                M3.Button("Key "+key,keyboard,key,M3Button.Variant.Tonal,new Vector2(-270+c*60,110-r*60),()=>Append(shift?key.ToUpperInvariant():key),width:56);
            }
            M3.Button("Prefix",keyboard,mirror?"Paste":"https://",M3Button.Variant.Outlined,new Vector2(-255,-145),()=>Append(mirror?GUIUtility.systemCopyBuffer:"https://"),width:140);
            M3.Button("Shift",keyboard,mirror?"https://":"Shift",M3Button.Variant.Outlined,new Vector2(-120,-145),()=>{if(mirror)Append("https://");else shift=!shift;},width:115);
            M3.Button("Delete",keyboard,"Delete",M3Button.Variant.Outlined,new Vector2(0,-145),()=>{if(entry.Length>0)entry=entry.Substring(0,entry.Length-1);UpdateKeyboard();},width:115);
            M3.Button("Play URL",keyboard,mirror?"Connect":"Play URL",M3Button.Variant.Filled,new Vector2(130,-145),SubmitUrl,width:140);
            M3.Button("Hide",keyboard,"Hide",M3Button.Variant.Text,new Vector2(265,-145),HideKeyboard,width:105);
            var rot=core.Head.rotation;
            float zoom=Mathf.Max(1f,core.Rig.ViewMagnification);
            keyboard.GetComponent<M3Fade>().SetBaseScale(Vector3.one*M3Theme.DpToMeters(1f,.7f)*.65f/zoom);
            keyboard.SetPositionAndRotation(core.Head.position+rot*new Vector3(0,-.055f,.7f),rot);
        }
        void Append(string text){if(entry.Length+text.Length<=2048)entry+=text;UpdateKeyboard();}
        void UpdateKeyboard(){if(keyboardText!=null)keyboardText.text=entry.Length==0?(mirrorEntry?"Laptop IP/code or HTTPS media URL":"Enter direct HTTPS media URL"):entry.Length>75?"…"+entry.Substring(entry.Length-74):entry;}
        void SubmitUrl()
        {
            if(keyboardOwner==null)return;
            if(mirrorEntry&&SkunkJamMirrorReceiver.Parse(entry,out var address,out var code))
            {
                var w=keyboardOwner;HideKeyboard();w.player.Stop();
                if(rtcPump==null)rtcPump=StartCoroutine(Unity.WebRTC.WebRTC.Update());
                if(w.mirror==null)w.mirror=w.root.gameObject.AddComponent<SkunkJamMirrorReceiver>();
                w.name="Laptop mirror";w.play.Text="Mute";w.lastMirrorFrame=null;w.material.mainTexture=w.texture;w.mirror.Connect(address,code);selected=w;ApplyAudio();return;
            }
            if(Uri.TryCreate(entry,UriKind.Absolute,out var uri)&&uri.Scheme=="https"&&IsVideoPath(uri.AbsolutePath))
            {var w=keyboardOwner;HideKeyboard();Play(w,uri.AbsoluteUri,uri.Host);}
            else if(keyboardText!=null)keyboardText.text="Enter laptop IP/code or direct HTTPS MP4/MOV.";
        }
        void HideKeyboard()
        {
            keyboardOwner=null;if(keyboard!=null)Destroy(keyboard.gameObject);keyboard=null;keyboardText=null;
        }
        void OnModeChanging(HeadPoseFusion.Mode mode)
        {
            // A new AR session has a different origin; never silently reuse the old anchor.
            foreach(var w in windows){RemoveAnchor(w);Suspend(w,true);if(w.allowOrientationOnly){w.placement=Placement.Locked;w.mode.Text="Locked";}}
            if(roomRoot!=null)
            {
                roomRoot.gameObject.SetActive(false);
                for(int i=roomRoot.childCount-1;i>=0;i--)Destroy(roomRoot.GetChild(i).gameObject);
                SkunkJamStudioDemo.InvalidateRoomPreview();
            }
            HideKeyboard();
        }
        void Suspend(Window w,bool suspend)
        {
            if(w.suspended==suspend)return;
            w.suspended=suspend;
            if(w.mirror!=null){w.mirror.Muted=suspend||selected!=w;return;}
            if(suspend)w.player.Pause();
            else if(w.wantedPlay&&w.player.isPrepared)w.player.Play();
        }
        void LateUpdate()
        {
            if(core==null)return;
            PollNativeKeyboard();
            if(phoneStatus!=null&&Time.unscaledTime>=nextPhoneStatus){nextPhoneStatus=Time.unscaledTime+.25f;phoneStatus.text=MirrorStatus;}
            bool tracking=core.Fusion.IsArTracking;
            bool scanning=SkunkJamRuntime.Instance!=null&&SkunkJamRuntime.Instance.NativeScanActive;
            bool visible=tracking&&!scanning;
            if(roomRoot!=null&&roomRoot.gameObject.activeSelf!=visible)roomRoot.gameObject.SetActive(visible);
            foreach(var w in windows)
            {
                if(w.mirror!=null)
                {
                    var frame=w.mirror.Frame;
                    if(frame==null&&w.lastMirrorFrame!=null){w.material.mainTexture=w.texture;w.lastMirrorFrame=null;}
                    if(frame!=null)
                    {
                        if(w.lastMirrorFrame!=frame){w.lastMirrorFrame=frame;w.material.mainTexture=frame;}
                        float aspect=(float)frame.width/Mathf.Max(1,frame.height);
                        if(Mathf.Abs(aspect-w.aspect)>.02f){w.aspect=aspect;SetSize(w);}
                    }
                }
                bool anchored=w.nativeAnchor!=null&&w.nativeAnchor.trackingState==TrackingState.Tracking;
                bool orientationOnly=w.allowOrientationOnly&&w.placement==Placement.Locked&&!scanning;
                bool show=(visible||orientationOnly)&&(anchored||w.anchorValid||w.anchorPending||w.placement!=Placement.Stay);
                // Disable the actual graphics instead of the whole root, preserving player state.
                if(w.visible!=show)
                {
                    w.visible=show;Suspend(w,!show);
                    w.root.GetChild(0).GetComponent<MeshRenderer>().enabled=show;
                    w.picture.GetComponent<MeshRenderer>().enabled=show;
                    w.root.GetChild(2).gameObject.SetActive(show&&w.controlsVisible);
                }
                if(!show)continue;
                if(w.placement==Placement.Stay)
                {
                    if(HandInteractorRig.Interacting)continue;
                    if(anchored)w.root.SetPositionAndRotation(w.nativeAnchor.transform.position,w.nativeAnchor.transform.rotation);
                    else if(w.anchorValid){var session=core.Fusion.SessionToWorld;w.root.SetPositionAndRotation(session.position+session.rotation*w.anchor.position,session.rotation*w.anchor.rotation);}
                }
                else
                {
                    if(HandInteractorRig.Interacting)continue;
                    var target=Target(w);if(w.placement==Placement.Follow&&Vector3.Distance(w.root.position,target.position)<.35f&&Quaternion.Angle(w.root.rotation,target.rotation)<14f)continue;
                    float a=w.placement==Placement.Locked?1f:1-Mathf.Exp(-Time.unscaledDeltaTime*3f);
                    w.root.SetPositionAndRotation(Vector3.Lerp(w.root.position,target.position,a),Quaternion.Slerp(w.root.rotation,target.rotation,a));
                }
                Suspend(w,false);
            }
            if(!visible&&keyboard!=null)HideKeyboard();
            // Keyboard remains where it was opened until explicitly hidden or tracking is lost.
            if(Time.unscaledTime<nextStatus)return;
            nextStatus=Time.unscaledTime+.5f;
            foreach(var w in windows)
            {
                string state=w.mirror!=null?w.mirror.Status+(w.mirror.HasAudio?" / audio":" / no audio track"):w.player.isPlaying?"Playing":w.player.isPrepared?"Paused":w.status;
                if(w.player.isPrepared){int t=(int)Math.Max(0,w.player.time);state+="  "+(t/60).ToString("00")+":"+(t%60).ToString("00");}
                string label=w.name.Length>30?w.name.Substring(0,29)+"…":w.name;
                w.title.text="DISPLAY "+(w.slot+1)+"  /  "+label+"  •  "+state;
            }
        }
        void OnDestroy(){if(core!=null)core.Fusion.ModeChanging-=OnModeChanging;CloseAll();if(Instance==this)Instance=null;}
    }
}
