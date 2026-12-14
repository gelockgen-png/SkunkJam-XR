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
        RectTransform hud,menu,quick; TMP_Text readout,selection; Action exitArena,apps; readonly SJControllerFusion tracking=new(); SJStickCalibration stickCal; readonly RaycastHit[] castHits=new RaycastHit[48]; readonly Collider[] overlapHits=new Collider[48]; bool quickOpen,stickLatched,clickHeld,clickLong,requestPulse,spawnReady; ScreenFade wallFade; M3Button[] menuButtons; float clickStart; int selected; string calMessage=""; float messageUntil; float heightOffset,reachOffset; Action[] actions; string[] labels; readonly int[] packet=new int[13]; int lastEpoch;
        readonly List<Material> materials=new(); readonly List<Mesh> meshes=new(); readonly List<Transform> targets=new();
        Avatar avatar; AudioSource audioSource; AudioClip click; Material sharedTint,mapPaint; SJGameShots shots; readonly List<Transform> originalScenery=new(); readonly List<Mesh> mapMeshes=new(); readonly List<Mesh> modelMeshes=new(); readonly List<(Transform target,float due)> respawns=new(); Transform mapGroup; int mapIndex,menuPage; bool sandbox,auto,triggerArmed; int hopSetting=2;
        Vector3 baseFeet,initialHead; Transform opticalMarker; bool markerMode=false,trackedMode=false,aligning=false,alignmentPriorPassthrough=false; bool trackedReady; Vector3 savedArenaOffset; bool priorTrackedMode; Pose displayedPose; bool displayReady; bool inputFresh,requireNeutral=true,markerHeld; Renderer markerRenderer; Pose lastMarker; int linkState; float visualBodyY; bool visualBodyReady; Quaternion bodyYaw=Quaternion.identity;
        bool running,primed,flip,compact=true;
        const int RooftopMap=3;
        const int RoofLayer=25;
        bool prone,zoomed;
        float forwardSeconds,moveSpeed=1.45f,stableSince=-1f;
        Vector3 stableHead;
        Quaternion stableRotation;
        GameObject scopePanel,scopeCameraObject;
        Camera scopeCamera;
        RenderTexture scopeTexture;
        Material scopeMaterial;
        bool Roof=>mapIndex==RooftopMap; int presses,clicks,lastSeq,ammo=24,score;
        float nextPulse,reloadUntil,shotTime,walkPhase,walkBlend;  Vector3 magHome,slideHome; float nextHud;
        public bool Paused {get;set;}
#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void SJGameStart();
        [DllImport("__Internal")] static extern void SJGameStop();
        [DllImport("__Internal")] static extern int SJGameRead([Out]int[] values);
        [DllImport("__Internal")] static extern int SJGameStatus();
