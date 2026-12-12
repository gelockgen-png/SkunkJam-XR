using System;
using System.Runtime.InteropServices;
using UnityEngine;
using CardboardXR.Stereo;
namespace CardboardXR.Demos {
 // Generic hand-controller pose in AR session space. It never changes headset tracking.
 public sealed class SJControllerFusion {
  readonly float[] sample=new float[9]; Quaternion rotation=Quaternion.identity,modelFromTag=Quaternion.identity;
  Vector3 position,velocity,gyroBias,lastGyro,modelOffset;
  int lastSerial,lastSeq=-1,biasCount,axisPreset;float lastFix=-100,lastFrame,lastPacket,stillSince;
  bool initialized,calibrated,requested=true,enabled=true,renderReady; Vector3 renderPosition; Quaternion renderRotation; float renderAt;public string State{get;private set;}="FIND TAG";
  public bool HasPose=>initialized&&calibrated&&Time.unscaledTime-lastFix<.75f;
#if UNITY_IOS && !UNITY_EDITOR
  [DllImport("__Internal")] static extern void SJOpticalStart();
  [DllImport("__Internal")] static extern void SJOpticalStop();
  [DllImport("__Internal")] static extern int SJOpticalPoll([Out]float[] data);
#endif
  public void Start(){
#if UNITY_IOS && !UNITY_EDITOR
   SJOpticalStart();
#endif
  }
  public void Stop(){
#if UNITY_IOS && !UNITY_EDITOR
   SJOpticalStop();
#endif
  }
  public void Reset(){requested=true;calibrated=false;initialized=false;lastSerial=0;lastSeq=-1;biasCount=0;gyroBias=Vector3.zero;velocity=Vector3.zero;lastFix=-100;renderReady=false;}
  public int AxisNumber=>axisPreset+1;
  public string CycleAxes(){axisPreset=(axisPreset+1)%24;Reset();return "IMU orientation preset "+AxisNumber;}
  public string Toggle(){enabled=!enabled;Reset();return enabled?"Optical + IMU":"Head-relative preview";}
  static Quaternion Unit(Quaternion q){float n=Mathf.Sqrt(q.x*q.x+q.y*q.y+q.z*q.z+q.w*q.w);return n>.00001f?new Quaternion(q.x/n,q.y/n,q.z/n,q.w/n):Quaternion.identity;}
  static Quaternion Delta(Vector3 rate,float dt){float a=rate.magnitude*dt;return a>.00001f?Quaternion.AngleAxis(a,rate.normalized):Quaternion.identity;}
  static readonly Vector3[] faces={Vector3.forward,Vector3.back,Vector3.right,Vector3.left,Vector3.up,Vector3.down};
  Vector3 Axes(Vector3 v){Vector3 forward=faces[axisPreset/4];Vector3 up=Mathf.Abs(Vector3.Dot(forward,Vector3.up))>.9f?Vector3.forward:Vector3.up;
    return Quaternion.LookRotation(forward,up)*Quaternion.AngleAxis(90*(axisPreset%4),Vector3.forward)*new Vector3(v.x,-v.y,-v.z);}
  public void Tick(HeadPoseFusion head,int[] packet,bool live,Pose neutral){
   float now=Time.unscaledTime,dt=Mathf.Clamp(now-lastFrame,0,.05f);lastFrame=now;
   if(!enabled){State="PREVIEW";return;}
   bool imu=live&&(packet[3]&4)!=0;
   if(imu&&packet[0]!=lastSeq){
    int gap=lastSeq<0?0:(packet[0]-lastSeq)&65535;lastSeq=packet[0];
    Vector3 g=Axes(new Vector3(packet[4],packet[5],packet[6])/131f);
    float accel=new Vector3(packet[7],packet[8],packet[9]).magnitude/16384f;
    if(g.magnitude<5&&Mathf.Abs(accel-1)<.12f){biasCount=Mathf.Min(biasCount+1,100);gyroBias=Vector3.Lerp(gyroBias,g,1f/biasCount);}
    lastGyro=g-gyroBias;lastPacket=now;
    if(initialized&&gap>0&&gap<=3&&now-lastFix<.35f&&lastGyro.magnitude<300)rotation=Unit(rotation*Delta(lastGyro,.02f*gap));
   }else if(!imu){lastSeq=-1;lastGyro=Vector3.zero;}
   int serial=0;
#if UNITY_IOS && !UNITY_EDITOR
   serial=SJOpticalPoll(sample);
#endif
   if(serial>0&&serial!=lastSerial&&head.IsArTracking){
    lastSerial=serial;float age=sample[8];
    Vector3 p=new Vector3(sample[0],sample[1],sample[2]);Quaternion q=Unit(new Quaternion(sample[3],sample[4],sample[5],sample[6]));
    if(age>=0&&age<.22f&&!float.IsNaN(p.sqrMagnitude)&&!float.IsInfinity(p.sqrMagnitude)){
     if(imu&&now-lastPacket<.12f)q=Unit(q*Delta(lastGyro,Mathf.Min(age,.10f)));
     float elapsed=Mathf.Clamp(now-lastFix,.02f,.15f);
     bool reacquire=!initialized||now-lastFix>.35f;
     if(reacquire){position=p;rotation=q;velocity=Vector3.zero;initialized=true;}
     else if(Vector3.Distance(position,p)<.35f&&Quaternion.Angle(rotation,q)<75){
      Vector3 prev=position;float gain=1-Mathf.Exp(-elapsed*(Vector3.Distance(position,p)>.035f?20:10));
      position=Vector3.Lerp(position,p,gain);velocity=Vector3.ClampMagnitude(Vector3.Lerp(velocity,(position-prev)/elapsed,.35f),2);
      rotation=Unit(Quaternion.Slerp(rotation,q,1-Mathf.Exp(-elapsed*(imu?8:18))));
     }else{State="REJECTED TAG";return;}
     lastFix=now;
     if(requested){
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
   State=!calibrated?"FIND TAG / CALIBRATE":stale<.18f?(imu?"6DOF FUSED":"6DOF OPTICAL"):stale<.35f?"IMU COAST":stale<.75f?"POSE HELD":"TAG LOST";
  }
  public bool TryPose(HeadPoseFusion head,out Pose pose){
   pose=default;if(!enabled||!HasPose){renderReady=false;return false;}
   Pose w=head.SessionToWorld;float age=Mathf.Clamp(Time.unscaledTime-lastFix,0,.065f);
   Vector3 p=position+(Time.unscaledTime-lastFix<.18f?velocity*age:Vector3.zero)+rotation*modelOffset;
   float now=Time.unscaledTime;float dt=Mathf.Clamp(now-renderAt,0,.05f);renderAt=now;
   Quaternion q=rotation*modelFromTag;
   if(!renderReady){renderPosition=p;renderRotation=q;renderReady=true;}else{renderPosition=Vector3.Lerp(renderPosition,p,1-Mathf.Exp(-dt*24));renderRotation=Quaternion.Slerp(renderRotation,q,1-Mathf.Exp(-dt*36));}
   pose=new Pose(w.position+w.rotation*renderPosition,w.rotation*renderRotation);return true;
  }
  public bool Calibrated=>calibrated;
  public bool Enabled=>enabled;
 }
}
