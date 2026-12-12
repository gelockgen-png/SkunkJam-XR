using System;
using System.IO;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using CardboardXR.Hands;
using CardboardXR.Interaction;
using CardboardXR.UI;
using CardboardXR.Stereo;
using UnityEngine;
using UnityEngine.Rendering;
using TMPro;
namespace CardboardXR.Demos {
    // Lives in the original Unity arena. Never drives or replaces the head pose or lens compositor.
    [DefaultExecutionOrder(100)]
    public sealed class SkunkJamArenaPlay : MonoBehaviour {
        CoreServices core; Transform environment,player,viewItem,mag,slide,effect,grip,support;
        RectTransform hud,menu,quick; TMP_Text readout,selection; Action exitArena,apps; readonly SJControllerFusion tracking=new(); SJStickCalibration stickCal; readonly RaycastHit[] castHits=new RaycastHit[48]; readonly Collider[] overlapHits=new Collider[48]; bool quickOpen,stickLatched,clickHeld,clickLong,requestPulse,spawnReady; ScreenFade wallFade; M3Button[] menuButtons; float clickStart; int selected; string calMessage=""; float messageUntil; float heightOffset,reachOffset; Action[] actions; string[] labels; readonly int[] packet=new int[12];
        readonly List<Material> materials=new(); readonly List<Mesh> meshes=new(); readonly List<Transform> targets=new();
        Avatar avatar; AudioSource audioSource; AudioClip click; LineRenderer line; Material sharedTint;
        Vector3 baseFeet,initialHead; Transform opticalMarker; bool markerMode=true; float visualBodyY; bool visualBodyReady; Quaternion bodyYaw=Quaternion.identity;
        bool running,primed,flip,compact=true; int presses,clicks,lastSeq,ammo=24,score;
        float nextPulse,reloadUntil,shotTime,walkPhase,walkBlend;  Vector3 magHome,slideHome; float nextHud;
        public bool Paused {get;set;}
#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void SJGameStart();
        [DllImport("__Internal")] static extern void SJGameStop();
        [DllImport("__Internal")] static extern int SJGameRead([Out]int[] values);
#endif
        public void Begin(CoreServices services,Transform original,Action openMenu,Action exit,Action back) {
            if(original==null){Debug.LogError("Original arena missing.");return;}
            core=services;environment=original;stickCal=new SJStickCalibration();heightOffset=PlayerPrefs.GetFloat("SJ.ViewHeight",0);reachOffset=PlayerPrefs.GetFloat("SJ.ViewReach",0);exitArena=exit;apps=back;core.Fusion.ArenaOffset=Vector3.zero;initialHead=core.Head.position;
            baseFeet=new Vector3(initialHead.x,environment.position.y,initialHead.z);
            bodyYaw=Heading();HandJointsView.ArenaSuppress=true;
            player=new GameObject("First person avatar").transform;player.SetParent(transform,false);player.position=baseFeet;player.rotation=bodyYaw;
            avatar=LoadAvatar(player);viewItem=new GameObject("Virtual game prop").transform;viewItem.SetParent(transform,false);viewItem.localScale=Vector3.one*.78f;
            Physics.SyncTransforms();BuildModel();BuildTargets();
            opticalMarker=GameObject.CreatePrimitive(PrimitiveType.Cube).transform;opticalMarker.name="Measured optical controller reference";opticalMarker.SetParent(transform,false);opticalMarker.localScale=Vector3.one*.048f;Destroy(opticalMarker.GetComponent<Collider>());opticalMarker.GetComponent<Renderer>().sharedMaterial=Tint(new Color(.18f,.85f,.95f));opticalMarker.gameObject.SetActive(false);
            hud=M3.Canvas("Arena game HUD",core.Head,new Vector2(280,138),.85f,new Color(.055f,.07f,.09f,.84f),14);
            hud.localPosition=new Vector3(-.25f,.17f,.86f);
            readout=M3.Text("Game state",hud,"CONTROLLER …",M3Theme.Type.BodyMedium,Vector2.zero,new Vector2(268,126),Color.white);
            menu=M3.Canvas("Arena settings HUD",core.Head,new Vector2(106,64),.85f,new Color(.055f,.07f,.09f,.82f),14);
            menu.localPosition=new Vector3(.27f,.17f,.86f);menu.gameObject.AddComponent<GazeCanvas>();
            M3.Button("Menu",menu,"MENU",M3Button.Variant.Tonal,Vector2.zero,()=>{if(quickOpen)CloseMenu();else OpenMenu();},width:98);
            BuildQuickMenu();tracking.Start();
            var sourceFade=core.Head.GetComponentInChildren<ScreenFade>(true);
            if(sourceFade!=null){var copy=Instantiate(sourceFade.gameObject,sourceFade.transform.parent,false);copy.name="Virtual wall view fade";wallFade=copy.GetComponent<ScreenFade>();wallFade.Alpha=0;}
            audioSource=gameObject.AddComponent<AudioSource>();audioSource.playOnAwake=false;audioSource.spatialBlend=0;audioSource.volume=.25f;
            click=AudioClip.Create("Synthetic game click",2400,1,24000,false);var samples=new float[2400];var rng=new System.Random(19);
            for(int i=0;i<samples.Length;i++)samples[i]=((float)rng.NextDouble()*2-1)*Mathf.Exp(-i/240f)*.32f;
            click.SetData(samples,0);
            line=new GameObject("Virtual feedback trail").AddComponent<LineRenderer>();line.transform.SetParent(transform,false);line.useWorldSpace=true;line.positionCount=2;line.startWidth=.008f;line.endWidth=.002f;line.sharedMaterial=Tint(new Color(1,.65f,.22f));line.enabled=false;
            running=true;
#if UNITY_IOS && !UNITY_EDITOR
            SJGameStart();
#endif
        }
        Quaternion Heading(){Vector3 f=Vector3.ProjectOnPlane(core.Head.forward,Vector3.up);return f.sqrMagnitude>.01f?Quaternion.LookRotation(f,Vector3.up):bodyYaw;}
        Material Tint(Color c) {
            var shader=Shader.Find("Universal Render Pipeline/Unlit");var mat=new Material(shader);mat.SetColor("_BaseColor",c);materials.Add(mat);return mat;
        }
        [Serializable] class ModelData { public PartData[] parts;public AnchorData[] anchors; }
        [Serializable] class PartData {public string name;public float[] pivot;public MeshData[] meshes;}
        [Serializable] class AnchorData {public string name;public float[] position;}
        [Serializable] class MeshData {public float[] vertices,normals,color;public int[] triangles;public string name;}
        static Vector3 V(float[] a,int i=0)=>new Vector3(a[i],a[i+1],a[i+2]);
        static Vector3[] Vectors(float[] a){var v=new Vector3[a.Length/3];for(int i=0;i<v.Length;i++)v[i]=V(a,i*3);return v;}
        void BuildModel() {
            foreach(Transform child in viewItem) {child.gameObject.SetActive(false);Destroy(child.gameObject);}
            mag=slide=effect=grip=support=null;
            var data=Resources.Load<TextAsset>(compact?"SJGame/AR_Compact":"SJGame/AR_Standard");
            if(data==null){Debug.LogError("Missing virtual game art");return;}
            var m=JsonUtility.FromJson<ModelData>(data.text);
            foreach(var part in m.parts) {
                var p=new GameObject(part.name).transform;p.SetParent(viewItem,false);p.localPosition=V(part.pivot);
                if(part.name=="MagazineVisual"){mag=p;magHome=p.localPosition;}if(part.name=="SlideVisual"){slide=p;slideHome=p.localPosition;}
                foreach(var md in part.meshes) {
                    var go=new GameObject(md.name);go.transform.SetParent(p,false);
                    var mesh=new Mesh();mesh.vertices=Vectors(md.vertices);mesh.normals=Vectors(md.normals);mesh.triangles=md.triangles;mesh.RecalculateBounds();meshes.Add(mesh);
                    go.AddComponent<MeshFilter>().sharedMesh=mesh;var mr=go.AddComponent<MeshRenderer>();var paint=Resources.Load<Shader>("SJGame/VertexSkin");
                    if(paint!=null){var col=new Color32[mesh.vertexCount];var tone=(Color32)new Color(md.color[0],md.color[1],md.color[2],md.color[3]);for(int k=0;k<col.Length;k++)col[k]=tone;mesh.colors32=col;mr.sharedMaterial=new Material(paint);materials.Add(mr.sharedMaterial);}else mr.sharedMaterial=Tint(new Color(md.color[0],md.color[1],md.color[2],md.color[3]));mr.shadowCastingMode=ShadowCastingMode.Off;
                }
            }
            foreach(var a in m.anchors){var p=new GameObject(a.name).transform;p.SetParent(viewItem,false);p.localPosition=V(a.position);
                if(a.name=="GripAnchor")grip=p;if(a.name=="SupportHandAnchor")support=p;if(a.name=="EffectAnchor")effect=p;}
        }
        void BuildTargets(){
            sharedTint=Tint(new Color(.12f,.72f,.85f));
            foreach(var p in new[]{new Vector3(0,1.2f,2.65f),new Vector3(-.7f,1.15f,1.25f),new Vector3(2.7f,1.1f,-1.6f)}) {
                var go=GameObject.CreatePrimitive(PrimitiveType.Cylinder);go.name="Virtual score target";go.transform.SetParent(environment,false);go.transform.localPosition=p;go.transform.localRotation=Quaternion.Euler(90,0,0);go.transform.localScale=new Vector3(.35f,.035f,.35f);go.GetComponent<Renderer>().sharedMaterial=sharedTint;targets.Add(go.transform);
            }
        }
        public void ChangeModel(){if(!running)return;compact=!compact;BuildModel();}
        public void FlipY(){flip=!flip;}
        public void ResetGrip(){tracking.Reset();ShowMessage("Reacquiring marker; no head-relative snap");}
        public string ToggleIMU()=>tracking.Toggle();
        public void ResetScore(){score=0;ammo=24;reloadUntil=0;foreach(var t in targets)if(t)t.gameObject.SetActive(true);}
        bool EnvCollider(Collider c)=>c!=null&&environment!=null&&c.transform.IsChildOf(environment);
        bool Blocked(Vector3 delta) {
            if(delta.sqrMagnitude<.000001f)return false;
            Vector3 a=baseFeet+Vector3.up*.31f,b=baseFeet+Vector3.up*1.10f;
            int n=Physics.CapsuleCastNonAlloc(a,b,.25f,delta.normalized,castHits,delta.magnitude+.012f,~0,QueryTriggerInteraction.Ignore);for(int i=0;i<n;i++)if(EnvCollider(castHits[i].collider))return true;if(n==castHits.Length)return true;
            n=Physics.OverlapCapsuleNonAlloc(a+delta,b+delta,.25f,overlapHits,~0,QueryTriggerInteraction.Ignore);for(int i=0;i<n;i++)if(EnvCollider(overlapHits[i]))return true;if(n==overlapHits.Length)return true;
            return false;
        }
        float FollowPhysicalBody(){
            if(!spawnReady||!core.Fusion.IsArTracking)return 0;
            Vector3 delta=core.Head.position-baseFeet;delta.y=0;float distance=delta.magnitude;
            if(distance<.075f)return 0;
            Vector3 step=Vector3.ClampMagnitude(delta.normalized*(distance-.075f),Mathf.Min(.15f,Time.unscaledDeltaTime*2.5f));float moved=0;
            Vector3 x=new Vector3(step.x,0,0),z=new Vector3(0,0,step.z);
            if(!Blocked(x)){baseFeet+=x;moved+=x.magnitude;}
            if(!Blocked(z)){baseFeet+=z;moved+=z.magnitude;}return moved;
        }
        float Walk(Vector3 d){
            float distance=0;
            // Static original environment; only a separate joystick offset is added after original headset fusion.
            Vector3 x=new Vector3(d.x,0,0),z=new Vector3(0,0,d.z);
            if(!Blocked(x)){baseFeet+=x;core.Fusion.ArenaOffset+=x;distance+=x.magnitude;}
            if(!Blocked(z)){baseFeet+=z;core.Fusion.ArenaOffset+=z;distance+=z.magnitude;}return distance;
        }
        void Update(){
            if(!running||core==null)return;
            if(!spawnReady&&core.Fusion.IsArTracking){initialHead=core.Head.position;environment.position=initialHead+new Vector3(0,-1.35f,1.5f);baseFeet=new Vector3(initialHead.x,environment.position.y,initialHead.z);Physics.SyncTransforms();spawnReady=true;}
            bool live=false;float walked=FollowPhysicalBody();
#if UNITY_IOS && !UNITY_EDITOR
            live=SJGameRead(packet)==1;
#endif
            tracking.Tick(core.Fusion,packet,live,Neutral());
            if(live)stickCal.Observe(packet[1],packet[2]);
            if(!live){primed=false;clickHeld=false;clickLong=false;stickLatched=true;}
            if(live){
                bool aEdge=primed&&packet[10]!=presses,held=(packet[3]&2)!=0;
                if(!primed){presses=packet[10];clicks=packet[11];primed=true;clickHeld=held;clickLong=held;clickStart=Time.unscaledTime;stickLatched=true;}
                if(held&&!clickHeld){clickStart=Time.unscaledTime;clickLong=false;}
                if(held&&!clickLong&&Time.unscaledTime-clickStart>=.45f){clickLong=true;if(stickCal.Active||tracking.Guiding){stickCal.Cancel();tracking.CancelGuide();ShowMessage("Calibration cancelled");}else if(quickOpen)CloseMenu();else OpenMenu();}
                if(!held&&clickHeld&&!clickLong&&!stickCal.Active&&!tracking.Guiding){if(quickOpen)CloseMenu();else if(!Paused)Reload();}
                clickHeld=held;
                Vector2 stick=stickCal.Value(flip);
                float length=stick.magnitude;
                if(stickCal.Active||tracking.Guiding){if(aEdge){ShowMessage(stickCal.Active?stickCal.Capture():tracking.ConfirmGuide());messageUntil=Time.unscaledTime+1.5f;}}
                else if(quickOpen){
                    if(length<.23f)stickLatched=false;
                    if(!stickLatched&&Mathf.Max(Mathf.Abs(stick.x),Mathf.Abs(stick.y))>.58f){int step=Mathf.Abs(stick.y)>=Mathf.Abs(stick.x)?(stick.y>0?-2:2):(stick.x>0?1:-1);selected=(selected+step+actions.Length)%actions.Length;stickLatched=true;RefreshMenu();}
                    if(aEdge)actions[selected]();
                }else if(!Paused&&!held&&spawnReady){
                    if(length>.001f){walked+=Walk(Heading()*new Vector3(stick.x,0,stick.y)*1.45f*Mathf.Min(Time.unscaledDeltaTime,.04f));}
                    if(aEdge)requestPulse=true;
                }
                presses=packet[10];clicks=packet[11];lastSeq=packet[0];
            }
            walkPhase+=walked*7.5f;walkBlend=Mathf.MoveTowards(walkBlend,walked>.0001f?1:0,Time.unscaledDeltaTime*5);
            float t=Time.unscaledTime;
            if(reloadUntil>0&&t>=reloadUntil){reloadUntil=0;ammo=24;}
            if(mag!=null)mag.localPosition=magHome+Vector3.down*(reloadUntil>0?.16f*Mathf.Sin(Mathf.Clamp01((reloadUntil-t)/.6f)*Mathf.PI):0);
            if(slide!=null)slide.localPosition=slideHome+Vector3.back*(.026f*Mathf.Clamp01(1-(t-shotTime)/.10f));
            if(line!=null&&t-shotTime>.08f)line.enabled=false;
            if(readout!=null&&t>=nextHud){nextHud=t+.15f;readout.text=(live?"● CONNECTED":"○ CONTROLLER")+"  /  "+(compact?"ARP":"AR")+"\n"+(reloadUntil>0?"RELOADING":ammo.ToString("00")+" / 24")+"   SCORE "+score.ToString("000")+"\n"+(Time.unscaledTime<messageUntil?calMessage:stickCal.Active?stickCal.Prompt:tracking.Guiding?tracking.GuidePrompt:tracking.State);}
        }
        void Reload(){if(reloadUntil<=0)reloadUntil=Time.unscaledTime+.6f;}
        void Pulse(){
            float now=Time.unscaledTime;if(markerMode||Paused||quickOpen||viewItem==null||!viewItem.gameObject.activeSelf||effect==null||now<nextPulse||reloadUntil>0||ammo<=0)return;
            nextPulse=now+.15f;shotTime=now;ammo--;audioSource.PlayOneShot(click);
            // Fictional game scene only. Only virtual scene objects participate in scoring.
            Vector3 start=effect.position,dir=viewItem.forward,end=start+dir*16;float nearest=16;Transform hitTarget=null;
            foreach(var hit in Physics.RaycastAll(start,dir,16,~0,QueryTriggerInteraction.Ignore))if(EnvCollider(hit.collider)&&hit.distance<nearest){nearest=hit.distance;end=hit.point;hitTarget=hit.collider.transform;}
            if(hitTarget!=null&&targets.Contains(hitTarget)){score+=100;hitTarget.gameObject.SetActive(false);if(targets.TrueForAll(x=>!x.gameObject.activeSelf))foreach(var target in targets)target.gameObject.SetActive(true);}
            line.SetPosition(0,start);line.SetPosition(1,end);line.enabled=true;
        }
        void LateUpdate(){
            if(!running||core==null||player==null)return;
            // The original gyro/ARKit fusion remains the only authority over the camera.
            bodyYaw=Quaternion.Slerp(bodyYaw,Heading(),1-Mathf.Exp(-Time.unscaledDeltaTime*7));
            float desiredY=Mathf.Clamp(core.Head.position.y-1.35f,baseFeet.y-.65f,baseFeet.y+.08f);
            if(!visualBodyReady){visualBodyY=desiredY;visualBodyReady=true;}else visualBodyY=Mathf.Lerp(visualBodyY,desiredY,1-Mathf.Exp(-Time.unscaledDeltaTime*12));
            player.SetPositionAndRotation(new Vector3(baseFeet.x,visualBodyY,baseFeet.z),bodyYaw);
            Pose pose=Neutral();
            bool tracked=tracking.TryPose(core.Fusion,out var fused);if(tracked)pose=fused;else if(!tracking.Calibrated&&tracking.TryRotationPreview(core.Fusion,out var preview))pose.rotation=preview;
            bool measured=tracking.TryMarkerPose(core.Fusion,out var markerPose);
            if(opticalMarker!=null){opticalMarker.gameObject.SetActive(markerMode&&measured);if(markerMode&&measured)opticalMarker.SetPositionAndRotation(markerPose.position,markerPose.rotation);}
            bool visible=!markerMode&&(tracked||!tracking.Enabled);
            if(viewItem.gameObject.activeSelf!=visible)viewItem.gameObject.SetActive(visible);
            if(visible)viewItem.SetPositionAndRotation(pose.position,pose.rotation);
            if(avatar!=null){avatar.SetView(core.Head.position,visible);if(grip!=null&&support!=null&&visible)avatar.Pose(grip.position,support.position,bodyYaw,Mathf.Sin(walkPhase)*walkBlend*16f);}
            if(requestPulse){requestPulse=false;Pulse();}
            UpdateWallFade();
        }
        Pose Neutral()=>new Pose(core.Head.position+core.Head.rotation*new Vector3(.10f,-.14f+heightOffset,.32f+reachOffset),core.Head.rotation);
        void UpdateWallFade(){
            if(wallFade==null||!spawnReady)return;
            Vector3 eye=core.Head.position,origin=new Vector3(baseFeet.x,eye.y,baseFeet.z),delta=eye-origin;
            bool blocked=false;
            if(delta.magnitude>.015f){
                int count=Physics.SphereCastNonAlloc(origin,.035f,delta.normalized,castHits,delta.magnitude,~0,QueryTriggerInteraction.Ignore);
                for(int i=0;i<count;i++){var c=castHits[i].collider;if(EnvCollider(c)&&(c.name.Contains("Wall")||c.name.Contains("Booth"))){blocked=true;break;}}
            }
            wallFade.Alpha=Mathf.MoveTowards(wallFade.Alpha,blocked?1:0,Time.unscaledDeltaTime*12f);
        }
        void ShowMessage(string message){calMessage=message;messageUntil=Time.unscaledTime+4;}
        void AdjustView(float h,float d){heightOffset=Mathf.Clamp(heightOffset+h,-.16f,.16f);reachOffset=Mathf.Clamp(reachOffset+d,-.12f,.18f);PlayerPrefs.SetFloat("SJ.ViewHeight",heightOffset);PlayerPrefs.SetFloat("SJ.ViewReach",reachOffset);PlayerPrefs.Save();ResetGrip();ShowMessage("Visual offset adjusted");RefreshMenu();}
        void BuildQuickMenu(){
            labels=new[]{"Resume","Marker / preview","Reacquire tag","IMU calibrate","Stick calibrate","Tracking mode","View higher","View lower","View farther","View closer","Reset score","Head zero","Passthrough","Back to apps"};
            actions=new Action[]{CloseMenu,()=>{markerMode=!markerMode;ShowMessage(markerMode?"Measured marker test":"Virtual model preview • alignment unverified");CloseMenu();},()=>{ResetGrip();CloseMenu();},()=>{tracking.BeginGuide();CloseMenu();},()=>{stickCal.Begin();flip=false;CloseMenu();},()=>{ToggleIMU();RefreshMenu();},()=>AdjustView(.025f,0),()=>AdjustView(-.025f,0),()=>AdjustView(0,.025f),()=>AdjustView(0,-.025f),()=>{ResetScore();CloseMenu();},()=>{core.Fusion.Recenter();ResetGrip();CloseMenu();},()=>{CloseMenu();exitArena?.Invoke();},()=>{CloseMenu();apps?.Invoke();}};
            quick=M3.Canvas("Arena controller menu",core.Head,new Vector2(372,440),.85f,new Color(.045f,.06f,.08f,.96f),22);
            quick.localPosition=new Vector3(0,0,.94f);
            quick.gameObject.AddComponent<GazeCanvas>();
            selection=M3.Text("Selected",quick,"",M3Theme.Type.BodyMedium,new Vector2(0,188),new Vector2(350,45),Color.white);
            menuButtons=new M3Button[labels.Length];
            for(int i=0;i<labels.Length;i++){int item=i;menuButtons[i]=M3.Button(labels[i],quick,labels[i],M3Button.Variant.Tonal,new Vector2(i%2==0?-88:88,144-(i/2)*49),()=>{selected=item;actions[item]();},width:165);}
            M3.Text("Navigation",quick,"Stick: navigate  •  Button: select",M3Theme.Type.BodyMedium,new Vector2(0,-197),new Vector2(350,35),Color.white);
            quick.gameObject.SetActive(false);
        }
        public void OpenMenu(){if(!running||quick==null||stickCal.Active||tracking.Guiding)return;quickOpen=true;selected=0;stickLatched=true;quick.gameObject.SetActive(true);RefreshMenu();}
        void CloseMenu(){quickOpen=false;if(quick!=null)quick.gameObject.SetActive(false);}
        void RefreshMenu(){
            if(selection==null)return;
            selection.text=(markerMode?"MARKER TEST / ":"PREVIEW / ")+(stickCal.Ready?"STICK CALIBRATED":"STICK DEFAULT");
            for(int i=0;i<menuButtons.Length;i++)menuButtons[i].Selected=i==selected;
        }
        sealed class Avatar {
            public Transform[] bones;public Vector3[] rest;public Transform root;public Material arms,legs;
            public void SetView(Vector3 eye,bool visible){if(arms){arms.SetVector("_EyePosition",new Vector4(eye.x,eye.y,eye.z,1));arms.SetFloat("_PartVisible",visible?1:0);}if(legs){legs.SetVector("_EyePosition",new Vector4(eye.x,eye.y,eye.z,1));}}
            public void Pose(Vector3 right,Vector3 left,Quaternion yaw,float stride){bones[9].localRotation=Quaternion.Euler(stride,0,0);bones[17].localRotation=Quaternion.Euler(-stride,0,0);bones[10].localRotation=Quaternion.Euler(Mathf.Max(0,-stride)*.5f,0,0);bones[18].localRotation=Quaternion.Euler(Mathf.Max(0,stride)*.5f,0,0);Arm(14,15,16,right,1,yaw);Arm(6,7,8,left,-1,yaw);}
            void Arm(int upper,int lower,int hand,Vector3 target,float side,Quaternion yaw){
                if(bones.Length<=hand)return;
                var u=bones[upper];var l=bones[lower];var h=bones[hand];
                u.localRotation=Quaternion.identity;l.localRotation=Quaternion.identity;h.localRotation=Quaternion.identity;
                Vector3 a=u.position;float len1=Vector3.Distance(a,l.position),len2=Vector3.Distance(l.position,h.position);
                Vector3 d=target-a;float distance=Mathf.Clamp(d.magnitude,.05f,len1+len2-.006f);if(d.sqrMagnitude<.001f)return;Vector3 direction=d.normalized;
                Vector3 pole=Vector3.ProjectOnPlane(yaw*new Vector3(side*.7f,-1,-.12f),direction).normalized;
                if(pole.sqrMagnitude<.01f)pole=Vector3.Cross(direction,Vector3.forward).normalized;
                float x=(len1*len1-len2*len2+distance*distance)/(2*distance);float height=Mathf.Sqrt(Mathf.Max(0,len1*len1-x*x));
                Vector3 elbow=a+direction*x+pole*height;Vector3 wrist=a+direction*distance;
                u.rotation=Quaternion.FromToRotation(l.position-u.position,elbow-a)*u.rotation;
                l.rotation=Quaternion.FromToRotation(h.position-l.position,wrist-l.position)*l.rotation;
            }
        }
        static bool LimbBone(int i,bool arm)=>arm?(i>=5&&i<=8)||(i>=13&&i<=16):(i>=9&&i<=12)||(i>=17&&i<=20);
        static bool IsLimb(BoneWeight w,bool arm){float sum=(LimbBone(w.boneIndex0,arm)?w.weight0:0)+(LimbBone(w.boneIndex1,arm)?w.weight1:0)+(LimbBone(w.boneIndex2,arm)?w.weight2:0)+(LimbBone(w.boneIndex3,arm)?w.weight3:0);return sum>=.80f;}
        Avatar LoadAvatar(Transform parent){
            var asset=Resources.Load<TextAsset>("SJGame/RookSkin");var shader=Resources.Load<Shader>("SJGame/VertexSkin");
            if(asset==null||shader==null){Debug.LogError("Original Rook asset or shader missing");return null;}
            try{
                using var reader=new BinaryReader(new MemoryStream(asset.bytes));
                if(reader.ReadUInt32()!=0x31524a53)throw new Exception("Skin magic");
                int n=reader.ReadInt32(),f=reader.ReadInt32(),count=reader.ReadInt32();if(n<=0||n>60000||f<=0||count!=21)throw new Exception("Skin counts");
                var a=new Avatar{root=parent,bones=new Transform[count],rest=new Vector3[count]};
                for(int i=0;i<count;i++){int p=reader.ReadInt32();Vector3 local=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());a.rest[i]=local;var bone=new GameObject("Rook bone "+i).transform;bone.SetParent(p<0?parent:a.bones[p],false);bone.localPosition=local;a.bones[i]=bone;}
                var vertices=new Vector3[n];var normals=new Vector3[n];var colors=new Color32[n];var weights=new BoneWeight[n];
                for(int i=0;i<n;i++){
                    vertices[i]=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());normals[i]=new Vector3(reader.ReadSingle(),reader.ReadSingle(),reader.ReadSingle());
                    colors[i]=new Color32(reader.ReadByte(),reader.ReadByte(),reader.ReadByte(),reader.ReadByte());
                    weights[i]=new BoneWeight{boneIndex0=reader.ReadByte(),boneIndex1=reader.ReadByte(),boneIndex2=reader.ReadByte(),boneIndex3=reader.ReadByte(),weight0=reader.ReadSingle(),weight1=reader.ReadSingle(),weight2=reader.ReadSingle(),weight3=reader.ReadSingle()};
                }
                var indices=new int[f*3];for(int i=0;i<indices.Length;i++)indices[i]=reader.ReadInt32();
                var arms=new List<int>();var legs=new List<int>();
                for(int i=0;i<indices.Length;i+=3){int x=indices[i],y=indices[i+1],z=indices[i+2];if(IsLimb(weights[x],true)&&IsLimb(weights[y],true)&&IsLimb(weights[z],true)){arms.Add(x);arms.Add(y);arms.Add(z);}else if(IsLimb(weights[x],false)&&IsLimb(weights[y],false)&&IsLimb(weights[z],false)){legs.Add(x);legs.Add(y);legs.Add(z);}}
                if(arms.Count==0||legs.Count==0)throw new Exception("First-person limb mesh empty");
                var mesh=new Mesh();mesh.vertices=vertices;mesh.normals=normals;mesh.colors32=colors;mesh.boneWeights=weights;mesh.subMeshCount=2;mesh.SetTriangles(arms,0);mesh.SetTriangles(legs,1);
                var bind=new Matrix4x4[count];for(int i=0;i<count;i++)bind[i]=a.bones[i].worldToLocalMatrix*parent.localToWorldMatrix;mesh.bindposes=bind;mesh.RecalculateBounds();meshes.Add(mesh);
                var skin=parent.gameObject.AddComponent<SkinnedMeshRenderer>();skin.sharedMesh=mesh;skin.bones=a.bones;skin.rootBone=a.bones[0];skin.localBounds=new Bounds(new Vector3(0,.85f,0),new Vector3(2,2.1f,2));skin.updateWhenOffscreen=true;a.arms=new Material(shader);a.legs=new Material(shader);a.arms.SetFloat("_HeadClip",.28f);a.legs.SetFloat("_HeadClip",.28f);a.arms.SetFloat("_PartVisible",0);skin.sharedMaterials=new[]{a.arms,a.legs};materials.Add(a.arms);materials.Add(a.legs);skin.shadowCastingMode=ShadowCastingMode.Off;
                parent.localScale=Vector3.one*.80f;return a;
            }catch(Exception e){Debug.LogError("Rook mesh import failed: "+e);return null;}
        }
        public void End(){
            if(!running)return;running=false;HandJointsView.ArenaSuppress=false;tracking.Stop();if(core!=null)core.Fusion.ArenaOffset=Vector3.zero;if(quick)Destroy(quick.gameObject);if(wallFade)Destroy(wallFade.gameObject);
#if UNITY_IOS && !UNITY_EDITOR
            SJGameStop();
#endif
            if(hud)Destroy(hud.gameObject);if(menu)Destroy(menu.gameObject);
            if(opticalMarker)Destroy(opticalMarker.gameObject);if(player)Destroy(player.gameObject);if(viewItem)Destroy(viewItem.gameObject);if(line)Destroy(line.gameObject);if(audioSource)Destroy(audioSource);if(click)Destroy(click);
            foreach(var t in targets)if(t)Destroy(t.gameObject);foreach(var m in meshes)if(m)Destroy(m);foreach(var m in materials)if(m)Destroy(m);
        }
        void OnDestroy(){End();}
    }
}
