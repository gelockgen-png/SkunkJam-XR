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
  public bool HasPose=>initialized&&calibrated&&Time.unscaledTime-lastFix<.75f;
#if UNITY_IOS && !UNITY_EDITOR
  [DllImport("__Internal")] static extern void SJOpticalStart();
  [DllImport("__Internal")] static extern void SJOpticalStop();
  [DllImport("__Internal")] static extern int SJOpticalPoll([Out]float[] data);
#endif
  public void Start(){LoadMounting();
#if UNITY_IOS && !UNITY_EDITOR
   SJOpticalStart();
#endif
  }
  public void Stop(){
#if UNITY_IOS && !UNITY_EDITOR
   SJOpticalStop();
#endif
  }
  public void Reset(){requested=!calibrated;initialized=false;lastSerial=0;lastSeq=-1;biasCount=0;gyroBias=Vector3.zero;velocity=Vector3.zero;lastFix=-100;renderReady=false;imuPreviewReady=false;}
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
   bool imu=live&&(packet[3]&4)!=0;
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
     float elapsed=Mathf.Clamp(now-lastFix,.02f,.15f);
     bool reacquire=!initialized||now-lastFix>.35f;
     if(reacquire){position=p;rotation=q;velocity=Vector3.zero;initialized=true;}
     else if(Vector3.Distance(position,p)<.35f&&Quaternion.Angle(rotation,q)<75){
      Vector3 prev=position;float gain=1-Mathf.Exp(-elapsed*(Vector3.Distance(position,p)>.035f?20:10));
      position=Vector3.Lerp(position,p,gain);velocity=Vector3.ClampMagnitude(Vector3.Lerp(velocity,(position-prev)/elapsed,.35f),2);
      rotation=Unit(Quaternion.Slerp(rotation,q,1-Mathf.Exp(-elapsed*(imu&&mountingReady?8:18))));
     }else{State="REJECTED TAG";return;}
     lastFix=now;
     if(requested&&!Guiding){
      Pose world=head.SessionToWorld;
      Quaternion inv=Quaternion.Inverse(world.rotation);
      Vector3 localGoal=inv*(neutral.position-world.position);
      Quaternion localRot=inv*neutral.rotation;
      modelOffset=Vector3.ClampMagnitude(Quaternion.Inverse(rotation)*(localGoal-position),.45f);
      modelFromTag=Quaternion.Inverse(rotation)*localRot;
      requested=false;calibrated=true;
     }
    }
   }
   float stale=now-lastFix;
   State=Guiding?GuidePrompt:!calibrated?(mountingReady&&imu?"IMU ROTATION ONLY / FIND TAG":"FIND TAG / CALIBRATE"):stale<.18f?(imu&&mountingReady?"6DOF FUSED":"6DOF OPTICAL"):stale<.35f&&mountingReady?"IMU COAST":stale<.75f?"POSE HELD":"TAG LOST";
  }
  public bool TryMarkerPose(HeadPoseFusion head,out Pose pose){pose=default;if(!enabled||!initialized||!head.IsArTracking||Time.unscaledTime-lastFix>.18f)return false;Pose w=head.SessionToWorld;pose=new Pose(w.position+w.rotation*position,w.rotation*rotation);return true;}
  public bool TryPose(HeadPoseFusion head,out Pose pose){
   pose=default;if(!enabled||!HasPose||!head.IsArTracking){renderReady=false;return false;}
   Pose w=head.SessionToWorld;float age=Mathf.Clamp(Time.unscaledTime-lastFix,0,.065f);
   Vector3 p=position+(Time.unscaledTime-lastFix<.18f?velocity*age:Vector3.zero)+rotation*modelOffset;
   float now=Time.unscaledTime;float dt=Mathf.Clamp(now-renderAt,0,.05f);renderAt=now;
   Quaternion q=rotation*modelFromTag;
   if(!renderReady){renderPosition=p;renderRotation=q;renderReady=true;}else{renderPosition=Vector3.Lerp(renderPosition,p,1-Mathf.Exp(-dt*24));renderRotation=Quaternion.Slerp(renderRotation,q,1-Mathf.Exp(-dt*36));}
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
   PlayerPrefs.SetString("SJ.Mount.V013",JsonUtility.ToJson(new Mount{x=sensorX,y=sensorY,z=sensorZ}));PlayerPrefs.Save();Reset();GuidePrompt="IMU saved • return controller to neutral, use Grip zero";return GuidePrompt;
  }
  public bool TryRotationPreview(HeadPoseFusion head,out Quaternion q){q=head.SessionToWorld.rotation*imuPreview;return enabled&&mountingReady&&imuPreviewReady&&!Guiding&&Time.unscaledTime-lastPacket<.35f;}
  public bool Calibrated=>calibrated;
  public bool Enabled=>enabled;
 }
}