#endif
        public void Begin(CoreServices services,Transform original,Action openMenu,Action exit,Action back) {
            if(original==null){Debug.LogError("Original arena missing.");return;}
            core=services;environment=original;stickCal=new SJStickCalibration();heightOffset=PlayerPrefs.GetFloat("SJ.ViewHeight",0);reachOffset=PlayerPrefs.GetFloat("SJ.ViewReach",0);exitArena=exit;apps=back;core.Fusion.ArenaOffset=Vector3.zero;initialHead=core.Head.position;
            baseFeet=new Vector3(initialHead.x,environment.position.y,initialHead.z);
            bodyYaw=Heading();HandJointsView.ArenaSuppress=true;
            player=new GameObject("First person avatar").transform;player.SetParent(transform,false);player.position=baseFeet;player.rotation=bodyYaw;
            avatar=LoadAvatar(player);viewItem=new GameObject("Virtual game prop").transform;viewItem.SetParent(transform,false);viewItem.localScale=Vector3.one*.78f;
            foreach(Transform child in environment)originalScenery.Add(child);
            mapPaint=new Material(Resources.Load<Shader>("SJGame/VertexSkin"));materials.Add(mapPaint);
            Physics.SyncTransforms();BuildModel();BuildTargets();
            opticalMarker=GameObject.CreatePrimitive(PrimitiveType.Cube).transform;opticalMarker.name="Measured optical controller reference";opticalMarker.SetParent(transform,false);opticalMarker.localScale=Vector3.one*.048f;Destroy(opticalMarker.GetComponent<Collider>());markerRenderer=opticalMarker.GetComponent<Renderer>();markerRenderer.sharedMaterial=Tint(new Color(.18f,.85f,.95f));opticalMarker.gameObject.SetActive(false);
            hud=M3.Canvas("Arena game HUD",core.Head,new Vector2(290,166),.85f,new Color(.055f,.07f,.09f,.84f),14);
            hud.localPosition=new Vector3(-.25f,.17f,.86f);
            readout=M3.Text("Game state",hud,"CONTROLLER …",M3Theme.Type.BodyMedium,Vector2.zero,new Vector2(278,154),Color.white);
            menu=M3.Canvas("Arena settings HUD",core.Head,new Vector2(106,64),.85f,new Color(.055f,.07f,.09f,.82f),14);
            menu.localPosition=new Vector3(.27f,.17f,.86f);menu.gameObject.AddComponent<GazeCanvas>();
            M3.Button("Menu",menu,"MENU",M3Button.Variant.Tonal,Vector2.zero,()=>{if(quickOpen)CloseMenu();else OpenMenu();},width:98);
            BuildQuickMenu();tracking.Start();tracking.SetDiagnostic(false);
            var sourceFade=core.Head.GetComponentInChildren<ScreenFade>(true);
            if(sourceFade!=null){var copy=Instantiate(sourceFade.gameObject,sourceFade.transform.parent,false);copy.name="Virtual wall view fade";wallFade=copy.GetComponent<ScreenFade>();wallFade.Alpha=0;}
            audioSource=gameObject.AddComponent<AudioSource>();audioSource.playOnAwake=false;audioSource.spatialBlend=0;audioSource.volume=.25f;
            click=AudioClip.Create("Synthetic game pop and vapor",2400,1,24000,false);var samples=new float[2400];var rng=new System.Random(19);
            for(int i=0;i<samples.Length;i++){float t=i/24000f;float n=(float)rng.NextDouble()*2-1;samples[i]=n*Mathf.Exp(-t*110)*.30f+Mathf.Sin(t*2*Mathf.PI*210)*Mathf.Exp(-t*150)*.17f+n*Mathf.Exp(-t*35)*.055f;}
            click.SetData(samples,0);
            shots=gameObject.AddComponent<SJGameShots>();shots.Init(core.Head,c=>EnvCollider(c)&&c.name!="Roof boundary",OnGameHit,()=>environment.position.y);shots.Hop=hopSetting;
            shots.Tracer=PlayerPrefs.GetInt("SJ.Game.Tracers",1)!=0;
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
            foreach(var old in modelMeshes)if(old)Destroy(old);modelMeshes.Clear();
            mag=slide=effect=grip=support=null;
            var data=Resources.Load<TextAsset>(compact&&!Roof?"SJGame/AR_Compact":"SJGame/AR_Standard");
            if(data==null){Debug.LogError("Missing virtual game art");return;}
            var m=JsonUtility.FromJson<ModelData>(data.text);
            foreach(var part in m.parts) {
                var p=new GameObject(part.name).transform;p.SetParent(viewItem,false);p.localPosition=V(part.pivot);
                if(part.name=="MagazineVisual"){mag=p;magHome=p.localPosition;}if(part.name=="SlideVisual"){slide=p;slideHome=p.localPosition;}
                foreach(var md in part.meshes) {
                    var go=new GameObject(md.name);go.transform.SetParent(p,false);
                    var mesh=new Mesh();mesh.vertices=Vectors(md.vertices);mesh.normals=Vectors(md.normals);mesh.triangles=md.triangles;mesh.RecalculateBounds();modelMeshes.Add(mesh);
                    go.AddComponent<MeshFilter>().sharedMesh=mesh;var mr=go.AddComponent<MeshRenderer>();
                    var col=new Color32[mesh.vertexCount];var tone=(Color32)new Color(md.color[0],md.color[1],md.color[2],md.color[3]);for(int k=0;k<col.Length;k++)col[k]=tone;mesh.colors32=col;mr.sharedMaterial=mapPaint;mr.shadowCastingMode=ShadowCastingMode.Off;
                }
            }
            foreach(var a in m.anchors){var p=new GameObject(a.name).transform;p.SetParent(viewItem,false);p.localPosition=V(a.position);
                if(a.name=="GripAnchor")grip=p;if(a.name=="SupportHandAnchor")support=p;if(a.name=="EffectAnchor")effect=p;}
            if(Roof)BuildRoofViewModelDetails();
        }
        // Cosmetic virtual-only optic silhouette on the existing standard art.
        void BuildRoofViewModelDetails(){
            var anchor=grip!=null?grip.localPosition:Vector3.zero;
            var optic=new GameObject("Virtual long-range viewfinder").transform;
            optic.SetParent(viewItem,false);
            optic.localPosition=new Vector3(0,anchor.y+.20f,.17f);
            var dark=Tint(new Color(.10f,.14f,.18f));
            var accent=Tint(new Color(.17f,.27f,.31f));
            var glass=Tint(new Color(.18f,.56f,.64f));
            void Piece(string name,PrimitiveType shape,Vector3 p,Vector3 scale,Material mat,bool along){
                var go=GameObject.CreatePrimitive(shape);go.name=name;
                go.transform.SetParent(optic,false);go.transform.localPosition=p;go.transform.localScale=scale;
                if(along)go.transform.localRotation=Quaternion.Euler(90,0,0);
                var col=go.GetComponent<Collider>();if(col){col.enabled=false;Destroy(col);}
                go.GetComponent<Renderer>().sharedMaterial=mat;
            }
            Piece("Optic shell",PrimitiveType.Cylinder,Vector3.zero,new Vector3(.079f,.14f,.079f),dark,true);
            Piece("Front hood",PrimitiveType.Cylinder,new Vector3(0,0,.13f),new Vector3(.108f,.055f,.108f),accent,true);
            Piece("Rear eyepiece",PrimitiveType.Cylinder,new Vector3(0,0,-.13f),new Vector3(.095f,.045f,.095f),dark,true);
            Piece("Lens accent",PrimitiveType.Cylinder,new Vector3(0,0,-.177f),new Vector3(.070f,.003f,.070f),glass,true);
            Piece("Upper dial",PrimitiveType.Cylinder,new Vector3(0,.057f,0),new Vector3(.045f,.018f,.045f),accent,false);
        }
        void BuildTargets(){
            foreach(var p in new[]{new Vector3(0,1.2f,2.65f),new Vector3(-.7f,1.15f,1.25f),new Vector3(2.7f,1.1f,-1.6f)})
                targets.Add(SJGameMaps.Target(environment,p,mapPaint,mapMeshes,targets.Count+1));
        }
        void OnGameHit(Transform hit){
            if(hit==null||!targets.Contains(hit)||!hit.gameObject.activeSelf)return;
            score+=100;hit.gameObject.SetActive(false);
            if(sandbox)respawns.Add((hit,Time.unscaledTime+.45f));
            else if(targets.TrueForAll(x=>!x.gameObject.activeSelf))foreach(var target in targets)respawns.Add((target,Time.unscaledTime+.8f));
        }
        void ChangeMap(){
            if(!spawnReady){ShowMessage("Wait for headset tracking");return;}
            if(shots!=null)shots.Clear();respawns.Clear();
            foreach(var target in targets)if(target){target.gameObject.SetActive(false);Destroy(target.gameObject);}targets.Clear();
            if(mapGroup){mapGroup.gameObject.SetActive(false);Destroy(mapGroup.gameObject);mapGroup=null;}
            foreach(var mesh in mapMeshes)if(mesh)Destroy(mesh);mapMeshes.Clear();
            SetZoom(false);prone=false;forwardSeconds=0;moveSpeed=1.45f;
            mapIndex=(mapIndex+1)%SJGameMaps.Names.Length;
            foreach(var child in originalScenery)if(child)child.gameObject.SetActive(mapIndex==0);
            Vector3 realHead=core.Head.position-core.Fusion.ArenaOffset;
            core.Fusion.ArenaOffset=Vector3.zero;
            environment.position=realHead+new Vector3(0,-1.35f,mapIndex==0?1.5f:0);
            baseFeet=new Vector3(realHead.x,environment.position.y,realHead.z);initialHead=realHead;visualBodyReady=false;
            if(mapIndex==0)BuildTargets();
            else {mapGroup=new GameObject(SJGameMaps.Names[mapIndex]).transform;mapGroup.SetParent(environment,false);SJGameMaps.Build(mapIndex,mapGroup,mapPaint,mapMeshes,targets);}
            if(Roof&&mapGroup)foreach(var t in mapGroup.GetComponentsInChildren<Transform>(true))t.gameObject.layer=RoofLayer;
            BuildModel();Physics.SyncTransforms();ResetScore();triggerArmed=false;requestPulse=false;ShowMessage(SJGameMaps.Names[mapIndex]);RefreshMenu();
        }
        void ToggleSandbox(){sandbox=!sandbox;ammo=24;reloadUntil=0;ResetScore();RefreshMenu();}
        void ChangeHop(int delta){hopSetting=Mathf.Clamp(hopSetting+delta,0,5);if(shots!=null)shots.Hop=hopSetting;RefreshMenu();}
        void ToggleTracer(){if(shots!=null){shots.Tracer=!shots.Tracer;PlayerPrefs.SetInt("SJ.Game.Tracers",shots.Tracer?1:0);PlayerPrefs.Save();}RefreshMenu();}
        public void ChangeModel(){if(!running)return;if(Roof){ShowMessage("Rooftop view model is selected");return;}compact=!compact;BuildModel();}
        public void FlipY(){flip=!flip;}
        public void ResetGrip(){if(trackedMode)BeginAlignment();else {tracking.Reset();ShowMessage("Fixed view unchanged");}}
        public string ToggleIMU(){SetTrackedMode(!trackedMode);return trackedMode?"Tracked game view":"Fixed game view";}
        void SetTrackedMode(bool value){if(aligning)EndAlignment();if(value&&!tracking.Calibrated){BeginAlignment();return;}trackedMode=value;tracking.SetDiagnostic(trackedMode||markerMode);triggerArmed=false;requestPulse=false;requireNeutral=true;ShowMessage(value?"Tracked view • waiting for optical pose":"Fixed game view");}
        void SetMarkerMode(bool marker){markerMode=marker;markerHeld=false;tracking.SetDiagnostic(trackedMode||markerMode);ShowMessage(marker?"Optical reference overlay ON":"Optical reference overlay OFF");}
        void BeginAlignment(){if(aligning)return;priorTrackedMode=trackedMode;trackedMode=true;tracking.SetDiagnostic(true);tracking.Reset();aligning=true;savedArenaOffset=core.Fusion.ArenaOffset;core.Fusion.ArenaOffset=Vector3.zero;alignmentPriorPassthrough=core.Passthrough.IsOn;core.Passthrough.Choose(true);triggerArmed=false;requestPulse=false;requireNeutral=true;CloseMenu();ShowMessage("Match VR controller to preview • hold still • confirm");}
        void EndAlignment(){if(!aligning)return;aligning=false;core.Passthrough.Choose(alignmentPriorPassthrough);core.Fusion.ArenaOffset=savedArenaOffset;requireNeutral=true;triggerArmed=false;requestPulse=false;}
        void ConfirmAlignment(){if(tracking.RegisterVirtualPose(core.Fusion,Neutral())){EndAlignment();ShowMessage("Virtual controller alignment saved");}else ShowMessage("Wait for a stable visible marker, then confirm");}
        public void ResetScore(){score=0;ammo=24;reloadUntil=0;respawns.Clear();if(shots!=null)shots.Clear();foreach(var t in targets)if(t)t.gameObject.SetActive(true);}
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
            if(!spawnReady)TryStableSpawn();
            bool live=false;float walked=aligning?0:FollowPhysicalBody();
