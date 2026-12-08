using System;
using System.Collections.Generic;
using System.IO;
using CardboardXR.Interaction;
using CardboardXR.Stereo;
using CardboardXR.UI;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Video;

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
            public int slot, fileIndex=-1, sizeIndex=0;
            public Transform root, picture;
            public Material material;
            public RenderTexture texture;
            public VideoPlayer player;
            public TMP_Text title;
            public M3Button audio, mode;
            public Placement placement;
            public Pose anchor;
            public bool anchorValid, wantedPlay, suspended, visible=true;
            public string name="No video", status="Choose a file";
        }
        readonly List<Window> windows=new();
        CoreServices core;
        Window selected, keyboardOwner;
        RectTransform keyboard;
        TMP_Text keyboardText;
        string entry="";
        bool shift;
        float nextStatus;
        static readonly Color Panel=new(.09f,.105f,.14f,.97f);
        static readonly Color Accent=new(.65f,.83f,1f);
        public int Count=>windows.Count;
        public string Summary=>windows.Count+" / "+MaxWindows+" displays";
        public static SkunkJamWorkspace Instance {get;private set;}
        string Folder=>Path.Combine(Application.persistentDataPath,"Videos");

        void Awake()=>Instance=this;
        void Start()
        {
            core=CoreServices.Instance;
            if(core!=null)core.Fusion.ModeChanging+=OnModeChanging;
        }
        public bool OpenWindow()
        {
            if(core==null||VideoMaterial==null||windows.Count>=MaxWindows)return false;
            if(!core.Fusion.IsArTracking)return false;
            int slot=0;
            while(windows.Exists(w=>w.slot==slot))slot++;
            var w=new Window{slot=slot,placement=Placement.Stay};
            w.root=new GameObject("Spatial Display "+(slot+1)).transform;
            w.root.SetParent(transform,false);
            // Real 3D geometry, same URP camera/depth pipeline as the arena.
            var frame=GameObject.CreatePrimitive(PrimitiveType.Cube);
            frame.name="Display frame";frame.transform.SetParent(w.root,false);
            Destroy(frame.GetComponent<Collider>());
            var frameMat=new Material(VideoMaterial){color=new Color(.035f,.045f,.065f)};
            frame.GetComponent<MeshRenderer>().sharedMaterial=frameMat;
            w.picture=GameObject.CreatePrimitive(PrimitiveType.Quad).transform;
            w.picture.name="Video surface";w.picture.SetParent(w.root,false);
            w.picture.localPosition=new Vector3(0,0,-.018f);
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
            w.root.gameObject.AddComponent<SkunkJamDisplayResources>().Frame=frameMat;
            BuildControls(w);
            windows.Add(w);selected=w;SetSize(w);Place(w);ApplyAudio();
            NextFile(w);
            return true;
        }
        void BuildControls(Window w)
        {
            var bar=M3.Canvas("Display controls",w.root,new Vector2(550,146),1f,Panel,22);
            bar.gameObject.AddComponent<GazeCanvas>();
            w.title=M3.Text("Title",bar,"DISPLAY "+(w.slot+1),M3Theme.Type.TitleMedium,new Vector2(0,48),new Vector2(520,35),Accent);
            M3.Button("Play",bar,"Play",M3Button.Variant.Tonal,new Vector2(-220,0),()=>Toggle(w),width:100);
            M3.Button("File",bar,"File",M3Button.Variant.Tonal,new Vector2(-110,0),()=>NextFile(w),width:100);
            M3.Button("URL",bar,"URL",M3Button.Variant.Tonal,Vector2.zero,()=>ShowKeyboard(w),width:100);
            w.mode=M3.Button("Mode",bar,"Stay",M3Button.Variant.Tonal,new Vector2(110,0),()=>CycleMode(w),width:100);
            M3.Button("Close",bar,"Close",M3Button.Variant.Outlined,new Vector2(220,0),()=>Close(w),width:100);
            w.audio=M3.Button("Audio",bar,"Audio",M3Button.Variant.Text,new Vector2(-220,-48),()=>{selected=w;ApplyAudio();},width:100);
            M3.Button("Size",bar,"Size",M3Button.Variant.Text,new Vector2(-110,-48),()=>{w.sizeIndex=(w.sizeIndex+1)%3;SetSize(w);},width:100);
            M3.Button("Back",bar,"-10s",M3Button.Variant.Text,new Vector2(0,-48),()=>Seek(w,-10),width:100);
            M3.Button("Forward",bar,"+10s",M3Button.Variant.Text,new Vector2(110,-48),()=>Seek(w,10),width:100);
            M3.Button("Place",bar,"Place",M3Button.Variant.Text,new Vector2(220,-48),()=>Place(w),width:100);
        }
        void SetSize(Window w)
        {
            float width=new[]{1.25f,1.8f,2.4f}[w.sizeIndex],height=width*9f/16f;
            w.picture.localScale=new Vector3(width,height,1);
            w.root.GetChild(0).localScale=new Vector3(width+.045f,height+.045f,.025f);
            var bar=(RectTransform)w.root.GetChild(2);
            float scale=width/550f;
            bar.GetComponent<M3Fade>().SetBaseScale(Vector3.one*scale);
            bar.localPosition=new Vector3(0,-height*.5f-146f*scale*.5f-.055f,-.02f);
        }
        Quaternion Heading()
        {
            var f=Vector3.ProjectOnPlane(core.Head.forward,Vector3.up);
            return f.sqrMagnitude<.001f?Quaternion.identity:Quaternion.LookRotation(f.normalized,Vector3.up);
        }
        Pose Target(Window w)
        {
            var heading=w.placement==Placement.Locked?core.Head.rotation:Heading();
            // Slot 0 is centered; secondary displays are arranged on either side.
            float yaw=w.slot==0?0:w.slot==1?-37:37;
            var rot=heading*Quaternion.Euler(0,yaw,0);
            return new Pose(core.Head.position+rot*new Vector3(0,.22f,2.35f),rot);
        }
        void Place(Window w)
        {
            if(core==null||!core.Fusion.IsArTracking)return;
            var pose=Target(w);
            w.root.SetPositionAndRotation(pose.position,pose.rotation);
            var session=core.Fusion.SessionToWorld;
            var inv=Quaternion.Inverse(session.rotation);
            w.anchor=new Pose(inv*(pose.position-session.position),inv*pose.rotation);
            w.anchorValid=true;
        }
        void CycleMode(Window w)
        {
            w.placement=(Placement)(((int)w.placement+1)%3);
            if(w.placement==Placement.Stay)
            {
                var session=core.Fusion.SessionToWorld;var inv=Quaternion.Inverse(session.rotation);
                w.anchor=new Pose(inv*(w.root.position-session.position),inv*w.root.rotation);w.anchorValid=core.Fusion.IsArTracking;
            }
            w.mode.Text=w.placement.ToString();
        }
        public void RecallAll()
        {
            if(core==null||!core.Fusion.IsArTracking)return;
            foreach(var w in windows)Place(w);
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
            w.player.Stop();w.player.targetTexture=null;
            Destroy(w.root.gameObject);
            w.texture.Release();Destroy(w.texture);Destroy(w.material);
            if(selected==w)selected=windows.Count==0?null:windows[0];
            ApplyAudio();
        }
        void ApplyAudio()
        {
            foreach(var w in windows)
            {
                bool audible=selected==w;
                w.audio.Text=audible?"Sound on":"Sound off";
                if(w.player.isPrepared)
                    for(ushort i=0;i<w.player.audioTrackCount;i++)w.player.SetDirectAudioMute(i,!audible);
            }
        }
        void Toggle(Window w)
        {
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
            w.player.Stop();w.name=label;w.status="Loading";w.wantedPlay=true;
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
                var sample=Path.Combine(Application.streamingAssetsPath,"SkunkJamCinema.mp4");
                if(File.Exists(sample))files.Add(sample);
                if(files.Count==0){w.status="Add MP4 in Files / Videos";return;}
                if(w.fileIndex<0)w.fileIndex=w.slot%files.Count;else w.fileIndex=(w.fileIndex+1)%files.Count;
                string file=files[w.fileIndex];Play(w,new Uri(file).AbsoluteUri,Path.GetFileNameWithoutExtension(file));
            }catch(Exception e){w.status="File access failed";Debug.LogWarning(e.Message);}
        }
        static bool IsVideoPath(string path)=>path.EndsWith(".mp4",StringComparison.OrdinalIgnoreCase)||path.EndsWith(".mov",StringComparison.OrdinalIgnoreCase)||path.EndsWith(".m4v",StringComparison.OrdinalIgnoreCase);
        void ShowKeyboard(Window w)
        {
            HideKeyboard();
            keyboardOwner=w;entry="";shift=false;
            keyboard=M3.Canvas("Spatial URL keyboard",transform,new Vector2(660,410),.7f,Panel,22);
            keyboard.gameObject.AddComponent<GazeCanvas>();
            keyboardText=M3.Text("URL",keyboard,"Enter direct HTTPS media URL",M3Theme.Type.BodyMedium,new Vector2(0,170),new Vector2(620,45),Accent);
            string[] rows={"1234567890","qwertyuiop","asdfghjkl-","zxcvbnm._/"};
            for(int r=0;r<rows.Length;r++)for(int c=0;c<rows[r].Length;c++)
            {
                string key=rows[r][c].ToString();
                M3.Button("Key "+key,keyboard,key,M3Button.Variant.Tonal,new Vector2(-270+c*60,110-r*60),()=>Append(shift?key.ToUpperInvariant():key),width:56);
            }
            M3.Button("Prefix",keyboard,"https://",M3Button.Variant.Outlined,new Vector2(-255,-145),()=>Append("https://"),width:140);
            M3.Button("Shift",keyboard,"Shift",M3Button.Variant.Outlined,new Vector2(-120,-145),()=>shift=!shift,width:115);
            M3.Button("Delete",keyboard,"Delete",M3Button.Variant.Outlined,new Vector2(0,-145),()=>{if(entry.Length>0)entry=entry.Substring(0,entry.Length-1);UpdateKeyboard();},width:115);
            M3.Button("Play URL",keyboard,"Play URL",M3Button.Variant.Filled,new Vector2(130,-145),SubmitUrl,width:140);
            M3.Button("Hide",keyboard,"Hide",M3Button.Variant.Text,new Vector2(265,-145),HideKeyboard,width:105);
            var rot=Heading();keyboard.SetPositionAndRotation(core.Head.position+rot*new Vector3(0,-.13f,.7f),rot);
        }
        void Append(string text){if(entry.Length+text.Length<=2048)entry+=text;UpdateKeyboard();}
        void UpdateKeyboard(){if(keyboardText!=null)keyboardText.text=entry.Length==0?"Enter direct HTTPS media URL":entry.Length>75?"…"+entry.Substring(entry.Length-74):entry;}
        void SubmitUrl()
        {
            if(keyboardOwner==null)return;
            if(Uri.TryCreate(entry,UriKind.Absolute,out var uri)&&uri.Scheme=="https"&&IsVideoPath(uri.AbsolutePath))
            {var w=keyboardOwner;HideKeyboard();Play(w,uri.AbsoluteUri,uri.Host);}
            else if(keyboardText!=null)keyboardText.text="Enter a direct HTTPS MP4/MOV link (not a webpage).";
        }
        void HideKeyboard()
        {
            keyboardOwner=null;if(keyboard!=null)Destroy(keyboard.gameObject);keyboard=null;keyboardText=null;
        }
        void OnModeChanging(HeadPoseFusion.Mode mode)
        {
            // A new AR session has a different origin; never silently reuse the old anchor.
            foreach(var w in windows){w.anchorValid=false;Suspend(w,true);}
            HideKeyboard();
        }
        void Suspend(Window w,bool suspend)
        {
            if(w.suspended==suspend)return;
            w.suspended=suspend;
            if(suspend)w.player.Pause();
            else if(w.wantedPlay&&w.player.isPrepared)w.player.Play();
        }
        void LateUpdate()
        {
            if(core==null)return;
            bool tracking=core.Fusion.IsArTracking;
            bool scanning=SkunkJamRuntime.Instance!=null&&SkunkJamRuntime.Instance.NativeScanActive;
            bool visible=tracking&&!scanning;
            foreach(var w in windows)
            {
                bool show=visible&&(w.anchorValid||w.placement!=Placement.Stay);
                // Disable the actual graphics instead of the whole root, preserving player state.
                if(w.visible!=show)
                {
                    w.visible=show;Suspend(w,!show);
                    w.root.GetChild(0).GetComponent<MeshRenderer>().enabled=show;
                    w.picture.GetComponent<MeshRenderer>().enabled=show;
                    w.root.GetChild(2).gameObject.SetActive(show);
                }
                if(!show)continue;
                if(w.placement==Placement.Stay)
                {
                    var s=core.Fusion.SessionToWorld;
                    w.root.SetPositionAndRotation(s.position+s.rotation*w.anchor.position,s.rotation*w.anchor.rotation);
                }
                else
                {
                    var target=Target(w);float a=w.placement==Placement.Locked?1f:1-Mathf.Exp(-Time.unscaledDeltaTime*5f);
                    w.root.SetPositionAndRotation(Vector3.Lerp(w.root.position,target.position,a),Quaternion.Slerp(w.root.rotation,target.rotation,a));
                }
                Suspend(w,false);
            }
            if(!visible&&keyboard!=null)HideKeyboard();
            if(Time.unscaledTime<nextStatus)return;
            nextStatus=Time.unscaledTime+.5f;
            foreach(var w in windows)
            {
                string state=w.player.isPlaying?"Playing":w.player.isPrepared?"Paused":w.status;
                if(w.player.isPrepared){int t=(int)Math.Max(0,w.player.time);state+="  "+(t/60).ToString("00")+":"+(t%60).ToString("00");}
                string label=w.name.Length>30?w.name.Substring(0,29)+"…":w.name;
                w.title.text="DISPLAY "+(w.slot+1)+"  /  "+label+"  •  "+state;
            }
        }
        void OnDestroy(){if(core!=null)core.Fusion.ModeChanging-=OnModeChanging;CloseAll();if(Instance==this)Instance=null;}
    }
    public sealed class SkunkJamDisplayResources : MonoBehaviour
    {
        public Material Frame;
        void OnDestroy(){if(Frame!=null)Destroy(Frame);}
    }
}
