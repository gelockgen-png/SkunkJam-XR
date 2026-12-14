using System;
using System.Runtime.InteropServices;
using UnityEngine;
using CardboardXR.Stereo;
namespace CardboardXR.Demos {
 // Generic hand-controller pose in AR session space. It never changes headset tracking.
 public sealed class SJControllerFusion {
  readonly float[] sample=new float[9]; Quaternion rotation=Quaternion.identity,modelFromTag=Quaternion.identity;
  Vector3 position,velocity,gyroBias,lastGyro,modelOffset;
  int lastSerial,lastSeq=-1,biasCount,axisPreset;
  int guide=-1,guideStill; Vector3 guideBias,guideSum,yawRaw; Vector3 sensorX,sensorY,sensorZ; bool mountingReady,imuPreviewReady; Quaternion imuPreview=Quaternion.identity; public string GuidePrompt{get;private set;}=""; public bool Guiding=>guide>=0;float lastFix=-100,lastFrame,lastPacket,stillSince;
  bool initialized,calibrated,requested=true,enabled=true,renderReady; Vector3 renderPosition; Quaternion renderRotation; float renderAt;public string State{get;private set;}="FIND TAG";
  public bool HasPose=>initialized&&calibrated;
  public bool Fresh=>initialized&&Time.unscaledTime-lastFix<.22f;
  public bool CanRegister=>Fresh&&stableFixes>=4&&!Guiding;
  int stableFixes;
  [Serializable] class Registration {public Vector3 offset;public Quaternion rotation;}
  const string RegistrationKey="SJ.VirtualRegistration.V018.Cube";
  void LoadRegistration(){if(!PlayerPrefs.HasKey(RegistrationKey))return;try{var m=JsonUtility.FromJson<Registration>(PlayerPrefs.GetString(RegistrationKey));if(m!=null&&m.offset.sqrMagnitude<.36f&&m.rotation.x*m.rotation.x+m.rotation.y*m.rotation.y+m.rotation.z*m.rotation.z+m.rotation.w*m.rotation.w>.9f){modelOffset=m.offset;modelFromTag=Unit(m.rotation);calibrated=true;}}catch(ArgumentException){calibrated=false;}}
  public bool RegisterVirtualPose(HeadPoseFusion head,Pose desired){if(!CanRegister||!head.IsArTracking)return false;Pose w=head.SessionToWorld;Quaternion inv=Quaternion.Inverse(w.rotation);Vector3 local=inv*(desired.position-w.position);Vector3 offset=Quaternion.Inverse(rotation)*(local-position);if(offset.sqrMagnitude>.36f)return false;modelOffset=offset;modelFromTag=Unit(Quaternion.Inverse(rotation)*inv*desired.rotation);calibrated=true;requested=false;renderReady=false;PlayerPrefs.SetString(RegistrationKey,JsonUtility.ToJson(new Registration{offset=modelOffset,rotation=modelFromTag}));PlayerPrefs.Save();return true;}
#if UNITY_IOS && !UNITY_EDITOR
  [DllImport("__Internal")] static extern void SJOpticalStart();
  [DllImport("__Internal")] static extern void SJOpticalStop();
  [DllImport("__Internal")] static extern int SJOpticalPoll([Out]float[] data);
#endif
  public void Start(){LoadMounting();LoadRegistration();
#if UNITY_IOS && !UNITY_EDITOR
   SJOpticalStart();
#endif
  }
  public void Stop(){
#if UNITY_IOS && !UNITY_EDITOR
   SJOpticalStop();
#endif
  }
  public void SetDiagnostic(bool value){if(enabled==value)return;enabled=value;lastSeq=-1;velocity=Vector3.zero;State=value?"FIND TAG":"FIXED GAME VIEW";}
  public void Reset(){requested=false;lastSeq=-1;stableFixes=0;velocity=Vector3.zero;lastFix=-100;imuPreviewReady=false;}
  public int AxisNumber=>axisPreset+1;
  public string CycleAxes(){BeginGuide();return GuidePrompt;}
  public string Toggle(){enabled=!enabled;Reset();return enabled?"Optical + IMU":"Head-relative preview";}
  static Quaternion Unit(Quaternion q){float n=Mathf.Sqrt(q.x*q.x+q.y*q.y+q.z*q.z+q.w*q.w);return n>.00001f?new Quaternion(q.x/n,q.y/n,q.z/n,q.w/n):Quaternion.identity;}
  static Quaternion Delta(Vector3 rate,float dt){float a=rate.magnitude*dt;return a>.00001f?Quaternion.AngleAxis(a,rate.normalized):Quaternion.identity;}
  static readonly Vector3[] faces={Vector3.forward,Vector3.back,Vector3.right,Vector3.left,Vector3.up,Vector3.down};
  Vector3 Axes(Vector3 v)=>mountingReady?new Vector3(Vector3.Dot(v,sensorX),Vector3.Dot(v,sensorY),Vector3.Dot(v,sensorZ)):Vector3.zero;
  public void Tick(HeadPoseFusion head,int[] packet,bool live,Pose neutral){
   float now=Time.unscaledTime,dt=Mathf.Clamp(now-lastFrame,0,.05f);lastFrame=now;
   if(!enabled){State="PREVIEW";return;}
   bool imu=false; // V018 optical-only pose; BLE buttons remain active.
   if(imu&&packet[0]!=lastSeq){
    int gap=lastSeq<0?0:(packet[0]-lastSeq)&65535;lastSeq=packet[0];
    Vector3 raw=new Vector3(packet[4],packet[5],packet[6])/131f;GuideSample(raw,gap);
    Vector3 g=Axes(raw);
    float accel=new Vector3(packet[7],packet[8],packet[9]).magnitude/16384f;
    if(g.magnitude<5&&Mathf.Abs(accel-1)<.12f){biasCount=Mathf.Min(biasCount+1,100);gyroBias=Vector3.Lerp(gyroBias,g,1f/biasCount);}
    lastGyro=g-gyroBias;lastPacket=now;
    if(mountingReady&&!Guiding){if(!imuPreviewReady){imuPreview=Quaternion.Inverse(head.SessionToWorld.rotation)*neutral.rotation;imuPreviewReady=true;}else if(gap>0&&gap<=3)imuPreview=Unit(imuPreview*Delta(lastGyro,.02f*gap));}
    if(mountingReady&&!Guiding&&initialized&&calibrated&&gap>0&&gap<=3&&now-lastFix<.35f&&lastGyro.magnitude<300)rotation=Unit(rotation*Delta(modelFromTag*lastGyro,.02f*gap));
   }else if(!imu){lastSeq=-1;lastGyro=Vector3.zero;}
   int serial=0;
#if UNITY_IOS && !UNITY_EDITOR
   serial=SJOpticalPoll(sample);
#endif
   if(serial>0&&serial!=lastSerial&&head.IsArTracking){
    lastSerial=serial;float age=sample[8];
    Vector3 p=new Vector3(sample[0],sample[1],sample[2]);Quaternion q=Unit(new Quaternion(sample[3],sample[4],sample[5],sample[6]));
    if(age>=0&&age<.22f&&!float.IsNaN(p.sqrMagnitude)&&!float.IsInfinity(p.sqrMagnitude)){
     if(imu&&mountingReady&&calibrated&&!Guiding&&now-lastPacket<.12f)q=Unit(q*Delta(modelFromTag*lastGyro,Mathf.Min(age,.10f)));
     float elapsed=Mathf.Clamp(now-age-lastFix,.02f,.15f);
     bool reacquire=!initialized||now-lastFix>.35f;
     if(reacquire){position=p;rotation=q;velocity=Vector3.zero;initialized=true;stableFixes=1;}
     else if(Vector3.Distance(position,p)<.35f&&Quaternion.Angle(rotation,q)<75){
      stableFixes=Vector3.Distance(position,p)<.045f&&Quaternion.Angle(rotation,q)<12?Mathf.Min(stableFixes+1,20):0;
      Vector3 prev=position;float gain=1-Mathf.Exp(-elapsed*(Vector3.Distance(position,p)>.035f?20:10));
      position=Vector3.Lerp(position,p,gain);velocity=Vector3.ClampMagnitude(Vector3.Lerp(velocity,(position-prev)/elapsed,.35f),2);
      rotation=Unit(Quaternion.Slerp(rotation,q,1-Mathf.Exp(-elapsed*(imu&&mountingReady?8:18))));
     }else{stableFixes=0;State="REJECTED TAG";return;}
     lastFix=now-age;

    }
   }
   float stale=now-lastFix;
   State=Guiding?GuidePrompt:!initialized?"FIND TAG":!calibrated?(CanRegister?"READY TO ALIGN":"HOLD CONTROLLER STILL"):stale<.22f?"TRACKED":"TRACKING HELD";
  }
  public bool TryMarkerPose(HeadPoseFusion head,out Pose pose){pose=default;if(!enabled||!initialized||!head.IsArTracking||Time.unscaledTime-lastFix>.18f)return false;Pose w=head.SessionToWorld;pose=new Pose(w.position+w.rotation*position,w.rotation*rotation);return true;}
  public bool TryPose(HeadPoseFusion head,out Pose pose){
   pose=default;if(!enabled||!HasPose)return false;
   Pose w=head.SessionToWorld;float age=Mathf.Clamp(Time.unscaledTime-lastFix,0,.065f);
   Vector3 p=position+(Time.unscaledTime-lastFix<.18f?velocity*age:Vector3.zero)+rotation*modelOffset;
   float now=Time.unscaledTime;float dt=Mathf.Clamp(now-renderAt,0,.05f);renderAt=now;
   Quaternion q=rotation*modelFromTag;
   if(!renderReady){renderPosition=p;renderRotation=q;renderReady=true;}else if(head.IsArTracking&&Time.unscaledTime-lastFix<.35f){renderPosition=Vector3.MoveTowards(renderPosition,Vector3.Lerp(renderPosition,p,1-Mathf.Exp(-dt*24)),dt*3f);renderRotation=Quaternion.RotateTowards(renderRotation,q,dt*480f);}
   pose=new Pose(w.position+w.rotation*renderPosition,w.rotation*renderRotation);return true;
  }