#if UNITY_IOS && !UNITY_EDITOR
            live=SJGameRead(packet)==1;linkState=SJGameStatus();
#endif
            inputFresh=live;
            if(trackedMode||markerMode||aligning||tracking.Guiding)tracking.Tick(core.Fusion,packet,live,Neutral());
            if(live)stickCal.Observe(packet[1],packet[2]);
            if(!live){requireNeutral=true;primed=false;clickHeld=false;clickLong=false;stickLatched=true;triggerArmed=false;requestPulse=false;forwardSeconds=0;SetZoom(false);}
            if(live){
                if(packet[12]!=lastEpoch){lastEpoch=packet[12];requireNeutral=true;primed=false;triggerArmed=false;requestPulse=false;}
                bool aEdge=primed&&packet[10]!=presses,held=(packet[3]&2)!=0,trigger=(packet[3]&1)!=0;
                if(!trigger&&!held&&stickCal.Value(flip).magnitude<.18f){requireNeutral=false;triggerArmed=true;}
                if(!primed){presses=packet[10];clicks=packet[11];primed=true;clickHeld=held;clickLong=held;clickStart=Time.unscaledTime;stickLatched=true;}
                if(held&&!clickHeld){clickStart=Time.unscaledTime;clickLong=false;}
                if((aligning||!requireNeutral)&&held&&!clickLong&&Time.unscaledTime-clickStart>=.45f){clickLong=true;if(aligning){EndAlignment();trackedMode=priorTrackedMode;tracking.SetDiagnostic(trackedMode||markerMode);ShowMessage("Alignment cancelled");}else if(stickCal.Active||tracking.Guiding){stickCal.Cancel();tracking.CancelGuide();ShowMessage("Calibration cancelled");}else if(quickOpen)CloseMenu();else OpenMenu();}
                if(!aligning&&!requireNeutral&&!held&&clickHeld&&!clickLong&&!stickCal.Active&&!tracking.Guiding){if(quickOpen)CloseMenu();else if(!Paused){if(Roof&&(zoomed||CanZoom()))SetZoom(!zoomed);else Reload();}}
                clickHeld=held;
                Vector2 stick=stickCal.Value(flip);
                float length=stick.magnitude;
                if(aligning){if(aEdge&&!requireNeutral)ConfirmAlignment();}
                else if(requireNeutral&&!stickCal.Active&&!tracking.Guiding){presses=packet[10];clicks=packet[11];requestPulse=false;}
                else if(stickCal.Active||tracking.Guiding){if(aEdge){ShowMessage(stickCal.Active?stickCal.Capture():tracking.ConfirmGuide());messageUntil=Time.unscaledTime+1.5f;}}
                else if(quickOpen){
                    if(length<.23f)stickLatched=false;
                    if(!stickLatched&&Mathf.Max(Mathf.Abs(stick.x),Mathf.Abs(stick.y))>.58f){int step=Mathf.Abs(stick.y)>=Mathf.Abs(stick.x)?(stick.y>0?-2:2):(stick.x>0?1:-1);selected=(selected+step+actions.Length)%actions.Length;stickLatched=true;RefreshMenu();}
                    if(aEdge)actions[selected]();
                }else if(!Paused&&!held&&spawnReady&&core.Fusion.IsArTracking){
                    float dt=Mathf.Min(Time.unscaledDeltaTime,.04f);
                    bool forward=stick.y>.72f&&Mathf.Abs(stick.x)<.55f&&!prone&&!zoomed;
                    forwardSeconds=forward?forwardSeconds+dt:0;
                    float desired=prone?.45f:zoomed?.65f:forwardSeconds>=1.15f?3.05f:1.45f;
                    moveSpeed=Mathf.MoveTowards(moveSpeed,desired,dt*5f);
                    if(length>.001f){walked+=Walk(Heading()*new Vector3(stick.x,0,stick.y)*moveSpeed*dt);}
                    if(triggerArmed&&(aEdge||(auto&&trigger)))requestPulse=true;
                }
                presses=packet[10];clicks=packet[11];lastSeq=packet[0];
            }
            if(!live||Paused||quickOpen||aligning||requireNeutral||!spawnReady){forwardSeconds=0;moveSpeed=Mathf.MoveTowards(moveSpeed,1.45f,Time.unscaledDeltaTime*5f);}
            if(zoomed&&(!Roof||Paused||quickOpen||aligning||!core.Fusion.IsArTracking||(trackedMode&&!tracking.Fresh)||!CanZoom()))SetZoom(false);
            walkPhase+=walked*7.5f;walkBlend=Mathf.MoveTowards(walkBlend,walked>.0001f?1:0,Time.unscaledDeltaTime*5);
            float t=Time.unscaledTime;
            for(int i=respawns.Count-1;i>=0;i--)if(t>=respawns[i].due){if(respawns[i].target)respawns[i].target.gameObject.SetActive(true);respawns.RemoveAt(i);}
            if(reloadUntil>0&&t>=reloadUntil){reloadUntil=0;ammo=24;}
            if(mag!=null)mag.localPosition=magHome+Vector3.down*(reloadUntil>0?.16f*Mathf.Sin(Mathf.Clamp01((reloadUntil-t)/.6f)*Mathf.PI):0);
            if(slide!=null){float phase=Mathf.Clamp01((t-shotTime)/.095f);slide.localPosition=slideHome+Vector3.back*(.035f*Mathf.Sin(phase*Mathf.PI));}

            if(readout!=null&&t>=nextHud){nextHud=t+.15f;readout.text=(live?(requireNeutral?"RELEASE CONTROLS":"● CONNECTED"):linkState==3?"INPUT PAUSED":linkState==4?"RECONNECTING":linkState==1?"CONNECTING":"BLUETOOTH WAIT")+"  /  "+(Roof?"ROOF OPTIC":compact?"ARP":"AR")+"\n"+(sandbox?"∞ AMMO":reloadUntil>0?"RELOADING":ammo.ToString("00")+" / 24")+"   SCORE "+score.ToString("000")+"\n"+SJGameMaps.Names[mapIndex]+"  /  "+(auto?"AUTO":"SEMI")+"  /  "+(prone?"PRONE":forwardSeconds>=1.15f?"SPRINT":"WALK")+"\n"+(Time.unscaledTime<messageUntil?calMessage:stickCal.Active?stickCal.Prompt:tracking.Guiding?tracking.GuidePrompt:aligning?(tracking.CanRegister?"ALIGN • BUTTON CONFIRM":"SHOW TAG • HOLD STILL"):trackedMode?(tracking.Calibrated?tracking.State:"ALIGN CONTROLLER IN CALIBRATION"):"FIXED GAME VIEW");}
        }
        void Reload(){if(!sandbox&&reloadUntil<=0)reloadUntil=Time.unscaledTime+.6f;}
        void Pulse(){
            float now=Time.unscaledTime;
            if(!inputFresh||requireNeutral||aligning||(trackedMode&&(!trackedReady||!tracking.Fresh||!core.Fusion.IsArTracking))||Paused||quickOpen||viewItem==null||!viewItem.gameObject.activeSelf||effect==null||shots==null||now<nextPulse||reloadUntil>0||(!sandbox&&ammo<=0))return;
            nextPulse=now+(auto?.115f:.15f);shotTime=now;if(!sandbox)ammo--;audioSource.PlayOneShot(click);
            // Purely cosmetic game animation and finite-time virtual particles; no hardware output.
            shots.Emit(effect.position,viewItem.forward);
        }
        void LateUpdate(){
            if(!running||core==null||player==null)return;
            // The original gyro/ARKit fusion remains the only authority over the camera.
            bodyYaw=Quaternion.Slerp(bodyYaw,Heading(),1-Mathf.Exp(-Time.unscaledDeltaTime*7));
            float desiredY=prone?baseFeet.y+.12f:Mathf.Clamp(core.Head.position.y-1.35f,baseFeet.y-.65f,baseFeet.y+.08f);
            if(!visualBodyReady){visualBodyY=desiredY;visualBodyReady=true;}else visualBodyY=Mathf.Lerp(visualBodyY,desiredY,1-Mathf.Exp(-Time.unscaledDeltaTime*12));
            var bodyPosition=new Vector3(baseFeet.x,visualBodyY,baseFeet.z);
            player.SetPositionAndRotation(prone?bodyPosition-bodyYaw*Vector3.forward*.75f:bodyPosition,prone?bodyYaw*Quaternion.Euler(80,0,0):bodyYaw);
            Pose pose=Neutral();
            Pose fused=default;trackedReady=trackedMode&&!aligning&&tracking.TryPose(core.Fusion,out fused);
            if(trackedReady)pose=fused;
            Pose markerPose=default;bool measured=(markerMode||aligning)&&tracking.TryMarkerPose(core.Fusion,out markerPose);
            if(measured){lastMarker=markerPose;markerHeld=true;}
            if(opticalMarker!=null){
                opticalMarker.gameObject.SetActive(markerMode&&markerHeld);
                if(markerMode&&markerHeld){opticalMarker.SetPositionAndRotation(lastMarker.position,lastMarker.rotation);markerRenderer.sharedMaterial.SetColor("_BaseColor",measured?new Color(.18f,.85f,.95f):new Color(.95f,.65f,.16f));}
            }
            // Keep the game model rendered across all mode changes and losses; never substitute the diagnostic object.
            if(!displayReady||aligning||!trackedMode){displayedPose=pose;displayReady=true;}
            else {float dt=Mathf.Min(Time.unscaledDeltaTime,.05f);displayedPose.position=Vector3.MoveTowards(displayedPose.position,pose.position,dt*4f);displayedPose.rotation=Quaternion.RotateTowards(displayedPose.rotation,pose.rotation,dt*540f);}
            if(!viewItem.gameObject.activeSelf)viewItem.gameObject.SetActive(true);
            viewItem.SetPositionAndRotation(displayedPose.position,displayedPose.rotation);
            if(avatar!=null){
                bool limbsVisible=!aligning&&grip!=null&&support!=null&&(!trackedMode||avatar.CanReach(grip.position,support.position));
                avatar.SetView(core.Head.position,limbsVisible);
                if(limbsVisible)avatar.Pose(grip.position,support.position,bodyYaw,Mathf.Sin(walkPhase)*walkBlend*16f);
            }
            if(zoomed&&scopeCamera!=null){scopeCamera.transform.SetPositionAndRotation(core.Head.position,viewItem.rotation);}
            if(requestPulse){requestPulse=false;Pulse();}
            UpdateWallFade();
        }
        void TryStableSpawn(){
            if(!core.Fusion.IsArTracking){stableSince=-1;return;}
            var h=core.Head;float now=Time.unscaledTime;
            if(stableSince<0||Vector3.Distance(h.position,stableHead)>.045f||Quaternion.Angle(h.rotation,stableRotation)>8f){stableSince=now;stableHead=h.position;stableRotation=h.rotation;return;}
            if(now-stableSince<.8f)return;
            initialHead=h.position;environment.position=initialHead+new Vector3(0,-1.35f,1.5f);
            baseFeet=new Vector3(initialHead.x,environment.position.y,initialHead.z);visualBodyReady=false;Physics.SyncTransforms();spawnReady=true;
            ShowMessage("Stable headset height locked");
        }
        void ConfirmProne(){
            if(!Roof||!spawnReady||!core.Fusion.IsArTracking){ShowMessage("Open rooftop and wait for tracking");return;}
            prone=!prone;SetZoom(false);forwardSeconds=0;
            float wanted=environment.position.y+(prone?.35f:1.35f);
            core.Fusion.ArenaOffset+=Vector3.up*(wanted-core.Head.position.y);
            visualBodyReady=false;CloseMenu();ShowMessage(prone?"Prone height calibrated":"Standing height calibrated");
        }
        bool CanZoom()=>Roof&&spawnReady&&viewItem!=null&&(!trackedMode||tracking.Fresh)&&Vector3.Distance(viewItem.position,core.Head.position)<.48f;
        void SetZoom(bool enable){
            if(enable==zoomed)return;
            if(enable&&!CanZoom())return;
            if(enable&&scopePanel==null){
                var shader=Resources.Load<Shader>("SJGame/ScopeView");if(shader==null){ShowMessage("Scope shader missing");return;}
                scopeTexture=new RenderTexture(512,512,16,RenderTextureFormat.ARGB32){name="Virtual scope texture",antiAliasing=1};scopeTexture.Create();
                scopeMaterial=new Material(shader);scopeMaterial.SetTexture("_MainTex",scopeTexture);
                scopeCameraObject=new GameObject("Virtual scope camera");scopeCameraObject.transform.SetParent(transform,false);
                scopeCamera=scopeCameraObject.AddComponent<Camera>();scopeCamera.enabled=false;scopeCamera.targetTexture=scopeTexture;scopeCamera.stereoTargetEye=StereoTargetEyeMask.None;
                scopeCamera.cullingMask=1<<RoofLayer;scopeCamera.clearFlags=CameraClearFlags.SolidColor;scopeCamera.backgroundColor=new Color(.47f,.67f,.83f);
                scopeCamera.nearClipPlane=.08f;scopeCamera.farClipPlane=200f;scopeCamera.fieldOfView=22f;scopeCamera.aspect=1;scopeCamera.allowHDR=false;scopeCamera.allowMSAA=false;scopeCamera.depth=-5;
                scopePanel=GameObject.CreatePrimitive(PrimitiveType.Quad);scopePanel.name="Circular virtual zoom view";scopePanel.transform.SetParent(core.Head,false);scopePanel.transform.localPosition=new Vector3(0,0,.75f);scopePanel.transform.localScale=Vector3.one*.53f;
                var collider=scopePanel.GetComponent<Collider>();if(collider){collider.enabled=false;Destroy(collider);}
                scopePanel.GetComponent<Renderer>().sharedMaterial=scopeMaterial;
            }
            zoomed=enable;if(scopeCamera)scopeCamera.enabled=enable;if(scopePanel)scopePanel.SetActive(enable);
            if(enable){scopeCamera.transform.SetPositionAndRotation(core.Head.position,viewItem.rotation);}
            if(enable)ShowMessage("Zoom ON • short click to exit");
        }
        Pose Neutral()=>new Pose(core.Head.position+core.Head.rotation*new Vector3(.10f,-.14f+heightOffset,.32f+reachOffset),core.Head.rotation);
        void UpdateWallFade(){
            if(wallFade==null||!spawnReady)return;if(aligning){wallFade.Alpha=0;return;}
            Vector3 eye=core.Head.position,origin=new Vector3(baseFeet.x,eye.y,baseFeet.z),delta=eye-origin;
            bool blocked=false;
            if(delta.magnitude>.015f){
                int count=Physics.SphereCastNonAlloc(origin,.035f,delta.normalized,castHits,delta.magnitude,~0,QueryTriggerInteraction.Ignore);
                for(int i=0;i<count;i++){var c=castHits[i].collider;if(EnvCollider(c)&&(c.name.Contains("Wall")||c.name.Contains("Booth"))){blocked=true;break;}}
            }
            wallFade.Alpha=Mathf.MoveTowards(wallFade.Alpha,blocked?1:0,Time.unscaledDeltaTime*12f);
        }
        void ShowMessage(string message){calMessage=message;messageUntil=Time.unscaledTime+4;}
        void AdjustView(float h,float d){heightOffset=Mathf.Clamp(heightOffset+h,-.16f,.16f);reachOffset=Mathf.Clamp(reachOffset+d,-.12f,.18f);PlayerPrefs.SetFloat("SJ.ViewHeight",heightOffset);PlayerPrefs.SetFloat("SJ.ViewReach",reachOffset);PlayerPrefs.Save();ShowMessage("Fixed preview offset adjusted");RefreshMenu();}
        void BuildQuickMenu(){
            quick=M3.Canvas("Arena controller menu",core.Head,new Vector2(372,440),.85f,new Color(.045f,.06f,.08f,.96f),22);
            quick.localPosition=new Vector3(0,0,.94f);quick.gameObject.AddComponent<GazeCanvas>();
            selection=M3.Text("Selected",quick,"",M3Theme.Type.BodyMedium,new Vector2(0,188),new Vector2(350,45),Color.white);
            menuButtons=new M3Button[14];
            for(int i=0;i<menuButtons.Length;i++){
                int item=i;menuButtons[i]=M3.Button("Menu "+i,quick,"",M3Button.Variant.Tonal,new Vector2(i%2==0?-88:88,144-(i/2)*49),()=>{selected=item;actions[item]();},width:165);
            }
            M3.Text("Navigation",quick,"Stick: navigate  •  Button: select",M3Theme.Type.BodyMedium,new Vector2(0,-197),new Vector2(350,35),Color.white);
            SetMenu(0);quick.gameObject.SetActive(false);
        }
        void SetMenu(int page){menuPage=page;selected=0;stickLatched=true;
            if(page==0){
                labels=new[]{"Resume","Play / marker","Next map","Sandbox","Fire mode","Tracers","Hop +","Hop -",Roof?(prone?"Stand / calibrate":"Prone / confirm"):"Change model","Reset score","Calibration","Reload","Passthrough","Back to apps"};
                actions=new Action[]{CloseMenu,()=>{SetTrackedMode(!trackedMode);CloseMenu();},ChangeMap,ToggleSandbox,()=>{auto=!auto;RefreshMenu();},ToggleTracer,()=>ChangeHop(1),()=>ChangeHop(-1),()=>{if(Roof)ConfirmProne();else ChangeModel();RefreshMenu();},()=>{ResetScore();CloseMenu();},()=>SetMenu(1),()=>{Reload();CloseMenu();},()=>{CloseMenu();exitArena?.Invoke();},()=>{CloseMenu();apps?.Invoke();}};
            }else{
                labels=new[]{"Back to game","Align controller","Tag status","Stick calibrate","Marker overlay","Head zero","View higher","View lower","View farther","View closer","Reset score","Resume","Passthrough","Back to apps"};
                actions=new Action[]{()=>SetMenu(0),()=>{BeginAlignment();},()=>{SetMarkerMode(!markerMode);CloseMenu();},()=>{stickCal.Begin();flip=false;CloseMenu();},()=>{SetMarkerMode(!markerMode);RefreshMenu();},()=>{core.Fusion.Recenter();CloseMenu();},()=>AdjustView(.025f,0),()=>AdjustView(-.025f,0),()=>AdjustView(0,.025f),()=>AdjustView(0,-.025f),()=>{ResetScore();CloseMenu();},CloseMenu,()=>{CloseMenu();exitArena?.Invoke();},()=>{CloseMenu();apps?.Invoke();}};
            }
            RefreshMenu();
        }
        public void OpenMenu(){if(!running||quick==null||aligning||stickCal.Active||tracking.Guiding)return;SetZoom(false);quickOpen=true;triggerArmed=false;requestPulse=false;SetMenu(0);quick.gameObject.SetActive(true);}
        void CloseMenu(){quickOpen=false;triggerArmed=false;requestPulse=false;if(quick!=null)quick.gameObject.SetActive(false);}
        void RefreshMenu(){
            if(selection==null)return;
            if(menuPage==1)labels[4]=markerMode?"Marker ON":"Marker OFF";
            selection.text=menuPage==0?SJGameMaps.Names[mapIndex]+" / "+(sandbox?"SANDBOX":"GAME"):"CALIBRATION / "+(stickCal.Ready?"STICK CALIBRATED":"STICK DEFAULT");
            if(menuPage==0){labels[8]=Roof?(prone?"Stand / calibrate":"Prone / confirm"):"Change model";labels[1]=trackedMode?"Fixed game":"Tracked game";labels[3]="Sandbox "+(sandbox?"ON":"OFF");labels[4]=auto?"Full auto":"Semi auto";labels[5]="Tracer "+(shots==null||shots.Tracer?"ON":"OFF");labels[6]="Hop +  ["+hopSetting+"]";labels[7]="Hop -  ["+hopSetting+"]";}
            for(int i=0;i<menuButtons.Length;i++){menuButtons[i].Text=labels[i];menuButtons[i].Selected=i==selected;}
        }
        sealed class Avatar {
            public Transform[] bones;public Vector3[] rest;public Transform root;public Material arms,legs;
            public void SetView(Vector3 eye,bool visible){if(arms){arms.SetVector("_EyePosition",new Vector4(eye.x,eye.y,eye.z,1));arms.SetFloat("_PartVisible",visible?1:0);}if(legs){legs.SetVector("_EyePosition",new Vector4(eye.x,eye.y,eye.z,1));}}
            public bool CanReach(Vector3 right,Vector3 left){return Reach(14,15,16,right)&&Reach(6,7,8,left);}
            bool Reach(int u,int l,int h,Vector3 p){float length=(rest[l].magnitude+rest[h].magnitude)*root.lossyScale.x;return Vector3.Distance(bones[u].position,p)<length+.10f;}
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
            if(!running)return;SetZoom(false);if(scopePanel)Destroy(scopePanel);if(scopeCameraObject)Destroy(scopeCameraObject);if(scopeTexture){scopeTexture.Release();Destroy(scopeTexture);}if(scopeMaterial)Destroy(scopeMaterial);if(aligning)EndAlignment();running=false;HandJointsView.ArenaSuppress=false;tracking.Stop();if(core!=null)core.Fusion.ArenaOffset=Vector3.zero;if(quick)Destroy(quick.gameObject);if(wallFade)Destroy(wallFade.gameObject);
#if UNITY_IOS && !UNITY_EDITOR
            SJGameStop();
#endif
            if(hud)Destroy(hud.gameObject);if(menu)Destroy(menu.gameObject);
            if(opticalMarker)Destroy(opticalMarker.gameObject);if(player)Destroy(player.gameObject);if(viewItem)Destroy(viewItem.gameObject);if(shots){shots.Clear();Destroy(shots);}if(mapGroup)Destroy(mapGroup.gameObject);foreach(var mesh in mapMeshes)if(mesh)Destroy(mesh);foreach(var mesh in modelMeshes)if(mesh)Destroy(mesh);if(audioSource)Destroy(audioSource);if(click)Destroy(click);
            foreach(var t in targets)if(t)Destroy(t.gameObject);foreach(var m in meshes)if(m)Destroy(m);foreach(var m in materials)if(m)Destroy(m);
        }
        void OnDestroy(){End();}
    }
}
