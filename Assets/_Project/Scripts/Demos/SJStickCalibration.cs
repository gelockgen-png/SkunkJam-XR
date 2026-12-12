using System;
using UnityEngine;
namespace CardboardXR.Demos {
 // Calibrates the existing normalized BLE packet, without changing firmware or assuming a stick orientation.
 public sealed class SJStickCalibration {
  const string Key="SJ.Stick.V013";
  Vector2 center,forward,right,back,left,filtered;bool ready,hasFilter;
  int stage=-1;
  public bool Active=>stage>=0;
  public string Prompt=>stage==0?"Release stick • confirm center":stage==1?"Hold stick FORWARD • confirm":stage==2?"Hold stick RIGHT • confirm":stage==3?"Hold stick BACK • confirm":stage==4?"Hold stick LEFT • confirm":"";
  public SJStickCalibration(){if(PlayerPrefs.HasKey(Key)){try{var data=JsonUtility.FromJson<Stored>(PlayerPrefs.GetString(Key));if(data!=null){center=data.c;forward=data.f;right=data.r;back=data.b;left=data.l;ready=Valid(center,forward,right,back,left);}}catch(ArgumentException){ready=false;}}}
  [Serializable] class Stored {public Vector2 c,f,r,b,l;}
  static bool Valid(Vector2 c,Vector2 f,Vector2 r,Vector2 b,Vector2 l){
   f-=c;r-=c;b-=c;l-=c;
   return f.magnitude>.22f&&r.magnitude>.22f&&b.magnitude>.22f&&l.magnitude>.22f&&Mathf.Abs(Vector2.Dot(f.normalized,r.normalized))<.55f&&Vector2.Dot(f.normalized,b.normalized)<-.65f&&Vector2.Dot(r.normalized,l.normalized)<-.65f;
  }
  Vector2[] captured=new Vector2[5];
  public void Begin(){stage=0;hasFilter=false;}
  public void Cancel(){stage=-1;}
  public void Observe(int x,int y){Vector2 raw=new Vector2(x,y)/1000f;filtered=hasFilter?Vector2.Lerp(filtered,raw,.38f):raw;hasFilter=true;}
  public string Capture(){
   if(!Active||!hasFilter)return "Waiting for controller";
   if(stage>0&&(filtered-captured[0]).magnitude<.22f)return "Move stick farther, then confirm";
   captured[stage++]=filtered;
   if(stage<5)return Prompt;
   stage=-1;
   if(!Valid(captured[0],captured[1],captured[2],captured[3],captured[4]))return "Stick calibration rejected • retry";
   center=captured[0];forward=captured[1];right=captured[2];back=captured[3];left=captured[4];ready=true;
   PlayerPrefs.SetString(Key,JsonUtility.ToJson(new Stored{c=center,f=forward,r=right,b=back,l=left}));PlayerPrefs.Save();return "Stick calibration saved";
  }
  public Vector2 Value(bool invertY){
   Vector2 v=filtered;
   if(ready){
    Vector2 f=(forward-center).normalized,r=(right-center).normalized,d=v-center;
    float det=r.x*f.y-r.y*f.x;
    float x=(d.x*f.y-d.y*f.x)/det,y=(r.x*d.y-r.y*d.x)/det;
    v=new Vector2(x/(x>=0?(right-center).magnitude:(left-center).magnitude),y/(y>=0?(forward-center).magnitude:(back-center).magnitude));
   }else v.y=-v.y;
   if(invertY)v.y=-v.y;
   float n=v.magnitude;return n<.12f?Vector2.zero:v.normalized*Mathf.Clamp01((n-.12f)/.88f);
  }
  public bool Ready=>ready;
 }
}