  [Serializable] class Mount {public Vector3 x,y,z;}
  void LoadMounting(){if(!PlayerPrefs.HasKey("SJ.Mount.V013"))return;var m=JsonUtility.FromJson<Mount>(PlayerPrefs.GetString("SJ.Mount.V013"));if(m==null)return; sensorX=m.x;sensorY=m.y;sensorZ=m.z;mountingReady=Mathf.Abs(Vector3.Dot(sensorX,sensorY))<.05f&&sensorX.magnitude>.9f&&sensorY.magnitude>.9f&&sensorZ.magnitude>.9f;}
  public void BeginGuide(){enabled=true;guide=0;guideStill=0;guideBias=guideSum=Vector3.zero;GuidePrompt="Hold controller still • collecting bias";}
  public void CancelGuide(){guide=-1;GuidePrompt="Calibration cancelled";}
  void GuideSample(Vector3 raw,int gap){
   if(guide<0||gap<=0||gap>3)return;
   if(guide==0){if(raw.magnitude>8){guideStill=0;guideBias=Vector3.zero;return;}guideBias+=raw;guideStill++;if(guideStill>=40){guideBias/=guideStill;guide=1;guideSum=Vector3.zero;GuidePrompt="Turn controller RIGHT (not roll), then confirm";}}
   else guideSum+=(raw-guideBias)*(.02f*gap);
  }
  public string ConfirmGuide(){
   if(guide==0)return GuidePrompt;
   if(guide<0)return "Start IMU calibration";
   if(guideSum.magnitude<15||guideSum.magnitude>140){guideSum=Vector3.zero;return "Turn 20–45 degrees, then confirm";}
   if(guide==1){yawRaw=guideSum.normalized;guide=2;guideSum=Vector3.zero;GuidePrompt="Without returning, tilt UP, then confirm";return GuidePrompt;}
   Vector3 pitch=guideSum.normalized;
   if(Mathf.Abs(Vector3.Dot(pitch,yawRaw))>.45f){guide=1;guideSum=Vector3.zero;GuidePrompt="Axes too similar • turn RIGHT again";return GuidePrompt;}
   sensorY=yawRaw;sensorX=-Vector3.ProjectOnPlane(pitch,sensorY).normalized;sensorZ=Vector3.Cross(sensorX,sensorY).normalized;
   mountingReady=true;guide=-1;
   PlayerPrefs.SetString("SJ.Mount.V013",JsonUtility.ToJson(new Mount{x=sensorX,y=sensorY,z=sensorZ}));PlayerPrefs.Save();Reset();GuidePrompt="IMU saved • use Align controller in HUD if needed";return GuidePrompt;
  }
  public bool TryRotationPreview(HeadPoseFusion head,out Quaternion q){q=head.SessionToWorld.rotation*imuPreview;return enabled&&mountingReady&&imuPreviewReady&&!Guiding&&Time.unscaledTime-lastPacket<.35f;}
  public bool Calibrated=>calibrated;
  public bool Enabled=>enabled;
 }
}
